using System.Diagnostics;

namespace VoltDeck.App.Services;

/// <summary>
/// Registers or removes an elevated Windows Task Scheduler logon entry so VoltDeck starts silently
/// in the system tray without UAC prompts on every reboot.
/// </summary>
public static class StartupManager
{
    private const string TaskName = "VoltDeckAutoStart";

    public static bool SetStartWithWindows(bool enable, out string message)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            message = "Could not determine VoltDeck executable path.";
            return false;
        }

        if (enable)
        {
            var args = $"/Create /F /RL HIGHEST /SC ONLOGON /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\" --minimized\"";
            if (RunSchtasks(args, out var output))
            {
                message = "Enabled automatic elevated startup with Windows.";
                return true;
            }
            message = $"Failed to register startup task: {output}";
            return false;
        }
        else
        {
            var args = $"/Delete /F /TN \"{TaskName}\"";
            RunSchtasks(args, out _);
            message = "Disabled automatic startup with Windows.";
            return true;
        }
    }

    private static bool RunSchtasks(string arguments, out string output)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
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
            proc.WaitForExit(3000);
            output = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            return proc.ExitCode == 0;
        }
        catch (Exception ex)
        {
            output = ex.Message;
            return false;
        }
    }
}
