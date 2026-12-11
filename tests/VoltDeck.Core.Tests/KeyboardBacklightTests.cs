using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;
using Xunit;

namespace VoltDeck.Core.Tests;

public sealed class KeyboardBacklightTests
{
    private sealed class InMemorySettingsStore : ISettingsStore
    {
        public AppSettings Current { get; set; } = new();
        public AppSettings Load() => Current.Clone();
        public void Save(AppSettings settings) => Current = settings.Clone();
    }

    [Theory]
    [InlineData((ushort)0x0059, (ushort)0x0001, true)]   // Standard HID LampArray -> SAFE
    [InlineData((ushort)0xFF01, (ushort)0x0001, false)]  // Gigabyte vendor animation channel -> FORBIDDEN
    [InlineData((ushort)0xFF00, (ushort)0x0001, false)]  // Gigabyte vendor channel -> FORBIDDEN
    [InlineData((ushort)0x0001, (ushort)0x0006, false)]  // Generic keyboard HID -> NOT LampArray
    public void LampArrayProtocol_RejectsForbiddenVendorInterfaces(ushort usagePage, ushort usage, bool expected)
    {
        Assert.Equal(expected, LampArrayProtocol.IsSafeLampArrayInterface(usagePage, usage));
    }

    [Fact]
    public void LampArrayProtocol_BuildsExactAeroX16FeatureReports()
    {
        var ctrl = LampArrayProtocol.BuildControlReport(autonomousMode: false);
        Assert.Equal(new byte[] { 0x06, 0x00 }, ctrl);

        // Pure cyan #00C8FF at 50% brightness -> R=0, G=100, B=128 (rounded), intensity=0xFF
        var report = LampArrayProtocol.BuildRangeUpdateReport(new RgbColor(0, 200, 255), 50, lampCount: 1);
        Assert.Equal(10, report.Length);
        Assert.Equal(0x05, report[0]); // Report ID 5
        Assert.Equal(0x01, report[1]); // LampUpdateComplete flag
        Assert.Equal(0x00, report[2]); // startLo
        Assert.Equal(0x00, report[3]); // startHi
        Assert.Equal(0x00, report[4]); // endLo
        Assert.Equal(0x00, report[5]); // endHi
        Assert.Equal(0, report[6]);    // R scaled
        Assert.Equal(100, report[7]);  // G scaled
        Assert.Equal(128, report[8]);  // B scaled
        Assert.Equal(0xFF, report[9]); // Intensity on
    }

    [Fact]
    public void IdleTimeout_TurnsBacklightOffAfterInactivityAndWakesOnInput()
    {
        var sim = new SimulatedHardwareBackend();
        using var engine = new KeyboardBacklightEngine(sim, sim);

        engine.ApplySettings(new KeyboardBacklightSettings
        {
            Mode = KeyboardBacklightMode.Static,
            ColorHex = "#38BDF8",
            BrightnessPercent = 100,
            IdleTimeoutSeconds = 30
        });

        Assert.False(engine.IsTimedOut);
        Assert.Equal(new RgbColor(0x38, 0xBD, 0xF8), sim.LastWrittenKeyboardRgb);

        // 29s idle -> still ON
        sim.SetSimulatedIdle(TimeSpan.FromSeconds(29));
        engine.Step(TimeSpan.FromMilliseconds(50));
        Assert.False(engine.IsTimedOut);

        // 30s idle -> turns OFF automatically
        sim.SetSimulatedIdle(TimeSpan.FromSeconds(30));
        engine.Step(TimeSpan.FromMilliseconds(50));
        Assert.True(engine.IsTimedOut);
        Assert.Equal(RgbColor.Off, sim.LastWrittenKeyboardRgb);

        // User presses a key (idle resets to 0) -> wakes immediately
        sim.SetSimulatedIdle(TimeSpan.Zero);
        engine.Step(TimeSpan.FromMilliseconds(50));
        Assert.False(engine.IsTimedOut);
        Assert.Equal(new RgbColor(0x38, 0xBD, 0xF8), sim.LastWrittenKeyboardRgb);
    }

    [Fact]
    public void GpuModeIndicator_TintsKeyboardByActiveGpuState()
    {
        var sim = new SimulatedHardwareBackend();
        using var engine = new KeyboardBacklightEngine(sim, sim);

        engine.ApplySettings(new KeyboardBacklightSettings
        {
            Mode = KeyboardBacklightMode.GpuModeIndicator,
            BrightnessPercent = 100,
            IdleTimeoutSeconds = 0
        });

        engine.NotifyGpuMode(GpuMode.Eco);
        Assert.Equal(RgbColor.EcoEmerald, sim.LastWrittenKeyboardRgb);

        engine.NotifyGpuMode(GpuMode.Performance);
        Assert.Equal(RgbColor.PerfRose, sim.LastWrittenKeyboardRgb);

        engine.NotifyGpuMode(GpuMode.Standard);
        Assert.Equal(RgbColor.AeroCyan, sim.LastWrittenKeyboardRgb);
    }

    [Fact]
    public async Task PowerTransition_SwitchesKeyboardProfileAndRestoresOnWake()
    {
        var sim = new SimulatedHardwareBackend();
        var store = new InMemorySettingsStore();
        using var engine = new KeyboardBacklightEngine(sim, sim);
        using var orchestrator = new ProfileOrchestrator(sim, sim, sim, store, engine);

        await orchestrator.InitializeAsync(applyInitialProfile: true);

        // On AC: Aero Cyan 80%, 300s timeout
        Assert.Equal(300, engine.GetCurrentSettings().IdleTimeoutSeconds);
        Assert.Equal("#38BDF8", engine.GetCurrentSettings().ColorHex);

        // Unplug to Battery: Warm White 30%, 30s timeout
        await orchestrator.HandlePowerStatusUpdateAsync(new PowerStatusInfo
        {
            PowerSource = PowerSource.OnBattery,
            BatteryPercent = 80,
            HasBattery = true
        });
        Assert.Equal(30, engine.GetCurrentSettings().IdleTimeoutSeconds);
        Assert.Equal("#FFE0B2", engine.GetCurrentSettings().ColorHex);
        Assert.Equal(30, engine.GetCurrentSettings().BrightnessPercent);

        // Sleep resume re-applies backlight to counter AERO X16 EC cold-boot reset
        int writesBeforeWake = sim.KeyboardWriteCount;
        sim.SimulateResumeFromSleep();
        Assert.True(sim.KeyboardWriteCount > writesBeforeWake);
    }
}
