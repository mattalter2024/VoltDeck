using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using VoltDeck.Core.Models;

namespace VoltDeck.App.UI;

internal static class Theme
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    // Calm, high-contrast Windows 11 dark palette with clear depth separation
    public static readonly Color BgWindow = Color.FromArgb(14, 17, 23);
    public static readonly Color BgSidebar = Color.FromArgb(20, 25, 34);
    public static readonly Color BgCard = Color.FromArgb(24, 30, 41);
    public static readonly Color BgControl = Color.FromArgb(33, 41, 56);
    public static readonly Color BgHover = Color.FromArgb(44, 55, 74);
    public static readonly Color Border = Color.FromArgb(49, 61, 82);
    public static readonly Color Divider = Color.FromArgb(36, 45, 62);

    public static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
    public static readonly Color TextSecondary = Color.FromArgb(156, 170, 190);
    public static readonly Color TextMuted = Color.FromArgb(110, 125, 148);

    public static readonly Color AccentCyan = Color.FromArgb(56, 189, 248);
    public static readonly Color AccentEmerald = Color.FromArgb(52, 211, 153);
    public static readonly Color AccentAmber = Color.FromArgb(251, 191, 36);
    public static readonly Color AccentRose = Color.FromArgb(251, 113, 133);

    // Readable, well-proportioned Segoe UI type scale
    public static readonly Font FontAppBrand = new("Segoe UI Semibold", 14.5f, FontStyle.Bold);
    public static readonly Font FontPageTitle = new("Segoe UI Semibold", 15.5f, FontStyle.Bold);
    public static readonly Font FontSection = new("Segoe UI Semibold", 10.75f, FontStyle.Bold);
    public static readonly Font FontBody = new("Segoe UI", 9.75f, FontStyle.Regular);
    public static readonly Font FontBodyBold = new("Segoe UI Semibold", 9.75f, FontStyle.Bold);
    public static readonly Font FontSmall = new("Segoe UI", 8.75f, FontStyle.Regular);
    public static readonly Font FontMono = new("Consolas", 9.25f, FontStyle.Regular);

    /// <summary>
    /// Returns a 100% opaque (A=255) color blended between <paramref name="background"/> and <paramref name="tint"/>.
    /// Avoids WinForms ArgumentException ("Control does not support transparent background colors").
    /// </summary>
    public static Color Blend(Color background, Color tint, double tintWeight)
    {
        double w = Math.Clamp(tintWeight, 0.0, 1.0);
        int r = (int)Math.Round(background.R * (1.0 - w) + tint.R * w);
        int g = (int)Math.Round(background.G * (1.0 - w) + tint.G * w);
        int b = (int)Math.Round(background.B * (1.0 - w) + tint.B * w);
        return Color.FromArgb(255, Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255));
    }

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

    public static Button CreateActionButton(string text, Color? accent = null, int height = 36)
    {
        var borderColor = accent ?? Border;
        var btn = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = accent.HasValue ? Blend(BgCard, accent.Value, 0.14) : BgControl,
            ForeColor = TextPrimary,
            Font = FontBodyBold,
            Cursor = Cursors.Hand,
            Height = height,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(110, height),
            Padding = new Padding(14, 0, 14, 0),
            Margin = new Padding(0, 0, 10, 6)
        };
        btn.FlatAppearance.BorderColor = borderColor;
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.MouseOverBackColor = accent.HasValue ? Blend(BgCard, accent.Value, 0.24) : BgHover;
        btn.FlatAppearance.MouseDownBackColor = BgCard;
        return btn;
    }

    public static ComboBox CreateDarkComboBox(int width = 200)
    {
        return new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = BgControl,
            ForeColor = TextPrimary,
            Font = FontBody,
            Width = width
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
            Cursor = Cursors.Hand,
            Padding = new Padding(2, 2, 0, 2)
        };
    }

    public static Label CreatePageHeader(string title, string subtitle, out Panel headerPanel)
    {
        headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 0, 0, 16)
        };

        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var titleLbl = new Label
        {
            Text = title,
            Font = FontPageTitle,
            ForeColor = TextPrimary,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4)
        };

        var subLbl = new Label
        {
            Text = subtitle,
            Font = FontBody,
            ForeColor = TextSecondary,
            AutoSize = true,
            MaximumSize = new Size(680, 0),
            Margin = new Padding(0)
        };

        stack.Controls.Add(titleLbl, 0, 0);
        stack.Controls.Add(subLbl, 0, 1);
        headerPanel.Controls.Add(stack);
        return subLbl;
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
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}
