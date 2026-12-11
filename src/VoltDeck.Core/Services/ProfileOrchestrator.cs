using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;

namespace VoltDeck.Core.Services;

/// <summary>
/// Orchestrates GPU, display power, keyboard backlighting/timeout, and Windows power plan changes
/// across AC/Battery transitions for the Gigabyte AERO X16 while strictly respecting manual overrides.
/// </summary>
public sealed class ProfileOrchestrator : IDisposable
{
    private readonly IGpuController _gpuController;
    private readonly IDisplayController _displayController;
    private readonly IPowerManager _powerManager;
    private readonly ISettingsStore _settingsStore;
    private readonly KeyboardBacklightEngine? _keyboardEngine;
    private readonly ITuningController? _tuningController;
    private readonly FanCurveEngine? _fanEngine;
    private readonly SemaphoreSlim _applyLock = new(1, 1);
    private readonly List<ActionLogEntry> _logs = [];
    private readonly object _logSync = new();

    private AppSettings _settings;
    private PowerSource _lastPowerSource = PowerSource.Unknown;
    private bool _manualOverrideActive;
    private bool _lowBatteryGuardTriggered;
    private bool _crashGuardTrippedOnStartup;
    private bool _disposed;

    public ProfileOrchestrator(
        IGpuController gpuController,
        IDisplayController displayController,
        IPowerManager powerManager,
        ISettingsStore settingsStore,
        KeyboardBacklightEngine? keyboardEngine = null,
        ITuningController? tuningController = null,
        FanCurveEngine? fanEngine = null)
    {
        _gpuController = gpuController;
        _displayController = displayController;
        _powerManager = powerManager;
        _settingsStore = settingsStore;
        _keyboardEngine = keyboardEngine;
        _tuningController = tuningController;
        _fanEngine = fanEngine;
        _settings = _settingsStore.Load();

        if (_settings.PendingTuningCrashGuard)
        {
            // Previous session did not clear the crash-guard (possible BSOD/hang from aggressive undervolt)
            _crashGuardTrippedOnStartup = true;
            _settings.PendingTuningCrashGuard = false;
            _settings.Tuning.ApplyCpuUndervolt = false;
            _settings.Tuning.ApplyGpuClockOffsets = false;
            _settingsStore.Save(_settings);
        }

        if (_keyboardEngine is not null)
        {
            _keyboardEngine.WatchdogEnabled = _settings.ReapplyKeyboardOnWakeAndWatchdog;
            _keyboardEngine.StatusMessage += (_, msg) => Log("Keyboard", msg);
        }

        if (_fanEngine is not null)
        {
            _fanEngine.ApplySettings(_settings.Fans, applyImmediately: false);
            _fanEngine.StatusMessage += (_, msg) => Log("Fan", msg);
        }
    }

    public AppSettings Settings => _settings;
    public KeyboardBacklightEngine? KeyboardEngine => _keyboardEngine;
    public FanCurveEngine? FanEngine => _fanEngine;
    public bool IsManualOverrideActive => _manualOverrideActive;
    public bool CrashGuardTrippedOnStartup => _crashGuardTrippedOnStartup;
    public PowerSource LastPowerSource => _lastPowerSource;

    public event EventHandler<ActionLogEntry>? ActionLogged;
    public event EventHandler? StateChanged;

    public IReadOnlyList<ActionLogEntry> GetLogs()
    {
        lock (_logSync)
        {
            return _logs.ToList();
        }
    }

    public async Task InitializeAsync(bool applyInitialProfile = false)
    {
        var status = _powerManager.GetPowerStatus();
        _lastPowerSource = status.PowerSource;

        _powerManager.PowerStatusChanged += OnPowerStatusChanged;
        _powerManager.SystemResumed += OnSystemResumed;
        _powerManager.StartMonitoring();

        if (_keyboardEngine is not null)
        {
            _keyboardEngine.NotifyGpuMode(_gpuController.GetCurrentGpuMode());
            var initialProfile = GetProfileForPowerSource(status.PowerSource);
            if (initialProfile.ApplyKeyboardBacklight)
            {
                _keyboardEngine.ApplySettings(initialProfile.Keyboard, forceHardwareWrite: true);
            }
            _keyboardEngine.Start();
        }

        if (_fanEngine is not null)
        {
            _fanEngine.Start();
        }

        Log("System", $"VoltDeck (AERO X16 Edition) initialized. Power: {status.PowerSource} ({status.BatteryPercent}%).");

        if (applyInitialProfile && _settings.AutoSwitchOnPowerChange && status.PowerSource != PowerSource.Unknown)
        {
            var profile = GetProfileForPowerSource(status.PowerSource);
            await ApplyProfileAsync(profile, status.PowerSource, "Startup sync");
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateSettings(AppSettings updatedSettings)
    {
        _settings = updatedSettings.Clone();
        _settingsStore.Save(_settings);
        if (_keyboardEngine is not null)
        {
            _keyboardEngine.WatchdogEnabled = _settings.ReapplyKeyboardOnWakeAndWatchdog;
        }
        Log("Settings", "Saved VoltDeck AERO X16 settings and AC/Battery profiles.");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public PowerProfile GetProfileForPowerSource(PowerSource source) =>
        source == PowerSource.OnBattery ? _settings.OnBatteryProfile : _settings.PluggedInProfile;

    public async Task<ProfileApplyResult> ApplyProfileAsync(
        PowerProfile profile,
        PowerSource targetPowerSource,
        string triggerReason,
        bool clearManualOverride = false)
    {
        await _applyLock.WaitAsync();
        try
        {
            if (clearManualOverride)
            {
                _manualOverrideActive = false;
            }

            var result = new ProfileApplyResult
            {
                ProfileName = profile.Name,
                TriggerReason = triggerReason
            };

            Log("Profile", $"Applying '{profile.Name}' ({triggerReason})...");

            // 1. GPU Mode (including dGPU Disable in Eco mode)
            var gpuRes = _gpuController.SetGpuMode(profile.GpuMode);
            RecordResult(result, "GPU", gpuRes);
            _keyboardEngine?.NotifyGpuMode(profile.GpuMode);

            // 2. Optional NVIDIA GPU Power Limit (only when dGPU is active)
            if (profile.ApplyGpuPowerLimit && profile.GpuMode != GpuMode.Eco)
            {
                var plRes = _gpuController.SetDiscreteGpuPowerLimit(profile.GpuPowerLimitWatts);
                if (plRes.Success)
                {
                    result.AppliedActions.Add(plRes.Message);
                    Log("GPU", plRes.Message);
                }
                else
                {
                    result.Warnings.Add(plRes.Message);
                    Log("GPU", $"Note: {plRes.Message}");
                }
            }

            // 3. Display Refresh Rate
            if (profile.ApplyRefreshRate)
            {
                var display = _displayController.GetPrimaryDisplayInfo();
                var targetHz = profile.UseMaxRefreshRate
                    ? (display.SupportedRefreshRatesHz.Count > 0 ? display.SupportedRefreshRatesHz.Max() : profile.RefreshRateHz)
                    : SelectClosestSupportedRefreshRate(profile.RefreshRateHz, display.SupportedRefreshRatesHz);

                var hzRes = _displayController.SetRefreshRate(targetHz);
                RecordResult(result, "Display", hzRes);
            }

            // 4. Display Brightness
            if (profile.ApplyBrightness)
            {
                var brightRes = _displayController.SetBrightness(Math.Clamp(profile.BrightnessPercent, 5, 100));
                if (brightRes.Success)
                {
                    result.AppliedActions.Add(brightRes.Message);
                    Log("Display", brightRes.Message);
                }
                else
                {
                    result.Warnings.Add(brightRes.Message);
                    Log("Display", $"Note: {brightRes.Message}");
                }
            }

            // 5. Display Sleep Timeout
            if (profile.ApplyDisplaySleep)
            {
                var effectiveSource = targetPowerSource == PowerSource.Unknown ? PowerSource.PluggedIn : targetPowerSource;
                var sleepRes = _displayController.SetDisplaySleepTimeout(effectiveSource, Math.Max(0, profile.DisplaySleepMinutes));
                RecordResult(result, "Display", sleepRes);
            }

            // 6. Keyboard Backlight Color, Brightness & Idle Timeout
            if (profile.ApplyKeyboardBacklight && _keyboardEngine is not null)
            {
                var kbRes = _keyboardEngine.ApplySettings(profile.Keyboard, forceHardwareWrite: true);
                if (kbRes.Success)
                {
                    var timeoutLabel = profile.Keyboard.IdleTimeoutSeconds == 0 ? "Never" : $"{profile.Keyboard.IdleTimeoutSeconds}s";
                    var msg = $"Keyboard backlight: {profile.Keyboard.Mode} ({profile.Keyboard.ColorHex} @ {profile.Keyboard.BrightnessPercent}%, timeout {timeoutLabel}).";
                    result.AppliedActions.Add(msg);
                    Log("Keyboard", msg);
                }
                else
                {
                    result.Warnings.Add(kbRes.Message);
                    Log("Keyboard", $"Note: {kbRes.Message}");
                }
            }

            // 7. Windows Power Plan
            if (profile.ApplyPowerPlan)
            {
                var planRes = _powerManager.SetWindowsPowerPlan(profile.PowerPlan);
                RecordResult(result, "Power", planRes);
            }

            // 8. Cooling / Fan Mode
            if (profile.ApplyFanMode && _fanEngine is not null)
            {
                var fanRes = _fanEngine.SetMode(profile.FanMode);
                if (fanRes.Success)
                {
                    result.AppliedActions.Add(fanRes.Message);
                    Log("Fan", fanRes.Message);
                }
                else
                {
                    result.Warnings.Add(fanRes.Message);
                    Log("Fan", $"Note: {fanRes.Message}");
                }
            }

            StateChanged?.Invoke(this, EventArgs.Empty);
            return result;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public async Task<OperationResult> ApplyManualGpuModeAsync(GpuMode mode)
    {
        await _applyLock.WaitAsync();
        try
        {
            var res = _gpuController.SetGpuMode(mode);
            if (res.Success)
            {
                _keyboardEngine?.NotifyGpuMode(mode);
                if (_settings.RespectManualOverrideUntilPowerChange)
                {
                    _manualOverrideActive = true;
                }
            }
            Log("GPU", res.Message, !res.Success);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return res;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public async Task<OperationResult> ApplyManualGpuPowerLimitAsync(int watts)
    {
        await _applyLock.WaitAsync();
        try
        {
            var res = _gpuController.SetDiscreteGpuPowerLimit(watts);
            Log("GPU", res.Message, !res.Success);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return res;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public async Task<OperationResult> ApplyManualRefreshRateAsync(int hz)
    {
        await _applyLock.WaitAsync();
        try
        {
            var res = _displayController.SetRefreshRate(hz);
            if (res.Success && _settings.RespectManualOverrideUntilPowerChange)
            {
                _manualOverrideActive = true;
            }
            Log("Display", res.Message, !res.Success);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return res;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public async Task<OperationResult> ApplyManualBrightnessAsync(int percent)
    {
        await _applyLock.WaitAsync();
        try
        {
            var res = _displayController.SetBrightness(Math.Clamp(percent, 5, 100));
            Log("Display", res.Message, !res.Success);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return res;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public async Task<OperationResult> ApplyManualDisplaySleepAsync(int minutes)
    {
        await _applyLock.WaitAsync();
        try
        {
            var status = _powerManager.GetPowerStatus();
            var target = status.PowerSource == PowerSource.OnBattery ? PowerSource.OnBattery : PowerSource.PluggedIn;
            var res = _displayController.SetDisplaySleepTimeout(target, Math.Max(0, minutes));
            Log("Display", res.Message, !res.Success);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return res;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public async Task<OperationResult> ApplyManualPowerPlanAsync(WindowsPowerPlan plan)
    {
        await _applyLock.WaitAsync();
        try
        {
            var res = _powerManager.SetWindowsPowerPlan(plan);
            if (res.Success && _settings.RespectManualOverrideUntilPowerChange)
            {
                _manualOverrideActive = true;
            }
            Log("Power", res.Message, !res.Success);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return res;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public OperationResult ApplyManualKeyboardSettings(KeyboardBacklightSettings keyboardSettings)
    {
        if (_keyboardEngine is null)
            return OperationResult.Fail("Keyboard backlight controller is not initialized.");

        var res = _keyboardEngine.ApplySettings(keyboardSettings, forceHardwareWrite: true);
        Log("Keyboard", res.Message, !res.Success);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return res;
    }

    public OperationResult ApplyManualFanSettings(FanCurveSettings fanSettings)
    {
        _settings.Fans = fanSettings.Clone();
        _settingsStore.Save(_settings);

        if (_fanEngine is null)
            return OperationResult.Fail("Fan controller is not initialized.");

        var res = _fanEngine.ApplySettings(_settings.Fans, applyImmediately: true);
        if (res.Success && _settings.RespectManualOverrideUntilPowerChange)
        {
            _manualOverrideActive = true;
        }
        Log("Fan", res.Message, !res.Success);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return res;
    }

    public OperationResult ApplyManualFanMode(FanControlMode mode)
    {
        var next = _settings.Fans.Clone();
        next.Mode = mode;
        return ApplyManualFanSettings(next);
    }

    public OperationResult RestoreAutoFans()
    {
        _settings.Fans.Mode = FanControlMode.Auto;
        _settingsStore.Save(_settings);

        if (_fanEngine is null)
            return OperationResult.Ok("Fans left under BIOS automatic control.");

        var res = _fanEngine.RestoreAutoNow();
        Log("Fan", res.Message, !res.Success);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return res;
    }

    public async Task<ProfileApplyResult> ApplyTuningAsync(CpuGpuTuningSettings requested, HardwarePreCheckReport report)
    {
        await _applyLock.WaitAsync();
        try
        {
            var result = new ProfileApplyResult
            {
                ProfileName = "Safe CPU / GPU Tuning",
                TriggerReason = "User confirmed hardware pre-check"
            };

            if (_tuningController is null)
            {
                result.Errors.Add("Tuning controller is not available.");
                return result;
            }

            if (!requested.TuningUnlockedByUser)
            {
                const string msg = "Safe CPU/GPU tuning is locked until you confirm your hardware in the Hardware Pre-Check.";
                result.Errors.Add(msg);
                Log("Tuning", msg, isError: true);
                return result;
            }

            var safe = TuningSafetyPolicy.ClampToSafeBounds(requested, report.SafeBounds);

            // Arm Crash-Guard BEFORE touching SMU or GPU clocks so an unstable offset never boot-loops
            _settings.Tuning = safe.Clone();
            _settings.PendingTuningCrashGuard = safe.ApplyCpuUndervolt || safe.ApplyGpuClockOffsets;
            _settingsStore.Save(_settings);

            var status = _powerManager.GetPowerStatus();
            var targetPower = status.PowerSource == PowerSource.OnBattery ? PowerSource.OnBattery : PowerSource.PluggedIn;

            if (safe.ApplyCpuBoostMode)
            {
                var boostRes = _tuningController.SetCpuBoostMode(targetPower, safe.CpuBoostMode);
                RecordResult(result, "Tuning", boostRes);
            }

            if (safe.ApplyCpuUndervolt || safe.ApplyCpuTdpLimits || safe.ApplyCpuTempLimit)
            {
                if (!report.SafeBounds.CpuUndervoltSupported && safe.ApplyCpuUndervolt)
                {
                    var warn = $"Skipped AMD Curve Optimizer undervolt: {report.SafeBounds.TuningSummaryNote}";
                    result.Warnings.Add(warn);
                    Log("Tuning", warn);
                }
                else
                {
                    var amdRes = _tuningController.ApplyAmdRyzenTuning(safe, report);
                    RecordResult(result, "Tuning", amdRes);
                }
            }

            if (safe.ApplyGpuClockOffsets || safe.ApplyGpuCoreClockCap)
            {
                bool dgpuOn = _gpuController.GetCurrentGpuMode() != GpuMode.Eco;
                var gpuRes = _tuningController.ApplyNvidiaGpuClockTuning(safe, report, dgpuOn);
                RecordResult(result, "Tuning", gpuRes);
            }

            StateChanged?.Invoke(this, EventArgs.Empty);
            return result;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public void ConfirmTuningStable()
    {
        if (!_settings.PendingTuningCrashGuard) return;
        _settings.PendingTuningCrashGuard = false;
        _settingsStore.Save(_settings);
        Log("Tuning", "Crash-guard cleared: current CPU/GPU tuning marked stable.");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<OperationResult> ResetTuningToStockAsync(HardwarePreCheckReport report)
    {
        await _applyLock.WaitAsync();
        try
        {
            _settings.PendingTuningCrashGuard = false;
            _settings.Tuning = CpuGpuTuningSettings.CreateStockDefaults(_settings.Tuning.TuningUnlockedByUser);
            _settingsStore.Save(_settings);

            if (_tuningController is null)
                return OperationResult.Ok("Cleared tuning settings to stock defaults.");

            bool dgpuOn = _gpuController.GetCurrentGpuMode() != GpuMode.Eco;
            var res = _tuningController.ResetAllTuningToStock(report, dgpuOn);
            Log("Tuning", res.Message, !res.Success);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return res;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public OperationResult TurnOffDisplayNow()
    {
        var res = _displayController.TurnOffDisplayNow();
        Log("Display", res.Message, !res.Success);
        return res;
    }

    public void LogExternal(string category, string message, bool isError = false) =>
        Log(category, message, isError);

    /// <summary>
    /// Evaluates a new power status snapshot (AC/Battery transition or battery percentage drop).
    /// </summary>
    public async Task HandlePowerStatusUpdateAsync(PowerStatusInfo status)
    {
        var sourceChanged = status.PowerSource != PowerSource.Unknown && status.PowerSource != _lastPowerSource;

        if (sourceChanged)
        {
            var previous = _lastPowerSource;
            _lastPowerSource = status.PowerSource;
            _manualOverrideActive = false;

            if (status.PowerSource == PowerSource.PluggedIn)
            {
                _lowBatteryGuardTriggered = false;
            }

            if (_settings.AutoSwitchOnPowerChange)
            {
                var profile = GetProfileForPowerSource(status.PowerSource);
                await ApplyProfileAsync(
                    profile,
                    status.PowerSource,
                    $"Power changed: {previous} -> {status.PowerSource}",
                    clearManualOverride: true);
            }
            else
            {
                Log("Power", $"Power source changed to {status.PowerSource} (auto-switch disabled).");
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
            return;
        }

        // Low-battery guard: triggers once per discharge cycle when battery hits threshold
        if (status.PowerSource == PowerSource.OnBattery &&
            status.HasBattery &&
            _settings.EnableLowBatteryGuard &&
            !_lowBatteryGuardTriggered &&
            status.BatteryPercent <= _settings.LowBatteryThresholdPercent)
        {
            _lowBatteryGuardTriggered = true;
            var emergencyProfile = new PowerProfile
            {
                Name = $"Low Battery Guard ({status.BatteryPercent}%)",
                GpuMode = GpuMode.Eco,
                ApplyRefreshRate = true,
                UseMaxRefreshRate = false,
                RefreshRateHz = 60,
                ApplyBrightness = true,
                BrightnessPercent = Math.Min(_settings.OnBatteryProfile.BrightnessPercent, 25),
                ApplyDisplaySleep = true,
                DisplaySleepMinutes = Math.Min(Math.Max(1, _settings.OnBatteryProfile.DisplaySleepMinutes), 2),
                ApplyKeyboardBacklight = true,
                Keyboard = new KeyboardBacklightSettings
                {
                    Mode = KeyboardBacklightMode.Off,
                    ColorHex = "#000000",
                    BrightnessPercent = 0,
                    IdleTimeoutSeconds = 15
                },
                ApplyPowerPlan = true,
                PowerPlan = WindowsPowerPlan.PowerSaver
            };

            await ApplyProfileAsync(
                emergencyProfile,
                PowerSource.OnBattery,
                $"Battery reached {status.BatteryPercent}% (<= {_settings.LowBatteryThresholdPercent}%)",
                clearManualOverride: true);
        }
    }

    private void OnPowerStatusChanged(object? sender, PowerSourceChangedEventArgs e)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await HandlePowerStatusUpdateAsync(e.Status);
            }
            catch (Exception ex)
            {
                Log("Power", $"Error handling power status change: {ex.Message}", isError: true);
            }
        });
    }

    private void OnSystemResumed(object? sender, EventArgs e)
    {
        if (_keyboardEngine is not null && _settings.ReapplyKeyboardOnWakeAndWatchdog)
        {
            var res = _keyboardEngine.ForceReapplyAfterWake();
            Log("Keyboard", $"Restored AERO X16 keyboard backlight after sleep resume: {res.Message}", !res.Success);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        if (_fanEngine is not null && _settings.Fans.Mode != FanControlMode.Auto)
        {
            var res = _fanEngine.ApplySettings(_settings.Fans, applyImmediately: true);
            Log("Fan", $"Re-synced fan mode ({_settings.Fans.Mode}) after sleep resume: {res.Message}", !res.Success);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static int SelectClosestSupportedRefreshRate(int desiredHz, IReadOnlyList<int> supported)
    {
        if (supported.Count == 0) return desiredHz;
        if (supported.Contains(desiredHz)) return desiredHz;
        return supported.OrderBy(r => Math.Abs(r - desiredHz)).First();
    }

    private void RecordResult(ProfileApplyResult aggregate, string category, OperationResult op)
    {
        if (op.Success)
        {
            aggregate.AppliedActions.Add(op.Message);
            Log(category, op.Message);
        }
        else
        {
            aggregate.Errors.Add(op.Message);
            Log(category, op.Message, isError: true);
        }
    }

    private void Log(string category, string message, bool isError = false)
    {
        var entry = new ActionLogEntry(DateTimeOffset.Now, category, message, isError);
        lock (_logSync)
        {
            _logs.Add(entry);
            if (_logs.Count > 300)
            {
                _logs.RemoveAt(0);
            }
        }
        ActionLogged?.Invoke(this, entry);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _powerManager.PowerStatusChanged -= OnPowerStatusChanged;
        _powerManager.SystemResumed -= OnSystemResumed;
        _powerManager.StopMonitoring();
        _keyboardEngine?.Dispose();
        _fanEngine?.Dispose();
        _applyLock.Dispose();
    }
}
