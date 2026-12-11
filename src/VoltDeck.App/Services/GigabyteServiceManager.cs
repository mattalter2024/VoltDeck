using System.Diagnostics;
using System.Management;
using VoltDeck.Core.Models;

namespace VoltDeck.App.Services;

/// <summary>
/// G-Helper-inspired utilities for the Gigabyte AERO X16:
/// detects laptop hardware model, inspects/stops/restores competing GiMATE/GCC background services,
/// and opens Windows Dynamic Lighting settings.
/// </summary>
public static class GigabyteServiceManager
{
    public static (string Manufacturer, string Model, bool IsAeroX16) DetectLaptopModel()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Model, SystemFamily FROM Win32_ComputerSystem");
            foreach (ManagementObject obj in searcher.Get())
            {
                var mfr = obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown";
                var model = obj["Model"]?.ToString()?.Trim() ?? "Windows PC";
                var family = obj["SystemFamily"]?.ToString()?.Trim() ?? string.Empty;
                bool isAero = AeroX16Spec.IsAeroX16Model(model) || AeroX16Spec.IsAeroX16Model(family);
                return (mfr, model, isAero);
            }
        }
        catch
        {
            // Fallback when WMI is unavailable
        }
        return ("Unknown", "Windows PC", false);
    }

    public static IReadOnlyList<BackgroundServiceInfo> GetGigabyteServices()
    {
        var list = new List<BackgroundServiceInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, DisplayName, State, StartMode FROM Win32_Service");
            foreach (ManagementObject obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString() ?? string.Empty;
                var display = obj["DisplayName"]?.ToString() ?? name;
                if (!MatchesGigabyteKeyword(name) && !MatchesGigabyteKeyword(display))
                    continue;

                list.Add(new BackgroundServiceInfo(
                    name,
                    display,
                    obj["State"]?.ToString() ?? "Unknown",
                    obj["StartMode"]?.ToString() ?? "Unknown"));
            }
        }
        catch
        {
            // Non-fatal
        }

        return list.OrderBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static OperationResult StopAndDisableGigabyteServices()
    {
        var services = GetGigabyteServices();
        int stopped = 0;

        foreach (var svc in services)
        {
            RunCommand("sc.exe", $"stop \"{svc.ServiceName}\"");
            RunCommand("sc.exe", $"config \"{svc.ServiceName}\" start= disabled");
            stopped++;
        }

        // Also gracefully terminate user-mode GiMATE overlay/LLM helper processes if running
        string[] processHints = ["GiMATE", "AIvisual", "GigabyteControlCenter", "GCC"];
        int killedProcs = 0;
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (processHints.Any(h => proc.ProcessName.Contains(h, StringComparison.OrdinalIgnoreCase)))
                {
                    proc.Kill(entireProcessTree: true);
                    killedProcs++;
                }
            }
            catch
            {
                // Ignore protected or already-exited processes
            }
        }

        if (stopped == 0 && killedProcs == 0)
        {
            return OperationResult.Ok("No running GiMATE or Gigabyte Control Center services were found.");
        }

        return OperationResult.Ok($"Stopped & disabled {stopped} Gigabyte/GiMATE service(s) and closed {killedProcs} helper process(es).");
    }

    public static OperationResult ReEnableGigabyteServices()
    {
        var services = GetGigabyteServices();
        if (services.Count == 0)
        {
            return OperationResult.Ok("No Gigabyte/GiMATE services are installed on this system.");
        }

        int restored = 0;
        foreach (var svc in services)
        {
            RunCommand("sc.exe", $"config \"{svc.ServiceName}\" start= demand");
            RunCommand("sc.exe", $"start \"{svc.ServiceName}\"");
            restored++;
        }

        return OperationResult.Ok($"Restored {restored} Gigabyte/GiMATE service(s) to Manual startup and started them.");
    }

    public static void OpenWindowsDynamicLightingSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:personalization-lighting") { UseShellExecute = true });
        }
        catch
        {
            // Ignore on older Windows 10 builds without Dynamic Lighting
        }
    }

    private static bool MatchesGigabyteKeyword(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return AeroX16Spec.KnownGigabyteServiceKeywords.Any(k =>
            text.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private static void RunCommand(string fileName, string arguments)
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
                    CreateNoWindow = true
                }
            };
            proc.Start();
            proc.WaitForExit(3000);
        }
        catch
        {
            // Non-fatal
        }
    }
}
