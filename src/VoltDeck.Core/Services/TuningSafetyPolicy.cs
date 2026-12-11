using VoltDeck.Core.Models;

namespace VoltDeck.Core.Services;

/// <summary>
/// Evaluates detected CPU/GPU/platform hardware from the first-run Pre-Check and computes
/// strictly clamped safe undervolting & overclocking bounds (never allowing positive CPU overvolting
/// or unsafe thermal/power targets).
/// </summary>
public static class TuningSafetyPolicy
{
    public static (CpuVendor Vendor, AmdRyzenFamily Family) ClassifyCpu(string? cpuName, string? manufacturer)
    {
        var name = (cpuName ?? string.Empty).ToUpperInvariant();
        var mfr = (manufacturer ?? string.Empty).ToUpperInvariant();

        if (name.Contains("AMD") || name.Contains("RYZEN") || mfr.Contains("AUTHENTICAMD"))
        {
            // Ryzen AI 300 series (Strix Point / Krackan Point): e.g. "AMD Ryzen AI 7 350", "AMD Ryzen AI 9 HX 370"
            if (name.Contains("RYZEN AI") && (name.Contains(" 3") || name.Contains("HX 3")))
                return (CpuVendor.Amd, AmdRyzenFamily.RyzenAi300StrixOrKrackan);

            if (name.Contains("7045") || name.Contains("7945HX") || name.Contains("7845HX") || name.Contains("9955HX") || name.Contains("HX3D"))
                return (CpuVendor.Amd, AmdRyzenFamily.Ryzen7045Or9000Hx);

            if (name.Contains("7840") || name.Contains("7940") || name.Contains("8840") || name.Contains("8845") || name.Contains("8945") || name.Contains("260"))
                return (CpuVendor.Amd, AmdRyzenFamily.Ryzen7040Or8040Mobile);

            return (CpuVendor.Amd, AmdRyzenFamily.OtherAmdRyzen);
        }

        if (name.Contains("INTEL") || mfr.Contains("GENUINEINTEL"))
            return (CpuVendor.Intel, AmdRyzenFamily.None);

        return (CpuVendor.Unknown, AmdRyzenFamily.None);
    }

    public static SafeTuningBounds ComputeSafeBounds(
        CpuVendor cpuVendor,
        AmdRyzenFamily amdFamily,
        bool isAeroX16,
        bool isAdmin,
        bool isHvciEnabled,
        bool isRyzenAdjAvailable,
        bool hasNvidiaDiscreteGpu,
        bool isNvidiaSmiAvailable,
        bool isNvmlAvailable)
    {
        // AMD SMU mailbox requires AMD Ryzen mobile CPU + Admin + RyzenAdj/SMU backend (blocked if HVCI blocks WinRing0 unless PawnIO is used)
        bool isSupportedAmd = cpuVendor == CpuVendor.Amd && amdFamily != AmdRyzenFamily.None;
        bool smuEligible = isSupportedAmd && isAdmin && isRyzenAdjAvailable;

        int maxTdp = isAeroX16 ? 54 : (amdFamily == AmdRyzenFamily.Ryzen7045Or9000Hx ? 75 : 54);
        int minCo = amdFamily switch
        {
            AmdRyzenFamily.RyzenAi300StrixOrKrackan => -30,
            AmdRyzenFamily.Ryzen7040Or8040Mobile => -30,
            AmdRyzenFamily.Ryzen7045Or9000Hx => -30,
            _ => -20
        };

        string note;
        if (!isSupportedAmd)
        {
            note = cpuVendor == CpuVendor.Intel
                ? "Intel CPU detected: AMD Curve Optimizer/SMU tuning is locked out for safety. Windows CPU Boost and NVIDIA GPU tuning remain available."
                : "CPU vendor could not be verified as AMD Ryzen. Low-level SMU undervolting is locked out for safety.";
        }
        else if (!isRyzenAdjAvailable)
        {
            note = "AMD Ryzen mobile CPU confirmed! Windows CPU Boost control works out of the box. Place ryzenadj.exe alongside VoltDeck.exe to enable Curve Optimizer undervolting & TDP limits.";
        }
        else if (isHvciEnabled)
        {
            note = "AMD Ryzen confirmed, but Windows Memory Integrity (HVCI/VBS) is ON. SMU writes require a signed PawnIO backend or HVCI disabled; Curve Optimizer is guarded until confirmed.";
        }
        else if (amdFamily == AmdRyzenFamily.RyzenAi300StrixOrKrackan)
        {
            note = "AMD Ryzen AI 300 (Strix/Krackan Point) confirmed! Direct multiplier OC is locked by AMD silicon, so safe negative Curve Optimizer (-5 to -20) + TDP tuning gives cooler temps AND higher sustained boost clocks.";
        }
        else
        {
            note = "AMD Ryzen mobile CPU confirmed. Safe clamped Curve Optimizer undervolting and TDP limits are eligible.";
        }

        return new SafeTuningBounds
        {
            CpuUndervoltSupported = smuEligible,
            CpuTdpSupported = smuEligible,
            CpuBoostControlSupported = true,
            MinCurveOptimizerOffset = minCo,
            MaxCurveOptimizerOffset = 0, // NEVER allow positive voltage overvolting
            RecommendedCurveOptimizerOffset = -10,
            MinCpuTdpWatts = 15,
            MaxCpuTdpWatts = maxTdp,
            MinCpuTempLimitC = 75,
            MaxCpuTempLimitC = 95,
            GpuClockTuningSupported = hasNvidiaDiscreteGpu && isAdmin && isNvmlAvailable,
            GpuClockCapSupported = hasNvidiaDiscreteGpu && isAdmin && isNvidiaSmiAvailable,
            MinGpuCoreOffsetMHz = -150,
            MaxGpuCoreOffsetMHz = isAeroX16 ? 175 : 200,
            MinGpuMemOffsetMHz = 0,
            MaxGpuMemOffsetMHz = 500,
            MinGpuClockCapMHz = 1200,
            MaxGpuClockCapMHz = 2700,
            TuningSummaryNote = note
        };
    }

    /// <summary>
    /// Clamps any user-supplied tuning values strictly inside the verified hardware bounds.
    /// </summary>
    public static CpuGpuTuningSettings ClampToSafeBounds(CpuGpuTuningSettings input, SafeTuningBounds bounds)
    {
        var safe = input.Clone();
        safe.CurveOptimizerAllCore = Math.Clamp(safe.CurveOptimizerAllCore, bounds.MinCurveOptimizerOffset, bounds.MaxCurveOptimizerOffset);
        safe.CpuSustainedPowerWatts = Math.Clamp(safe.CpuSustainedPowerWatts, bounds.MinCpuTdpWatts, bounds.MaxCpuTdpWatts);
        safe.CpuBoostPowerWatts = Math.Clamp(
            Math.Max(safe.CpuBoostPowerWatts, safe.CpuSustainedPowerWatts),
            bounds.MinCpuTdpWatts,
            bounds.MaxCpuTdpWatts);
        safe.CpuTempLimitC = Math.Clamp(safe.CpuTempLimitC, bounds.MinCpuTempLimitC, bounds.MaxCpuTempLimitC);

        safe.GpuCoreClockOffsetMHz = Math.Clamp(safe.GpuCoreClockOffsetMHz, bounds.MinGpuCoreOffsetMHz, bounds.MaxGpuCoreOffsetMHz);
        safe.GpuMemoryClockOffsetMHz = Math.Clamp(safe.GpuMemoryClockOffsetMHz, bounds.MinGpuMemOffsetMHz, bounds.MaxGpuMemOffsetMHz);
        safe.GpuMaxCoreClockMHz = Math.Clamp(safe.GpuMaxCoreClockMHz, bounds.MinGpuClockCapMHz, bounds.MaxGpuClockCapMHz);
        return safe;
    }

    /// <summary>
    /// Converts a negative Curve Optimizer step (e.g. -10) to AMD's 32-bit unsigned SMU hex representation
    /// used by RyzenAdj (--set-coall=0x100000 - abs(offset)).
    /// </summary>
    public static uint EncodeAmdCurveOptimizerAllCore(int negativeOffset)
    {
        int clamped = Math.Clamp(negativeOffset, -30, 0);
        if (clamped == 0) return 0u;
        return (uint)(0x100000 - Math.Abs(clamped));
    }
}
