namespace VoltDeck.Core.Models;

public enum FanControlMode
{
    /// <summary>
    /// Firmware EC controls fans automatically (BIOS default).
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Quiet/Whisper cooling profile (low noise for light work or battery).
    /// </summary>
    Silent = 1,

    /// <summary>
    /// Balanced curve for everyday workloads and quiet gaming.
    /// </summary>
    Balanced = 2,

    /// <summary>
    /// Full cooling (100% fan duty / raw 229) for heavy sustained loads.
    /// </summary>
    Turbo = 3,

    /// <summary>
    /// VoltDeck actively drives CPU & GPU fan duty from your custom temperature curves.
    /// </summary>
    CustomCurve = 4
}

public enum ThermalProbeKind
{
    Cpu = 0,
    Gpu = 1,
    Chassis = 2,
    Storage = 3,
    Battery = 4,
    Other = 5
}

public sealed record ThermalProbeReading(
    string Id,
    string Name,
    ThermalProbeKind Kind,
    double? TemperatureC,
    string Source,
    bool IsAvailable,
    string? StatusNote = null);

public sealed record FanChannelStatus(
    string Id,
    string Name,
    int Rpm,
    int? DutyPercent,
    bool SupportsControl,
    string ModeLabel);

public sealed class ThermalTelemetrySnapshot
{
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
    public string FanBackendName { get; set; } = "Windows Thermal Sensors";
    public bool SupportsFanControl { get; set; }
    public FanControlMode ActiveMode { get; set; } = FanControlMode.Auto;
    public bool ThermalFailsafeActive { get; set; }
    public int? TargetCpuDutyPercent { get; set; }
    public int? TargetGpuDutyPercent { get; set; }
    public IReadOnlyList<FanChannelStatus> Fans { get; set; } = [];
    public IReadOnlyList<ThermalProbeReading> Probes { get; set; } = [];

    public double? CpuTemperatureC =>
        Probes.FirstOrDefault(p => p.Kind == ThermalProbeKind.Cpu && p.IsAvailable && p.TemperatureC.HasValue)?.TemperatureC;

    public double? GpuTemperatureC =>
        Probes.FirstOrDefault(p => p.Kind == ThermalProbeKind.Gpu && p.IsAvailable && p.TemperatureC.HasValue)?.TemperatureC;

    public int CpuFanRpm => Fans.Count > 0 ? Fans[0].Rpm : 0;
    public int GpuFanRpm => Fans.Count > 1 ? Fans[1].Rpm : 0;
}

public sealed class FanCurvePoint
{
    public int TemperatureC { get; set; }
    public int FanSpeedPercent { get; set; }

    public FanCurvePoint() { }

    public FanCurvePoint(int temperatureC, int fanSpeedPercent)
    {
        TemperatureC = temperatureC;
        FanSpeedPercent = fanSpeedPercent;
    }

    public FanCurvePoint Clone() => new(TemperatureC, FanSpeedPercent);
}

public sealed class FanCurveSettings
{
    public FanControlMode Mode { get; set; } = FanControlMode.Auto;

    /// <summary>
    /// When true, the GPU fan mirrors the CPU fan curve target (useful on shared-heatpipe laptops).
    /// </summary>
    public bool LinkCpuAndGpuCurves { get; set; }

    /// <summary>
    /// Temperature drop (°C) required before ramping fan duty back down (prevents oscillation on brief spikes).
    /// </summary>
    public int HysteresisC { get; set; } = 3;

    /// <summary>
    /// Always hands fan control back to BIOS/EC Automatic mode when VoltDeck closes.
    /// </summary>
    public bool RestoreAutoOnExit { get; set; } = true;

    public List<FanCurvePoint> CpuCurve { get; set; } = CreateBalancedCpuCurve();

    public List<FanCurvePoint> GpuCurve { get; set; } = CreateBalancedGpuCurve();

    public FanCurveSettings Clone() => new()
    {
        Mode = Mode,
        LinkCpuAndGpuCurves = LinkCpuAndGpuCurves,
        HysteresisC = HysteresisC,
        RestoreAutoOnExit = RestoreAutoOnExit,
        CpuCurve = CpuCurve.Select(p => p.Clone()).ToList(),
        GpuCurve = GpuCurve.Select(p => p.Clone()).ToList()
    };

    public static List<FanCurvePoint> CreateQuietCpuCurve() =>
    [
        new(45, 0),
        new(58, 20),
        new(68, 35),
        new(78, 52),
        new(86, 75),
        new(93, 100)
    ];

    public static List<FanCurvePoint> CreateQuietGpuCurve() =>
    [
        new(45, 0),
        new(56, 20),
        new(66, 38),
        new(74, 56),
        new(82, 78),
        new(88, 100)
    ];

    public static List<FanCurvePoint> CreateBalancedCpuCurve() =>
    [
        new(40, 0),
        new(52, 28),
        new(64, 46),
        new(75, 65),
        new(84, 84),
        new(92, 100)
    ];

    public static List<FanCurvePoint> CreateBalancedGpuCurve() =>
    [
        new(40, 0),
        new(50, 28),
        new(62, 48),
        new(72, 68),
        new(80, 86),
        new(88, 100)
    ];

    public static List<FanCurvePoint> CreateCoolGamingCpuCurve() =>
    [
        new(40, 22),
        new(50, 38),
        new(60, 56),
        new(70, 74),
        new(80, 90),
        new(88, 100)
    ];

    public static List<FanCurvePoint> CreateCoolGamingGpuCurve() =>
    [
        new(40, 24),
        new(50, 42),
        new(60, 60),
        new(70, 78),
        new(78, 92),
        new(85, 100)
    ];

    public static List<FanCurvePoint> CreateMaxCoolingCurve() =>
    [
        new(40, 65),
        new(50, 75),
        new(60, 85),
        new(70, 92),
        new(80, 100),
        new(90, 100)
    ];
}
