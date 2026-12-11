namespace VoltDeck.Core.Models;

/// <summary>
/// Persisted application configuration for VoltDeck (AERO X16 Edition).
/// </summary>
public sealed class AppSettings
{
    // First-run hardware & platform pre-check confirmation state
    public bool HasCompletedHardwarePreCheck { get; set; }
    public string ConfirmedPlatformModel { get; set; } = string.Empty;
    public string ConfirmedCpuName { get; set; } = string.Empty;

    /// <summary>
    /// Crash-guard flag: set to true immediately before applying CPU/GPU undervolt/OC
    /// and cleared once the user confirms stability or VoltDeck exits cleanly.
    /// If still true on next launch (e.g. after a BSOD), auto-tuning is skipped for safety.
    /// </summary>
    public bool PendingTuningCrashGuard { get; set; }

    /// <summary>
    /// Automatically apply PluggedInProfile / OnBatteryProfile when AC power is connected or disconnected.
    /// </summary>
    public bool AutoSwitchOnPowerChange { get; set; } = true;

    /// <summary>
    /// When true, manual changes made in Live Controls are preserved until the next AC/Battery transition.
    /// </summary>
    public bool RespectManualOverrideUntilPowerChange { get; set; } = true;

    /// <summary>
    /// Forces Eco mode (dGPU disabled), 60 Hz, keyboard LEDs off, and low brightness if battery hits threshold.
    /// </summary>
    public bool EnableLowBatteryGuard { get; set; } = true;

    public int LowBatteryThresholdPercent { get; set; } = 20;

    /// <summary>
    /// Re-applies the active keyboard color periodically and after wake-from-sleep (AERO X16 EC drops color on cold boot/sleep).
    /// </summary>
    public bool ReapplyKeyboardOnWakeAndWatchdog { get; set; } = true;

    /// <summary>
    /// Registers global hotkeys: Ctrl+Alt+K (toggle backlight), Ctrl+Alt+Up/Down (backlight brightness).
    /// </summary>
    public bool EnableGlobalKeyboardHotkeys { get; set; } = true;

    public bool StartWithWindows { get; set; }

    public bool MinimizeToTrayOnClose { get; set; } = true;

    /// <summary>
    /// Enables safe dry-run hardware simulation for testing without an AERO X16 or hybrid dGPU.
    /// </summary>
    public bool SimulationMode { get; set; }

    public PowerProfile PluggedInProfile { get; set; } = PowerProfile.CreateDefaultPluggedIn();

    public PowerProfile OnBatteryProfile { get; set; } = PowerProfile.CreateDefaultOnBattery();

    /// <summary>
    /// Safe AMD CPU undervolt/TDP/Boost and NVIDIA GPU clock/VF tuning settings (locked until Pre-Check confirmation).
    /// </summary>
    public CpuGpuTuningSettings Tuning { get; set; } = CpuGpuTuningSettings.CreateStockDefaults(keepUnlocked: false);

    /// <summary>
    /// Fan control mode, hysteresis, failsafe, and custom CPU/GPU fan curves.
    /// </summary>
    public FanCurveSettings Fans { get; set; } = new();

    public AppSettings Clone() => new()
    {
        HasCompletedHardwarePreCheck = HasCompletedHardwarePreCheck,
        ConfirmedPlatformModel = ConfirmedPlatformModel,
        ConfirmedCpuName = ConfirmedCpuName,
        PendingTuningCrashGuard = PendingTuningCrashGuard,
        AutoSwitchOnPowerChange = AutoSwitchOnPowerChange,
        RespectManualOverrideUntilPowerChange = RespectManualOverrideUntilPowerChange,
        EnableLowBatteryGuard = EnableLowBatteryGuard,
        LowBatteryThresholdPercent = LowBatteryThresholdPercent,
        ReapplyKeyboardOnWakeAndWatchdog = ReapplyKeyboardOnWakeAndWatchdog,
        EnableGlobalKeyboardHotkeys = EnableGlobalKeyboardHotkeys,
        StartWithWindows = StartWithWindows,
        MinimizeToTrayOnClose = MinimizeToTrayOnClose,
        SimulationMode = SimulationMode,
        PluggedInProfile = PluggedInProfile.Clone(),
        OnBatteryProfile = OnBatteryProfile.Clone(),
        Tuning = Tuning.Clone(),
        Fans = Fans.Clone()
    };
}
