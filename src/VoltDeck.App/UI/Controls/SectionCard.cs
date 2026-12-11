using System.Drawing;
using System.Drawing.Drawing2D;

namespace VoltDeck.App.UI.Controls;

/// <summary>
/// DPI-safe, auto-sizing rounded dark card container with generous whitespace and no clipped controls.
/// Add child controls to <see cref="Body"/> so layout automatically expands at any Windows display scale.
/// </summary>
internal sealed class SectionCard : Panel
{
    private readonly Label _titleLabel;
    private readonly Label _subtitleLabel;
    private readonly TableLayoutPanel _rootLayout;

    public Panel Body { get; }

    public SectionCard(string title, string? subtitle = null)
    {
        DoubleBuffered = true;
        BackColor = Theme.BgCard;
        Dock = DockStyle.Top;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(20, 16, 20, 18);
        Margin = new Padding(0, 0, 0, 16);

        _rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        _rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _titleLabel = new Label
        {
            Text = title,
            Font = Theme.FontSection,
            ForeColor = Theme.TextPrimary,
            BackColor = Color.Transparent,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, subtitle is null ? 10 : 3)
        };
        _rootLayout.Controls.Add(_titleLabel, 0, 0);

        _subtitleLabel = new Label
        {
            Text = subtitle ?? string.Empty,
            Font = Theme.FontSmall,
            ForeColor = Theme.TextSecondary,
            BackColor = Color.Transparent,
            AutoSize = true,
            MaximumSize = new Size(640, 0),
            Margin = new Padding(0, 0, 0, 12),
            Visible = !string.IsNullOrWhiteSpace(subtitle)
        };
        _rootLayout.Controls.Add(_subtitleLabel, 0, 1);

        Body = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        _rootLayout.Controls.Add(Body, 0, 2);

        Controls.Add(_rootLayout);
    }

    public void SetSubtitle(string text, Color? color = null)
    {
        _subtitleLabel.Text = text;
        _subtitleLabel.ForeColor = color ?? Theme.TextSecondary;
        _subtitleLabel.Visible = !string.IsNullOrWhiteSpace(text);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        using var path = Theme.CreateRoundedRect(rect, 10);
        using var pen = new Pen(Theme.Border, 1f);
        e.Graphics.DrawPath(pen, path);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Invalidate();
    }
}
