namespace VoltDeck.Core.Models;

public sealed class GpuAdapterInfo
{
    public string DeviceInstanceId { get; init; } = string.Empty;
    public string Name { get; init; } = "Unknown GPU";
    public string Vendor { get; init; } = "Unknown";
    public GpuRole Role { get; init; } = GpuRole.Unknown;
    public bool IsEnabled { get; set; } = true;
    public bool IsPrimaryDisplayOutput { get; init; }
    public string DriverVersion { get; init; } = string.Empty;

    // Optional live telemetry (NVIDIA via nvidia-smi or WMI)
    public double? TemperatureC { get; set; }
    public double? PowerDrawWatts { get; set; }
    public double? UtilizationPercent { get; set; }
    public bool SupportsPowerLimit { get; set; }
    public int? MinPowerLimitWatts { get; set; }
    public int? MaxPowerLimitWatts { get; set; }
    public int? CurrentPowerLimitWatts { get; set; }
}

public sealed class DisplayInfo
{
    public string DeviceName { get; init; } = @"\\.\DISPLAY1";
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1080;
    public int CurrentRefreshRateHz { get; init; } = 60;
    public IReadOnlyList<int> SupportedRefreshRatesHz { get; init; } = [60];
    public int? BrightnessPercent { get; init; }
    public bool SupportsBrightnessControl { get; init; }
    public int DisplaySleepAcMinutes { get; init; } = 15;
    public int DisplaySleepDcMinutes { get; init; } = 5;
}

public sealed class PowerStatusInfo
{
    public PowerSource PowerSource { get; init; } = PowerSource.Unknown;
    public int BatteryPercent { get; init; } = 100;
    public bool IsCharging { get; init; }
    public bool HasBattery { get; init; }
    public int? BatteryLifeRemainingMinutes { get; init; }
    public WindowsPowerPlan ActivePowerPlan { get; init; } = WindowsPowerPlan.Balanced;
}

public sealed record OperationResult(bool Success, string Message)
{
    public static OperationResult Ok(string message) => new(true, message);
    public static OperationResult Fail(string message) => new(false, message);
}

public sealed record ActionLogEntry(
    DateTimeOffset Timestamp,
    string Category,
    string Message,
    bool IsError = false);

public sealed class ProfileApplyResult
{
    public string ProfileName { get; init; } = string.Empty;
    public string TriggerReason { get; init; } = string.Empty;
    public List<string> AppliedActions { get; } = [];
    public List<string> Warnings { get; } = [];
    public List<string> Errors { get; } = [];
    public bool Succeeded => Errors.Count == 0;
}

public sealed class PowerSourceChangedEventArgs : EventArgs
{
    public PowerSourceChangedEventArgs(PowerStatusInfo status)
    {
        Status = status;
    }

    public PowerStatusInfo Status { get; }
}
