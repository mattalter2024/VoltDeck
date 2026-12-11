namespace VoltDeck.Core.Models;

/// <summary>
/// Configurable hardware profile applied when on AC power (Plugged In) or DC power (On Battery).
/// Calibrated out of the box for the Gigabyte AERO X16 (Ryzen AI 300 + RTX 50-series 85W TGP + 165Hz IPS + 1-zone RGB).
/// </summary>
public sealed class PowerProfile
{
    public string Name { get; set; } = "Custom";

    // GPU controls (AERO X16 RTX 5050/5060/5070 85W max TGP envelope)
    public GpuMode GpuMode { get; set; } = GpuMode.Standard;
    public bool ApplyGpuPowerLimit { get; set; }
    public int GpuPowerLimitWatts { get; set; } = AeroX16Spec.DefaultGpuMaxTgpWatts;

    // Display power controls (AERO X16 165Hz 1600p IPS)
    public bool ApplyRefreshRate { get; set; } = true;
    public bool UseMaxRefreshRate { get; set; }
    public int RefreshRateHz { get; set; } = AeroX16Spec.DefaultBatteryRefreshRateHz;

    public bool ApplyBrightness { get; set; } = true;
    public int BrightnessPercent { get; set; } = 75;

    public bool ApplyDisplaySleep { get; set; } = true;
    /// <summary>
    /// Display turn-off timeout in minutes (0 = Never).
    /// </summary>
    public int DisplaySleepMinutes { get; set; } = 10;

    // Keyboard backlighting controls (AERO X16 1-Zone HID LampArray RGB)
    public bool ApplyKeyboardBacklight { get; set; } = true;
    public KeyboardBacklightSettings Keyboard { get; set; } = new();

    // System power plan & cooling
    public bool ApplyPowerPlan { get; set; } = true;
    public WindowsPowerPlan PowerPlan { get; set; } = WindowsPowerPlan.Balanced;

    public bool ApplyFanMode { get; set; } = true;
    public FanControlMode FanMode { get; set; } = FanControlMode.Auto;

    public PowerProfile Clone() => new()
    {
        Name = Name,
        GpuMode = GpuMode,
        ApplyGpuPowerLimit = ApplyGpuPowerLimit,
        GpuPowerLimitWatts = GpuPowerLimitWatts,
        ApplyRefreshRate = ApplyRefreshRate,
        UseMaxRefreshRate = UseMaxRefreshRate,
        RefreshRateHz = RefreshRateHz,
        ApplyBrightness = ApplyBrightness,
        BrightnessPercent = BrightnessPercent,
        ApplyDisplaySleep = ApplyDisplaySleep,
        DisplaySleepMinutes = DisplaySleepMinutes,
        ApplyKeyboardBacklight = ApplyKeyboardBacklight,
        Keyboard = Keyboard.Clone(),
        ApplyPowerPlan = ApplyPowerPlan,
        PowerPlan = PowerPlan,
        ApplyFanMode = ApplyFanMode,
        FanMode = FanMode
    };

    public static PowerProfile CreateDefaultPluggedIn() => new()
    {
        Name = "On Power (AC)",
        GpuMode = GpuMode.Performance,
        ApplyGpuPowerLimit = false,
        GpuPowerLimitWatts = AeroX16Spec.DefaultGpuMaxTgpWatts, // 85W max TGP on AERO X16
        ApplyRefreshRate = true,
        UseMaxRefreshRate = true,
        RefreshRateHz = AeroX16Spec.DefaultNativeRefreshRateHz, // 165Hz
        ApplyBrightness = true,
        BrightnessPercent = 85,
        ApplyDisplaySleep = true,
        DisplaySleepMinutes = 15,
        ApplyKeyboardBacklight = true,
        Keyboard = new KeyboardBacklightSettings
        {
            Mode = KeyboardBacklightMode.Static,
            ColorHex = "#38BDF8", // Aero Cyan
            BrightnessPercent = 80,
            IdleTimeoutSeconds = 300 // 5 min on AC
        },
        ApplyPowerPlan = true,
        PowerPlan = WindowsPowerPlan.HighPerformance,
        ApplyFanMode = true,
        FanMode = FanControlMode.Auto
    };

    public static PowerProfile CreateDefaultOnBattery() => new()
    {
        Name = "Off Power (Battery)",
        GpuMode = GpuMode.Eco, // Disables discrete GPU to maximize 76Wh battery life
        ApplyGpuPowerLimit = false,
        GpuPowerLimitWatts = 45,
        ApplyRefreshRate = true,
        UseMaxRefreshRate = false,
        RefreshRateHz = AeroX16Spec.DefaultBatteryRefreshRateHz, // 60Hz
        ApplyBrightness = true,
        BrightnessPercent = 45,
        ApplyDisplaySleep = true,
        DisplaySleepMinutes = 3,
        ApplyKeyboardBacklight = true,
        Keyboard = new KeyboardBacklightSettings
        {
            Mode = KeyboardBacklightMode.Static,
            ColorHex = "#FFE0B2", // Low-power Warm White
            BrightnessPercent = 30,
            IdleTimeoutSeconds = 30 // Turn off keyboard LEDs after 30s idle on battery
        },
        ApplyPowerPlan = true,
        PowerPlan = WindowsPowerPlan.PowerSaver,
        ApplyFanMode = true,
        FanMode = FanControlMode.Silent
    };
}
