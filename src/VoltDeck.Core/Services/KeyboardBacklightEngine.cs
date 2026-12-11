using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;

namespace VoltDeck.Core.Services;

/// <summary>
/// Drives G-Helper-inspired keyboard lighting effects (Static, Breathing, Color Cycle, GPU Mode Indicator),
/// automatic idle timeout (separate for AC vs Battery), wake-from-sleep restore, and manual brightness stepping
/// for the Gigabyte AERO X16 1-zone HID LampArray keyboard.
/// </summary>
public sealed class KeyboardBacklightEngine : IDisposable
{
    private readonly IKeyboardBacklightController _controller;
    private readonly IUserIdleTimeProvider _idleProvider;
    private readonly object _sync = new();

    private KeyboardBacklightSettings _activeConfig = new();
    private GpuMode _currentGpuMode = GpuMode.Standard;
    private bool _isTimedOut;
    private bool _isManuallyToggledOff;
    private RgbColor _lastSentRgb = RgbColor.Off;
    private int _lastSentBrightness = -1;
    private DateTimeOffset _lastWatchdogWrite = DateTimeOffset.MinValue;
    private double _animationPhaseSeconds;
    private System.Threading.Timer? _tickTimer;
    private bool _disposed;

    public KeyboardBacklightEngine(
        IKeyboardBacklightController controller,
        IUserIdleTimeProvider idleProvider)
    {
        _controller = controller;
        _idleProvider = idleProvider;
    }

    public bool WatchdogEnabled { get; set; } = true;
    public bool IsTimedOut { get { lock (_sync) return _isTimedOut; } }
    public bool IsManuallyOff { get { lock (_sync) return _isManuallyToggledOff; } }

    public event EventHandler<string>? StatusMessage;

    public KeyboardBacklightSettings GetCurrentSettings()
    {
        lock (_sync) return _activeConfig.Clone();
    }

    public KeyboardBacklightStatus GetStatus()
    {
        var dev = _controller.GetDeviceStatus();
        lock (_sync)
        {
            return new KeyboardBacklightStatus
            {
                IsDeviceConnected = dev.IsDeviceConnected,
                DeviceName = dev.DeviceName,
                VendorId = dev.VendorId,
                ProductId = dev.ProductId,
                IsTimedOut = _isTimedOut,
                IsManuallyOff = _isManuallyToggledOff,
                EffectiveColor = (_isTimedOut || _isManuallyToggledOff || _activeConfig.Mode == KeyboardBacklightMode.Off)
                    ? RgbColor.Off
                    : _lastSentRgb.ScaleBrightness(Math.Clamp(_lastSentBrightness, 0, 100))
            };
        }
    }

    public void Start()
    {
        if (_tickTimer is not null) return;
        // 50ms tick supports smooth 20 FPS breathing/rainbow while keeping idle checks crisp (<0.05% CPU)
        _tickTimer = new System.Threading.Timer(_ => Step(TimeSpan.FromMilliseconds(50)), null, 50, 50);
    }

    public void Stop()
    {
        _tickTimer?.Dispose();
        _tickTimer = null;
    }

    public OperationResult ApplySettings(KeyboardBacklightSettings settings, bool forceHardwareWrite = true)
    {
        lock (_sync)
        {
            _activeConfig = settings.Clone();
            _activeConfig.BrightnessPercent = Math.Clamp(_activeConfig.BrightnessPercent, 0, 100);
            _activeConfig.IdleTimeoutSeconds = Math.Max(0, _activeConfig.IdleTimeoutSeconds);
            _isManuallyToggledOff = _activeConfig.Mode == KeyboardBacklightMode.Off;
            _isTimedOut = false;

            if (forceHardwareWrite)
            {
                return WriteCurrentFrameLocked(force: true);
            }
            return OperationResult.Ok("Updated keyboard backlight configuration.");
        }
    }

    public void NotifyGpuMode(GpuMode mode)
    {
        lock (_sync)
        {
            _currentGpuMode = mode;
            if (_activeConfig.Mode == KeyboardBacklightMode.GpuModeIndicator && !_isTimedOut && !_isManuallyToggledOff)
            {
                WriteCurrentFrameLocked(force: true);
            }
        }
    }

    public OperationResult ToggleOnOff()
    {
        lock (_sync)
        {
            if (_isManuallyToggledOff || _activeConfig.Mode == KeyboardBacklightMode.Off)
            {
                _isManuallyToggledOff = false;
                _isTimedOut = false;
                if (_activeConfig.Mode == KeyboardBacklightMode.Off)
                    _activeConfig.Mode = KeyboardBacklightMode.Static;
                if (_activeConfig.BrightnessPercent == 0)
                    _activeConfig.BrightnessPercent = 60;
                var res = WriteCurrentFrameLocked(force: true);
                StatusMessage?.Invoke(this, "Keyboard backlight turned ON.");
                return res;
            }
            else
            {
                _isManuallyToggledOff = true;
                var res = _controller.TurnOff();
                _lastSentRgb = RgbColor.Off;
                _lastSentBrightness = 0;
                StatusMessage?.Invoke(this, "Keyboard backlight turned OFF.");
                return res;
            }
        }
    }

    public OperationResult StepBrightness(int deltaPercent)
    {
        lock (_sync)
        {
            int next = Math.Clamp(_activeConfig.BrightnessPercent + deltaPercent, 0, 100);
            _activeConfig.BrightnessPercent = next;
            _isManuallyToggledOff = next == 0;
            _isTimedOut = false;
            if (next > 0 && _activeConfig.Mode == KeyboardBacklightMode.Off)
            {
                _activeConfig.Mode = KeyboardBacklightMode.Static;
            }
            var res = WriteCurrentFrameLocked(force: true);
            StatusMessage?.Invoke(this, $"Keyboard brightness set to {next}%.");
            return res;
        }
    }

    public OperationResult ForceReapplyAfterWake()
    {
        lock (_sync)
        {
            _isTimedOut = false;
            return WriteCurrentFrameLocked(force: true);
        }
    }

    /// <summary>
    /// Advances animation and checks idle timeout deterministically (callable directly from unit tests).
    /// </summary>
    public void Step(TimeSpan deltaTime, DateTimeOffset? nowOverride = null)
    {
        var now = nowOverride ?? DateTimeOffset.UtcNow;
        var idle = _idleProvider.GetUserIdleDuration();

        lock (_sync)
        {
            if (_isManuallyToggledOff || _activeConfig.Mode == KeyboardBacklightMode.Off || _activeConfig.BrightnessPercent <= 0)
            {
                return;
            }

            // 1. Check G-Helper-style keyboard idle timeout
            if (_activeConfig.IdleTimeoutSeconds > 0)
            {
                bool shouldTimeout = idle.TotalSeconds >= _activeConfig.IdleTimeoutSeconds;
                if (shouldTimeout && !_isTimedOut)
                {
                    _isTimedOut = true;
                    _controller.TurnOff();
                    _lastSentRgb = RgbColor.Off;
                    _lastSentBrightness = 0;
                    StatusMessage?.Invoke(this, $"Keyboard backlight timed out after {_activeConfig.IdleTimeoutSeconds}s idle.");
                    return;
                }

                if (!shouldTimeout && _isTimedOut)
                {
                    _isTimedOut = false;
                    WriteCurrentFrameLocked(force: true, now);
                    StatusMessage?.Invoke(this, "Keyboard backlight woke on user activity.");
                    return;
                }

                if (_isTimedOut)
                {
                    return;
                }
            }
            else if (_isTimedOut)
            {
                _isTimedOut = false;
                WriteCurrentFrameLocked(force: true, now);
                return;
            }

            // 2. Advance dynamic lighting effects
            _animationPhaseSeconds += deltaTime.TotalSeconds;
            bool isAnimated = _activeConfig.Mode is KeyboardBacklightMode.Breathing or KeyboardBacklightMode.ColorCycle;

            if (isAnimated)
            {
                WriteCurrentFrameLocked(force: false, now);
            }
            else if (WatchdogEnabled && (now - _lastWatchdogWrite) >= TimeSpan.FromSeconds(10))
            {
                // Periodic watchdog ensures Windows Dynamic Lighting / sleep glitches never leave the keyboard dark
                WriteCurrentFrameLocked(force: true, now);
            }
        }
    }

    private OperationResult WriteCurrentFrameLocked(bool force, DateTimeOffset? now = null)
    {
        var timestamp = now ?? DateTimeOffset.UtcNow;

        if (_isManuallyToggledOff || _isTimedOut || _activeConfig.Mode == KeyboardBacklightMode.Off || _activeConfig.BrightnessPercent <= 0)
        {
            _lastSentRgb = RgbColor.Off;
            _lastSentBrightness = 0;
            _lastWatchdogWrite = timestamp;
            return _controller.TurnOff();
        }

        var (color, brightness) = ComputeFrameColorLocked();

        if (!force && color == _lastSentRgb && brightness == _lastSentBrightness)
        {
            return OperationResult.Ok("No lighting change.");
        }

        _lastSentRgb = color;
        _lastSentBrightness = brightness;
        _lastWatchdogWrite = timestamp;
        return _controller.SetColor(color, brightness);
    }

    private (RgbColor Color, int Brightness) ComputeFrameColorLocked()
    {
        var baseColor = RgbColor.FromHex(_activeConfig.ColorHex, RgbColor.AeroCyan);
        int baseBright = Math.Clamp(_activeConfig.BrightnessPercent, 0, 100);

        return _activeConfig.Mode switch
        {
            KeyboardBacklightMode.Static => (baseColor, baseBright),
            KeyboardBacklightMode.GpuModeIndicator => (_currentGpuMode switch
            {
                GpuMode.Eco => RgbColor.EcoEmerald,
                GpuMode.Performance => RgbColor.PerfRose,
                _ => RgbColor.AeroCyan
            }, baseBright),
            KeyboardBacklightMode.Breathing => (
                baseColor,
                (int)Math.Round(baseBright * (0.15 + 0.85 * (0.5 + 0.5 * Math.Sin(_animationPhaseSeconds * Math.PI * 0.65))))),
            KeyboardBacklightMode.ColorCycle => (
                RgbColor.FromHsv((_animationPhaseSeconds * 60.0) % 360.0, 1.0, 1.0),
                baseBright),
            _ => (RgbColor.Off, 0)
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
