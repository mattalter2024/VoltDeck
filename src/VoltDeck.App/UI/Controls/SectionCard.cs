using System.Drawing;
using System.Drawing.Drawing2D;

namespace VoltDeck.App.UI.Controls;

/// <summary>
/// Rounded dark card container with crisp border and header label.
/// </summary>
internal sealed class SectionCard : Panel
{
    private readonly Label _titleLabel;
    private readonly Label _subtitleLabel;

    public SectionCard(string title, string? subtitle = null)
    {
        DoubleBuffered = true;
        BackColor = Theme.BgCard;
        Padding = new Padding(14, subtitle is null ? 36 : 52, 14, 14);
        Margin = new Padding(0, 0, 0, 10);

        _titleLabel = new Label
        {
            Text = title,
            Font = Theme.FontSection,
            ForeColor = Theme.TextPrimary,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(14, 11)
        };
        Controls.Add(_titleLabel);

        _subtitleLabel = new Label
        {
            Text = subtitle ?? string.Empty,
            Font = Theme.FontSmall,
            ForeColor = Theme.TextSecondary,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(14, 30),
            Visible = !string.IsNullOrWhiteSpace(subtitle)
        };
        Controls.Add(_subtitleLabel);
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
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.CreateRoundedRect(rect, 8);
        using var pen = new Pen(Theme.Border, 1f);
        e.Graphics.DrawPath(pen, path);
    }
}
