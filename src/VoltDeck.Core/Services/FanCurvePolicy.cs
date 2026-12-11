using VoltDeck.Core.Models;

namespace VoltDeck.Core.Services;

/// <summary>
/// Deterministic safety, interpolation, hysteresis, and Gigabyte EC duty/RPM encoding rules.
/// </summary>
public static class FanCurvePolicy
{
    public const int GigabyteMaxRawDuty = 229;
    public const double CpuHighTempFloorC = 92.0;
    public const double CpuCriticalTempC = 95.0;
    public const double GpuHighTempFloorC = 86.0;
    public const double GpuCriticalTempC = 89.0;
    public const int FallbackDutyWhenSensorUnavailable = 55;

    /// <summary>
    /// Ensures a fan curve is sorted, clamped to valid ranges, monotonic non-decreasing,
    /// and always maintains safe high-temperature cooling floors.
    /// </summary>
    public static List<FanCurvePoint> SanitizeCurve(IReadOnlyList<FanCurvePoint>? points, bool isGpu)
    {
        var source = points is { Count: >= 2 }
            ? points.Select(p => p.Clone()).ToList()
            : (isGpu ? FanCurveSettings.CreateBalancedGpuCurve() : FanCurveSettings.CreateBalancedCpuCurve());

        source.Sort((a, b) => a.TemperatureC.CompareTo(b.TemperatureC));

        int prevTemp = 29;
        int prevDuty = 0;
        double highFloorTemp = isGpu ? GpuHighTempFloorC : CpuHighTempFloorC;
        double criticalTemp = isGpu ? GpuCriticalTempC : CpuCriticalTempC;

        for (int i = 0; i < source.Count; i++)
        {
            int t = Math.Clamp(source[i].TemperatureC, Math.Max(30, prevTemp + 1), 100);
            int d = Math.Clamp(source[i].FanSpeedPercent, prevDuty, 100);

            if (t >= criticalTemp) d = 100;
            else if (t >= highFloorTemp) d = Math.Max(d, 85);

            source[i].TemperatureC = t;
            source[i].FanSpeedPercent = d;
            prevTemp = t;
            prevDuty = d;
        }

        return source;
    }

    /// <summary>
    /// Evaluates the target fan duty percentage (0-100%) using piecewise-linear interpolation,
    /// downward hysteresis, and hard thermal failsafe floors.
    /// </summary>
    public static int EvaluateDutyPercent(
        double? currentTempC,
        IReadOnlyList<FanCurvePoint> rawCurve,
        int previousDutyPercent,
        double? lastAppliedTempC,
        int hysteresisC,
        bool isGpu,
        out bool failsafeTriggered)
    {
        failsafeTriggered = false;

        if (!currentTempC.HasValue || double.IsNaN(currentTempC.Value) || currentTempC.Value <= 0 || currentTempC.Value > 130)
        {
            return FallbackDutyWhenSensorUnavailable;
        }

        double temp = currentTempC.Value;
        double highFloorTemp = isGpu ? GpuHighTempFloorC : CpuHighTempFloorC;
        double criticalTemp = isGpu ? GpuCriticalTempC : CpuCriticalTempC;

        // Hard thermal failsafe overrides any user curve at extreme temps
        if (temp >= criticalTemp)
        {
            failsafeTriggered = true;
            return 100;
        }

        var curve = SanitizeCurve(rawCurve, isGpu);
        int rawTarget = InterpolateCurve(temp, curve);

        if (temp >= highFloorTemp && rawTarget < 85)
        {
            failsafeTriggered = true;
            rawTarget = 85;
        }

        // Apply downward hysteresis: only slow down once temp has dropped by >= hysteresisC
        int h = Math.Clamp(hysteresisC, 0, 10);
        if (h > 0 && lastAppliedTempC.HasValue && rawTarget < previousDutyPercent)
        {
            if (lastAppliedTempC.Value - temp < h)
            {
                return Math.Clamp(previousDutyPercent, 0, 100);
            }
        }

        return Math.Clamp(rawTarget, 0, 100);
    }

    public static int InterpolateCurve(double tempC, IReadOnlyList<FanCurvePoint> sortedCurve)
    {
        if (sortedCurve.Count == 0) return FallbackDutyWhenSensorUnavailable;
        if (tempC <= sortedCurve[0].TemperatureC) return sortedCurve[0].FanSpeedPercent;
        if (tempC >= sortedCurve[^1].TemperatureC) return sortedCurve[^1].FanSpeedPercent;

        for (int i = 0; i < sortedCurve.Count - 1; i++)
        {
            var a = sortedCurve[i];
            var b = sortedCurve[i + 1];
            if (tempC >= a.TemperatureC && tempC <= b.TemperatureC)
            {
                double span = Math.Max(1, b.TemperatureC - a.TemperatureC);
                double t = (tempC - a.TemperatureC) / span;
                return (int)Math.Round(a.FanSpeedPercent + (b.FanSpeedPercent - a.FanSpeedPercent) * t);
            }
        }

        return sortedCurve[^1].FanSpeedPercent;
    }

    /// <summary>
    /// Converts 0-100% fan duty to Gigabyte's verified ACPI-WMI raw duty scale (0..229),
    /// matching observed firmware presets: 70% = 160, 80% = 183, 100% = 229.
    /// </summary>
    public static int PercentToGigabyteRawDuty(int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        if (clamped == 0) return 0;
        if (clamped == 100) return GigabyteMaxRawDuty;
        return Math.Clamp((int)Math.Round(clamped * (double)GigabyteMaxRawDuty / 100.0), 0, GigabyteMaxRawDuty);
    }

    public static int GigabyteRawDutyToPercent(int rawDuty)
    {
        if (rawDuty <= 0) return 0;
        return Math.Clamp((int)Math.Round(rawDuty * 100.0 / GigabyteMaxRawDuty), 0, 100);
    }

    /// <summary>
    /// Decodes Gigabyte ACPI-WMI 16-bit fan RPM registers. Many Gigabyte EC implementations store
    /// RPM1/RPM2 in big-endian byte order, while some newer BIOS AML methods pre-swap it.
    /// </summary>
    public static int DecodeGigabyteRpm(int rawValue)
    {
        if (rawValue <= 0) return 0;
        ushort u = (ushort)(rawValue & 0xFFFF);
        ushort swapped = (ushort)(((u & 0xFF) << 8) | ((u >> 8) & 0xFF));

        // If raw looks out-of-range (> 9500 RPM) or impossibly low (< 400) while swapped is a sane laptop fan RPM
        if ((u > 9500 || u < 400) && swapped is >= 400 and <= 9500)
        {
            return swapped;
        }

        if (u <= 9500)
        {
            return u;
        }

        return swapped <= 12000 ? swapped : 0;
    }
}
