using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using VoltDeck.App.Native;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;

namespace VoltDeck.App.Services;

/// <summary>
/// Monitors Windows AC/Battery power state changes in real time and switches Windows power plans.
/// </summary>
public sealed class WindowsPowerManager : IPowerManager
{
    private System.Threading.Timer? _pollTimer;
    private PowerSource _lastPowerSource = PowerSource.Unknown;
    private int _lastBatteryPercent = -1;
    private bool _monitoring;
    private bool _disposed;

    public event EventHandler<PowerSourceChangedEventArgs>? PowerStatusChanged;
    public event EventHandler? SystemResumed;

    public PowerStatusInfo GetPowerStatus()
    {
        if (!PowerNative.GetSystemPowerStatus(out var raw))
        {
            return new PowerStatusInfo
            {
                PowerSource = PowerSource.Unknown,
                ActivePowerPlan = GetActivePowerPlan()
            };
        }

        var source = raw.ACLineStatus switch
        {
            0 => PowerSource.OnBattery,
            1 => PowerSource.PluggedIn,
            _ => PowerSource.Unknown
        };

        bool hasBattery = (raw.BatteryFlag & 128) == 0 && raw.BatteryLifePercent <= 100;
        bool isCharging = (raw.BatteryFlag & 8) != 0;
        int batteryPct = hasBattery ? raw.BatteryLifePercent : 100;
        int? remainingMinutes = raw.BatteryLifeTime > 0 ? raw.BatteryLifeTime / 60 : null;

        return new PowerStatusInfo
        {
            PowerSource = source,
            BatteryPercent = batteryPct,
            IsCharging = isCharging,
            HasBattery = hasBattery,
            BatteryLifeRemainingMinutes = remainingMinutes,
            ActivePowerPlan = GetActivePowerPlan()
        };
    }

    public OperationResult SetWindowsPowerPlan(WindowsPowerPlan plan)
    {
        Guid targetGuid = plan switch
        {
            WindowsPowerPlan.PowerSaver => PowerNative.GuidPowerSaver,
            WindowsPowerPlan.HighPerformance => PowerNative.GuidHighPerformance,
            _ => PowerNative.GuidBalanced
        };

        uint result = PowerNative.PowerSetActiveScheme(IntPtr.Zero, ref targetGuid);
        if (result == 0)
        {
            return OperationResult.Ok($"Activated Windows power plan: {FormatPlanName(plan)}.");
        }

        // Fallback: on Modern Standby (S0ix) laptops, High Performance / Power Saver schemes may need powercfg overlay or duplication
        if (TryPowerCfgFallback(targetGuid))
        {
            return OperationResult.Ok($"Activated Windows power plan via powercfg: {FormatPlanName(plan)}.");
        }

        // Last fallback: Balanced is universally present on all Windows systems
        if (plan != WindowsPowerPlan.Balanced)
        {
            Guid balanced = PowerNative.GuidBalanced;
            PowerNative.PowerSetActiveScheme(IntPtr.Zero, ref balanced);
            return OperationResult.Ok($"Requested plan '{FormatPlanName(plan)}' is hidden by Modern Standby; fell back to Balanced.");
        }

        return OperationResult.Fail($"Failed to activate Windows power plan '{FormatPlanName(plan)}' (Win32 error {result}).");
    }

    public void StartMonitoring()
    {
        if (_monitoring) return;
        _monitoring = true;

        var initial = GetPowerStatus();
        _lastPowerSource = initial.PowerSource;
        _lastBatteryPercent = initial.BatteryPercent;

        SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
        _pollTimer = new System.Threading.Timer(_ => CheckAndEmitChanges(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    public void StopMonitoring()
    {
        if (!_monitoring) return;
        _monitoring = false;
        SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;
        _pollTimer?.Dispose();
        _pollTimer = null;
    }

    private void OnSystemPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            SystemResumed?.Invoke(this, EventArgs.Empty);
        }

        if (e.Mode is PowerModes.StatusChange or PowerModes.Resume)
        {
            CheckAndEmitChanges();
        }
    }

    private void CheckAndEmitChanges()
    {
        try
        {
            var current = GetPowerStatus();
            if (current.PowerSource != _lastPowerSource || current.BatteryPercent != _lastBatteryPercent)
            {
                _lastPowerSource = current.PowerSource;
                _lastBatteryPercent = current.BatteryPercent;
                PowerStatusChanged?.Invoke(this, new PowerSourceChangedEventArgs(current));
            }
        }
        catch
        {
            // Swallow transient wake-from-sleep query errors
        }
    }

    private static WindowsPowerPlan GetActivePowerPlan()
    {
        if (PowerNative.PowerGetActiveScheme(IntPtr.Zero, out IntPtr ptr) != 0 || ptr == IntPtr.Zero)
            return WindowsPowerPlan.Balanced;

        try
        {
            var guid = Marshal.PtrToStructure<Guid>(ptr);
            if (guid == PowerNative.GuidPowerSaver) return WindowsPowerPlan.PowerSaver;
            if (guid == PowerNative.GuidHighPerformance) return WindowsPowerPlan.HighPerformance;
            return WindowsPowerPlan.Balanced;
        }
        finally
        {
            PowerNative.LocalFree(ptr);
        }
    }

    private static bool TryPowerCfgFallback(Guid schemeGuid)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "powercfg",
                    Arguments = $"/setactive {schemeGuid:D}",
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            proc.Start();
            proc.WaitForExit(2000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string FormatPlanName(WindowsPowerPlan plan) => plan switch
    {
        WindowsPowerPlan.PowerSaver => "Power Saver",
        WindowsPowerPlan.HighPerformance => "High Performance",
        _ => "Balanced"
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopMonitoring();
    }
}
