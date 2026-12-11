using VoltDeck.Core.Models;

namespace VoltDeck.Core.Services;

/// <summary>
/// Builds standard USB HID LampArray (Usage Page 0x59) Feature Reports for the Gigabyte AERO X16
/// 1-zone RGB keyboard (VID 0x0414, PID 0x8104/0x8105) and validates interface safety.
/// </summary>
public static class LampArrayProtocol
{
    public const byte ReportIdAttributes = 0x01;
    public const byte ReportIdRangeUpdate = 0x05;
    public const byte ReportIdControl = 0x06;

    public const byte FlagUpdateComplete = 0x01;

    /// <summary>
    /// Verifies that a HID interface is a safe LampArray endpoint and NOT Gigabyte's vendor channel (0xFF00/0xFF01).
    /// </summary>
    public static bool IsSafeLampArrayInterface(ushort usagePage, ushort usage)
    {
        if (AeroX16Spec.ForbiddenVendorUsagePages.Contains(usagePage))
            return false;

        return usagePage == AeroX16Spec.LampArrayUsagePage && usage == AeroX16Spec.LampArrayUsage;
    }

    /// <summary>
    /// Feature Report 6 (LampArrayControlReport): [0x06, autonomousMode].
    /// Set autonomousMode=0 so VoltDeck takes host control of the RGB LED.
    /// </summary>
    public static byte[] BuildControlReport(bool autonomousMode) =>
        [ReportIdControl, autonomousMode ? (byte)0x01 : (byte)0x00];

    /// <summary>
    /// Feature Report 5 (LampRangeUpdateReport):
    /// [0x05, flags, startLo, startHi, endLo, endHi, R, G, B, intensity].
    /// Brightness is applied by scaling R/G/B because the AERO X16 reports intensity_lvls=1.
    /// </summary>
    public static byte[] BuildRangeUpdateReport(RgbColor color, int brightnessPercent, ushort lampCount = 1)
    {
        ushort startId = 0;
        ushort endId = (ushort)Math.Max(0, lampCount - 1);
        var scaled = color.ScaleBrightness(brightnessPercent);
        byte intensity = (scaled.R == 0 && scaled.G == 0 && scaled.B == 0) ? (byte)0x00 : (byte)0xFF;

        return
        [
            ReportIdRangeUpdate,
            FlagUpdateComplete,
            (byte)(startId & 0xFF),
            (byte)((startId >> 8) & 0xFF),
            (byte)(endId & 0xFF),
            (byte)((endId >> 8) & 0xFF),
            scaled.R,
            scaled.G,
            scaled.B,
            intensity
        ];
    }
}
