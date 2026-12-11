using System.Drawing;
using VoltDeck.Core.Models;

namespace VoltDeck.App.UI;

/// <summary>
/// Editor panel for configuring either the Plugged In (AC) or On Battery (DC) hardware profile,
/// including GPU mode, NVIDIA TGP cap (calibrated for AERO X16 85W), display power, and keyboard backlight color/timeout.
/// </summary>
internal sealed class ProfileEditorPanel : Panel
{
    private readonly ComboBox _gpuModeCombo;
    private readonly CheckBox _applyGpuPlCheck;
    private readonly NumericUpDown _gpuPlNumeric;

    private readonly CheckBox _applyHzCheck;
    private readonly CheckBox _useMaxHzCheck;
    private readonly ComboBox _hzCombo;

    private readonly CheckBox _applyBrightnessCheck;
    private readonly TrackBar _brightnessSlider;
    private readonly Label _brightnessValueLabel;

    private readonly CheckBox _applySleepCheck;
    private readonly ComboBox _sleepCombo;

    // Keyboard backlight per-profile controls
    private readonly CheckBox _applyKbCheck;
    private readonly ComboBox _kbModeCombo;
    private readonly Button _kbColorBtn;
    private readonly NumericUpDown _kbBrightnessNum;
    private readonly ComboBox _kbTimeoutCombo;
    private string _kbColorHex = "#38BDF8";

    private readonly CheckBox _applyPlanCheck;
    private readonly ComboBox _planCombo;

    private readonly Button _applyNowButton;

    private static readonly (string Label, int Minutes)[] SleepPresets =
    [
        ("1 minute", 1),
        ("2 minutes", 2),
        ("3 minutes", 3),
        ("5 minutes", 5),
        ("10 minutes", 10),
        ("15 minutes", 15),
        ("30 minutes", 30),
        ("Never", 0)
    ];

    public static readonly (string Label, int Seconds)[] KeyboardTimeoutPresets =
    [
        ("Never", 0),
        ("15 sec", 15),
        ("30 sec", 30),
        ("1 min", 60),
        ("2 min", 120),
        ("5 min", 300),
        ("10 min", 600),
        ("15 min", 900)
    ];

    private string _profileName = "Profile";

    public event EventHandler? ApplyNowClicked;

    public ProfileEditorPanel(IReadOnlyList<int> supportedRates)
    {
        BackColor = Theme.BgCard;
        Dock = DockStyle.Fill;
        AutoScroll = true;
        Padding = new Padding(10);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = Color.Transparent
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // 1. GPU Mode
        _gpuModeCombo = Theme.CreateDarkComboBox();
        _gpuModeCombo.Width = 285;
        _gpuModeCombo.Items.AddRange(
        [
            "Eco (Disable Discrete GPU)",
            "Standard (Hybrid / Optimus)",
            "Performance (dGPU Priority)"
        ]);
        _gpuModeCombo.SelectedIndexChanged += (_, _) => UpdateEnabledStates();
        AddRow(grid, "Discrete GPU Mode", _gpuModeCombo);

        // 2. Optional NVIDIA Power Limit (AERO X16 85W max TGP)
        _applyGpuPlCheck = Theme.CreateDarkCheckBox("Cap NVIDIA GPU TGP (W)");
        _applyGpuPlCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _gpuPlNumeric = new NumericUpDown
        {
            Minimum = 25,
            Maximum = 175,
            Value = AeroX16Spec.DefaultGpuMaxTgpWatts,
            Width = 76,
            BackColor = Theme.BgControl,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontBody
        };
        AddRowControl(grid, _applyGpuPlCheck, WrapInline(_gpuPlNumeric, CreateUnitLabel("W (AERO X16 range: 35–85 W)")));

        // 3. Display Refresh Rate
        _applyHzCheck = Theme.CreateDarkCheckBox("Switch Refresh Rate");
        _applyHzCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _useMaxHzCheck = Theme.CreateDarkCheckBox("Use Native Max (165 Hz)");
        _useMaxHzCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _hzCombo = Theme.CreateDarkComboBox();
        _hzCombo.Width = 92;
        var rates = supportedRates.Count > 0 ? supportedRates : new[] { 60, 165 };
        foreach (var r in rates.Distinct().OrderBy(x => x))
            _hzCombo.Items.Add($"{r} Hz");
        if (_hzCombo.Items.Count > 0) _hzCombo.SelectedIndex = 0;
        AddRowControl(grid, _applyHzCheck, WrapInline(_hzCombo, _useMaxHzCheck));

        // 4. Display Brightness
        _applyBrightnessCheck = Theme.CreateDarkCheckBox("Adjust Screen Brightness");
        _applyBrightnessCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _brightnessSlider = new TrackBar
        {
            Minimum = 5,
            Maximum = 100,
            Value = 75,
            TickFrequency = 10,
            Width = 190,
            Height = 26,
            BackColor = Theme.BgCard
        };
        _brightnessValueLabel = new Label
        {
            Text = "75%",
            ForeColor = Theme.AccentCyan,
            Font = Theme.FontBodyBold,
            AutoSize = true,
            Padding = new Padding(4, 5, 0, 0)
        };
        _brightnessSlider.ValueChanged += (_, _) => _brightnessValueLabel.Text = $"{_brightnessSlider.Value}%";
        AddRowControl(grid, _applyBrightnessCheck, WrapInline(_brightnessSlider, _brightnessValueLabel));

        // 5. Display Sleep Timeout
        _applySleepCheck = Theme.CreateDarkCheckBox("Display Sleep Timeout");
        _applySleepCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _sleepCombo = Theme.CreateDarkComboBox();
        _sleepCombo.Width = 140;
        foreach (var p in SleepPresets) _sleepCombo.Items.Add(p.Label);
        _sleepCombo.SelectedIndex = 3;
        AddRowControl(grid, _applySleepCheck, _sleepCombo);

        // 6. Keyboard Backlight Color, Brightness & Idle Timeout
        _applyKbCheck = Theme.CreateDarkCheckBox("Keyboard Backlight & Timeout");
        _applyKbCheck.CheckedChanged += (_, _) => UpdateEnabledStates();

        _kbModeCombo = Theme.CreateDarkComboBox();
        _kbModeCombo.Width = 112;
        _kbModeCombo.Items.AddRange(["Off", "Static", "Breathing", "Rainbow", "GPU Status"]);
        _kbModeCombo.SelectedIndex = 1;
        _kbModeCombo.SelectedIndexChanged += (_, _) => UpdateEnabledStates();

        _kbColorBtn = new Button
        {
            Text = "",
            Width = 32,
            Height = 25,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            BackColor = Theme.AccentCyan
        };
        _kbColorBtn.FlatAppearance.BorderColor = Theme.Border;
        _kbColorBtn.Click += (_, _) => PickKeyboardColor();

        _kbBrightnessNum = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 100,
            Value = 80,
            Increment = 10,
            Width = 56,
            BackColor = Theme.BgControl,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontBody
        };

        _kbTimeoutCombo = Theme.CreateDarkComboBox();
        _kbTimeoutCombo.Width = 86;
        foreach (var t in KeyboardTimeoutPresets) _kbTimeoutCombo.Items.Add(t.Label);
        _kbTimeoutCombo.SelectedIndex = 2;

        AddRowControl(grid, _applyKbCheck, WrapInline(
            _kbModeCombo,
            _kbColorBtn,
            _kbBrightnessNum,
            CreateUnitLabel("% | Idle:"),
            _kbTimeoutCombo));

        // 7. Windows Power Plan
        _applyPlanCheck = Theme.CreateDarkCheckBox("Windows Power Plan");
        _applyPlanCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _planCombo = Theme.CreateDarkComboBox();
        _planCombo.Width = 175;
        _planCombo.Items.AddRange(["Power Saver", "Balanced", "High Performance"]);
        _planCombo.SelectedIndex = 1;
        AddRowControl(grid, _applyPlanCheck, _planCombo);

        // Apply now action
        _applyNowButton = Theme.CreateActionButton("Test & Apply This Profile Now", Theme.AccentCyan);
        _applyNowButton.Width = 230;
        _applyNowButton.Margin = new Padding(0, 8, 0, 4);
        _applyNowButton.Click += (_, _) => ApplyNowClicked?.Invoke(this, EventArgs.Empty);

        grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(_applyNowButton, 1, grid.RowCount - 1);

        Controls.Add(grid);
    }

    public void LoadProfile(PowerProfile profile)
    {
        _profileName = profile.Name;
        _gpuModeCombo.SelectedIndex = (int)profile.GpuMode;
        _applyGpuPlCheck.Checked = profile.ApplyGpuPowerLimit;
        _gpuPlNumeric.Value = Math.Clamp(profile.GpuPowerLimitWatts, (int)_gpuPlNumeric.Minimum, (int)_gpuPlNumeric.Maximum);

        _applyHzCheck.Checked = profile.ApplyRefreshRate;
        _useMaxHzCheck.Checked = profile.UseMaxRefreshRate;
        SelectRefreshRate(profile.RefreshRateHz);

        _applyBrightnessCheck.Checked = profile.ApplyBrightness;
        _brightnessSlider.Value = Math.Clamp(profile.BrightnessPercent, 5, 100);
        _brightnessValueLabel.Text = $"{_brightnessSlider.Value}%";

        _applySleepCheck.Checked = profile.ApplyDisplaySleep;
        SelectSleepMinutes(profile.DisplaySleepMinutes);

        _applyKbCheck.Checked = profile.ApplyKeyboardBacklight;
        var kb = profile.Keyboard ?? new KeyboardBacklightSettings();
        _kbModeCombo.SelectedIndex = Math.Clamp((int)kb.Mode, 0, 4);
        _kbColorHex = kb.ColorHex;
        UpdateColorButtonSwatch();
        _kbBrightnessNum.Value = Math.Clamp(kb.BrightnessPercent, 0, 100);
        SelectKeyboardTimeout(kb.IdleTimeoutSeconds);

        _applyPlanCheck.Checked = profile.ApplyPowerPlan;
        _planCombo.SelectedIndex = (int)profile.PowerPlan;

        UpdateEnabledStates();
    }

    public PowerProfile ReadProfile()
    {
        return new PowerProfile
        {
            Name = _profileName,
            GpuMode = (GpuMode)Math.Clamp(_gpuModeCombo.SelectedIndex, 0, 2),
            ApplyGpuPowerLimit = _applyGpuPlCheck.Checked,
            GpuPowerLimitWatts = (int)_gpuPlNumeric.Value,
            ApplyRefreshRate = _applyHzCheck.Checked,
            UseMaxRefreshRate = _useMaxHzCheck.Checked,
            RefreshRateHz = ParseSelectedRefreshRate(),
            ApplyBrightness = _applyBrightnessCheck.Checked,
            BrightnessPercent = _brightnessSlider.Value,
            ApplyDisplaySleep = _applySleepCheck.Checked,
            DisplaySleepMinutes = SleepPresets[Math.Clamp(_sleepCombo.SelectedIndex, 0, SleepPresets.Length - 1)].Minutes,
            ApplyKeyboardBacklight = _applyKbCheck.Checked,
            Keyboard = new KeyboardBacklightSettings
            {
                Mode = (KeyboardBacklightMode)Math.Clamp(_kbModeCombo.SelectedIndex, 0, 4),
                ColorHex = _kbColorHex,
                BrightnessPercent = (int)_kbBrightnessNum.Value,
                IdleTimeoutSeconds = KeyboardTimeoutPresets[Math.Clamp(_kbTimeoutCombo.SelectedIndex, 0, KeyboardTimeoutPresets.Length - 1)].Seconds
            },
            ApplyPowerPlan = _applyPlanCheck.Checked,
            PowerPlan = (WindowsPowerPlan)Math.Clamp(_planCombo.SelectedIndex, 0, 2)
        };
    }

    private void PickKeyboardColor()
    {
        var cur = RgbColor.FromHex(_kbColorHex, RgbColor.AeroCyan);
        using var dlg = new ColorDialog
        {
            Color = Color.FromArgb(cur.R, cur.G, cur.B),
            FullOpen = true
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _kbColorHex = new RgbColor(dlg.Color.R, dlg.Color.G, dlg.Color.B).ToHex();
            UpdateColorButtonSwatch();
        }
    }

    private void UpdateColorButtonSwatch()
    {
        var c = RgbColor.FromHex(_kbColorHex, RgbColor.AeroCyan);
        _kbColorBtn.BackColor = Color.FromArgb(c.R, c.G, c.B);
    }

    private void UpdateEnabledStates()
    {
        bool dgpuActive = _gpuModeCombo.SelectedIndex != (int)GpuMode.Eco;
        _applyGpuPlCheck.Enabled = dgpuActive;
        _gpuPlNumeric.Enabled = dgpuActive && _applyGpuPlCheck.Checked;

        _useMaxHzCheck.Enabled = _applyHzCheck.Checked;
        _hzCombo.Enabled = _applyHzCheck.Checked && !_useMaxHzCheck.Checked;

        _brightnessSlider.Enabled = _applyBrightnessCheck.Checked;
        _sleepCombo.Enabled = _applySleepCheck.Checked;

        bool kbEnabled = _applyKbCheck.Checked;
        bool kbNotOff = kbEnabled && _kbModeCombo.SelectedIndex != (int)KeyboardBacklightMode.Off;
        _kbModeCombo.Enabled = kbEnabled;
        _kbColorBtn.Enabled = kbNotOff && _kbModeCombo.SelectedIndex is (int)KeyboardBacklightMode.Static or (int)KeyboardBacklightMode.Breathing;
        _kbBrightnessNum.Enabled = kbNotOff;
        _kbTimeoutCombo.Enabled = kbNotOff;

        _planCombo.Enabled = _applyPlanCheck.Checked;
    }

    private void SelectRefreshRate(int hz)
    {
        var label = $"{hz} Hz";
        int idx = _hzCombo.Items.IndexOf(label);
        if (idx >= 0) { _hzCombo.SelectedIndex = idx; return; }
        if (_hzCombo.Items.Count > 0) _hzCombo.SelectedIndex = 0;
    }

    private int ParseSelectedRefreshRate()
    {
        var text = _hzCombo.SelectedItem?.ToString() ?? "60 Hz";
        var digits = text.Replace("Hz", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        return int.TryParse(digits, out var hz) ? hz : 60;
    }

    private void SelectSleepMinutes(int minutes)
    {
        for (int i = 0; i < SleepPresets.Length; i++)
        {
            if (SleepPresets[i].Minutes == minutes) { _sleepCombo.SelectedIndex = i; return; }
        }
        _sleepCombo.SelectedIndex = 3;
    }

    private void SelectKeyboardTimeout(int seconds)
    {
        for (int i = 0; i < KeyboardTimeoutPresets.Length; i++)
        {
            if (KeyboardTimeoutPresets[i].Seconds == seconds) { _kbTimeoutCombo.SelectedIndex = i; return; }
        }
        _kbTimeoutCombo.SelectedIndex = 0;
    }

    private static void AddRow(TableLayoutPanel grid, string labelText, Control rightControl)
    {
        var lbl = new Label
        {
            Text = labelText,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontBodyBold,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 8, 6)
        };
        AddRowControl(grid, lbl, rightControl);
    }

    private static void AddRowControl(TableLayoutPanel grid, Control left, Control right)
    {
        left.Margin = new Padding(0, 5, 8, 5);
        right.Margin = new Padding(0, 4, 0, 4);
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(left, 0, row);
        grid.Controls.Add(right, 1, row);
    }

    private static FlowLayoutPanel WrapInline(params Control[] controls)
    {
        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        foreach (var c in controls) flow.Controls.Add(c);
        return flow;
    }

    private static Label CreateUnitLabel(string text) => new()
    {
        Text = text,
        ForeColor = Theme.TextSecondary,
        Font = Theme.FontSmall,
        AutoSize = true,
        Padding = new Padding(4, 5, 4, 0)
    };
}
