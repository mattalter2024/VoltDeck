namespace VoltDeck.Core.Models;

public enum PreCheckSeverity
{
    Pass = 0,
    Warning = 1,
    Blocked = 2
}

public enum CpuVendor
{
    Unknown = 0,
    Amd = 1,
    Intel = 2
}

public enum AmdRyzenFamily
{
    None = 0,
    RyzenAi300StrixOrKrackan = 1, // e.g., Ryzen AI 7 350, Ryzen AI 9 HX 370 (AERO X16)
    Ryzen7040Or8040Mobile = 2,    // Phoenix / Hawk Point
    Ryzen7045Or9000Hx = 3,        // Dragon Range / Fire Range
    OtherAmdRyzen = 4
}

public enum CpuBoostMode
{
    Disabled = 0,
    Enabled = 1,
    Aggressive = 2,
    EfficientEnabled = 3,
    EfficientAggressive = 4
}

public sealed record PreCheckItem(
    string Category,
    string Title,
    PreCheckSeverity Severity,
    string Detail);

public sealed class SafeTuningBounds
{
    public bool CpuUndervoltSupported { get; init; }
    public bool CpuTdpSupported { get; init; }
    public bool CpuBoostControlSupported { get; init; } = true;
    public int MinCurveOptimizerOffset { get; init; } = -25; // Negative only (undervolt)
    public int MaxCurveOptimizerOffset { get; init; } = 0;
    public int RecommendedCurveOptimizerOffset { get; init; } = -10;
    public int MinCpuTdpWatts { get; init; } = 15;
    public int MaxCpuTdpWatts { get; init; } = 54;
    public int MinCpuTempLimitC { get; init; } = 75;
    public int MaxCpuTempLimitC { get; init; } = 95;

    public bool GpuClockTuningSupported { get; init; }
    public bool GpuClockCapSupported { get; init; }
    public int MinGpuCoreOffsetMHz { get; init; } = -150;
    public int MaxGpuCoreOffsetMHz { get; init; } = 175;
    public int MinGpuMemOffsetMHz { get; init; } = 0;
    public int MaxGpuMemOffsetMHz { get; init; } = 500;
    public int MinGpuClockCapMHz { get; init; } = 1200;
    public int MaxGpuClockCapMHz { get; init; } = 2700;

    public string TuningSummaryNote { get; init; } = string.Empty;
}

public sealed class HardwarePreCheckReport
{
    public DateTimeOffset CheckedAt { get; init; } = DateTimeOffset.UtcNow;
    public string Manufacturer { get; init; } = "Unknown";
    public string Model { get; init; } = "Unknown";
    public bool IsAeroX16 { get; init; }

    public string CpuName { get; init; } = "Unknown CPU";
    public CpuVendor CpuVendor { get; init; } = CpuVendor.Unknown;
    public AmdRyzenFamily AmdFamily { get; init; } = AmdRyzenFamily.None;
    public int CpuPhysicalCores { get; init; }
    public int CpuLogicalProcessors { get; init; }

    public bool IsAdministrator { get; init; }
    public bool IsHvciMemoryIntegrityEnabled { get; init; }
    public bool IsRyzenAdjAvailable { get; init; }
    public string? RyzenAdjPath { get; init; }
    public bool IsNvidiaSmiAvailable { get; init; }
    public bool IsNvmlAvailable { get; init; }
    public bool IsAeroX16KeyboardDetected { get; init; }
    public int RunningGigabyteServiceCount { get; init; }

    public SafeTuningBounds SafeBounds { get; init; } = new();
    public List<PreCheckItem> Checks { get; init; } = [];

    public bool HasBlockers => Checks.Any(c => c.Severity == PreCheckSeverity.Blocked);
    public bool HasWarnings => Checks.Any(c => c.Severity == PreCheckSeverity.Warning);
}

public sealed class CpuGpuTuningSettings
{
    /// <summary>
    /// Must be explicitly enabled after confirming the Hardware Pre-Check.
    /// </summary>
    public bool TuningUnlockedByUser { get; set; }

    // AMD CPU Safe Undervolt & Power/Thermal Tuning
    public bool ApplyCpuBoostMode { get; set; }
    public CpuBoostMode CpuBoostMode { get; set; } = CpuBoostMode.EfficientAggressive;

    public bool ApplyCpuUndervolt { get; set; }
    /// <summary>
    /// All-core AMD Curve Optimizer offset (0 = stock, -5 to -30 = undervolt; positive values blocked).
    /// </summary>
    public int CurveOptimizerAllCore { get; set; } = -10;

    public bool ApplyCpuTdpLimits { get; set; }
    public int CpuSustainedPowerWatts { get; set; } = 35; // SPL / STAPM
    public int CpuBoostPowerWatts { get; set; } = 45;     // sPPT / fPPT

    public bool ApplyCpuTempLimit { get; set; }
    public int CpuTempLimitC { get; set; } = 85;

    // NVIDIA GPU Safe Undervolt / Overclock Tuning (VF Curve Shift + Clock Ceiling)
    public bool ApplyGpuClockOffsets { get; set; }
    public int GpuCoreClockOffsetMHz { get; set; } = 0;   // +100 MHz shifts VF curve -> undervolt/OC
    public int GpuMemoryClockOffsetMHz { get; set; } = 0; // Safe GDDR7 offset (0 to +500 MHz)

    public bool ApplyGpuCoreClockCap { get; set; }
    public int GpuMaxCoreClockMHz { get; set; } = 2400;   // Caps peak voltage/heat via nvidia-smi -lgc

    public CpuGpuTuningSettings Clone() => new()
    {
        TuningUnlockedByUser = TuningUnlockedByUser,
        ApplyCpuBoostMode = ApplyCpuBoostMode,
        CpuBoostMode = CpuBoostMode,
        ApplyCpuUndervolt = ApplyCpuUndervolt,
        CurveOptimizerAllCore = CurveOptimizerAllCore,
        ApplyCpuTdpLimits = ApplyCpuTdpLimits,
        CpuSustainedPowerWatts = CpuSustainedPowerWatts,
        CpuBoostPowerWatts = CpuBoostPowerWatts,
        ApplyCpuTempLimit = ApplyCpuTempLimit,
        CpuTempLimitC = CpuTempLimitC,
        ApplyGpuClockOffsets = ApplyGpuClockOffsets,
        GpuCoreClockOffsetMHz = GpuCoreClockOffsetMHz,
        GpuMemoryClockOffsetMHz = GpuMemoryClockOffsetMHz,
        ApplyGpuCoreClockCap = ApplyGpuCoreClockCap,
        GpuMaxCoreClockMHz = GpuMaxCoreClockMHz
    };

    public static CpuGpuTuningSettings CreateAeroX16SafeCoolAndFastPreset() => new()
    {
        TuningUnlockedByUser = true,
        ApplyCpuBoostMode = true,
        CpuBoostMode = CpuBoostMode.EfficientAggressive,
        ApplyCpuUndervolt = true,
        CurveOptimizerAllCore = -10, // Conservative starter Curve Optimizer undervolt for Ryzen AI 300
        ApplyCpuTdpLimits = true,
        CpuSustainedPowerWatts = 35,
        CpuBoostPowerWatts = 45,
        ApplyCpuTempLimit = true,
        CpuTempLimitC = 85,
        ApplyGpuClockOffsets = true,
        GpuCoreClockOffsetMHz = 100, // Mild Blackwell VF curve efficiency boost
        GpuMemoryClockOffsetMHz = 250,
        ApplyGpuCoreClockCap = false,
        GpuMaxCoreClockMHz = 2400
    };

    public static CpuGpuTuningSettings CreateStockDefaults(bool keepUnlocked) => new()
    {
        TuningUnlockedByUser = keepUnlocked,
        ApplyCpuBoostMode = false,
        CpuBoostMode = CpuBoostMode.Aggressive,
        ApplyCpuUndervolt = false,
        CurveOptimizerAllCore = 0,
        ApplyCpuTdpLimits = false,
        CpuSustainedPowerWatts = 45,
        CpuBoostPowerWatts = 54,
        ApplyCpuTempLimit = false,
        CpuTempLimitC = 95,
        ApplyGpuClockOffsets = false,
        GpuCoreClockOffsetMHz = 0,
        GpuMemoryClockOffsetMHz = 0,
        ApplyGpuCoreClockCap = false,
        GpuMaxCoreClockMHz = 2600
    };
}
