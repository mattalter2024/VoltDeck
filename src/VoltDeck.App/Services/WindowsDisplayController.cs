using System.Management;
using System.Runtime.InteropServices;
using VoltDeck.App.Native;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;

namespace VoltDeck.App.Services;

/// <summary>
/// Controls Windows display power features: refresh rate switching, internal panel brightness via WMI,
/// AC/DC display sleep timeout via PowrProf, and immediate monitor power-off.
/// </summary>
public sealed class WindowsDisplayController : IDisplayController
{
    public DisplayInfo GetPrimaryDisplayInfo()
    {
        var current = CreateDevMode();
        int width = 1920, height = 1080, currentHz = 60;

        if (DisplayNative.EnumDisplaySettingsEx(null, DisplayNative.ENUM_CURRENT_SETTINGS, ref current, 0))
        {
            width = (int)current.dmPelsWidth;
            height = (int)current.dmPelsHeight;
            currentHz = (int)current.dmDisplayFrequency;
        }

        var rates = new SortedSet<int>();
        if (currentHz > 0) rates.Add(currentHz);

        int modeIndex = 0;
        var mode = CreateDevMode();
        while (DisplayNative.EnumDisplaySettingsEx(null, modeIndex++, ref mode, 0))
        {
            if ((int)mode.dmPelsWidth == width &&
                (int)mode.dmPelsHeight == height &&
                mode.dmBitsPerPel == current.dmBitsPerPel &&
                mode.dmDisplayFrequency >= 30)
            {
                rates.Add((int)mode.dmDisplayFrequency);
            }
        }

        var brightness = TryReadBrightness(out var supportsBrightness);
        var (acMin, dcMin) = ReadDisplaySleepMinutes();

        return new DisplayInfo
        {
            DeviceName = string.IsNullOrWhiteSpace(current.dmDeviceName) ? @"\\.\DISPLAY1" : current.dmDeviceName,
            Width = width,
            Height = height,
            CurrentRefreshRateHz = currentHz,
            SupportedRefreshRatesHz = rates.ToList(),
            BrightnessPercent = brightness,
            SupportsBrightnessControl = supportsBrightness,
            DisplaySleepAcMinutes = acMin,
            DisplaySleepDcMinutes = dcMin
        };
    }

    public OperationResult SetRefreshRate(int refreshRateHz)
    {
        var current = CreateDevMode();
        if (!DisplayNative.EnumDisplaySettingsEx(null, DisplayNative.ENUM_CURRENT_SETTINGS, ref current, 0))
        {
            return OperationResult.Fail("Could not read current display mode from Windows.");
        }

        if ((int)current.dmDisplayFrequency == refreshRateHz)
        {
            return OperationResult.Ok($"Display refresh rate is already {refreshRateHz} Hz.");
        }

        current.dmDisplayFrequency = (uint)refreshRateHz;
        current.dmFields = DisplayNative.DM_PELSWIDTH | DisplayNative.DM_PELSHEIGHT | DisplayNative.DM_DISPLAYFREQUENCY;

        int testResult = DisplayNative.ChangeDisplaySettingsEx(null, ref current, IntPtr.Zero, DisplayNative.CDS_TEST, IntPtr.Zero);
        if (testResult != DisplayNative.DISP_CHANGE_SUCCESSFUL)
        {
            return OperationResult.Fail($"Display does not support {refreshRateHz} Hz at {current.dmPelsWidth}x{current.dmPelsHeight} (code {testResult}).");
        }

        int applyResult = DisplayNative.ChangeDisplaySettingsEx(null, ref current, IntPtr.Zero, DisplayNative.CDS_UPDATEREGISTRY, IntPtr.Zero);
        if (applyResult != DisplayNative.DISP_CHANGE_SUCCESSFUL)
        {
            return OperationResult.Fail($"Failed to apply {refreshRateHz} Hz refresh rate (code {applyResult}).");
        }

        return OperationResult.Ok($"Switched display refresh rate to {refreshRateHz} Hz.");
    }

    public OperationResult SetBrightness(int brightnessPercent)
    {
        byte level = (byte)Math.Clamp(brightnessPercent, 5, 100);
        try
        {
            var scope = new ManagementScope(@"\\.\root\wmi");
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM WmiMonitorBrightnessMethods"));
            bool updated = false;

            foreach (ManagementObject obj in searcher.Get())
            {
                obj.InvokeMethod("WmiSetBrightness", new object[] { 1u, level });
                updated = true;
            }

            if (!updated)
            {
                return OperationResult.Fail("No internal display supporting WMI brightness control was found (external monitors use OSD/DDC).");
            }

            return OperationResult.Ok($"Set internal display brightness to {level}%.");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"Brightness control unavailable on this display: {ex.Message}");
        }
    }

    public OperationResult SetDisplaySleepTimeout(PowerSource targetPowerSource, int minutes)
    {
        uint seconds = (uint)Math.Max(0, minutes) * 60u;
        if (!TryGetActiveSchemeGuid(out var schemeGuid))
        {
            return OperationResult.Fail("Could not read active Windows power scheme.");
        }

        var subgroup = PowerNative.GuidVideoSubgroup;
        var setting = PowerNative.GuidVideoPowerdownTimeout;

        uint writeStatus = targetPowerSource == PowerSource.OnBattery
            ? PowerNative.PowerWriteDCValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, seconds)
            : PowerNative.PowerWriteACValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, seconds);

        if (writeStatus != 0)
        {
            return OperationResult.Fail($"Failed to update display sleep timeout (Win32 error {writeStatus}).");
        }

        // Re-apply active scheme so Windows picks up the timeout immediately
        PowerNative.PowerSetActiveScheme(IntPtr.Zero, ref schemeGuid);

        var label = minutes == 0 ? "Never" : $"{minutes} min";
        var modeLabel = targetPowerSource == PowerSource.OnBattery ? "On Battery" : "Plugged In";
        return OperationResult.Ok($"Set {modeLabel} display sleep timeout to {label}.");
    }

    public OperationResult TurnOffDisplayNow()
    {
        DisplayNative.PostMessage(
            DisplayNative.HWND_BROADCAST,
            DisplayNative.WM_SYSCOMMAND,
            DisplayNative.SC_MONITORPOWER,
            DisplayNative.MONITOR_OFF);

        return OperationResult.Ok("Sent display power-off command.");
    }

    private static int? TryReadBrightness(out bool supported)
    {
        supported = false;
        try
        {
            var scope = new ManagementScope(@"\\.\root\wmi");
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness"));
            foreach (ManagementObject obj in searcher.Get())
            {
                if (obj["CurrentBrightness"] is byte val)
                {
                    supported = true;
                    return val;
                }
            }
        }
        catch
        {
            // Desktop monitors often do not expose WmiMonitorBrightness
        }
        return null;
    }

    private static (int AcMinutes, int DcMinutes) ReadDisplaySleepMinutes()
    {
        if (!TryGetActiveSchemeGuid(out var schemeGuid))
            return (15, 5);

        var subgroup = PowerNative.GuidVideoSubgroup;
        var setting = PowerNative.GuidVideoPowerdownTimeout;

        int acMin = 15, dcMin = 5;
        if (PowerNative.PowerReadACValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, out uint acSec) == 0)
            acMin = (int)(acSec / 60);

        if (PowerNative.PowerReadDCValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, out uint dcSec) == 0)
            dcMin = (int)(dcSec / 60);

        return (acMin, dcMin);
    }

    private static bool TryGetActiveSchemeGuid(out Guid schemeGuid)
    {
        schemeGuid = Guid.Empty;
        if (PowerNative.PowerGetActiveScheme(IntPtr.Zero, out IntPtr ptr) != 0 || ptr == IntPtr.Zero)
            return false;

        try
        {
            schemeGuid = Marshal.PtrToStructure<Guid>(ptr);
            return true;
        }
        finally
        {
            PowerNative.LocalFree(ptr);
        }
    }

    private static DisplayNative.DEVMODE CreateDevMode() => new()
    {
        dmSize = (ushort)Marshal.SizeOf<DisplayNative.DEVMODE>()
    };
}
