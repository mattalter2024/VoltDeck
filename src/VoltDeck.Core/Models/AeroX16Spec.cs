namespace VoltDeck.Core.Models;

/// <summary>
/// Hardware constants and calibrated defaults for the Gigabyte AERO X16 (EG61H / EG64H / 1VH / 1WH / 2WH).
/// </summary>
public static class AeroX16Spec
{
    public const string TargetModelDisplayName = "GIGABYTE AERO X16";

    // Confirmed USB HID LampArray identifiers for the AERO X16 / sibling A16 1-zone RGB keyboard
    public const ushort KeyboardVendorId = 0x0414; // Giga-Byte Technology
    public static readonly ushort[] KnownKeyboardProductIds = [0x8104, 0x8105];
    public const ushort LampArrayUsagePage = 0x0059;
    public const ushort LampArrayUsage = 0x0001;

    // Vendor-specific interfaces that must NEVER be opened (known to hang keyboard firmware)
    public static readonly ushort[] ForbiddenVendorUsagePages = [0xFF00, 0xFF01];

    // Calibrated AERO X16 power & display envelope
    public const int DefaultNativeRefreshRateHz = 165;
    public const int DefaultBatteryRefreshRateHz = 60;
    public const int DefaultGpuBaseTgpWatts = 70;
    public const int DefaultGpuMaxTgpWatts = 85; // 70W base + 15W Dynamic Boost
    public const int DefaultGpuMinTgpWatts = 35;
    public const double BatteryDesignCapacityWh = 76.1;

    // Known GiMATE / GCC background services that compete for GPU and RGB control
    public static readonly string[] KnownGigabyteServiceKeywords =
    [
        "powergear",
        "gproc",
        "gimate",
        "gigabyte",
        "gcc",
        "aivisual"
    ];

    public static bool IsAeroX16Model(string? modelString)
    {
        if (string.IsNullOrWhiteSpace(modelString)) return false;
        var m = modelString.ToUpperInvariant();
        return m.Contains("AERO X16") || m.Contains("EG61H") || m.Contains("EG64H");
    }
}
