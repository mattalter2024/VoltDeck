using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;

namespace VoltDeck.Core.Services;

/// <summary>
/// Safe Gigabyte AERO X16 hardware simulation backend (Ryzen AI 9 HX 370 + Radeon 890M +
/// RTX 5070 Laptop 85W TGP + 2560x1600 165Hz IPS + 1-zone HID LampArray keyboard 0414:8104).
/// </summary>
public sealed class SimulatedHardwareBackend :
    IGpuController,
    IDisplayController,
    IPowerManager,
    IKeyboardBacklightController,
    IUserIdleTimeProvider,
    IPlatformPreCheckService,
    ITuningController,
    IFanAndThermalController
{
    private readonly List<GpuAdapterInfo> _adapters;
    private GpuMode _gpuMode = GpuMode.Performance;
    private int _refreshRateHz = AeroX16Spec.DefaultNativeRefreshRateHz;
    private int _brightness = 80;
    private int _sleepAcMinutes = 15;
    private int _sleepDcMinutes = 3;
    private PowerSource _powerSource = PowerSource.PluggedIn;
    private int _batteryPercent = 92;
    private WindowsPowerPlan _powerPlan = WindowsPowerPlan.HighPerformance;
    private RgbColor _keyboardColor = RgbColor.AeroCyan;
    private int _keyboardBrightness = 80;
    private TimeSpan _simulatedIdle = TimeSpan.Zero;
    private FanControlMode _simFanMode = FanControlMode.Auto;
    private int _simCpuFanDuty = 38;
    private int _simGpuFanDuty = 34;
    private double _simCpuTempC = 58.0;
    private double _simGpuTempC = 49.0;
    private double _simSsdTempC = 41.0;
    private double _simChassisTempC = 37.0;
    private double _simBatteryTempC = 31.0;

    public string BackendName => "Gigabyte ACPI-WMI (AERO X16 Sim)";
    public bool SupportsFanControl => true;
    public int LastAppliedCpuFanDuty => _simCpuFanDuty;
    public int LastAppliedGpuFanDuty => _simGpuFanDuty;
    public bool AutoFanRestored { get; private set; }

    public CpuBoostMode LastCpuBoostMode { get; private set; } = CpuBoostMode.Aggressive;
    public int LastCurveOptimizerOffset { get; private set; }
    public int LastCpuSustainedWatts { get; private set; } = 45;
    public int LastGpuCoreOffsetMHz { get; private set; }
    public int LastGpuMemOffsetMHz { get; private set; }
    public int? LastGpuClockCapMHz { get; private set; }

    public SimulatedHardwareBackend()
    {
        _adapters =
        [
            new GpuAdapterInfo
            {
                DeviceInstanceId = @"PCI\VEN_1002&DEV_150E&SUBSYS_0001\SIM_IGPU",
                Name = "AMD Radeon(TM) 890M Graphics (AERO X16 Sim)",
                Vendor = "AMD",
                Role = GpuRole.Integrated,
                IsEnabled = true,
                IsPrimaryDisplayOutput = true,
                DriverVersion = "32.0.13031.3015"
            },
            new GpuAdapterInfo
            {
                DeviceInstanceId = @"PCI\VEN_10DE&DEV_2D18&SUBSYS_0001\SIM_DGPU",
                Name = "NVIDIA GeForce RTX 5070 Laptop GPU (AERO X16 85W Sim)",
                Vendor = "NVIDIA",
                Role = GpuRole.Discrete,
                IsEnabled = true,
                IsPrimaryDisplayOutput = false,
                DriverVersion = "572.83",
                TemperatureC = 45,
                PowerDrawWatts = 12.4,
                UtilizationPercent = 4,
                SupportsPowerLimit = true,
                MinPowerLimitWatts = AeroX16Spec.DefaultGpuMinTgpWatts,
                MaxPowerLimitWatts = AeroX16Spec.DefaultGpuMaxTgpWatts,
                CurrentPowerLimitWatts = AeroX16Spec.DefaultGpuMaxTgpWatts
            }
        ];
    }

    public event EventHandler<PowerSourceChangedEventArgs>? PowerStatusChanged;
    public event EventHandler? SystemResumed;

    public RgbColor LastWrittenKeyboardRgb { get; private set; } = RgbColor.Off;
    public int KeyboardWriteCount { get; private set; }

    public IReadOnlyList<GpuAdapterInfo> GetAdapters() => _adapters;
    public GpuMode GetCurrentGpuMode() => _gpuMode;

    public OperationResult SetGpuMode(GpuMode mode)
    {
        var dgpu = _adapters.First(a => a.Role == GpuRole.Discrete);
        if (mode == GpuMode.Eco)
        {
            var check = GpuSafetyPolicy.EvaluateDisableDiscreteGpu(_adapters);
            if (!check.CanDisable) return OperationResult.Fail(check.Reason);
            dgpu.IsEnabled = false;
            dgpu.PowerDrawWatts = 0;
            dgpu.TemperatureC = null;
            dgpu.UtilizationPercent = 0;
            _gpuMode = GpuMode.Eco;
            return OperationResult.Ok($"[AERO X16 Sim] Disabled discrete GPU '{dgpu.Name}' (Eco mode ~0W).");
        }

        dgpu.IsEnabled = true;
        dgpu.PowerDrawWatts = mode == GpuMode.Performance ? 22.0 : 11.0;
        dgpu.TemperatureC = mode == GpuMode.Performance ? 50 : 44;
        _gpuMode = mode;
        return OperationResult.Ok($"[AERO X16 Sim] Enabled discrete GPU '{dgpu.Name}' ({mode} mode).");
    }

    public OperationResult SetDiscreteGpuPowerLimit(int watts)
    {
        var dgpu = _adapters.First(a => a.Role == GpuRole.Discrete);
        if (!dgpu.IsEnabled) return OperationResult.Fail("Discrete GPU is disabled in Eco mode.");
        var clamped = Math.Clamp(watts, dgpu.MinPowerLimitWatts ?? 35, dgpu.MaxPowerLimitWatts ?? 85);
        dgpu.CurrentPowerLimitWatts = clamped;
        return OperationResult.Ok($"[AERO X16 Sim] Set RTX 5070 power limit to {clamped} W (AERO X16 85W cap).");
    }

    public DisplayInfo GetPrimaryDisplayInfo() => new()
    {
        DeviceName = @"\\.\DISPLAY1",
        Width = 2560,
        Height = 1600,
        CurrentRefreshRateHz = _refreshRateHz,
        SupportedRefreshRatesHz = [60, 165],
        BrightnessPercent = _brightness,
        SupportsBrightnessControl = true,
        DisplaySleepAcMinutes = _sleepAcMinutes,
        DisplaySleepDcMinutes = _sleepDcMinutes
    };

    public OperationResult SetRefreshRate(int refreshRateHz)
    {
        _refreshRateHz = refreshRateHz;
        return OperationResult.Ok($"[AERO X16 Sim] Switched 1600p panel refresh rate to {refreshRateHz} Hz.");
    }

    public OperationResult SetBrightness(int brightnessPercent)
    {
        _brightness = Math.Clamp(brightnessPercent, 5, 100);
        return OperationResult.Ok($"[AERO X16 Sim] Set display brightness to {_brightness}%.");
    }

    public OperationResult SetDisplaySleepTimeout(PowerSource targetPowerSource, int minutes)
    {
        if (targetPowerSource == PowerSource.OnBattery) _sleepDcMinutes = minutes;
        else _sleepAcMinutes = minutes;
        var label = minutes == 0 ? "Never" : $"{minutes} min";
        return OperationResult.Ok($"[AERO X16 Sim] Set {targetPowerSource} display sleep timeout to {label}.");
    }

    public OperationResult TurnOffDisplayNow() =>
        OperationResult.Ok("[AERO X16 Sim] Sent display power-off signal (SC_MONITORPOWER).");

    public PowerStatusInfo GetPowerStatus() => new()
    {
        PowerSource = _powerSource,
        BatteryPercent = _batteryPercent,
        IsCharging = _powerSource == PowerSource.PluggedIn && _batteryPercent < 100,
        HasBattery = true,
        BatteryLifeRemainingMinutes = _powerSource == PowerSource.OnBattery ? (_gpuMode == GpuMode.Eco ? 610 : 210) : null,
        ActivePowerPlan = _powerPlan
    };

    public OperationResult SetWindowsPowerPlan(WindowsPowerPlan plan)
    {
        _powerPlan = plan;
        return OperationResult.Ok($"[AERO X16 Sim] Activated Windows power plan: {plan}.");
    }

    public KeyboardBacklightStatus GetDeviceStatus() => new()
    {
        IsDeviceConnected = true,
        DeviceName = "GIGABYTE X15 HID LampArray (0414:8104 Sim)",
        VendorId = AeroX16Spec.KeyboardVendorId,
        ProductId = 0x8104,
        EffectiveColor = _keyboardColor.ScaleBrightness(_keyboardBrightness)
    };

    public OperationResult SetColor(RgbColor color, int brightnessPercent)
    {
        _keyboardColor = color;
        _keyboardBrightness = Math.Clamp(brightnessPercent, 0, 100);
        LastWrittenKeyboardRgb = color.ScaleBrightness(_keyboardBrightness);
        KeyboardWriteCount++;
        return OperationResult.Ok($"[AERO X16 Sim] LampArray RGB -> {color.ToHex()} @ {_keyboardBrightness}%.");
    }

    public OperationResult TurnOff()
    {
        _keyboardBrightness = 0;
        LastWrittenKeyboardRgb = RgbColor.Off;
        KeyboardWriteCount++;
        return OperationResult.Ok("[AERO X16 Sim] Keyboard backlight turned OFF.");
    }

    public TimeSpan GetUserIdleDuration() => _simulatedIdle;
    public void SetSimulatedIdle(TimeSpan idleDuration) => _simulatedIdle = idleDuration;

    public HardwarePreCheckReport RunPreCheck()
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

        return new HardwarePreCheckReport
        {
            Manufacturer = "GIGABYTE",
            Model = "AERO X16 EG61H (Simulated)",
            IsAeroX16 = true,
            CpuName = "AMD Ryzen AI 9 HX 370 w/ Radeon 890M",
            CpuVendor = CpuVendor.Amd,
            AmdFamily = AmdRyzenFamily.RyzenAi300StrixOrKrackan,
            CpuPhysicalCores = 12,
            CpuLogicalProcessors = 24,
            IsAdministrator = true,
            IsHvciMemoryIntegrityEnabled = false,
            IsRyzenAdjAvailable = true,
            RyzenAdjPath = "ryzenadj.exe (simulated)",
            IsNvidiaSmiAvailable = true,
            IsNvmlAvailable = true,
            IsAeroX16KeyboardDetected = true,
            RunningGigabyteServiceCount = 2,
            SafeBounds = bounds,
            Checks =
            [
                new("Platform", "Laptop Platform Confirmed", PreCheckSeverity.Pass, "GIGABYTE AERO X16 EG61H detected — calibrated for 85W RTX TGP, 165Hz IPS, and 76Wh battery."),
                new("CPU", "AMD Ryzen AI 300 Verified", PreCheckSeverity.Pass, "AMD Ryzen AI 9 HX 370 (12C/24T, Strix Point). Eligible for safe negative Curve Optimizer (-5 to -30) & TDP tuning."),
                new("Security", "Admin & SMU Access", PreCheckSeverity.Pass, "Running elevated; HVCI disabled; RyzenAdj SMU backend ready."),
                new("GPU", "Hybrid Graphics & RTX 5070 Verified", PreCheckSeverity.Pass, "Radeon 890M iGPU + RTX 5070 Laptop dGPU active — Eco dGPU-Off and NVML VF tuning supported."),
                new("Display", "1600p 165Hz Panel Ready", PreCheckSeverity.Pass, "2560x1600 with 60 Hz & 165 Hz modes plus WMI backlight control."),
                new("Keyboard", "AERO X16 LampArray Ready", PreCheckSeverity.Pass, "GIGABYTE X15 (0414:8104) detected on safe Usage Page 0x59."),
                new("Services", "Competing GiMATE Services", PreCheckSeverity.Warning, "2 Gigabyte background services simulated; stop them in AERO X16 Extras to avoid conflicts.")
            ]
        };
    }

    public OperationResult SetCpuBoostMode(PowerSource targetPowerSource, CpuBoostMode mode)
    {
        LastCpuBoostMode = mode;
        return OperationResult.Ok($"[AERO X16 Sim] Set {targetPowerSource} CPU Boost policy to {mode}.");
    }

    public OperationResult ApplyAmdRyzenTuning(CpuGpuTuningSettings safeSettings, HardwarePreCheckReport report)
    {
        if (safeSettings.ApplyCpuUndervolt)
            LastCurveOptimizerOffset = safeSettings.CurveOptimizerAllCore;
        if (safeSettings.ApplyCpuTdpLimits)
            LastCpuSustainedWatts = safeSettings.CpuSustainedPowerWatts;
        return OperationResult.Ok(
            $"[AERO X16 Sim] Applied AMD Ryzen AI 300 SMU tuning: CO={safeSettings.CurveOptimizerAllCore}, SPL={safeSettings.CpuSustainedPowerWatts}W, sPPT={safeSettings.CpuBoostPowerWatts}W, Tctl={safeSettings.CpuTempLimitC}°C.");
    }

    public OperationResult ApplyNvidiaGpuClockTuning(CpuGpuTuningSettings safeSettings, HardwarePreCheckReport report, bool isDiscreteGpuEnabled)
    {
        if (!isDiscreteGpuEnabled)
            return OperationResult.Ok("[AERO X16 Sim] dGPU is off in Eco mode; GPU clock tuning deferred.");

        if (safeSettings.ApplyGpuClockOffsets)
        {
            LastGpuCoreOffsetMHz = safeSettings.GpuCoreClockOffsetMHz;
            LastGpuMemOffsetMHz = safeSettings.GpuMemoryClockOffsetMHz;
        }
        if (safeSettings.ApplyGpuCoreClockCap)
        {
            LastGpuClockCapMHz = safeSettings.GpuMaxCoreClockMHz;
        }
        return OperationResult.Ok(
            $"[AERO X16 Sim] Applied RTX 5070 tuning: Core {safeSettings.GpuCoreClockOffsetMHz:+#;-#;0} MHz, Mem {safeSettings.GpuMemoryClockOffsetMHz:+#;-#;0} MHz" +
            (safeSettings.ApplyGpuCoreClockCap ? $", Max Cap {safeSettings.GpuMaxCoreClockMHz} MHz." : "."));
    }

    public OperationResult ResetAllTuningToStock(HardwarePreCheckReport report, bool isDiscreteGpuEnabled)
    {
        LastCpuBoostMode = CpuBoostMode.Aggressive;
        LastCurveOptimizerOffset = 0;
        LastCpuSustainedWatts = 45;
        LastGpuCoreOffsetMHz = 0;
        LastGpuMemOffsetMHz = 0;
        LastGpuClockCapMHz = null;
        return OperationResult.Ok("[AERO X16 Sim] Reset AMD CPU Curve Optimizer/TDP and NVIDIA GPU clocks back to stock defaults.");
    }

    public ThermalTelemetrySnapshot GetTelemetrySnapshot()
    {
        bool dgpuOn = _gpuMode != GpuMode.Eco;
        int cpuRpm = _simCpuFanDuty <= 0 ? 0 : (int)Math.Round(1300 + (_simCpuFanDuty / 100.0) * 4500);
        int gpuRpm = (!dgpuOn && _simFanMode == FanControlMode.Auto) || _simGpuFanDuty <= 0
            ? 0
            : (int)Math.Round(1200 + (_simGpuFanDuty / 100.0) * 4600);

        string modeLabel = _simFanMode switch
        {
            FanControlMode.Auto => "Auto (Firmware EC)",
            FanControlMode.Silent => "Silent / Whisper",
            FanControlMode.Turbo => "Turbo (100%)",
            _ => "Manual / Curve"
        };

        return new ThermalTelemetrySnapshot
        {
            Timestamp = DateTimeOffset.Now,
            FanBackendName = BackendName,
            SupportsFanControl = true,
            ActiveMode = _simFanMode,
            Fans =
            [
                new FanChannelStatus("fan-cpu", "CPU Fan (FAN1)", cpuRpm, _simCpuFanDuty, true, modeLabel),
                new FanChannelStatus("fan-gpu", "GPU Fan (FAN2)", gpuRpm, _simGpuFanDuty, true, modeLabel)
            ],
            Probes =
            [
                new ThermalProbeReading("cpu-ec", "CPU Package (Ryzen AI 9)", ThermalProbeKind.Cpu, _simCpuTempC, "GB_WMIACPI (Sim)", true),
                new ThermalProbeReading("gpu-nvml", "NVIDIA RTX 5070 Core", ThermalProbeKind.Gpu, dgpuOn ? _simGpuTempC : null, "NVML (Sim)", dgpuOn, dgpuOn ? null : "Disabled in Eco mode"),
                new ThermalProbeReading("ssd-nvme", "NVMe System SSD", ThermalProbeKind.Storage, _simSsdTempC, "Windows Storage (Sim)", true),
                new ThermalProbeReading("acpi-tz0", "Chassis / Motherboard Zone", ThermalProbeKind.Chassis, _simChassisTempC, "ACPI ThermalZone (Sim)", true),
                new ThermalProbeReading("bat-temp", "76 Wh Battery Pack", ThermalProbeKind.Battery, _simBatteryTempC, "GB_WMIACPI (Sim)", true)
            ]
        };
    }

    public OperationResult SetAutoFanControl()
    {
        _simFanMode = FanControlMode.Auto;
        _simCpuFanDuty = 38;
        _simGpuFanDuty = _gpuMode == GpuMode.Eco ? 0 : 34;
        AutoFanRestored = true;
        return OperationResult.Ok("[AERO X16 Sim] Restored BIOS/EC Automatic fan control.");
    }

    public OperationResult SetWhisperFanMode()
    {
        _simFanMode = FanControlMode.Silent;
        _simCpuFanDuty = 20;
        _simGpuFanDuty = _gpuMode == GpuMode.Eco ? 0 : 18;
        AutoFanRestored = false;
        return OperationResult.Ok("[AERO X16 Sim] Enabled Silent / Whisper fan mode.");
    }

    public OperationResult SetFixedFanDuty(int cpuPercent, int gpuPercent)
    {
        _simFanMode = (cpuPercent >= 100 && gpuPercent >= 100) ? FanControlMode.Turbo : FanControlMode.CustomCurve;
        _simCpuFanDuty = Math.Clamp(cpuPercent, 0, 100);
        _simGpuFanDuty = Math.Clamp(gpuPercent, 0, 100);
        AutoFanRestored = false;
        int rawCpu = FanCurvePolicy.PercentToGigabyteRawDuty(_simCpuFanDuty);
        int rawGpu = FanCurvePolicy.PercentToGigabyteRawDuty(_simGpuFanDuty);
        return OperationResult.Ok($"[AERO X16 Sim] Set fan duty: CPU {_simCpuFanDuty}% (raw {rawCpu}/229), GPU {_simGpuFanDuty}% (raw {rawGpu}/229).");
    }

    public void SetSimulatedTemps(double cpuTempC, double? gpuTempC = null)
    {
        _simCpuTempC = cpuTempC;
        if (gpuTempC.HasValue) _simGpuTempC = gpuTempC.Value;
    }

    public void SimulatePowerSource(PowerSource source, int? batteryPercent = null)
    {
        _powerSource = source;
        if (batteryPercent.HasValue)
            _batteryPercent = Math.Clamp(batteryPercent.Value, 1, 100);

        PowerStatusChanged?.Invoke(this, new PowerSourceChangedEventArgs(GetPowerStatus()));
    }

    public void SimulateResumeFromSleep() => SystemResumed?.Invoke(this, EventArgs.Empty);
    public void StartMonitoring() { }
    public void StopMonitoring() { }
    public void Dispose() { }
}
