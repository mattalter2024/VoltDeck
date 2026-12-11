using System.Diagnostics;
using System.Management;
using System.Security.Principal;
using Microsoft.Win32;
using VoltDeck.App.Native;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App.Services;

/// <summary>
/// Performs a comprehensive first-run hardware, platform, security, and driver pre-check on Windows
/// before unlocking AMD Ryzen undervolting/TDP or NVIDIA GPU VF/clock tuning.
/// </summary>
public sealed class WindowsPlatformPreCheckService : IPlatformPreCheckService
{
    private readonly IGpuController _gpuController;
    private readonly IDisplayController _displayController;
    private readonly IKeyboardBacklightController _keyboardController;

    public WindowsPlatformPreCheckService(
        IGpuController gpuController,
        IDisplayController displayController,
        IKeyboardBacklightController keyboardController)
    {
        _gpuController = gpuController;
        _displayController = displayController;
        _keyboardController = keyboardController;
    }

    public HardwarePreCheckReport RunPreCheck()
    {
        var checks = new List<PreCheckItem>();

        // 1. Platform / Laptop Model
        var (mfr, model, isAeroX16) = GigabyteServiceManager.DetectLaptopModel();
        checks.Add(new PreCheckItem(
            "Platform",
            isAeroX16 ? "Gigabyte AERO X16 Confirmed" : "Generic Windows Platform",
            isAeroX16 ? PreCheckSeverity.Pass : PreCheckSeverity.Warning,
            isAeroX16
                ? $"{mfr} {model} confirmed. Profiles calibrated for 85W RTX TGP, 165Hz IPS, and 76 Wh battery."
                : $"Detected '{mfr} {model}' (not AERO X16). Core GPU/display controls work, and safe bounds have been adjusted."));

        // 2. CPU Vendor & AMD Ryzen Architecture
        var (cpuName, cpuMfr, cores, threads) = DetectCpu();
        var (cpuVendor, amdFamily) = TuningSafetyPolicy.ClassifyCpu(cpuName, cpuMfr);
        var cpuSeverity = cpuVendor == CpuVendor.Amd ? PreCheckSeverity.Pass : PreCheckSeverity.Warning;
        var cpuDetail = cpuVendor == CpuVendor.Amd
            ? $"{cpuName} ({cores}C/{threads}T, family: {amdFamily}). Direct multiplier OC is silicon-locked; safe Curve Optimizer negative undervolting + TDP tuning yields cooler temps and higher boost clocks."
            : $"{cpuName} ({cores}C/{threads}T). Non-AMD CPU detected — AMD SMU undervolting is automatically locked out for safety.";
        checks.Add(new PreCheckItem("CPU", $"Processor: {cpuVendor}", cpuSeverity, cpuDetail));

        // 3. Elevation, Memory Integrity (HVCI), and RyzenAdj SMU Backend
        bool isAdmin = IsRunningAsAdministrator();
        bool hvciEnabled = IsMemoryIntegrityEnabled();
        string? ryzenAdjPath = LocateExecutable("ryzenadj.exe");
        bool ryzenAdjFound = !string.IsNullOrEmpty(ryzenAdjPath);

        if (!isAdmin)
        {
            checks.Add(new PreCheckItem(
                "Privileges",
                "Administrator Required",
                PreCheckSeverity.Blocked,
                "VoltDeck is not running elevated. PnP GPU disablement, NVIDIA clock tuning, and AMD SMU tuning require Administrator."));
        }
        else
        {
            checks.Add(new PreCheckItem(
                "Privileges",
                "Administrator Confirmed",
                PreCheckSeverity.Pass,
                "Elevated permissions active for PnP GPU toggling, PowrProf, and hardware tuning."));
        }

        if (cpuVendor == CpuVendor.Amd)
        {
            if (!ryzenAdjFound)
            {
                checks.Add(new PreCheckItem(
                    "AMD SMU",
                    "RyzenAdj Not Found (Optional)",
                    PreCheckSeverity.Warning,
                    "Windows CPU Boost Mode works natively now. To unlock AMD Curve Optimizer undervolting & SPL/sPPT TDP limits, place ryzenadj.exe in VoltDeck's folder (or PATH)."));
            }
            else if (hvciEnabled)
            {
                checks.Add(new PreCheckItem(
                    "AMD SMU",
                    "Memory Integrity (HVCI) Enabled",
                    PreCheckSeverity.Warning,
                    $"Found {ryzenAdjPath}, but Windows Core Isolation (HVCI) is ON. Standard WinRing0 SMU drivers are blocked by HVCI unless using a signed PawnIO build."));
            }
            else
            {
                checks.Add(new PreCheckItem(
                    "AMD SMU",
                    "AMD SMU Tuning Ready",
                    PreCheckSeverity.Pass,
                    $"Found {ryzenAdjPath} with HVCI off. Safe clamped Curve Optimizer (-30 to 0) and TDP limits are ready."));
            }
        }

        // 4. Hybrid GPU, MUX Safety, and NVIDIA Tools
        var adapters = _gpuController.GetAdapters();
        var safety = GpuSafetyPolicy.EvaluateDisableDiscreteGpu(adapters);
        bool hasNvidia = adapters.Any(a => a.Role == GpuRole.Discrete && a.Vendor.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase));
        bool nvidiaSmiOk = hasNvidia && !string.IsNullOrEmpty(LocateExecutable("nvidia-smi.exe"));
        bool nvmlOk = hasNvidia && NvmlNative.IsAvailable();

        checks.Add(new PreCheckItem(
            "GPU",
            safety.CanDisable ? "Hybrid Graphics Safe for Eco Mode" : "Discrete GPU Disable Notice",
            safety.CanDisable ? PreCheckSeverity.Pass : PreCheckSeverity.Warning,
            safety.Reason));

        if (hasNvidia)
        {
            checks.Add(new PreCheckItem(
                "NVIDIA",
                (nvidiaSmiOk || nvmlOk) ? "NVIDIA Clock & TGP Tuning Ready" : "NVIDIA Tools Unavailable",
                (nvidiaSmiOk || nvmlOk) ? PreCheckSeverity.Pass : PreCheckSeverity.Warning,
                $"NVML VF Offsets: {(nvmlOk ? "Available" : "Unavailable")} | nvidia-smi Clock Cap & TGP: {(nvidiaSmiOk ? "Available" : "Unavailable")}."));
        }

        // 5. Display Panel
        var display = _displayController.GetPrimaryDisplayInfo();
        checks.Add(new PreCheckItem(
            "Display",
            $"{display.Width}x{display.Height} @ {display.CurrentRefreshRateHz} Hz",
            display.SupportedRefreshRatesHz.Count >= 2 ? PreCheckSeverity.Pass : PreCheckSeverity.Warning,
            $"Supported refresh rates: {string.Join(", ", display.SupportedRefreshRatesHz.Select(r => $"{r} Hz"))}. WMI brightness: {(display.SupportsBrightnessControl ? "Supported" : "External/Unsupported")}."));

        // 6. AERO X16 Keyboard LampArray
        var kb = _keyboardController.GetDeviceStatus();
        checks.Add(new PreCheckItem(
            "Keyboard",
            kb.IsDeviceConnected ? "HID LampArray Detected" : "HID LampArray Not Found",
            kb.IsDeviceConnected ? PreCheckSeverity.Pass : PreCheckSeverity.Warning,
            kb.IsDeviceConnected
                ? $"{kb.DeviceName} confirmed on safe Usage Page 0x59 (vendor channels 0xFF00/0xFF01 untouched)."
                : "No HID LampArray (0x59) keyboard detected. On AERO X16, turn off Windows Dynamic Lighting if it is locking the device."));

        // 7. Competing GiMATE / GCC Services
        var runningGigabyte = GigabyteServiceManager.GetGigabyteServices()
            .Count(s => s.Status.Equals("Running", StringComparison.OrdinalIgnoreCase));
        if (runningGigabyte > 0)
        {
            checks.Add(new PreCheckItem(
                "Services",
                $"{runningGigabyte} Competing Gigabyte Service(s) Running",
                PreCheckSeverity.Warning,
                "GiMATE/GCC background services can fight VoltDeck over dGPU state and keyboard RGB. You can stop them from AERO X16 Extras."));
        }
        else
        {
            checks.Add(new PreCheckItem(
                "Services",
                "No Competing GiMATE Services Active",
                PreCheckSeverity.Pass,
                "No running Gigabyte/GiMATE background services detected."));
        }

        // 8. Gigabyte ACPI-WMI Fan & Thermal Probes
        bool gbFanWmi = WindowsFanAndThermalController.IsGigabyteWmiFanControlAvailable();
        checks.Add(new PreCheckItem(
            "Cooling",
            gbFanWmi ? "Gigabyte ACPI-WMI Fan Control Ready" : "Standard Thermal Probes (Read-Only Fans)",
            gbFanWmi ? PreCheckSeverity.Pass : PreCheckSeverity.Warning,
            gbFanWmi
                ? "root\\WMI GB_WMIACPI_Set/Get detected — live CPU/GPU RPM telemetry, EC thermal probes, and custom fan curves enabled."
                : "Gigabyte ACPI-WMI fan interface not detected on this system. Live NVML, ACPI, and NVMe temperature probes remain active."));

        var bounds = TuningSafetyPolicy.ComputeSafeBounds(
            cpuVendor,
            amdFamily,
            isAeroX16,
            isAdmin,
            hvciEnabled,
            ryzenAdjFound,
            hasNvidia,
            nvidiaSmiOk,
            nvmlOk);

        return new HardwarePreCheckReport
        {
            CheckedAt = DateTimeOffset.Now,
            Manufacturer = mfr,
            Model = model,
            IsAeroX16 = isAeroX16,
            CpuName = cpuName,
            CpuVendor = cpuVendor,
            AmdFamily = amdFamily,
            CpuPhysicalCores = cores,
            CpuLogicalProcessors = threads,
            IsAdministrator = isAdmin,
            IsHvciMemoryIntegrityEnabled = hvciEnabled,
            IsRyzenAdjAvailable = ryzenAdjFound,
            RyzenAdjPath = ryzenAdjPath,
            IsNvidiaSmiAvailable = nvidiaSmiOk,
            IsNvmlAvailable = nvmlOk,
            IsAeroX16KeyboardDetected = kb.IsDeviceConnected,
            RunningGigabyteServiceCount = runningGigabyte,
            SafeBounds = bounds,
            Checks = checks
        };
    }

    private static (string Name, string Manufacturer, int Cores, int Threads) DetectCpu()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
            foreach (ManagementObject obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString()?.Trim() ?? "Unknown CPU";
                var mfr = obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown";
                int cores = Convert.ToInt32(obj["NumberOfCores"] ?? 0);
                int threads = Convert.ToInt32(obj["NumberOfLogicalProcessors"] ?? Environment.ProcessorCount);
                return (name, mfr, cores, threads);
            }
        }
        catch
        {
            // Fallback
        }
        return ("Unknown Processor", "Unknown", Environment.ProcessorCount / 2, Environment.ProcessorCount);
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsMemoryIntegrityEnabled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity");
            var val = key?.GetValue("Enabled");
            return val is int i && i == 1;
        }
        catch
        {
            return false;
        }
    }

    internal static string? LocateExecutable(string exeName)
    {
        var baseDir = AppContext.BaseDirectory;
        string[] localCandidates =
        [
            Path.Combine(baseDir, exeName),
            Path.Combine(baseDir, "tools", exeName),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exeName),
            Path.Combine(@"C:\Program Files\NVIDIA Corporation\NVSMI", exeName)
        ];

        foreach (var path in localCandidates)
        {
            if (File.Exists(path)) return path;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), exeName);
                    if (File.Exists(candidate)) return candidate;
                }
                catch
                {
                    // Ignore malformed PATH entries
                }
            }
        }

        return null;
    }
}
