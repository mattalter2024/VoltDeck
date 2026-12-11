using VoltDeck.Core.Models;
using VoltDeck.Core.Services;
using Xunit;

namespace VoltDeck.Core.Tests;

public sealed class JsonSettingsStoreTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsAllProfilesAndFlags()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"voltdeck_test_{Guid.NewGuid():N}.json");
        try
        {
            var store = new JsonSettingsStore(tempFile);
            var settings = new AppSettings
            {
                AutoSwitchOnPowerChange = true,
                EnableLowBatteryGuard = true,
                LowBatteryThresholdPercent = 15,
                PluggedInProfile = new PowerProfile
                {
                    Name = "Desk AC",
                    GpuMode = GpuMode.Performance,
                    ApplyGpuPowerLimit = true,
                    GpuPowerLimitWatts = 125,
                    ApplyRefreshRate = true,
                    UseMaxRefreshRate = true,
                    RefreshRateHz = 240,
                    ApplyBrightness = false,
                    BrightnessPercent = 90,
                    ApplyDisplaySleep = true,
                    DisplaySleepMinutes = 20,
                    ApplyPowerPlan = true,
                    PowerPlan = WindowsPowerPlan.HighPerformance
                },
                OnBatteryProfile = new PowerProfile
                {
                    Name = "Travel Battery",
                    GpuMode = GpuMode.Eco,
                    ApplyRefreshRate = true,
                    UseMaxRefreshRate = false,
                    RefreshRateHz = 60,
                    ApplyBrightness = true,
                    BrightnessPercent = 35,
                    ApplyDisplaySleep = true,
                    DisplaySleepMinutes = 2,
                    ApplyPowerPlan = true,
                    PowerPlan = WindowsPowerPlan.PowerSaver
                }
            };

            store.Save(settings);
            var loaded = store.Load();

            Assert.Equal(15, loaded.LowBatteryThresholdPercent);
            Assert.Equal(GpuMode.Performance, loaded.PluggedInProfile.GpuMode);
            Assert.True(loaded.PluggedInProfile.ApplyGpuPowerLimit);
            Assert.Equal(125, loaded.PluggedInProfile.GpuPowerLimitWatts);
            Assert.False(loaded.PluggedInProfile.ApplyBrightness);

            Assert.Equal(GpuMode.Eco, loaded.OnBatteryProfile.GpuMode);
            Assert.Equal(60, loaded.OnBatteryProfile.RefreshRateHz);
            Assert.Equal(35, loaded.OnBatteryProfile.BrightnessPercent);
            Assert.Equal(2, loaded.OnBatteryProfile.DisplaySleepMinutes);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void Load_RecoversGracefullyFromCorruptedJson()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"voltdeck_corrupt_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tempFile, "{ invalid json !!!");
            var store = new JsonSettingsStore(tempFile);
            var loaded = store.Load();

            Assert.NotNull(loaded);
            Assert.Equal(GpuMode.Eco, loaded.OnBatteryProfile.GpuMode);
            Assert.Equal(GpuMode.Performance, loaded.PluggedInProfile.GpuMode);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
