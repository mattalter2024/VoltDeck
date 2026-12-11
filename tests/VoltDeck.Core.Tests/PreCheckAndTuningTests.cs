using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;
using Xunit;

namespace VoltDeck.Core.Tests;

public sealed class PreCheckAndTuningTests
{
    private sealed class InMemorySettingsStore : ISettingsStore
    {
        public AppSettings Current { get; set; } = new();
        public AppSettings Load() => Current.Clone();
        public void Save(AppSettings settings) => Current = settings.Clone();
    }

    [Theory]
    [InlineData("AMD Ryzen AI 9 HX 370 w/ Radeon 890M", "AuthenticAMD", CpuVendor.Amd, AmdRyzenFamily.RyzenAi300StrixOrKrackan)]
    [InlineData("AMD Ryzen AI 7 350 w/ Radeon 860M", "AuthenticAMD", CpuVendor.Amd, AmdRyzenFamily.RyzenAi300StrixOrKrackan)]
    [InlineData("AMD Ryzen 7 8845HS w/ Radeon 780M Graphics", "AuthenticAMD", CpuVendor.Amd, AmdRyzenFamily.Ryzen7040Or8040Mobile)]
    [InlineData("Intel(R) Core(TM) Ultra 9 185H", "GenuineIntel", CpuVendor.Intel, AmdRyzenFamily.None)]
    public void ClassifyCpu_IdentifiesAmdRyzenFamiliesAndIntel(
        string name,
        string mfr,
        CpuVendor expectedVendor,
        AmdRyzenFamily expectedFamily)
    {
        var (vendor, family) = TuningSafetyPolicy.ClassifyCpu(name, mfr);
        Assert.Equal(expectedVendor, vendor);
        Assert.Equal(expectedFamily, family);
    }

    [Fact]
    public void ComputeSafeBounds_LocksOutAmdSmuOnIntelCpu()
    {
        var bounds = TuningSafetyPolicy.ComputeSafeBounds(
            CpuVendor.Intel,
            AmdRyzenFamily.None,
            isAeroX16: false,
            isAdmin: true,
            isHvciEnabled: false,
            isRyzenAdjAvailable: true,
            hasNvidiaDiscreteGpu: true,
            isNvidiaSmiAvailable: true,
            isNvmlAvailable: true);

        Assert.False(bounds.CpuUndervoltSupported);
        Assert.False(bounds.CpuTdpSupported);
        Assert.True(bounds.GpuClockTuningSupported);
    }

    [Fact]
    public void ClampToSafeBounds_BlocksPositiveOvervoltAndExcessiveOffsets()
    {
        var bounds = TuningSafetyPolicy.ComputeSafeBounds(
            CpuVendor.Amd,
            AmdRyzenFamily.RyzenAi300StrixOrKrackan,
            isAeroX16: true,
            isAdmin: true,
            isHvciEnabled: false,
            isRyzenAdjAvailable: true,
            hasNvidiaDiscreteGpu: true,
            isNvidiaSmiAvailable: true,
            isNvmlAvailable: true);

        var unsafeRequest = new CpuGpuTuningSettings
        {
            TuningUnlockedByUser = true,
            CurveOptimizerAllCore = +20,       // Attempted positive overvolt -> must clamp to 0
            CpuSustainedPowerWatts = 95,       // Exceeds AERO X16 54W limit
            CpuBoostPowerWatts = 120,
            CpuTempLimitC = 105,               // Exceeds 95°C cap
            GpuCoreClockOffsetMHz = +450,      // Exceeds +175 MHz AERO X16 safe cap
            GpuMemoryClockOffsetMHz = +1500,   // Exceeds +500 MHz safe cap
            GpuMaxCoreClockMHz = 3500          // Exceeds 2700 MHz cap
        };

        var clamped = TuningSafetyPolicy.ClampToSafeBounds(unsafeRequest, bounds);

        Assert.Equal(0, clamped.CurveOptimizerAllCore);
        Assert.Equal(54, clamped.CpuSustainedPowerWatts);
        Assert.Equal(54, clamped.CpuBoostPowerWatts);
        Assert.Equal(95, clamped.CpuTempLimitC);
        Assert.Equal(175, clamped.GpuCoreClockOffsetMHz);
        Assert.Equal(500, clamped.GpuMemoryClockOffsetMHz);
        Assert.Equal(2700, clamped.GpuMaxCoreClockMHz);

        // Extreme negative undervolt (-80) must also clamp to -30
        unsafeRequest.CurveOptimizerAllCore = -80;
        var clampedNeg = TuningSafetyPolicy.ClampToSafeBounds(unsafeRequest, bounds);
        Assert.Equal(-30, clampedNeg.CurveOptimizerAllCore);
    }

    [Theory]
    [InlineData(0, 0x0u)]
    [InlineData(-10, 0xFFFF6u)]
    [InlineData(-30, 0xFFFE2u)]
    [InlineData(-50, 0xFFFE2u)] // Clamped at -30
    public void EncodeAmdCurveOptimizerAllCore_ProducesCorrectSmuHex(int offset, uint expected)
    {
        Assert.Equal(expected, TuningSafetyPolicy.EncodeAmdCurveOptimizerAllCore(offset));
    }

    [Fact]
    public async Task ApplyTuning_RefusesWhenLockedAndArmsCrashGuardWhenUnlocked()
    {
        var sim = new SimulatedHardwareBackend();
        var store = new InMemorySettingsStore();
        var report = sim.RunPreCheck();

        using var orchestrator = new ProfileOrchestrator(sim, sim, sim, store, tuningController: sim);
        await orchestrator.InitializeAsync();

        // Locked before Pre-Check confirmation -> refused
        var lockedReq = CpuGpuTuningSettings.CreateAeroX16SafeCoolAndFastPreset();
        lockedReq.TuningUnlockedByUser = false;
        var lockedRes = await orchestrator.ApplyTuningAsync(lockedReq, report);
        Assert.False(lockedRes.Succeeded);
        Assert.Equal(0, sim.LastCurveOptimizerOffset);

        // Unlocked after Pre-Check -> applies clamped values & arms Crash-Guard
        var unlockedReq = CpuGpuTuningSettings.CreateAeroX16SafeCoolAndFastPreset();
        unlockedReq.TuningUnlockedByUser = true;
        var okRes = await orchestrator.ApplyTuningAsync(unlockedReq, report);

        Assert.True(okRes.Succeeded);
        Assert.Equal(-10, sim.LastCurveOptimizerOffset);
        Assert.Equal(100, sim.LastGpuCoreOffsetMHz);
        Assert.Equal(250, sim.LastGpuMemOffsetMHz);
        Assert.True(store.Current.PendingTuningCrashGuard);

        // Simulate BSOD reboot (new orchestrator instance loads persisted PendingTuningCrashGuard == true)
        using var afterCrash = new ProfileOrchestrator(sim, sim, sim, store, tuningController: sim);
        Assert.True(afterCrash.CrashGuardTrippedOnStartup);
        Assert.False(afterCrash.Settings.PendingTuningCrashGuard);
        Assert.False(afterCrash.Settings.Tuning.ApplyCpuUndervolt);
        Assert.False(afterCrash.Settings.Tuning.ApplyGpuClockOffsets);
    }

    [Fact]
    public async Task ResetTuningToStock_ClearsCrashGuardAndRestoresHardware()
    {
        var sim = new SimulatedHardwareBackend();
        var store = new InMemorySettingsStore();
        var report = sim.RunPreCheck();

        using var orchestrator = new ProfileOrchestrator(sim, sim, sim, store, tuningController: sim);
        await orchestrator.InitializeAsync();

        var preset = CpuGpuTuningSettings.CreateAeroX16SafeCoolAndFastPreset();
        await orchestrator.ApplyTuningAsync(preset, report);
        Assert.True(store.Current.PendingTuningCrashGuard);

        var resetRes = await orchestrator.ResetTuningToStockAsync(report);
        Assert.True(resetRes.Success);
        Assert.False(store.Current.PendingTuningCrashGuard);
        Assert.Equal(0, sim.LastCurveOptimizerOffset);
        Assert.Equal(0, sim.LastGpuCoreOffsetMHz);
        Assert.Equal(0, sim.LastGpuMemOffsetMHz);
    }
}
