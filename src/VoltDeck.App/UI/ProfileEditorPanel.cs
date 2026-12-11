using System.Drawing;
using VoltDeck.Core.Models;

namespace VoltDeck.App.UI;

/// <summary>
/// Spacious, DPI-safe editor panel for configuring On-Power (AC) or Off-Power (Battery) profiles,
/// cleanly grouped into Graphics, Display, Keyboard, and System Power sections.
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

    private readonly CheckBox _applyKbCheck;
    private readonly ComboBox _kbModeCombo;
    private readonly Button _kbColorBtn;
    private readonly NumericUpDown _kbBrightnessNum;
    private readonly ComboBox _kbTimeoutCombo;
    private string _kbColorHex = "#38BDF8";

    private readonly CheckBox _applyPlanCheck;
    private readonly ComboBox _planCombo;

    private readonly CheckBox _applyFanModeCheck;
    private readonly ComboBox _fanModeCombo;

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
        BackColor = Color.Transparent;
        Dock = DockStyle.Top;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(0, 4, 0, 4);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Color.Transparent
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 235));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // --- GRAPHICS ---
        AddSectionHeader(grid, "GRAPHICS");

        _gpuModeCombo = Theme.CreateDarkComboBox(295);
        _gpuModeCombo.Items.AddRange(
        [
            "Eco  (Disable Discrete GPU)",
            "Standard  (Hybrid / Optimus)",
            "Performance  (dGPU Priority)"
        ]);
        _gpuModeCombo.SelectedIndexChanged += (_, _) => UpdateEnabledStates();
        AddRow(grid, "Discrete GPU Mode", _gpuModeCombo);

        _applyGpuPlCheck = Theme.CreateDarkCheckBox("Cap NVIDIA GPU TGP");
        _applyGpuPlCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _gpuPlNumeric = new NumericUpDown
        {
            Minimum = 25,
            Maximum = 175,
            Value = AeroX16Spec.DefaultGpuMaxTgpWatts,
            Width = 80,
            BackColor = Theme.BgControl,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontBody
        };
        AddRowControl(grid, _applyGpuPlCheck, WrapInline(_gpuPlNumeric, CreateUnitLabel("Watts  (AERO X16 range: 35–85 W)")));

        // --- DISPLAY ---
        AddSectionHeader(grid, "DISPLAY POWER");

        _applyHzCheck = Theme.CreateDarkCheckBox("Switch Refresh Rate");
        _applyHzCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _useMaxHzCheck = Theme.CreateDarkCheckBox("Use Native Max (165 Hz)");
        _useMaxHzCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _hzCombo = Theme.CreateDarkComboBox(105);
        var rates = supportedRates.Count > 0 ? supportedRates : new[] { 60, 165 };
        foreach (var r in rates.Distinct().OrderBy(x => x))
            _hzCombo.Items.Add($"{r} Hz");
        if (_hzCombo.Items.Count > 0) _hzCombo.SelectedIndex = 0;
        AddRowControl(grid, _applyHzCheck, WrapInline(_hzCombo, _useMaxHzCheck));

        _applyBrightnessCheck = Theme.CreateDarkCheckBox("Adjust Screen Brightness");
        _applyBrightnessCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _brightnessSlider = new TrackBar
        {
            Minimum = 5,
            Maximum = 100,
            Value = 75,
            TickFrequency = 10,
            Width = 220,
            Height = 30,
            BackColor = Theme.BgCard
        };
        _brightnessValueLabel = new Label
        {
            Text = "75%",
            ForeColor = Theme.AccentCyan,
            Font = Theme.FontBodyBold,
            AutoSize = true,
            Padding = new Padding(8, 6, 0, 0)
        };
        _brightnessSlider.ValueChanged += (_, _) => _brightnessValueLabel.Text = $"{_brightnessSlider.Value}%";
        AddRowControl(grid, _applyBrightnessCheck, WrapInline(_brightnessSlider, _brightnessValueLabel));

        _applySleepCheck = Theme.CreateDarkCheckBox("Display Sleep Timeout");
        _applySleepCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _sleepCombo = Theme.CreateDarkComboBox(160);
        foreach (var p in SleepPresets) _sleepCombo.Items.Add(p.Label);
        _sleepCombo.SelectedIndex = 3;
        AddRowControl(grid, _applySleepCheck, _sleepCombo);

        // --- KEYBOARD ---
        AddSectionHeader(grid, "KEYBOARD BACKLIGHT");

        _applyKbCheck = Theme.CreateDarkCheckBox("Apply Keyboard RGB");
        _applyKbCheck.CheckedChanged += (_, _) => UpdateEnabledStates();

        _kbModeCombo = Theme.CreateDarkComboBox(135);
        _kbModeCombo.Items.AddRange(["Off", "Static", "Breathing", "Rainbow", "GPU Status"]);
        _kbModeCombo.SelectedIndex = 1;
        _kbModeCombo.SelectedIndexChanged += (_, _) => UpdateEnabledStates();

        _kbColorBtn = new Button
        {
            Text = "",
            Width = 36,
            Height = 28,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            BackColor = Theme.AccentCyan,
            Margin = new Padding(8, 0, 8, 0)
        };
        _kbColorBtn.FlatAppearance.BorderColor = Theme.Border;
        _kbColorBtn.Click += (_, _) => PickKeyboardColor();

        _kbBrightnessNum = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 100,
            Value = 80,
            Increment = 10,
            Width = 64,
            BackColor = Theme.BgControl,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontBody
        };
        AddRowControl(grid, _applyKbCheck, WrapInline(_kbModeCombo, _kbColorBtn, _kbBrightnessNum, CreateUnitLabel("% brightness")));

        _kbTimeoutCombo = Theme.CreateDarkComboBox(135);
        foreach (var t in KeyboardTimeoutPresets) _kbTimeoutCombo.Items.Add(t.Label);
        _kbTimeoutCombo.SelectedIndex = 2;
        AddRow(grid, "Keyboard Idle Timeout", _kbTimeoutCombo);

        // --- SYSTEM POWER & COOLING ---
        AddSectionHeader(grid, "WINDOWS POWER & COOLING");

        _applyPlanCheck = Theme.CreateDarkCheckBox("Windows Power Plan");
        _applyPlanCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _planCombo = Theme.CreateDarkComboBox(200);
        _planCombo.Items.AddRange(["Power Saver", "Balanced", "High Performance"]);
        _planCombo.SelectedIndex = 1;
        AddRowControl(grid, _applyPlanCheck, _planCombo);

        _applyFanModeCheck = Theme.CreateDarkCheckBox("Cooling / Fan Mode");
        _applyFanModeCheck.CheckedChanged += (_, _) => UpdateEnabledStates();
        _fanModeCombo = Theme.CreateDarkComboBox(200);
        _fanModeCombo.Items.AddRange(["Auto (BIOS)", "Silent", "Balanced", "Turbo (100%)", "Custom Curve"]);
        _fanModeCombo.SelectedIndex = 0;
        AddRowControl(grid, _applyFanModeCheck, _fanModeCombo);

        // Apply now action
        _applyNowButton = Theme.CreateActionButton("Test & Apply This Profile Now", Theme.AccentCyan, height: 38);
        _applyNowButton.Margin = new Padding(0, 14, 0, 4);
        _applyNowButton.Click += (_, _) => ApplyNowClicked?.Invoke(this, EventArgs.Empty);

        int btnRow = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(_applyNowButton, 1, btnRow);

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

        _applyFanModeCheck.Checked = profile.ApplyFanMode;
        _fanModeCombo.SelectedIndex = Math.Clamp((int)profile.FanMode, 0, 4);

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
            PowerPlan = (WindowsPowerPlan)Math.Clamp(_planCombo.SelectedIndex, 0, 2),
            ApplyFanMode = _applyFanModeCheck.Checked,
            FanMode = (FanControlMode)Math.Clamp(_fanModeCombo.SelectedIndex, 0, 4)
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
        _fanModeCombo.Enabled = _applyFanModeCheck.Checked;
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

    private static void AddSectionHeader(TableLayoutPanel grid, string heading)
    {
        var lbl = new Label
        {
            Text = heading,
            ForeColor = Theme.TextMuted,
            Font = Theme.FontSmall,
            AutoSize = true,
            Margin = new Padding(0, grid.RowCount == 0 ? 4 : 14, 0, 4)
        };
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(lbl, 0, row);
        grid.SetColumnSpan(lbl, 2);
    }

    private static void AddRow(TableLayoutPanel grid, string labelText, Control rightControl)
    {
        var lbl = new Label
        {
            Text = labelText,
            ForeColor = Theme.TextSecondary,
            Font = Theme.FontBodyBold,
            AutoSize = true,
            Anchor = AnchorStyles.Left
        };
        AddRowControl(grid, lbl, rightControl);
    }

    private static void AddRowControl(TableLayoutPanel grid, Control left, Control right)
    {
        left.Margin = new Padding(0, 8, 12, 8);
        right.Margin = new Padding(0, 5, 0, 8);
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
            WrapContents = true,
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
        Padding = new Padding(6, 6, 4, 0)
    };
}
