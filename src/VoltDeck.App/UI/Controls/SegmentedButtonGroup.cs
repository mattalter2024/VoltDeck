using System.Drawing;

namespace VoltDeck.App.UI.Controls;

internal sealed record SegmentedOption<T>(T Value, string Label, Color ActiveColor);

/// <summary>
/// Clean dark-mode segmented toggle bar for GPU modes, refresh rates, and Windows power plans.
/// </summary>
internal sealed class SegmentedButtonGroup<T> : FlowLayoutPanel where T : notnull
{
    private readonly List<(SegmentedOption<T> Option, Button Button)> _items = [];
    private T? _selectedValue;

    public SegmentedButtonGroup()
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.Transparent;
        FlowDirection = FlowDirection.LeftToRight;
        WrapContents = true;
        Margin = new Padding(0);
        Padding = new Padding(0);
    }

    public event EventHandler<T>? SelectionChanged;

    public T? SelectedValue => _selectedValue;

    public void SetOptions(IEnumerable<SegmentedOption<T>> options, int buttonWidth = 140)
    {
        SuspendLayout();
        Controls.Clear();
        _items.Clear();

        foreach (var opt in options)
        {
            var btn = new Button
            {
                Text = opt.Label,
                Width = buttonWidth,
                Height = 34,
                FlatStyle = FlatStyle.Flat,
                Font = Theme.FontBodyBold,
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 8, 6),
                BackColor = Theme.BgControl,
                ForeColor = Theme.TextSecondary
            };
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = Theme.Border;
            btn.FlatAppearance.MouseOverBackColor = Theme.BgHover;

            var captured = opt;
            btn.Click += (_, _) =>
            {
                SetSelected(captured.Value, raiseEvent: true);
            };

            _items.Add((opt, btn));
            Controls.Add(btn);
        }

        ResumeLayout();
        UpdateVisuals();
    }

    public void SetSelected(T value, bool raiseEvent = false)
    {
        bool changed = !EqualityComparer<T>.Default.Equals(_selectedValue, value);
        _selectedValue = value;
        UpdateVisuals();

        if (raiseEvent && changed)
        {
            SelectionChanged?.Invoke(this, value);
        }
    }

    private void UpdateVisuals()
    {
        foreach (var (opt, btn) in _items)
        {
            bool isSelected = EqualityComparer<T>.Default.Equals(opt.Value, _selectedValue);
            if (isSelected)
            {
                btn.BackColor = Color.FromArgb(40, opt.ActiveColor);
                btn.ForeColor = Theme.TextPrimary;
                btn.FlatAppearance.BorderColor = opt.ActiveColor;
                btn.FlatAppearance.BorderSize = 2;
            }
            else
            {
                btn.BackColor = Theme.BgControl;
                btn.ForeColor = Theme.TextSecondary;
                btn.FlatAppearance.BorderColor = Theme.Border;
                btn.FlatAppearance.BorderSize = 1;
            }
        }
    }
}
