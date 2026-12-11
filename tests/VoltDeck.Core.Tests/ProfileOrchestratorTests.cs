using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;
using Xunit;

namespace VoltDeck.Core.Tests;

public sealed class ProfileOrchestratorTests
{
    private sealed class InMemorySettingsStore : ISettingsStore
    {
        public AppSettings Current { get; set; } = new();
        public AppSettings Load() => Current.Clone();
        public void Save(AppSettings settings) => Current = settings.Clone();
    }

    [Fact]
    public async Task UnpluggingPower_AutomaticallyDisablesDgpuAndLowersDisplayPower()
    {
        var sim = new SimulatedHardwareBackend();
        var store = new InMemorySettingsStore();
        using var orchestrator = new ProfileOrchestrator(sim, sim, sim, store);

        await orchestrator.InitializeAsync(applyInitialProfile: true);

        Assert.Equal(GpuMode.Performance, sim.GetCurrentGpuMode());
        Assert.Equal(165, sim.GetPrimaryDisplayInfo().CurrentRefreshRateHz);

        // Simulate unplugging charger -> OnBattery
        await orchestrator.HandlePowerStatusUpdateAsync(new PowerStatusInfo
        {
            PowerSource = PowerSource.OnBattery,
            BatteryPercent = 82,
            HasBattery = true
        });

        Assert.Equal(GpuMode.Eco, sim.GetCurrentGpuMode());
        Assert.False(sim.GetAdapters().First(a => a.Role == GpuRole.Discrete).IsEnabled);
        Assert.Equal(60, sim.GetPrimaryDisplayInfo().CurrentRefreshRateHz);
        Assert.Equal(45, sim.GetPrimaryDisplayInfo().BrightnessPercent);
        Assert.Equal(3, sim.GetPrimaryDisplayInfo().DisplaySleepDcMinutes);
        Assert.Equal(WindowsPowerPlan.PowerSaver, sim.GetPowerStatus().ActivePowerPlan);
    }

    [Fact]
    public async Task PluggingInPower_ReEnablesDgpuAndRestoresMaxRefreshRate()
    {
        var sim = new SimulatedHardwareBackend();
        var store = new InMemorySettingsStore();
        using var orchestrator = new ProfileOrchestrator(sim, sim, sim, store);

        await orchestrator.InitializeAsync(applyInitialProfile: false);

        // Move to battery first
        await orchestrator.HandlePowerStatusUpdateAsync(new PowerStatusInfo
        {
            PowerSource = PowerSource.OnBattery,
            BatteryPercent = 70,
            HasBattery = true
        });
        Assert.Equal(GpuMode.Eco, sim.GetCurrentGpuMode());

        // Plug back in -> AC
        await orchestrator.HandlePowerStatusUpdateAsync(new PowerStatusInfo
        {
            PowerSource = PowerSource.PluggedIn,
            BatteryPercent = 71,
            IsCharging = true,
            HasBattery = true
        });

        Assert.Equal(GpuMode.Performance, sim.GetCurrentGpuMode());
        Assert.True(sim.GetAdapters().First(a => a.Role == GpuRole.Discrete).IsEnabled);
        Assert.Equal(165, sim.GetPrimaryDisplayInfo().CurrentRefreshRateHz);
        Assert.Equal(WindowsPowerPlan.HighPerformance, sim.GetPowerStatus().ActivePowerPlan);
    }

    [Fact]
    public async Task ManualOverride_IsPreservedUntilNextPowerTransition()
    {
        var sim = new SimulatedHardwareBackend();
        var store = new InMemorySettingsStore();
        using var orchestrator = new ProfileOrchestrator(sim, sim, sim, store);

        await orchestrator.InitializeAsync();
        await orchestrator.HandlePowerStatusUpdateAsync(new PowerStatusInfo
        {
            PowerSource = PowerSource.OnBattery,
            BatteryPercent = 80,
            HasBattery = true
        });

        // User manually enables Standard GPU mode while still on battery
        var res = await orchestrator.ApplyManualGpuModeAsync(GpuMode.Standard);
        Assert.True(res.Success);
        Assert.True(orchestrator.IsManualOverrideActive);
        Assert.Equal(GpuMode.Standard, sim.GetCurrentGpuMode());

        // Battery drains from 80% -> 75% (no power source transition, above low-battery guard)
        await orchestrator.HandlePowerStatusUpdateAsync(new PowerStatusInfo
        {
            PowerSource = PowerSource.OnBattery,
            BatteryPercent = 75,
            HasBattery = true
        });

        // VoltDeck MUST NOT hijack user's manual override
        Assert.Equal(GpuMode.Standard, sim.GetCurrentGpuMode());
        Assert.True(orchestrator.IsManualOverrideActive);

        // Next AC transition clears manual override and applies AC profile
        await orchestrator.HandlePowerStatusUpdateAsync(new PowerStatusInfo
        {
            PowerSource = PowerSource.PluggedIn,
            BatteryPercent = 76,
            HasBattery = true
        });

        Assert.False(orchestrator.IsManualOverrideActive);
        Assert.Equal(GpuMode.Performance, sim.GetCurrentGpuMode());
    }

    [Fact]
    public async Task LowBatteryGuard_ForcesEcoModeAndLowBrightnessAtThreshold()
    {
        var sim = new SimulatedHardwareBackend();
        var store = new InMemorySettingsStore();
        store.Current.OnBatteryProfile.GpuMode = GpuMode.Standard; // User normally leaves dGPU on while on battery
        store.Current.EnableLowBatteryGuard = true;
        store.Current.LowBatteryThresholdPercent = 20;

        using var orchestrator = new ProfileOrchestrator(sim, sim, sim, store);
        await orchestrator.InitializeAsync();

        await orchestrator.HandlePowerStatusUpdateAsync(new PowerStatusInfo
        {
            PowerSource = PowerSource.OnBattery,
            BatteryPercent = 40,
            HasBattery = true
        });
        Assert.Equal(GpuMode.Standard, sim.GetCurrentGpuMode());

        // Battery hits 18% -> Low Battery Guard kicks in
        await orchestrator.HandlePowerStatusUpdateAsync(new PowerStatusInfo
        {
            PowerSource = PowerSource.OnBattery,
            BatteryPercent = 18,
            HasBattery = true
        });

        Assert.Equal(GpuMode.Eco, sim.GetCurrentGpuMode());
        Assert.Equal(60, sim.GetPrimaryDisplayInfo().CurrentRefreshRateHz);
        Assert.True(sim.GetPrimaryDisplayInfo().BrightnessPercent <= 25);
        Assert.Equal(WindowsPowerPlan.PowerSaver, sim.GetPowerStatus().ActivePowerPlan);
    }
}
