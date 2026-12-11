using VoltDeck.Core.Models;

namespace VoltDeck.Core.Interfaces;

public interface IGpuController
{
    IReadOnlyList<GpuAdapterInfo> GetAdapters();
    GpuMode GetCurrentGpuMode();
    OperationResult SetGpuMode(GpuMode mode);
    OperationResult SetDiscreteGpuPowerLimit(int watts);
}

public interface IDisplayController
{
    DisplayInfo GetPrimaryDisplayInfo();
    OperationResult SetRefreshRate(int refreshRateHz);
    OperationResult SetBrightness(int brightnessPercent);
    OperationResult SetDisplaySleepTimeout(PowerSource targetPowerSource, int minutes);
    OperationResult TurnOffDisplayNow();
}

public interface IPowerManager : IDisposable
{
    event EventHandler<PowerSourceChangedEventArgs>? PowerStatusChanged;
    event EventHandler? SystemResumed;
    PowerStatusInfo GetPowerStatus();
    OperationResult SetWindowsPowerPlan(WindowsPowerPlan plan);
    void StartMonitoring();
    void StopMonitoring();
}

public interface IKeyboardBacklightController : IDisposable
{
    KeyboardBacklightStatus GetDeviceStatus();
    OperationResult SetColor(RgbColor color, int brightnessPercent);
    OperationResult TurnOff();
}

public interface IUserIdleTimeProvider
{
    TimeSpan GetUserIdleDuration();
}

public interface IPlatformPreCheckService
{
    HardwarePreCheckReport RunPreCheck();
}

public interface ITuningController
{
    OperationResult SetCpuBoostMode(PowerSource targetPowerSource, CpuBoostMode mode);
    OperationResult ApplyAmdRyzenTuning(CpuGpuTuningSettings safeSettings, HardwarePreCheckReport report);
    OperationResult ApplyNvidiaGpuClockTuning(CpuGpuTuningSettings safeSettings, HardwarePreCheckReport report, bool isDiscreteGpuEnabled);
    OperationResult ResetAllTuningToStock(HardwarePreCheckReport report, bool isDiscreteGpuEnabled);
}

public interface IFanAndThermalController : IDisposable
{
    string BackendName { get; }
    bool SupportsFanControl { get; }
    ThermalTelemetrySnapshot GetTelemetrySnapshot();
    OperationResult SetAutoFanControl();
    OperationResult SetWhisperFanMode();
    OperationResult SetFixedFanDuty(int cpuPercent, int gpuPercent);
}

public interface ISettingsStore
{
    AppSettings Load();
    void Save(AppSettings settings);
}
