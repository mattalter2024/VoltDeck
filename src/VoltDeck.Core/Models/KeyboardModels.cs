namespace VoltDeck.Core.Models;

public enum KeyboardBacklightMode
{
    Off = 0,
    Static = 1,
    Breathing = 2,
    ColorCycle = 3,
    /// <summary>
    /// Automatically tints the AERO X16 1-zone keyboard based on active GPU mode
    /// (Emerald = Eco/dGPU Off, Cyan = Standard/Hybrid, Rose = Performance).
    /// </summary>
    GpuModeIndicator = 4
}

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public static readonly RgbColor Off = new(0, 0, 0);
    public static readonly RgbColor WarmWhite = new(255, 224, 178);
    public static readonly RgbColor PureWhite = new(255, 255, 255);
    public static readonly RgbColor AeroCyan = new(56, 189, 248);
    public static readonly RgbColor EcoEmerald = new(52, 211, 153);
    public static readonly RgbColor PerfRose = new(251, 113, 133);
    public static readonly RgbColor Amber = new(251, 191, 36);

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    public static RgbColor FromHex(string? hex, RgbColor fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var clean = hex.Trim().TrimStart('#');
        if (clean.Length != 6) return fallback;
        if (byte.TryParse(clean[..2], System.Globalization.NumberStyles.HexNumber, null, out var r) &&
            byte.TryParse(clean[2..4], System.Globalization.NumberStyles.HexNumber, null, out var g) &&
            byte.TryParse(clean[4..6], System.Globalization.NumberStyles.HexNumber, null, out var b))
        {
            return new RgbColor(r, g, b);
        }
        return fallback;
    }

    /// <summary>
    /// Scales RGB channels by brightness (0-100%) since the AERO X16 HID LampArray controller
    /// reports intensity_lvls=1 (on/off only) and requires host-side RGB scaling.
    /// </summary>
    public RgbColor ScaleBrightness(int brightnessPercent)
    {
        var factor = Math.Clamp(brightnessPercent, 0, 100) / 100.0;
        return new RgbColor(
            (byte)Math.Round(R * factor),
            (byte)Math.Round(G * factor),
            (byte)Math.Round(B * factor));
    }

    public static RgbColor FromHsv(double hueDegrees, double saturation, double value)
    {
        double h = ((hueDegrees % 360) + 360) % 360;
        double c = value * saturation;
        double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        double m = value - c;

        (double r1, double g1, double b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        return new RgbColor(
            (byte)Math.Clamp(Math.Round((r1 + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255), 0, 255));
    }
}

public sealed class KeyboardBacklightSettings
{
    public KeyboardBacklightMode Mode { get; set; } = KeyboardBacklightMode.Static;
    public string ColorHex { get; set; } = "#38BDF8"; // Aero Cyan
    public int BrightnessPercent { get; set; } = 80;
    /// <summary>
    /// Turns keyboard LEDs off after N seconds of keyboard/mouse inactivity (0 = Never).
    /// </summary>
    public int IdleTimeoutSeconds { get; set; } = 0;

    public KeyboardBacklightSettings Clone() => new()
    {
        Mode = Mode,
        ColorHex = ColorHex,
        BrightnessPercent = BrightnessPercent,
        IdleTimeoutSeconds = IdleTimeoutSeconds
    };
}

public sealed class KeyboardBacklightStatus
{
    public bool IsDeviceConnected { get; init; }
    public string DeviceName { get; init; } = "Not detected";
    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public bool IsTimedOut { get; init; }
    public bool IsManuallyOff { get; init; }
    public RgbColor EffectiveColor { get; init; } = RgbColor.Off;
}

public sealed record BackgroundServiceInfo(
    string ServiceName,
    string DisplayName,
    string Status,
    string StartType);
