using System.Diagnostics;
using System.Runtime.InteropServices;
using VoltDeck.App.Native;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App.Services;

/// <summary>
/// Applies safe, hardware-clamped AMD Ryzen CPU tuning (Windows CPU Boost via PowrProf,
/// Curve Optimizer undervolt & SPL/sPPT/Tctl via RyzenAdj) and NVIDIA RTX GPU tuning
/// (VF curve clock offsets via official nvml.dll + peak clock cap via nvidia-smi -lgc).
/// </summary>
public sealed class WindowsTuningController : ITuningController
{
    public OperationResult SetCpuBoostMode(PowerSource targetPowerSource, CpuBoostMode mode)
    {
        if (PowerNative.PowerGetActiveScheme(IntPtr.Zero, out IntPtr ptr) != 0 || ptr == IntPtr.Zero)
            return OperationResult.Fail("Could not read active Windows power scheme for CPU Boost control.");

        Guid schemeGuid;
        try
        {
            schemeGuid = Marshal.PtrToStructure<Guid>(ptr);
        }
        finally
        {
            PowerNative.LocalFree(ptr);
        }

        var subgroup = PowerNative.GuidProcessorSubgroup;
        var setting = PowerNative.GuidProcessorPerfBoostMode;
        uint value = (uint)mode;

        uint status = targetPowerSource == PowerSource.OnBattery
            ? PowerNative.PowerWriteDCValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, value)
            : PowerNative.PowerWriteACValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, value);

        if (status != 0)
            return OperationResult.Fail($"Failed to set Windows CPU Boost Mode to {mode} (Win32 error {status}).");

        PowerNative.PowerSetActiveScheme(IntPtr.Zero, ref schemeGuid);
        return OperationResult.Ok($"Set {targetPowerSource} Windows CPU Boost policy to {mode}.");
    }

    public OperationResult ApplyAmdRyzenTuning(CpuGpuTuningSettings safeSettings, HardwarePreCheckReport report)
    {
        if (report.CpuVendor != CpuVendor.Amd)
            return OperationResult.Fail("Blocked AMD SMU tuning: detected CPU is not AMD Ryzen.");

        var ryzenAdj = report.RyzenAdjPath ?? WindowsPlatformPreCheckService.LocateExecutable("ryzenadj.exe");
        if (string.IsNullOrWhiteSpace(ryzenAdj))
        {
            return OperationResult.Fail(
                "ryzenadj.exe was not found. Place ryzenadj.exe next to VoltDeck.exe (or in PATH) to apply AMD Curve Optimizer & TDP limits.");
        }

        var args = new List<string>();
        var summary = new List<string>();

        if (safeSettings.ApplyCpuUndervolt)
        {
            uint encodedCo = TuningSafetyPolicy.EncodeAmdCurveOptimizerAllCore(safeSettings.CurveOptimizerAllCore);
            args.Add($"--set-coall=0x{encodedCo:X}");
            summary.Add($"CO={safeSettings.CurveOptimizerAllCore}");
        }

        if (safeSettings.ApplyCpuTdpLimits)
        {
            int splMw = safeSettings.CpuSustainedPowerWatts * 1000;
            int spptMw = safeSettings.CpuBoostPowerWatts * 1000;
            args.Add($"--stapm-limit={splMw}");
            args.Add($"--slow-limit={spptMw}");
            args.Add($"--fast-limit={spptMw}");
            summary.Add($"SPL={safeSettings.CpuSustainedPowerWatts}W/sPPT={safeSettings.CpuBoostPowerWatts}W");
        }

        if (safeSettings.ApplyCpuTempLimit)
        {
            args.Add($"--tctl-temp={safeSettings.CpuTempLimitC}");
            summary.Add($"Tctl={safeSettings.CpuTempLimitC}°C");
        }

        if (args.Count == 0)
            return OperationResult.Ok("No AMD SMU parameters selected.");

        var (exitCode, output) = RunProcess(ryzenAdj, string.Join(" ", args));
        if (exitCode != 0)
        {
            var hint = report.IsHvciMemoryIntegrityEnabled
                ? " (Memory Integrity / HVCI may be blocking unsigned WinRing0 — use a PawnIO-backed RyzenAdj or disable HVCI)."
                : string.Empty;
            return OperationResult.Fail($"RyzenAdj exited with code {exitCode}: {output.Trim()}{hint}");
        }

        return OperationResult.Ok($"Applied AMD Ryzen SMU tuning ({string.Join(", ", summary)}).");
    }

    public OperationResult ApplyNvidiaGpuClockTuning(
        CpuGpuTuningSettings safeSettings,
        HardwarePreCheckReport report,
        bool isDiscreteGpuEnabled)
    {
        if (!isDiscreteGpuEnabled)
            return OperationResult.Ok("Discrete GPU is disabled in Eco mode; NVIDIA clock tuning skipped safely.");

        var notes = new List<string>();

        if (safeSettings.ApplyGpuClockOffsets)
        {
            if (NvmlNative.TrySetClockOffsets(safeSettings.GpuCoreClockOffsetMHz, safeSettings.GpuMemoryClockOffsetMHz, out var nvmlMsg))
            {
                notes.Add(nvmlMsg);
            }
            else
            {
                return OperationResult.Fail(nvmlMsg);
            }
        }

        if (safeSettings.ApplyGpuCoreClockCap)
        {
            var smi = WindowsPlatformPreCheckService.LocateExecutable("nvidia-smi.exe") ?? "nvidia-smi";
            var (code, output) = RunProcess(smi, $"-lgc 300,{safeSettings.GpuMaxCoreClockMHz}");
            if (code != 0)
                return OperationResult.Fail($"nvidia-smi -lgc failed: {output.Trim()}");

            notes.Add($"Capped NVIDIA max core clock to {safeSettings.GpuMaxCoreClockMHz} MHz.");
        }

        return OperationResult.Ok(notes.Count > 0 ? string.Join(" ", notes) : "No NVIDIA clock changes selected.");
    }

    public OperationResult ResetAllTuningToStock(HardwarePreCheckReport report, bool isDiscreteGpuEnabled)
    {
        var actions = new List<string>();

        // 1. Restore Windows CPU Boost to Aggressive on AC
        SetCpuBoostMode(PowerSource.PluggedIn, CpuBoostMode.Aggressive);
        actions.Add("CPU Boost -> Aggressive");

        // 2. Reset AMD Curve Optimizer to 0 if RyzenAdj is available
        if (report.CpuVendor == CpuVendor.Amd && !string.IsNullOrWhiteSpace(report.RyzenAdjPath))
        {
            RunProcess(report.RyzenAdjPath, "--set-coall=0x0 --tctl-temp=95");
            actions.Add("AMD CO -> 0 / Tctl -> 95°C");
        }

        // 3. Reset NVIDIA VF offsets & locked clocks if dGPU is active
        if (isDiscreteGpuEnabled)
        {
            if (NvmlNative.IsAvailable())
            {
                NvmlNative.TrySetClockOffsets(0, 0, out _);
                actions.Add("NVIDIA VF Offsets -> 0/0");
            }
            var smi = WindowsPlatformPreCheckService.LocateExecutable("nvidia-smi.exe") ?? "nvidia-smi";
            RunProcess(smi, "-rgc");
            actions.Add("NVIDIA Clock Cap -> Reset");
        }

        return OperationResult.Ok($"Restored stock defaults ({string.Join(", ", actions)}).");
    }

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
            if (!proc.WaitForExit(3500))
            {
                try { proc.Kill(); } catch { }
                return (-1, "Command timed out.");
            }
            return (proc.ExitCode, string.IsNullOrWhiteSpace(stderr) ? stdout : stderr);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
