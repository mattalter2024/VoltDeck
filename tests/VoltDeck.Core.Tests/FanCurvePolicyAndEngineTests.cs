using VoltDeck.Core.Models;
using VoltDeck.Core.Services;
using Xunit;

namespace VoltDeck.Core.Tests;

public sealed class FanCurvePolicyAndEngineTests
{
    [Fact]
    public void SanitizeCurve_SortsClampsEnforcesMonotonicAndSafetyFloor()
    {
        var messy = new List<FanCurvePoint>
        {
            new(95, 20), // dangerously low at critical temp!
            new(50, 60),
            new(70, 40), // non-monotonic drop!
            new(40, 10)
        };

        var clean = FanCurvePolicy.SanitizeCurve(messy, isGpu: false);

        Assert.Equal(4, clean.Count);
        Assert.Equal(40, clean[0].TemperatureC);
        Assert.Equal(50, clean[1].TemperatureC);
        Assert.Equal(70, clean[2].TemperatureC);
        Assert.Equal(95, clean[3].TemperatureC);

        // Monotonic non-decreasing
        Assert.True(clean[2].FanSpeedPercent >= clean[1].FanSpeedPercent);
        // Critical CPU temp (>= 95C) forced to 100%
        Assert.Equal(100, clean[3].FanSpeedPercent);
    }

    [Fact]
    public void EvaluateDutyPercent_InterpolatesLinearlyBetweenPoints()
    {
        var curve = new List<FanCurvePoint>
        {
            new(40, 20),
            new(60, 60),
            new(80, 90),
            new(95, 100)
        };

        int mid = FanCurvePolicy.EvaluateDutyPercent(
            currentTempC: 50.0,
            rawCurve: curve,
            previousDutyPercent: 20,
            lastAppliedTempC: 40.0,
            hysteresisC: 3,
            isGpu: false,
            out bool failsafe);

        Assert.Equal(40, mid);
        Assert.False(failsafe);
    }

    [Fact]
    public void EvaluateDutyPercent_AppliesDownwardHysteresisToPreventFanHunting()
    {
        var curve = FanCurveSettings.CreateBalancedCpuCurve();

        // Previous duty was 65% at 75C; temperature dips slightly to 73C (only 2C drop < 3C hysteresis)
        int held = FanCurvePolicy.EvaluateDutyPercent(
            currentTempC: 73.0,
            rawCurve: curve,
            previousDutyPercent: 65,
            lastAppliedTempC: 75.0,
            hysteresisC: 3,
            isGpu: false,
            out _);
        Assert.Equal(65, held);

        // Once temp drops to 71C (4C drop >= 3C hysteresis), fan ramps down cleanly
        int dropped = FanCurvePolicy.EvaluateDutyPercent(
            currentTempC: 71.0,
            rawCurve: curve,
            previousDutyPercent: 65,
            lastAppliedTempC: 75.0,
            hysteresisC: 3,
            isGpu: false,
            out _);
        Assert.True(dropped < 65);
    }

    [Fact]
    public void EvaluateDutyPercent_EnforcesHardThermalFailsafeAtCriticalTemperatures()
    {
        var lazyCurve = new List<FanCurvePoint>
        {
            new(40, 0),
            new(85, 30)
        };

        int cpuCrit = FanCurvePolicy.EvaluateDutyPercent(95.0, lazyCurve, 30, 80.0, 3, isGpu: false, out bool cpuFail);
        Assert.Equal(100, cpuCrit);
        Assert.True(cpuFail);

        int gpuCrit = FanCurvePolicy.EvaluateDutyPercent(89.0, lazyCurve, 30, 75.0, 3, isGpu: true, out bool gpuFail);
        Assert.Equal(100, gpuCrit);
        Assert.True(gpuFail);
    }

    [Fact]
    public void EvaluateDutyPercent_UsesSafeModerateFallbackWhenSensorIsUnavailable()
    {
        int fallback = FanCurvePolicy.EvaluateDutyPercent(
            currentTempC: null,
            rawCurve: FanCurveSettings.CreateQuietCpuCurve(),
            previousDutyPercent: 0,
            lastAppliedTempC: null,
            hysteresisC: 3,
            isGpu: false,
            out bool failsafe);

        Assert.Equal(FanCurvePolicy.FallbackDutyWhenSensorUnavailable, fallback);
        Assert.False(failsafe);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(70, 160)]
    [InlineData(80, 183)]
    [InlineData(100, 229)]
    public void PercentToGigabyteRawDuty_MatchesVerifiedFirmwareScale(int pct, int expectedRaw)
    {
        Assert.Equal(expectedRaw, FanCurvePolicy.PercentToGigabyteRawDuty(pct));
    }

    [Fact]
    public void DecodeGigabyteRpm_HandlesBothBigEndianAndPreSwappedRegisters()
    {
        // 2800 RPM = 0x0AF0; stored big-endian in Gigabyte EC = 0xF00A (61450)
        Assert.Equal(2800, FanCurvePolicy.DecodeGigabyteRpm(0xF00A));
        // 2560 RPM = 0x0A00; stored big-endian = 0x000A (10)
        Assert.Equal(2560, FanCurvePolicy.DecodeGigabyteRpm(0x000A));
        // Already little-endian 3200 RPM
        Assert.Equal(3200, FanCurvePolicy.DecodeGigabyteRpm(3200));
        // Fan stopped
        Assert.Equal(0, FanCurvePolicy.DecodeGigabyteRpm(0));
    }

    [Fact]
    public void FanCurveEngine_DrivesCustomCurveAndRestoresAutoOnDispose()
    {
        var sim = new SimulatedHardwareBackend();
        sim.SetSimulatedTemps(cpuTempC: 84.0, gpuTempC: 80.0);

        using (var engine = new FanCurveEngine(sim))
        {
            var cfg = new FanCurveSettings
            {
                Mode = FanControlMode.CustomCurve,
                RestoreAutoOnExit = true,
                CpuCurve = FanCurveSettings.CreateBalancedCpuCurve(),
                GpuCurve = FanCurveSettings.CreateBalancedGpuCurve()
            };

            var res = engine.ApplySettings(cfg, applyImmediately: true);
            Assert.True(res.Success);
            Assert.Equal(84, sim.LastAppliedCpuFanDuty);
            Assert.Equal(86, sim.LastAppliedGpuFanDuty);
            Assert.False(sim.AutoFanRestored);
        }

        // Disposing FanCurveEngine must automatically hand fans back to BIOS Auto control
        Assert.True(sim.AutoFanRestored);
    }

    [Fact]
    public async Task ProfileOrchestrator_SwitchesFanModeAcrossAcAndBatteryTransitions()
    {
        var sim = new SimulatedHardwareBackend();
        var store = new InMemorySettingsStore(new AppSettings
        {
            AutoSwitchOnPowerChange = true,
            PluggedInProfile = new PowerProfile
            {
                Name = "AC Gaming",
                GpuMode = GpuMode.Performance,
                ApplyFanMode = true,
                FanMode = FanControlMode.Turbo
            },
            OnBatteryProfile = new PowerProfile
            {
                Name = "Battery Quiet",
                GpuMode = GpuMode.Eco,
                ApplyFanMode = true,
                FanMode = FanControlMode.Silent
            }
        });

        using var fanEngine = new FanCurveEngine(sim);
        using var orchestrator = new ProfileOrchestrator(sim, sim, sim, store, fanEngine: fanEngine);
        await orchestrator.InitializeAsync(applyInitialProfile: false);

        // Unplug -> Silent fan mode
        await orchestrator.HandlePowerStatusUpdateAsync(new PowerStatusInfo
        {
            PowerSource = PowerSource.OnBattery,
            BatteryPercent = 80,
            HasBattery = true
        });
        Assert.Equal(20, sim.LastAppliedCpuFanDuty);

        // Plug back in -> Turbo fan mode (100%)
        await orchestrator.HandlePowerStatusUpdateAsync(new PowerStatusInfo
        {
            PowerSource = PowerSource.PluggedIn,
            BatteryPercent = 81,
            HasBattery = true
        });
        Assert.Equal(100, sim.LastAppliedCpuFanDuty);
        Assert.Equal(100, sim.LastAppliedGpuFanDuty);
    }

    private sealed class InMemorySettingsStore(AppSettings settings) : Core.Interfaces.ISettingsStore
    {
        private AppSettings _settings = settings;
        public AppSettings Load() => _settings.Clone();
        public void Save(AppSettings settings) => _settings = settings.Clone();
    }
}
