using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using VoltDeck.App.Native;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App.Services;

/// <summary>
/// Controls Windows GPUs using SetupAPI/CfgMgr32 for PnP discrete GPU disable/enable,
/// WMI for driver metadata, and nvidia-smi for live NVIDIA telemetry and wattage capping.
/// </summary>
public sealed class WindowsGpuController : IGpuController
{
    private GpuMode _requestedActiveMode = GpuMode.Standard;

    public IReadOnlyList<GpuAdapterInfo> GetAdapters()
    {
        var adapters = new List<GpuAdapterInfo>();
        var primaryDeviceString = GetPrimaryDisplayAdapterName();
        var wmiDrivers = QueryWmiDriverVersions();

        Guid displayClass = SetupApiNative.GuidDevClassDisplay;
        IntPtr devInfo = SetupApiNative.SetupDiGetClassDevs(
            ref displayClass,
            null,
            IntPtr.Zero,
            SetupApiNative.DIGCF_PRESENT);

        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1))
        {
            return adapters;
        }

        try
        {
            uint index = 0;
            while (true)
            {
                var devData = new SetupApiNative.SP_DEVINFO_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<SetupApiNative.SP_DEVINFO_DATA>()
                };

                if (!SetupApiNative.SetupDiEnumDeviceInfo(devInfo, index++, ref devData))
                    break;

                var instanceId = GetDeviceInstanceId(devInfo, ref devData);
                var name = GetDeviceProperty(devInfo, ref devData, SetupApiNative.SPDRP_FRIENDLYNAME)
                           ?? GetDeviceProperty(devInfo, ref devData, SetupApiNative.SPDRP_DEVICEDESC)
                           ?? "Unknown Display Adapter";

                var isEnabled = IsDeviceEnabled(devData.DevInst);
                var role = GpuSafetyPolicy.ClassifyRole(name, instanceId);
                var vendor = GpuSafetyPolicy.DetectVendor(name, instanceId);
                var isPrimary = !string.IsNullOrWhiteSpace(primaryDeviceString) &&
                                name.Equals(primaryDeviceString, StringComparison.OrdinalIgnoreCase);

                wmiDrivers.TryGetValue(instanceId.ToUpperInvariant(), out var driverVersion);

                adapters.Add(new GpuAdapterInfo
                {
                    DeviceInstanceId = instanceId,
                    Name = name,
                    Vendor = vendor,
                    Role = role,
                    IsEnabled = isEnabled,
                    IsPrimaryDisplayOutput = isPrimary,
                    DriverVersion = driverVersion ?? string.Empty
                });
            }
        }
        finally
        {
            SetupApiNative.SetupDiDestroyDeviceInfoList(devInfo);
        }

        EnrichNvidiaTelemetry(adapters);
        return adapters;
    }

    public GpuMode GetCurrentGpuMode()
    {
        var adapters = GetAdapters();
        var dgpu = adapters.FirstOrDefault(a => a.Role == GpuRole.Discrete);
        if (dgpu is null) return GpuMode.Standard;
        if (!dgpu.IsEnabled) return GpuMode.Eco;
        return _requestedActiveMode == GpuMode.Performance ? GpuMode.Performance : GpuMode.Standard;
    }

    public OperationResult SetGpuMode(GpuMode mode)
    {
        var adapters = GetAdapters();

        if (mode == GpuMode.Eco)
        {
            var validation = GpuSafetyPolicy.EvaluateDisableDiscreteGpu(adapters);
            if (!validation.CanDisable || validation.TargetDiscreteGpu is null)
            {
                return OperationResult.Fail(validation.Reason);
            }

            if (!validation.TargetDiscreteGpu.IsEnabled)
            {
                return OperationResult.Ok($"Discrete GPU '{validation.TargetDiscreteGpu.Name}' is already disabled (Eco mode).");
            }

            var disabled = SetDeviceState(validation.TargetDiscreteGpu.DeviceInstanceId, enable: false, out var error);
            if (!disabled)
            {
                return OperationResult.Fail(
                    $"Failed to disable '{validation.TargetDiscreteGpu.Name}': {error}. Ensure VoltDeck is running as Administrator and no app is locking the GPU.");
            }

            return OperationResult.Ok(
                $"Disabled discrete GPU '{validation.TargetDiscreteGpu.Name}' (Eco mode). Active display: '{validation.FallbackIntegratedGpu?.Name}'.");
        }

        // Standard or Performance mode -> ensure discrete GPU is enabled
        var dgpu = adapters.FirstOrDefault(a => a.Role == GpuRole.Discrete);
        _requestedActiveMode = mode;

        if (dgpu is null)
        {
            return OperationResult.Ok($"No discrete GPU detected; keeping system in {mode} mode.");
        }

        if (!dgpu.IsEnabled)
        {
            var enabled = SetDeviceState(dgpu.DeviceInstanceId, enable: true, out var error);
            if (!enabled)
            {
                return OperationResult.Fail($"Failed to re-enable '{dgpu.Name}': {error}");
            }
        }

        return OperationResult.Ok($"Discrete GPU '{dgpu.Name}' enabled ({mode} mode).");
    }

    public OperationResult SetDiscreteGpuPowerLimit(int watts)
    {
        var adapters = GetAdapters();
        var nvidia = adapters.FirstOrDefault(a =>
            a.Role == GpuRole.Discrete &&
            a.Vendor.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase));

        if (nvidia is null)
        {
            return OperationResult.Fail("GPU wattage cap requires an NVIDIA discrete GPU.");
        }

        if (!nvidia.IsEnabled)
        {
            return OperationResult.Fail("Cannot set GPU power limit while the discrete GPU is disabled in Eco mode.");
        }

        var minW = nvidia.MinPowerLimitWatts ?? 25;
        var maxW = nvidia.MaxPowerLimitWatts ?? 175;
        var clamped = Math.Clamp(watts, minW, maxW);

        var (exitCode, output) = RunProcess("nvidia-smi", $"-pl {clamped}");
        if (exitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(output) ? "nvidia-smi returned an error (some mobile GPUs lock TGP in VBIOS)." : output.Trim();
            return OperationResult.Fail($"Could not set NVIDIA power limit to {clamped} W: {detail}");
        }

        return OperationResult.Ok($"Set NVIDIA GPU power limit to {clamped} W.");
    }

    private static bool SetDeviceState(string targetInstanceId, bool enable, out string errorMessage)
    {
        errorMessage = string.Empty;
        Guid displayClass = SetupApiNative.GuidDevClassDisplay;
        IntPtr devInfo = SetupApiNative.SetupDiGetClassDevs(
            ref displayClass,
            null,
            IntPtr.Zero,
            SetupApiNative.DIGCF_PRESENT);

        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1))
        {
            errorMessage = $"SetupDiGetClassDevs failed (Win32 error {Marshal.GetLastWin32Error()}).";
            return false;
        }

        try
        {
            uint index = 0;
            while (true)
            {
                var devData = new SetupApiNative.SP_DEVINFO_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<SetupApiNative.SP_DEVINFO_DATA>()
                };

                if (!SetupApiNative.SetupDiEnumDeviceInfo(devInfo, index++, ref devData))
                    break;

                var instanceId = GetDeviceInstanceId(devInfo, ref devData);
                if (!instanceId.Equals(targetInstanceId, StringComparison.OrdinalIgnoreCase))
                    continue;

                var propChange = new SetupApiNative.SP_PROPCHANGE_PARAMS
                {
                    ClassInstallHeader = new SetupApiNative.SP_CLASSINSTALL_HEADER
                    {
                        cbSize = (uint)Marshal.SizeOf<SetupApiNative.SP_CLASSINSTALL_HEADER>(),
                        InstallFunction = SetupApiNative.DIF_PROPERTYCHANGE
                    },
                    StateChange = enable ? SetupApiNative.DICS_ENABLE : SetupApiNative.DICS_DISABLE,
                    Scope = SetupApiNative.DICS_FLAG_GLOBAL,
                    HwProfile = 0
                };

                if (!SetupApiNative.SetupDiSetClassInstallParams(
                        devInfo,
                        ref devData,
                        ref propChange,
                        (uint)Marshal.SizeOf<SetupApiNative.SP_PROPCHANGE_PARAMS>()))
                {
                    errorMessage = $"SetupDiSetClassInstallParams failed (Win32 error {Marshal.GetLastWin32Error()}).";
                    return false;
                }

                if (!SetupApiNative.SetupDiCallClassInstaller(
                        SetupApiNative.DIF_PROPERTYCHANGE,
                        devInfo,
                        ref devData))
                {
                    errorMessage = $"SetupDiCallClassInstaller failed (Win32 error {Marshal.GetLastWin32Error()}).";
                    return false;
                }

                return true;
            }

            errorMessage = $"Display adapter '{targetInstanceId}' was not found.";
            return false;
        }
        finally
        {
            SetupApiNative.SetupDiDestroyDeviceInfoList(devInfo);
        }
    }

    private static bool IsDeviceEnabled(uint devInst)
    {
        uint cr = SetupApiNative.CM_Get_DevNode_Status(out uint status, out uint problem, devInst, 0);
        if (cr != 0) return true;
        if (problem == SetupApiNative.CM_PROB_DISABLED) return false;
        return (status & SetupApiNative.DN_STARTED) != 0;
    }

    private static string GetDeviceInstanceId(IntPtr devInfo, ref SetupApiNative.SP_DEVINFO_DATA devData)
    {
        var sb = new StringBuilder(512);
        return SetupApiNative.SetupDiGetDeviceInstanceId(devInfo, ref devData, sb, sb.Capacity, out _)
            ? sb.ToString()
            : string.Empty;
    }

    private static string? GetDeviceProperty(IntPtr devInfo, ref SetupApiNative.SP_DEVINFO_DATA devData, uint property)
    {
        SetupApiNative.SetupDiGetDeviceRegistryProperty(devInfo, ref devData, property, out _, null, 0, out uint needed);
        if (needed == 0) return null;

        var buffer = new byte[needed];
        if (!SetupApiNative.SetupDiGetDeviceRegistryProperty(devInfo, ref devData, property, out _, buffer, needed, out _))
            return null;

        return Encoding.Unicode.GetString(buffer).TrimEnd('\0');
    }

    private static string? GetPrimaryDisplayAdapterName()
    {
        uint devNum = 0;
        while (true)
        {
            var dd = new DisplayNative.DISPLAY_DEVICE
            {
                cb = (uint)Marshal.SizeOf<DisplayNative.DISPLAY_DEVICE>()
            };
            if (!DisplayNative.EnumDisplayDevices(null, devNum++, ref dd, 0))
                break;

            if ((dd.StateFlags & DisplayNative.DISPLAY_DEVICE_PRIMARY_DEVICE) != 0)
            {
                return dd.DeviceString;
            }
        }
        return null;
    }

    private static Dictionary<string, string> QueryWmiDriverVersions()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT PNPDeviceID, DriverVersion FROM Win32_VideoController");
            foreach (ManagementObject obj in searcher.Get())
            {
                var pnp = obj["PNPDeviceID"]?.ToString();
                var drv = obj["DriverVersion"]?.ToString();
                if (!string.IsNullOrWhiteSpace(pnp) && !string.IsNullOrWhiteSpace(drv))
                {
                    map[pnp.ToUpperInvariant()] = drv;
                }
            }
        }
        catch
        {
            // Non-fatal: driver version is informational only
        }
        return map;
    }

    private static void EnrichNvidiaTelemetry(List<GpuAdapterInfo> adapters)
    {
        var nvidia = adapters.FirstOrDefault(a =>
            a.Role == GpuRole.Discrete &&
            a.IsEnabled &&
            a.Vendor.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase));

        if (nvidia is null) return;

        var (exitCode, output) = RunProcess(
            "nvidia-smi",
            "--query-gpu=temperature.gpu,power.draw,utilization.gpu,power.min_limit,power.max_limit,power.limit --format=csv,noheader,nounits");

        if (exitCode != 0 || string.IsNullOrWhiteSpace(output)) return;

        var firstLine = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (firstLine is null) return;

        var parts = firstLine.Split(',').Select(p => p.Trim()).ToArray();
        if (parts.Length < 6) return;

        if (TryParseDouble(parts[0], out var temp)) nvidia.TemperatureC = temp;
        if (TryParseDouble(parts[1], out var watts)) nvidia.PowerDrawWatts = watts;
        if (TryParseDouble(parts[2], out var util)) nvidia.UtilizationPercent = util;
        if (TryParseDouble(parts[3], out var minPl) && TryParseDouble(parts[4], out var maxPl))
        {
            nvidia.SupportsPowerLimit = true;
            nvidia.MinPowerLimitWatts = (int)Math.Round(minPl);
            nvidia.MaxPowerLimitWatts = (int)Math.Round(maxPl);
        }
        if (TryParseDouble(parts[5], out var curPl))
        {
            nvidia.CurrentPowerLimitWatts = (int)Math.Round(curPl);
        }
    }

    private static bool TryParseDouble(string raw, out double value) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static (int ExitCode, string Output) RunProcess(string fileName, string arguments)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };

            proc.Start();
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(2500))
            {
                try { proc.Kill(); } catch { }
                return (-1, "Command timed out.");
            }
            return (proc.ExitCode, string.IsNullOrWhiteSpace(stdout) ? stderr : stdout);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
