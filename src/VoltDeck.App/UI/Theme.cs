using System.Drawing;
using System.Drawing.Drawing2D;
using VoltDeck.Core.Models;

namespace VoltDeck.App.UI;

internal static class Theme
{
    public static readonly Color BgWindow = Color.FromArgb(15, 19, 26);
    public static readonly Color BgCard = Color.FromArgb(23, 29, 40);
    public static readonly Color BgControl = Color.FromArgb(31, 39, 54);
    public static readonly Color BgHover = Color.FromArgb(41, 51, 70);
    public static readonly Color Border = Color.FromArgb(46, 58, 79);

    public static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
    public static readonly Color TextSecondary = Color.FromArgb(148, 163, 184);
    public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);

    public static readonly Color AccentCyan = Color.FromArgb(56, 189, 248);
    public static readonly Color AccentEmerald = Color.FromArgb(52, 211, 153);
    public static readonly Color AccentAmber = Color.FromArgb(251, 191, 36);
    public static readonly Color AccentRose = Color.FromArgb(251, 113, 133);

    public static readonly Font FontTitle = new("Segoe UI Semibold", 13.5f, FontStyle.Bold);
    public static readonly Font FontSection = new("Segoe UI Semibold", 10f, FontStyle.Bold);
    public static readonly Font FontBody = new("Segoe UI", 9.25f, FontStyle.Regular);
    public static readonly Font FontBodyBold = new("Segoe UI Semibold", 9.25f, FontStyle.Bold);
    public static readonly Font FontSmall = new("Segoe UI", 8.25f, FontStyle.Regular);
    public static readonly Font FontMono = new("Consolas", 8.75f, FontStyle.Regular);

    public static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Button CreateActionButton(string text, Color? accent = null)
    {
        var borderColor = accent ?? Border;
        var btn = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = BgControl,
            ForeColor = TextPrimary,
            Font = FontBodyBold,
            Cursor = Cursors.Hand,
            Height = 32,
            AutoSize = false
        };
        btn.FlatAppearance.BorderColor = borderColor;
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.MouseOverBackColor = BgHover;
        btn.FlatAppearance.MouseDownBackColor = BgCard;
        return btn;
    }

    public static ComboBox CreateDarkComboBox()
    {
        return new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = BgControl,
            ForeColor = TextPrimary,
            Font = FontBody
        };
    }

    public static CheckBox CreateDarkCheckBox(string text)
    {
        return new CheckBox
        {
            Text = text,
            ForeColor = TextPrimary,
            BackColor = Color.Transparent,
            Font = FontBody,
            AutoSize = true,
            Cursor = Cursors.Hand
        };
    }

    public static Icon CreateStatusIcon(GpuMode gpuMode, PowerSource powerSource)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        Color ringColor = gpuMode switch
        {
            GpuMode.Eco => AccentEmerald,
            GpuMode.Performance => AccentRose,
            _ => AccentCyan
        };

        using (var bgBrush = new SolidBrush(Color.FromArgb(20, 26, 36)))
            g.FillEllipse(bgBrush, 2, 2, 28, 28);

        using (var ringPen = new Pen(ringColor, 3f))
            g.DrawEllipse(ringPen, 3, 3, 26, 26);

        // Draw subtle lightning bolt (AC) or leaf/dot (Battery) glyph in center
        PointF[] bolt =
        [
            new(17.5f, 7f),
            new(11f, 17f),
            new(16f, 17f),
            new(14.5f, 25f),
            new(21f, 15f),
            new(16f, 15f)
        ];

        Color glyphColor = powerSource == PowerSource.OnBattery ? AccentAmber : ringColor;
        using (var glyphBrush = new SolidBrush(glyphColor))
            g.FillPolygon(glyphBrush, bolt);

        IntPtr hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }
}
