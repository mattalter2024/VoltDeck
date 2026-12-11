using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;

namespace VoltDeck.Core.Services;

/// <summary>
/// Background thermal monitor & fan curve controller. Evaluates CPU/GPU temperature probes
/// every 2 seconds and applies smooth, hysteresis-guarded fan targets via IFanAndThermalController,
/// with automatic BIOS Auto-Fan restoration on shutdown.
/// </summary>
public sealed class FanCurveEngine : IDisposable
{
    private readonly IFanAndThermalController _controller;
    private readonly object _sync = new();
    private readonly Timer _timer;

    private FanCurveSettings _settings = new();
    private ThermalTelemetrySnapshot _latestSnapshot;
    private int _lastCpuDuty = -1;
    private int _lastGpuDuty = -1;
    private double? _lastCpuTempApplied;
    private double? _lastGpuTempApplied;
    private bool _hasTakenManualControl;
    private bool _running;
    private int _tickBusy;
    private bool _disposed;

    public FanCurveEngine(IFanAndThermalController controller)
    {
        _controller = controller;
        _latestSnapshot = new ThermalTelemetrySnapshot
        {
            FanBackendName = controller.BackendName,
            SupportsFanControl = controller.SupportsFanControl,
            ActiveMode = FanControlMode.Auto
        };
        _timer = new Timer(OnTick, null, Timeout.Infinite, Timeout.Infinite);
    }

    public event EventHandler<ThermalTelemetrySnapshot>? TelemetryUpdated;
    public event EventHandler<string>? StatusMessage;

    public FanCurveSettings GetSettings()
    {
        lock (_sync) return _settings.Clone();
    }

    public ThermalTelemetrySnapshot GetLatestSnapshot()
    {
        lock (_sync) return _latestSnapshot;
    }

    public void Start()
    {
        lock (_sync)
        {
            if (_disposed || _running) return;
            _running = true;
            _timer.Change(TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(2));
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            _running = false;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    public OperationResult ApplySettings(FanCurveSettings newSettings, bool applyImmediately = true)
    {
        FanCurveSettings clean;
        lock (_sync)
        {
            clean = newSettings.Clone();
            clean.HysteresisC = Math.Clamp(clean.HysteresisC, 0, 10);
            clean.CpuCurve = FanCurvePolicy.SanitizeCurve(clean.CpuCurve, isGpu: false);
            clean.GpuCurve = FanCurvePolicy.SanitizeCurve(clean.GpuCurve, isGpu: true);
            _settings = clean;
            _lastCpuDuty = -1;
            _lastGpuDuty = -1;
            _lastCpuTempApplied = null;
            _lastGpuTempApplied = null;
        }

        if (!applyImmediately)
            return OperationResult.Ok($"Saved fan mode ({clean.Mode}).");

        return ApplyModeNow(clean);
    }

    public OperationResult SetMode(FanControlMode mode)
    {
        FanCurveSettings updated;
        lock (_sync)
        {
            updated = _settings.Clone();
            updated.Mode = mode;
        }
        return ApplySettings(updated, applyImmediately: true);
    }

    public OperationResult RestoreAutoNow()
    {
        lock (_sync)
        {
            _settings.Mode = FanControlMode.Auto;
            _lastCpuDuty = -1;
            _lastGpuDuty = -1;
            _lastCpuTempApplied = null;
            _lastGpuTempApplied = null;
            _hasTakenManualControl = false;
        }

        if (!_controller.SupportsFanControl)
        {
            return OperationResult.Ok("Fans are controlled by system BIOS (read-only telemetry backend).");
        }

        var res = _controller.SetAutoFanControl();
        StatusMessage?.Invoke(this, res.Message);
        RefreshNow();
        return res;
    }

    public ThermalTelemetrySnapshot RefreshNow()
    {
        var snap = _controller.GetTelemetrySnapshot();
        FanCurveSettings cfg;
        lock (_sync) cfg = _settings.Clone();

        snap.ActiveMode = cfg.Mode;
        if (cfg.Mode is FanControlMode.CustomCurve or FanControlMode.Balanced or FanControlMode.Silent or FanControlMode.Turbo)
        {
            EvaluateAndDispatchCurve(snap, cfg, forceWrite: false);
        }

        lock (_sync) _latestSnapshot = snap;
        TelemetryUpdated?.Invoke(this, snap);
        return snap;
    }

    private OperationResult ApplyModeNow(FanCurveSettings cfg)
    {
        var snap = _controller.GetTelemetrySnapshot();
        snap.ActiveMode = cfg.Mode;

        if (!_controller.SupportsFanControl)
        {
            lock (_sync) _latestSnapshot = snap;
            TelemetryUpdated?.Invoke(this, snap);
            var msg = $"Saved {cfg.Mode} fan settings. Hardware fan control is unavailable on '{_controller.BackendName}' (read-only telemetry active).";
            StatusMessage?.Invoke(this, msg);
            return OperationResult.Ok(msg);
        }

        OperationResult res;
        switch (cfg.Mode)
        {
            case FanControlMode.Auto:
                _hasTakenManualControl = false;
                res = _controller.SetAutoFanControl();
                break;

            case FanControlMode.Silent:
                _hasTakenManualControl = true;
                res = _controller.SetWhisperFanMode();
                if (!res.Success)
                {
                    // Fallback to quiet curve if EC doesn't expose SetWhisperMode
                    res = EvaluateAndDispatchCurve(snap, cfg, forceWrite: true, overrideCurves: (FanCurveSettings.CreateQuietCpuCurve(), FanCurveSettings.CreateQuietGpuCurve()));
                }
                break;

            case FanControlMode.Turbo:
                _hasTakenManualControl = true;
                snap.TargetCpuDutyPercent = 100;
                snap.TargetGpuDutyPercent = 100;
                res = _controller.SetFixedFanDuty(100, 100);
                break;

            case FanControlMode.Balanced:
                _hasTakenManualControl = true;
                res = EvaluateAndDispatchCurve(snap, cfg, forceWrite: true, overrideCurves: (FanCurveSettings.CreateBalancedCpuCurve(), FanCurveSettings.CreateBalancedGpuCurve()));
                break;

            case FanControlMode.CustomCurve:
            default:
                _hasTakenManualControl = true;
                res = EvaluateAndDispatchCurve(snap, cfg, forceWrite: true);
                break;
        }

        lock (_sync) _latestSnapshot = snap;
        StatusMessage?.Invoke(this, res.Message);
        TelemetryUpdated?.Invoke(this, snap);
        return res;
    }

    private OperationResult EvaluateAndDispatchCurve(
        ThermalTelemetrySnapshot snap,
        FanCurveSettings cfg,
        bool forceWrite,
        (List<FanCurvePoint> Cpu, List<FanCurvePoint> Gpu)? overrideCurves = null)
    {
        if (!_controller.SupportsFanControl)
            return OperationResult.Ok("Read-only telemetry mode.");

        if (cfg.Mode == FanControlMode.Turbo)
        {
            snap.TargetCpuDutyPercent = 100;
            snap.TargetGpuDutyPercent = 100;
            if (!forceWrite && _lastCpuDuty == 100 && _lastGpuDuty == 100)
                return OperationResult.Ok("Turbo fans active (100%).");

            _lastCpuDuty = 100;
            _lastGpuDuty = 100;
            return _controller.SetFixedFanDuty(100, 100);
        }

        if (cfg.Mode == FanControlMode.Auto)
            return OperationResult.Ok("Auto BIOS fan control active.");

        if (cfg.Mode == FanControlMode.Silent && overrideCurves is null)
        {
            // Keep EC whisper mode active unless CPU/GPU gets hot (>= 82C), in which case engage quiet curve safety
            bool hot = (snap.CpuTemperatureC ?? 0) >= 82.0 || (snap.GpuTemperatureC ?? 0) >= 78.0;
            if (!hot && !forceWrite)
                return OperationResult.Ok("Silent / Whisper mode active.");
            overrideCurves = (FanCurveSettings.CreateQuietCpuCurve(), FanCurveSettings.CreateQuietGpuCurve());
        }

        var cpuCurve = overrideCurves?.Cpu ?? (cfg.Mode == FanControlMode.Balanced ? FanCurveSettings.CreateBalancedCpuCurve() : cfg.CpuCurve);
        var gpuCurve = overrideCurves?.Gpu ?? (cfg.Mode == FanControlMode.Balanced ? FanCurveSettings.CreateBalancedGpuCurve() : cfg.GpuCurve);

        int prevCpu, prevGpu;
        double? prevCpuTemp, prevGpuTemp;
        lock (_sync)
        {
            prevCpu = _lastCpuDuty < 0 ? 40 : _lastCpuDuty;
            prevGpu = _lastGpuDuty < 0 ? 40 : _lastGpuDuty;
            prevCpuTemp = _lastCpuTempApplied;
            prevGpuTemp = _lastGpuTempApplied;
        }

        int cpuTarget = FanCurvePolicy.EvaluateDutyPercent(
            snap.CpuTemperatureC,
            cpuCurve,
            prevCpu,
            prevCpuTemp,
            cfg.HysteresisC,
            isGpu: false,
            out bool cpuFailsafe);

        int gpuTarget;
        bool gpuFailsafe = false;
        if (cfg.LinkCpuAndGpuCurves || !snap.GpuTemperatureC.HasValue)
        {
            // If dGPU is sleeping/Eco (null temp) or curves are linked, mirror CPU or run quiet low duty
            gpuTarget = cfg.LinkCpuAndGpuCurves ? cpuTarget : Math.Min(cpuTarget, 30);
        }
        else
        {
            gpuTarget = FanCurvePolicy.EvaluateDutyPercent(
                snap.GpuTemperatureC,
                gpuCurve,
                prevGpu,
                prevGpuTemp,
                cfg.HysteresisC,
                isGpu: true,
                out gpuFailsafe);
        }

        snap.ThermalFailsafeActive = cpuFailsafe || gpuFailsafe;
        snap.TargetCpuDutyPercent = cpuTarget;
        snap.TargetGpuDutyPercent = gpuTarget;

        bool changedEnough = forceWrite ||
                             snap.ThermalFailsafeActive ||
                             _lastCpuDuty < 0 ||
                             Math.Abs(cpuTarget - _lastCpuDuty) >= 2 ||
                             Math.Abs(gpuTarget - _lastGpuDuty) >= 2;

        if (!changedEnough)
            return OperationResult.Ok($"Fan curve holding CPU {cpuTarget}% / GPU {gpuTarget}%.");

        var res = _controller.SetFixedFanDuty(cpuTarget, gpuTarget);
        if (res.Success)
        {
            lock (_sync)
            {
                _hasTakenManualControl = true;
                _lastCpuDuty = cpuTarget;
                _lastGpuDuty = gpuTarget;
                _lastCpuTempApplied = snap.CpuTemperatureC;
                _lastGpuTempApplied = snap.GpuTemperatureC;
            }
        }
        return res;
    }

    private void OnTick(object? state)
    {
        if (_disposed || Interlocked.Exchange(ref _tickBusy, 1) == 1)
            return;

        try
        {
            RefreshNow();
        }
        catch
        {
            // Never crash background polling on transient sensor errors
        }
        finally
        {
            Interlocked.Exchange(ref _tickBusy, 0);
        }
    }

    public void Dispose()
    {
        bool shouldRestore;
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _running = false;
            shouldRestore = _hasTakenManualControl && _settings.RestoreAutoOnExit && _controller.SupportsFanControl;
        }

        _timer.Dispose();

        if (shouldRestore)
        {
            try { _controller.SetAutoFanControl(); } catch { }
        }
        try { _controller.Dispose(); } catch { }
    }
}
