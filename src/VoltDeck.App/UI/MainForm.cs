using System.Drawing;
using VoltDeck.App.Native;
using VoltDeck.App.Services;
using VoltDeck.App.UI.Controls;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App.UI;

internal sealed class MainForm : Form
{
    private const int HotkeyToggleKb = 0x5101;
    private const int HotkeyKbBrightUp = 0x5102;
    private const int HotkeyKbBrightDown = 0x5103;

    private readonly ProfileOrchestrator _orchestrator;
    private readonly IGpuController _gpuController;
    private readonly IDisplayController _displayController;
    private readonly IPowerManager _powerManager;
    private readonly IPlatformPreCheckService _preCheckService;
    private readonly SimulatedHardwareBackend? _simBackend;
    private HardwarePreCheckReport _preCheckReport;

    // Header telemetry
    private readonly Label _powerBadge;
    private readonly Label _gpuBadge;
    private readonly Label _displayBadge;
    private readonly Label _kbBadge;
    private readonly Label _overrideBadge;
    private readonly Label _statusFooter;

    // Navigation
    private readonly Button _tabLiveBtn;
    private readonly Button _tabKeyboardBtn;
    private readonly Button _tabTuningBtn;
    private readonly Button _tabProfilesBtn;
    private readonly Button _tabExtrasBtn;
    private readonly Button _tabLogBtn;
    private readonly Panel _livePage;
    private readonly Panel _keyboardPage;
    private readonly SafeTuningPanel _tuningPage;
    private readonly Panel _profilesPage;
    private readonly Panel _extrasPage;
    private readonly Panel _logPage;

    // Live Control widgets
    private readonly SegmentedButtonGroup<GpuMode> _gpuModeSelector;
    private readonly Label _gpuSafetyLabel;
    private readonly Label _gpuAdaptersLabel;
    private readonly TrackBar _gpuPlSlider;
    private readonly Label _gpuPlLabel;
    private readonly Button _applyGpuPlBtn;

    private readonly SegmentedButtonGroup<int> _refreshRateSelector;
    private readonly TrackBar _brightnessSlider;
    private readonly Label _brightnessLabel;
    private readonly ComboBox _sleepTimeoutCombo;
    private readonly SegmentedButtonGroup<WindowsPowerPlan> _powerPlanSelector;

    // Keyboard RGB page widgets
    private readonly SegmentedButtonGroup<KeyboardBacklightMode> _kbModeSelector;
    private readonly Label _kbDeviceStatusLabel;
    private readonly Panel _kbSelectedSwatch;
    private readonly Label _kbHexLabel;
    private readonly TrackBar _kbBrightSlider;
    private readonly Label _kbBrightLabel;
    private readonly ComboBox _kbTimeoutCombo;
    private readonly CheckBox _kbWatchdogCheck;
    private string _liveKbColorHex = "#38BDF8";

    // Profiles page widgets
    private readonly Button _editAcBtn;
    private readonly Button _editDcBtn;
    private readonly ProfileEditorPanel _acEditor;
    private readonly ProfileEditorPanel _dcEditor;
    private readonly CheckBox _autoSwitchCheck;
    private readonly CheckBox _respectOverrideCheck;
    private readonly CheckBox _lowBatteryGuardCheck;
    private readonly NumericUpDown _lowBatteryNumeric;
    private readonly CheckBox _startWithWindowsCheck;
    private readonly CheckBox _minimizeToTrayCheck;

    // Extras page widgets
    private readonly TextBox _servicesBox;
    private readonly Label _modelSummaryLabel;

    // Log page
    private readonly RichTextBox _logBox;

    private readonly System.Windows.Forms.Timer _telemetryTimer;
    private bool _suppressEvents;
    private bool _allowExit;
    private bool _hotkeysRegistered;

    private static readonly (string Label, int Minutes)[] SleepOptions =
    [
        ("1 min", 1), ("2 min", 2), ("3 min", 3), ("5 min", 5),
        ("10 min", 10), ("15 min", 15), ("30 min", 30), ("Never", 0)
    ];

    private static readonly (string Name, string Hex)[] QuickSwatches =
    [
        ("Aero Cyan", "#38BDF8"),
        ("Pure White", "#FFFFFF"),
        ("Warm White", "#FFE0B2"),
        ("Eco Emerald", "#34D399"),
        ("Perf Coral", "#FB7185"),
        ("Solar Amber", "#FBBF24"),
        ("Electric Indigo", "#818CF8"),
        ("Neon Violet", "#C084FC"),
        ("Crimson", "#EF4444"),
        ("Deep Ocean", "#2563EB")
    ];

    public MainForm(
        ProfileOrchestrator orchestrator,
        IGpuController gpuController,
        IDisplayController displayController,
        IPowerManager powerManager,
        IPlatformPreCheckService preCheckService,
        HardwarePreCheckReport preCheckReport,
        SimulatedHardwareBackend? simBackend = null)
    {
        _orchestrator = orchestrator;
        _gpuController = gpuController;
        _displayController = displayController;
        _powerManager = powerManager;
        _preCheckService = preCheckService;
        _preCheckReport = preCheckReport;
        _simBackend = simBackend;

        var (mfr, model, isAeroX16) = (preCheckReport.Manufacturer, preCheckReport.Model, preCheckReport.IsAeroX16);

        Text = simBackend is null
            ? $"VoltDeck — {(isAeroX16 ? "AERO X16 Edition" : "GPU, Display & Keyboard Control")}"
            : "VoltDeck — AERO X16 Edition [Simulation Mode]";

        Size = new Size(740, 790);
        MinimumSize = new Size(710, 720);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.BgWindow;
        ForeColor = Theme.TextPrimary;
        Font = Theme.FontBody;
        DoubleBuffered = true;

        var initialDisplay = _displayController.GetPrimaryDisplayInfo();

        // === TOP HEADER ===
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = simBackend is null ? 108 : 142,
            BackColor = Theme.BgCard,
            Padding = new Padding(16, 10, 16, 10)
        };

        var titleLbl = new Label
        {
            Text = "VOLTDECK",
            Font = Theme.FontTitle,
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Location = new Point(16, 10)
        };

        var modelChip = new Label
        {
            Text = isAeroX16 ? "AERO X16" : model,
            Font = Theme.FontSmall,
            ForeColor = Theme.AccentCyan,
            BackColor = Color.FromArgb(32, Theme.AccentCyan),
            AutoSize = true,
            Padding = new Padding(6, 2, 6, 2),
            Location = new Point(122, 13)
        };

        var subLbl = new Label
        {
            Text = "GPU, Display Power, Keyboard RGB & AC/Battery Automation",
            Font = Theme.FontSmall,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Location = new Point(214, 15)
        };

        _overrideBadge = new Label
        {
            Text = "MANUAL OVERRIDE",
            Font = Theme.FontSmall,
            ForeColor = Theme.AccentAmber,
            BackColor = Color.FromArgb(40, Theme.AccentAmber),
            AutoSize = true,
            Padding = new Padding(6, 2, 6, 2),
            Location = new Point(575, 13),
            Visible = false
        };

        var telemetryStrip = new FlowLayoutPanel
        {
            Location = new Point(14, 46),
            Size = new Size(695, 48),
            BackColor = Color.Transparent,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true
        };

        _powerBadge = CreateTelemetryBadge("Power: Detecting...", Theme.AccentCyan);
        _gpuBadge = CreateTelemetryBadge("GPU: Detecting...", Theme.AccentEmerald);
        _displayBadge = CreateTelemetryBadge("Display: Detecting...", Theme.TextPrimary);
        _kbBadge = CreateTelemetryBadge("KB: Detecting...", Theme.AccentCyan);

        telemetryStrip.Controls.AddRange([_powerBadge, _gpuBadge, _displayBadge, _kbBadge]);
        header.Controls.AddRange([titleLbl, modelChip, subLbl, _overrideBadge, telemetryStrip]);

        if (simBackend is not null)
        {
            var simStrip = new FlowLayoutPanel
            {
                Location = new Point(14, 100),
                Size = new Size(695, 34),
                BackColor = Color.Transparent
            };
            var simLbl = new Label
            {
                Text = "AERO X16 SIM:",
                ForeColor = Theme.AccentAmber,
                Font = Theme.FontBodyBold,
                AutoSize = true,
                Padding = new Padding(0, 6, 6, 0)
            };
            var btnSimAc = Theme.CreateActionButton("Plug In (AC)", Theme.AccentCyan);
            btnSimAc.Width = 108; btnSimAc.Height = 28;
            btnSimAc.Click += (_, _) => simBackend.SimulatePowerSource(PowerSource.PluggedIn, 92);

            var btnSimDc = Theme.CreateActionButton("Unplug (Battery)", Theme.AccentAmber);
            btnSimDc.Width = 130; btnSimDc.Height = 28;
            btnSimDc.Click += (_, _) => simBackend.SimulatePowerSource(PowerSource.OnBattery, 78);

            var btnSimLow = Theme.CreateActionButton("Low Batt (15%)", Theme.AccentRose);
            btnSimLow.Width = 122; btnSimLow.Height = 28;
            btnSimLow.Click += (_, _) => simBackend.SimulatePowerSource(PowerSource.OnBattery, 15);

            var btnSimIdle = Theme.CreateActionButton("Sim Idle Timeout", Theme.AccentEmerald);
            btnSimIdle.Width = 132; btnSimIdle.Height = 28;
            btnSimIdle.Click += (_, _) =>
            {
                simBackend.SetSimulatedIdle(TimeSpan.FromMinutes(10));
                _orchestrator.KeyboardEngine?.Step(TimeSpan.FromSeconds(1));
                RefreshHardwareState();
            };

            var btnSimWake = Theme.CreateActionButton("Wake Input");
            btnSimWake.Width = 92; btnSimWake.Height = 28;
            btnSimWake.Click += (_, _) =>
            {
                simBackend.SetSimulatedIdle(TimeSpan.Zero);
                _orchestrator.KeyboardEngine?.Step(TimeSpan.FromSeconds(1));
                RefreshHardwareState();
            };

            simStrip.Controls.AddRange([simLbl, btnSimAc, btnSimDc, btnSimLow, btnSimIdle, btnSimWake]);
            header.Controls.Add(simStrip);
        }

        // === NAVIGATION BAR ===
        var navBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = Theme.BgWindow,
            Padding = new Padding(16, 8, 16, 4)
        };

        _tabLiveBtn = CreateNavButton("Live Controls", true);
        _tabKeyboardBtn = CreateNavButton("Keyboard RGB", false);
        _tabTuningBtn = CreateNavButton("Safe Tuning", false);
        _tabProfilesBtn = CreateNavButton("On / Off Profiles", false);
        _tabExtrasBtn = CreateNavButton("AERO X16 Extras", false);
        _tabLogBtn = CreateNavButton("Activity Log", false);

        _tabLiveBtn.Click += (_, _) => ShowPage(0);
        _tabKeyboardBtn.Click += (_, _) => ShowPage(1);
        _tabTuningBtn.Click += (_, _) => ShowPage(2);
        _tabProfilesBtn.Click += (_, _) => ShowPage(3);
        _tabExtrasBtn.Click += (_, _) => { RefreshGigabyteServices(); ShowPage(4); };
        _tabLogBtn.Click += (_, _) => ShowPage(5);

        navBar.Controls.AddRange([_tabLiveBtn, _tabKeyboardBtn, _tabTuningBtn, _tabProfilesBtn, _tabExtrasBtn, _tabLogBtn]);

        // === CONTENT HOST ===
        var contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 4, 16, 8),
            BackColor = Theme.BgWindow
        };

        // --- PAGE 0: LIVE CONTROLS ---
        _livePage = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.BgWindow };

        var gpuCard = new SectionCard("GPU Control & Discrete GPU Power", "Eco mode safely disables the RTX 50-series dGPU (~0 W) while Radeon 860M/890M drives the display")
        {
            Dock = DockStyle.Top,
            Height = 215
        };

        _gpuModeSelector = new SegmentedButtonGroup<GpuMode> { Location = new Point(14, 54) };
        _gpuModeSelector.SetOptions(
        [
            new(GpuMode.Eco, "Eco (dGPU Off)", Theme.AccentEmerald),
            new(GpuMode.Standard, "Standard (Hybrid)", Theme.AccentCyan),
            new(GpuMode.Performance, "Performance", Theme.AccentRose)
        ], buttonWidth: 205);
        _gpuModeSelector.SelectionChanged += async (_, mode) =>
        {
            if (_suppressEvents) return;
            SetFooter($"Switching GPU mode to {mode}...");
            var res = await _orchestrator.ApplyManualGpuModeAsync(mode);
            SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };

        _gpuSafetyLabel = new Label
        {
            Location = new Point(14, 96),
            Size = new Size(650, 20),
            Font = Theme.FontSmall,
            ForeColor = Theme.AccentEmerald
        };

        _gpuAdaptersLabel = new Label
        {
            Location = new Point(14, 118),
            Size = new Size(650, 42),
            Font = Theme.FontMono,
            ForeColor = Theme.TextSecondary
        };

        var plRow = new FlowLayoutPanel
        {
            Location = new Point(14, 166),
            Size = new Size(655, 38),
            BackColor = Color.Transparent,
            WrapContents = false
        };
        var plTitle = new Label
        {
            Text = "RTX TGP Cap (AERO X16 35–85W):",
            ForeColor = Theme.TextSecondary,
            Font = Theme.FontBody,
            AutoSize = true,
            Padding = new Padding(0, 7, 6, 0)
        };
        _gpuPlSlider = new TrackBar
        {
            Minimum = AeroX16Spec.DefaultGpuMinTgpWatts,
            Maximum = AeroX16Spec.DefaultGpuMaxTgpWatts,
            Value = AeroX16Spec.DefaultGpuMaxTgpWatts,
            TickFrequency = 5,
            Width = 190,
            Height = 28,
            BackColor = Theme.BgCard
        };
        _gpuPlLabel = new Label
        {
            Text = "85 W",
            ForeColor = Theme.AccentCyan,
            Font = Theme.FontBodyBold,
            Width = 54,
            Padding = new Padding(4, 7, 4, 0)
        };
        _gpuPlSlider.ValueChanged += (_, _) => _gpuPlLabel.Text = $"{_gpuPlSlider.Value} W";

        _applyGpuPlBtn = Theme.CreateActionButton("Apply TGP", Theme.AccentCyan);
        _applyGpuPlBtn.Width = 100;
        _applyGpuPlBtn.Height = 30;
        _applyGpuPlBtn.Click += async (_, _) =>
        {
            var res = await _orchestrator.ApplyManualGpuPowerLimitAsync(_gpuPlSlider.Value);
            SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };
        plRow.Controls.AddRange([plTitle, _gpuPlSlider, _gpuPlLabel, _applyGpuPlBtn]);
        gpuCard.Controls.AddRange([_gpuModeSelector, _gpuSafetyLabel, _gpuAdaptersLabel, plRow]);

        var displayCard = new SectionCard("Display Power (16\" 1600p 165 Hz Panel)", "Switch refresh rate, adjust backlight brightness, and configure display sleep")
        {
            Dock = DockStyle.Top,
            Height = 205
        };

        var hzLabel = new Label
        {
            Text = "Refresh Rate:",
            Location = new Point(14, 58),
            AutoSize = true,
            ForeColor = Theme.TextSecondary
        };
        _refreshRateSelector = new SegmentedButtonGroup<int> { Location = new Point(112, 52) };
        PopulateRefreshRateButtons(initialDisplay.SupportedRefreshRatesHz);
        _refreshRateSelector.SelectionChanged += async (_, hz) =>
        {
            if (_suppressEvents) return;
            var res = await _orchestrator.ApplyManualRefreshRateAsync(hz);
            SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };

        var brightRow = new FlowLayoutPanel
        {
            Location = new Point(14, 98),
            Size = new Size(650, 38),
            BackColor = Color.Transparent,
            WrapContents = false
        };
        var brightTitle = new Label
        {
            Text = "Brightness:",
            ForeColor = Theme.TextSecondary,
            Width = 96,
            Padding = new Padding(0, 7, 0, 0)
        };
        _brightnessSlider = new TrackBar
        {
            Minimum = 5,
            Maximum = 100,
            Value = initialDisplay.BrightnessPercent ?? 75,
            TickFrequency = 10,
            Width = 350,
            Height = 28,
            BackColor = Theme.BgCard
        };
        _brightnessLabel = new Label
        {
            Text = $"{_brightnessSlider.Value}%",
            ForeColor = Theme.AccentCyan,
            Font = Theme.FontBodyBold,
            AutoSize = true,
            Padding = new Padding(6, 7, 0, 0)
        };
        _brightnessSlider.ValueChanged += (_, _) => _brightnessLabel.Text = $"{_brightnessSlider.Value}%";
        _brightnessSlider.MouseUp += async (_, _) =>
        {
            if (_suppressEvents) return;
            var res = await _orchestrator.ApplyManualBrightnessAsync(_brightnessSlider.Value);
            SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };
        brightRow.Controls.AddRange([brightTitle, _brightnessSlider, _brightnessLabel]);

        var sleepRow = new FlowLayoutPanel
        {
            Location = new Point(14, 146),
            Size = new Size(650, 40),
            BackColor = Color.Transparent,
            WrapContents = false
        };
        var sleepTitle = new Label
        {
            Text = "Screen Sleep:",
            ForeColor = Theme.TextSecondary,
            Width = 96,
            Padding = new Padding(0, 7, 0, 0)
        };
        _sleepTimeoutCombo = Theme.CreateDarkComboBox();
        _sleepTimeoutCombo.Width = 130;
        foreach (var opt in SleepOptions) _sleepTimeoutCombo.Items.Add(opt.Label);
        _sleepTimeoutCombo.SelectedIndex = 4;
        _sleepTimeoutCombo.SelectedIndexChanged += async (_, _) =>
        {
            if (_suppressEvents || _sleepTimeoutCombo.SelectedIndex < 0) return;
            int min = SleepOptions[_sleepTimeoutCombo.SelectedIndex].Minutes;
            var res = await _orchestrator.ApplyManualDisplaySleepAsync(min);
            SetFooter(res.Message, !res.Success);
        };

        var screenOffBtn = Theme.CreateActionButton("Turn Display Off Now", Theme.AccentAmber);
        screenOffBtn.Width = 185;
        screenOffBtn.Height = 30;
        screenOffBtn.Margin = new Padding(20, 0, 0, 0);
        screenOffBtn.Click += (_, _) =>
        {
            var res = _orchestrator.TurnOffDisplayNow();
            SetFooter(res.Message, !res.Success);
        };
        sleepRow.Controls.AddRange([sleepTitle, _sleepTimeoutCombo, screenOffBtn]);

        displayCard.Controls.AddRange([hzLabel, _refreshRateSelector, brightRow, sleepRow]);

        var planCard = new SectionCard("Windows Power Plan", "Paired with Ryzen AI 300 efficiency states for silent 0 dB idle or full load")
        {
            Dock = DockStyle.Top,
            Height = 108
        };
        _powerPlanSelector = new SegmentedButtonGroup<WindowsPowerPlan> { Location = new Point(14, 54) };
        _powerPlanSelector.SetOptions(
        [
            new(WindowsPowerPlan.PowerSaver, "Power Saver", Theme.AccentEmerald),
            new(WindowsPowerPlan.Balanced, "Balanced", Theme.AccentCyan),
            new(WindowsPowerPlan.HighPerformance, "High Performance", Theme.AccentRose)
        ], buttonWidth: 205);
        _powerPlanSelector.SelectionChanged += async (_, plan) =>
        {
            if (_suppressEvents) return;
            var res = await _orchestrator.ApplyManualPowerPlanAsync(plan);
            SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };
        planCard.Controls.Add(_powerPlanSelector);

        _livePage.Controls.Add(planCard);
        _livePage.Controls.Add(CreateSpacer());
        _livePage.Controls.Add(displayCard);
        _livePage.Controls.Add(CreateSpacer());
        _livePage.Controls.Add(gpuCard);

        // --- PAGE 1: KEYBOARD RGB (AERO X16 1-ZONE HID LAMPARRAY) ---
        _keyboardPage = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.BgWindow, Visible = false };

        var kbModeCard = new SectionCard("AERO X16 Keyboard Backlight (HID LampArray 0414:8104)", "Safe standard Usage Page 0x59 driver — never touches firmware-hanging vendor channel 0xFF01")
        {
            Dock = DockStyle.Top,
            Height = 140
        };
        _kbModeSelector = new SegmentedButtonGroup<KeyboardBacklightMode> { Location = new Point(14, 54) };
        _kbModeSelector.SetOptions(
        [
            new(KeyboardBacklightMode.Off, "Off", Theme.TextMuted),
            new(KeyboardBacklightMode.Static, "Static", Theme.AccentCyan),
            new(KeyboardBacklightMode.Breathing, "Breathing", Theme.AccentAmber),
            new(KeyboardBacklightMode.ColorCycle, "Rainbow", Theme.AccentRose),
            new(KeyboardBacklightMode.GpuModeIndicator, "GPU Status", Theme.AccentEmerald)
        ], buttonWidth: 120);
        _kbModeSelector.SelectionChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            ApplyLiveKeyboardFromUi();
        };

        _kbDeviceStatusLabel = new Label
        {
            Location = new Point(14, 100),
            Size = new Size(650, 26),
            Font = Theme.FontMono,
            ForeColor = Theme.TextSecondary
        };
        kbModeCard.Controls.AddRange([_kbModeSelector, _kbDeviceStatusLabel]);

        var kbColorCard = new SectionCard("Color, Brightness & Idle Timeout", "Brightness is scaled across 8-bit RGB channels; idle timeout wakes automatically on keypress")
        {
            Dock = DockStyle.Top,
            Height = 250
        };

        var swatchFlow = new FlowLayoutPanel
        {
            Location = new Point(14, 54),
            Size = new Size(655, 42),
            BackColor = Color.Transparent
        };
        foreach (var (name, hex) in QuickSwatches)
        {
            var rgb = RgbColor.FromHex(hex, RgbColor.AeroCyan);
            var sw = new Button
            {
                Width = 34,
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(rgb.R, rgb.G, rgb.B),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 6, 4)
            };
            sw.FlatAppearance.BorderColor = Theme.Border;
            var capturedHex = hex;
            var tip = new ToolTip();
            tip.SetToolTip(sw, $"{name} ({hex})");
            sw.Click += (_, _) =>
            {
                _liveKbColorHex = capturedHex;
                UpdateLiveSwatchPreview();
                if (_kbModeSelector.SelectedValue == KeyboardBacklightMode.Off)
                    _kbModeSelector.SetSelected(KeyboardBacklightMode.Static, raiseEvent: false);
                ApplyLiveKeyboardFromUi();
            };
            swatchFlow.Controls.Add(sw);
        }

        var customColorBtn = Theme.CreateActionButton("Custom RGB...", Theme.AccentCyan);
        customColorBtn.Width = 115;
        customColorBtn.Height = 30;
        customColorBtn.Click += (_, _) =>
        {
            var cur = RgbColor.FromHex(_liveKbColorHex, RgbColor.AeroCyan);
            using var dlg = new ColorDialog { Color = Color.FromArgb(cur.R, cur.G, cur.B), FullOpen = true };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _liveKbColorHex = new RgbColor(dlg.Color.R, dlg.Color.G, dlg.Color.B).ToHex();
                UpdateLiveSwatchPreview();
                ApplyLiveKeyboardFromUi();
            }
        };

        _kbSelectedSwatch = new Panel
        {
            Width = 28,
            Height = 28,
            BackColor = Theme.AccentCyan,
            Margin = new Padding(8, 1, 4, 0)
        };
        _kbHexLabel = new Label
        {
            Text = "#38BDF8",
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontMono,
            AutoSize = true,
            Padding = new Padding(2, 7, 0, 0)
        };
        swatchFlow.Controls.AddRange([customColorBtn, _kbSelectedSwatch, _kbHexLabel]);

        var kbBrightRow = new FlowLayoutPanel
        {
            Location = new Point(14, 108),
            Size = new Size(650, 38),
            BackColor = Color.Transparent,
            WrapContents = false
        };
        var kbBrightTitle = new Label
        {
            Text = "KB Brightness:",
            ForeColor = Theme.TextSecondary,
            Width = 108,
            Padding = new Padding(0, 7, 0, 0)
        };
        _kbBrightSlider = new TrackBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 80,
            TickFrequency = 10,
            Width = 340,
            Height = 28,
            BackColor = Theme.BgCard
        };
        _kbBrightLabel = new Label
        {
            Text = "80%",
            ForeColor = Theme.AccentCyan,
            Font = Theme.FontBodyBold,
            AutoSize = true,
            Padding = new Padding(6, 7, 0, 0)
        };
        _kbBrightSlider.ValueChanged += (_, _) => _kbBrightLabel.Text = $"{_kbBrightSlider.Value}%";
        _kbBrightSlider.MouseUp += (_, _) =>
        {
            if (!_suppressEvents) ApplyLiveKeyboardFromUi();
        };
        kbBrightRow.Controls.AddRange([kbBrightTitle, _kbBrightSlider, _kbBrightLabel]);

        var kbTimeoutRow = new FlowLayoutPanel
        {
            Location = new Point(14, 156),
            Size = new Size(650, 38),
            BackColor = Color.Transparent,
            WrapContents = false
        };
        var kbTimeoutTitle = new Label
        {
            Text = "Idle Timeout:",
            ForeColor = Theme.TextSecondary,
            Width = 108,
            Padding = new Padding(0, 7, 0, 0)
        };
        _kbTimeoutCombo = Theme.CreateDarkComboBox();
        _kbTimeoutCombo.Width = 135;
        foreach (var preset in ProfileEditorPanel.KeyboardTimeoutPresets)
            _kbTimeoutCombo.Items.Add(preset.Label);
        _kbTimeoutCombo.SelectedIndex = 2;
        _kbTimeoutCombo.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressEvents) ApplyLiveKeyboardFromUi();
        };

        var kbToggleBtn = Theme.CreateActionButton("Toggle On / Off (Ctrl+Alt+K)", Theme.AccentAmber);
        kbToggleBtn.Width = 220;
        kbToggleBtn.Height = 30;
        kbToggleBtn.Margin = new Padding(18, 0, 0, 0);
        kbToggleBtn.Click += (_, _) =>
        {
            var res = _orchestrator.KeyboardEngine?.ToggleOnOff();
            if (res is not null) SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };
        kbTimeoutRow.Controls.AddRange([kbTimeoutTitle, _kbTimeoutCombo, kbToggleBtn]);

        _kbWatchdogCheck = Theme.CreateDarkCheckBox("Restore backlight on sleep wake & run 10s watchdog (prevents EC cold-boot dark keyboard)");
        _kbWatchdogCheck.Location = new Point(16, 206);
        _kbWatchdogCheck.CheckedChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            var updated = _orchestrator.Settings.Clone();
            updated.ReapplyKeyboardOnWakeAndWatchdog = _kbWatchdogCheck.Checked;
            _orchestrator.UpdateSettings(updated);
        };

        kbColorCard.Controls.AddRange([swatchFlow, kbBrightRow, kbTimeoutRow, _kbWatchdogCheck]);

        _keyboardPage.Controls.Add(kbColorCard);
        _keyboardPage.Controls.Add(CreateSpacer());
        _keyboardPage.Controls.Add(kbModeCard);

        // --- PAGE 2: ON / OFF POWER PROFILES ---
        _profilesPage = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.BgWindow, Visible = false };

        var profileCard = new SectionCard("Power State Profiles (Plugged In vs On Battery)", "Configure automatic GPU, display, keyboard color/timeout, and power plan behavior")
        {
            Dock = DockStyle.Top,
            Height = 380
        };

        var switcherBar = new FlowLayoutPanel
        {
            Location = new Point(14, 50),
            Size = new Size(650, 36),
            BackColor = Color.Transparent
        };
        _editAcBtn = Theme.CreateActionButton("On Power (Plugged In / AC)", Theme.AccentCyan);
        _editAcBtn.Width = 230;
        _editDcBtn = Theme.CreateActionButton("Off Power (On Battery / DC)", Theme.AccentEmerald);
        _editDcBtn.Width = 230;
        _editAcBtn.Click += (_, _) => SelectProfileEditor(isAc: true);
        _editDcBtn.Click += (_, _) => SelectProfileEditor(isAc: false);
        switcherBar.Controls.AddRange([_editAcBtn, _editDcBtn]);

        var editorHost = new Panel
        {
            Location = new Point(12, 88),
            Size = new Size(660, 282),
            BackColor = Theme.BgCard
        };
        _acEditor = new ProfileEditorPanel(initialDisplay.SupportedRefreshRatesHz);
        _dcEditor = new ProfileEditorPanel(initialDisplay.SupportedRefreshRatesHz) { Visible = false };
        _acEditor.ApplyNowClicked += async (_, _) =>
        {
            SaveSettingsFromUi(quiet: true);
            var res = await _orchestrator.ApplyProfileAsync(_orchestrator.Settings.PluggedInProfile, PowerSource.PluggedIn, "Manual AC test", clearManualOverride: true);
            SetFooter(res.Succeeded ? "Applied On-Power (AC) profile." : string.Join("; ", res.Errors), !res.Succeeded);
            RefreshHardwareState();
        };
        _dcEditor.ApplyNowClicked += async (_, _) =>
        {
            SaveSettingsFromUi(quiet: true);
            var res = await _orchestrator.ApplyProfileAsync(_orchestrator.Settings.OnBatteryProfile, PowerSource.OnBattery, "Manual Battery test", clearManualOverride: true);
            SetFooter(res.Succeeded ? "Applied Off-Power (Battery) profile." : string.Join("; ", res.Errors), !res.Succeeded);
            RefreshHardwareState();
        };
        editorHost.Controls.AddRange([_acEditor, _dcEditor]);
        profileCard.Controls.AddRange([switcherBar, editorHost]);

        var autoCard = new SectionCard("Automation & Guardrails", "Explicit rules — VoltDeck never silently reverts your choices")
        {
            Dock = DockStyle.Top,
            Height = 200
        };

        _autoSwitchCheck = Theme.CreateDarkCheckBox("Automatically switch profiles when plugging or unplugging power");
        _autoSwitchCheck.Location = new Point(16, 52);

        _respectOverrideCheck = Theme.CreateDarkCheckBox("Respect manual Live Control overrides until next AC/Battery transition");
        _respectOverrideCheck.Location = new Point(16, 78);

        _lowBatteryGuardCheck = Theme.CreateDarkCheckBox("Low Battery Guard: force Eco (dGPU Off) + 60 Hz + KB Off when battery <=");
        _lowBatteryGuardCheck.Location = new Point(16, 106);

        _lowBatteryNumeric = new NumericUpDown
        {
            Minimum = 5,
            Maximum = 50,
            Value = 20,
            Width = 56,
            Location = new Point(485, 103),
            BackColor = Theme.BgControl,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontBody
        };
        var pctLbl = new Label
        {
            Text = "%",
            Location = new Point(545, 106),
            AutoSize = true,
            ForeColor = Theme.TextSecondary
        };

        _startWithWindowsCheck = Theme.CreateDarkCheckBox("Start VoltDeck silently with Windows (elevated Task Scheduler)");
        _startWithWindowsCheck.Location = new Point(16, 132);

        _minimizeToTrayCheck = Theme.CreateDarkCheckBox("Minimize to system tray when closing window");
        _minimizeToTrayCheck.Location = new Point(16, 158);

        var saveBtn = Theme.CreateActionButton("Save Profiles & Settings", Theme.AccentEmerald);
        saveBtn.Width = 200;
        saveBtn.Location = new Point(465, 154);
        saveBtn.Click += (_, _) => SaveSettingsFromUi(quiet: false);

        autoCard.Controls.AddRange([
            _autoSwitchCheck, _respectOverrideCheck, _lowBatteryGuardCheck,
            _lowBatteryNumeric, pctLbl, _startWithWindowsCheck, _minimizeToTrayCheck, saveBtn
        ]);

        _profilesPage.Controls.Add(autoCard);
        _profilesPage.Controls.Add(CreateSpacer());
        _profilesPage.Controls.Add(profileCard);

        // --- PAGE 3: AERO X16 EXTRAS (G-HELPER INSPIRED) ---
        _extrasPage = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.BgWindow, Visible = false };

        var svcCard = new SectionCard("GiMATE / Gigabyte Background Services (G-Helper Style)", "Stop competing Gigabyte services so GiMATE stops eating RAM and fighting over dGPU & keyboard RGB")
        {
            Dock = DockStyle.Top,
            Height = 255
        };

        _servicesBox = new TextBox
        {
            Location = new Point(14, 54),
            Size = new Size(655, 140),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.BgWindow,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontMono,
            BorderStyle = BorderStyle.FixedSingle
        };

        var svcBtnRow = new FlowLayoutPanel
        {
            Location = new Point(14, 204),
            Size = new Size(655, 38),
            BackColor = Color.Transparent
        };
        var stopSvcBtn = Theme.CreateActionButton("Stop & Disable GiMATE Services", Theme.AccentRose);
        stopSvcBtn.Width = 230;
        stopSvcBtn.Click += (_, _) =>
        {
            if (_simBackend is not null)
            {
                SetFooter("[Simulated] Stopped gigabyte powergear, gproc, and AIvisual services.");
                return;
            }
            var res = GigabyteServiceManager.StopAndDisableGigabyteServices();
            _orchestrator.LogExternal("Services", res.Message, !res.Success);
            SetFooter(res.Message, !res.Success);
            RefreshGigabyteServices();
        };

        var startSvcBtn = Theme.CreateActionButton("Re-Enable Services", Theme.AccentEmerald);
        startSvcBtn.Width = 155;
        startSvcBtn.Click += (_, _) =>
        {
            if (_simBackend is not null)
            {
                SetFooter("[Simulated] Restored Gigabyte services to Manual start.");
                return;
            }
            var res = GigabyteServiceManager.ReEnableGigabyteServices();
            _orchestrator.LogExternal("Services", res.Message, !res.Success);
            SetFooter(res.Message, !res.Success);
            RefreshGigabyteServices();
        };

        var refreshSvcBtn = Theme.CreateActionButton("Scan Services");
        refreshSvcBtn.Width = 120;
        refreshSvcBtn.Click += (_, _) => RefreshGigabyteServices();

        svcBtnRow.Controls.AddRange([stopSvcBtn, startSvcBtn, refreshSvcBtn]);
        svcCard.Controls.AddRange([_servicesBox, svcBtnRow]);

        var aeroInfoCard = new SectionCard("AERO X16 Setup, Hotkeys & Credits", "Recommended one-time Windows tweaks and open-source acknowledgments")
        {
            Dock = DockStyle.Top,
            Height = 235
        };

        _modelSummaryLabel = new Label
        {
            Location = new Point(14, 52),
            Size = new Size(655, 92),
            Font = Theme.FontBody,
            ForeColor = Theme.TextSecondary,
            Text =
                $"Detected Machine: {mfr} {model}\n" +
                "• Global Hotkeys: Ctrl+Alt+K (Toggle Keyboard Backlight) | Ctrl+Alt+Up / Down (KB Brightness +/-20%)\n" +
                "• Conflict Tip: Turn OFF Windows Dynamic Lighting so Windows doesn't overwrite VoltDeck's LampArray color.\n" +
                "• AERO X16 Target Envelope: Ryzen AI 300 APU + RTX 5050/5060/5070 (85W max TGP) + 165Hz 1600p IPS + 76 Wh battery."
        };

        var dynLightBtn = Theme.CreateActionButton("Open Windows Dynamic Lighting Settings", Theme.AccentCyan);
        dynLightBtn.Width = 290;
        dynLightBtn.Location = new Point(14, 152);
        dynLightBtn.Click += (_, _) => GigabyteServiceManager.OpenWindowsDynamicLightingSettings();

        var rerunPreCheckBtn = Theme.CreateActionButton("Re-Run Hardware Pre-Check", Theme.AccentEmerald);
        rerunPreCheckBtn.Width = 220;
        rerunPreCheckBtn.Location = new Point(316, 152);
        rerunPreCheckBtn.Click += (_, _) => OpenHardwarePreCheckDialog();

        var gHelperCreditLink = new LinkLabel
        {
            Text = "Inspired by G-Helper by @seerge (github.com/seerge/g-helper)",
            Location = new Point(14, 198),
            AutoSize = true,
            Font = Theme.FontSmall,
            LinkColor = Theme.AccentCyan,
            ActiveLinkColor = Theme.AccentEmerald,
            VisitedLinkColor = Theme.AccentCyan
        };
        gHelperCreditLink.LinkClicked += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/seerge/g-helper")
                {
                    UseShellExecute = true
                });
            }
            catch { }
        };

        aeroInfoCard.Controls.AddRange([_modelSummaryLabel, dynLightBtn, rerunPreCheckBtn, gHelperCreditLink]);

        _extrasPage.Controls.Add(aeroInfoCard);
        _extrasPage.Controls.Add(CreateSpacer());
        _extrasPage.Controls.Add(svcCard);

        // --- PAGE 2: SAFE CPU / GPU TUNING ---
        _tuningPage = new SafeTuningPanel(_orchestrator, _preCheckReport) { Visible = false };
        _tuningPage.OpenPreCheckRequested += (_, _) => OpenHardwarePreCheckDialog();
        _tuningPage.StatusReported += (_, info) =>
        {
            SetFooter(info.Message, info.IsError);
            RefreshHardwareState();
        };

        // --- PAGE 5: ACTIVITY LOG ---
        _logPage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgWindow, Visible = false };
        var logToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 40,
            BackColor = Theme.BgWindow
        };
        _logBox = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.BgCard,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontMono
        };

        var refreshBtn = Theme.CreateActionButton("Refresh Telemetry", Theme.AccentCyan);
        refreshBtn.Width = 145;
        refreshBtn.Click += (_, _) => RefreshHardwareState();
        var clearLogBtn = Theme.CreateActionButton("Clear View");
        clearLogBtn.Width = 105;
        clearLogBtn.Click += (_, _) => _logBox.Clear();
        logToolbar.Controls.AddRange([refreshBtn, clearLogBtn]);

        _logPage.Controls.Add(_logBox);
        _logPage.Controls.Add(logToolbar);

        contentHost.Controls.AddRange([_livePage, _keyboardPage, _tuningPage, _profilesPage, _extrasPage, _logPage]);

        // === STATUS FOOTER ===
        _statusFooter = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 28,
            BackColor = Theme.BgCard,
            ForeColor = Theme.TextSecondary,
            Font = Theme.FontSmall,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(14, 0, 14, 0),
            Text = "Ready."
        };

        Controls.Add(contentHost);
        Controls.Add(navBar);
        Controls.Add(header);
        Controls.Add(_statusFooter);

        _orchestrator.ActionLogged += (_, entry) => RunOnUi(() => AppendLog(entry));
        _orchestrator.StateChanged += (_, _) => RunOnUi(RefreshHardwareState);

        LoadSettingsIntoUi();
        SelectProfileEditor(isAc: true);
        foreach (var entry in _orchestrator.GetLogs())
            AppendLog(entry);

        _telemetryTimer = new System.Windows.Forms.Timer { Interval = 3000 };
        _telemetryTimer.Tick += (_, _) =>
        {
            if (Visible) RefreshHardwareState();
        };
        _telemetryTimer.Start();

        HandleCreated += (_, _) =>
        {
            DwmNative.EnableDarkTitleBar(Handle);
            RegisterGlobalHotkeys();
        };
        Shown += (_, _) => RefreshHardwareState();
        FormClosing += OnMainFormClosing;
    }

    public void AllowExit() => _allowExit = true;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == HidNative.WM_HOTKEY && _orchestrator.KeyboardEngine is not null)
        {
            int id = m.WParam.ToInt32();
            if (id == HotkeyToggleKb)
            {
                var res = _orchestrator.KeyboardEngine.ToggleOnOff();
                SetFooter(res.Message, !res.Success);
                RefreshHardwareState();
            }
            else if (id == HotkeyKbBrightUp)
            {
                var res = _orchestrator.KeyboardEngine.StepBrightness(+20);
                SetFooter(res.Message, !res.Success);
                RefreshHardwareState();
            }
            else if (id == HotkeyKbBrightDown)
            {
                var res = _orchestrator.KeyboardEngine.StepBrightness(-20);
                SetFooter(res.Message, !res.Success);
                RefreshHardwareState();
            }
        }
        base.WndProc(ref m);
    }

    public void RefreshHardwareState()
    {
        _suppressEvents = true;
        try
        {
            var power = _powerManager.GetPowerStatus();
            var adapters = _gpuController.GetAdapters();
            var gpuMode = _gpuController.GetCurrentGpuMode();
            var display = _displayController.GetPrimaryDisplayInfo();

            var powerText = power.PowerSource switch
            {
                PowerSource.PluggedIn => power.HasBattery ? $"AC ({power.BatteryPercent}%)" : "AC Plugged In",
                PowerSource.OnBattery => power.BatteryLifeRemainingMinutes.HasValue
                    ? $"Battery {power.BatteryPercent}% (~{power.BatteryLifeRemainingMinutes / 60}h {power.BatteryLifeRemainingMinutes % 60}m)"
                    : $"Battery {power.BatteryPercent}%",
                _ => "Power: Unknown"
            };
            _powerBadge.Text = powerText;
            _powerBadge.ForeColor = power.PowerSource == PowerSource.OnBattery ? Theme.AccentAmber : Theme.AccentCyan;

            var dgpu = adapters.FirstOrDefault(a => a.Role == GpuRole.Discrete);
            if (dgpu is null)
            {
                _gpuBadge.Text = "GPU: Integrated Only";
                _gpuBadge.ForeColor = Theme.TextSecondary;
            }
            else if (!dgpu.IsEnabled)
            {
                _gpuBadge.Text = "dGPU: OFF (Eco ~0W)";
                _gpuBadge.ForeColor = Theme.AccentEmerald;
            }
            else
            {
                var metrics = new List<string>();
                if (dgpu.TemperatureC.HasValue) metrics.Add($"{dgpu.TemperatureC:0}°C");
                if (dgpu.PowerDrawWatts.HasValue) metrics.Add($"{dgpu.PowerDrawWatts:0.0}W");
                var metricStr = metrics.Count > 0 ? $" ({string.Join("/", metrics)})" : string.Empty;
                _gpuBadge.Text = $"dGPU: ON{metricStr}";
                _gpuBadge.ForeColor = gpuMode == GpuMode.Performance ? Theme.AccentRose : Theme.AccentCyan;
            }

            var brightStr = display.BrightnessPercent.HasValue ? $" | {display.BrightnessPercent}%" : string.Empty;
            _displayBadge.Text = $"{display.CurrentRefreshRateHz} Hz{brightStr}";

            if (_orchestrator.KeyboardEngine is not null)
            {
                var kbStatus = _orchestrator.KeyboardEngine.GetStatus();
                var kbCfg = _orchestrator.KeyboardEngine.GetCurrentSettings();

                if (kbStatus.IsTimedOut)
                {
                    _kbBadge.Text = "KB: Idle Off";
                    _kbBadge.ForeColor = Theme.TextSecondary;
                }
                else if (kbStatus.IsManuallyOff || kbCfg.Mode == KeyboardBacklightMode.Off)
                {
                    _kbBadge.Text = "KB: Off";
                    _kbBadge.ForeColor = Theme.TextMuted;
                }
                else
                {
                    _kbBadge.Text = $"KB: {kbCfg.Mode} ({kbCfg.BrightnessPercent}%)";
                    var c = kbStatus.EffectiveColor;
                    _kbBadge.ForeColor = (c.R + c.G + c.B > 60) ? Color.FromArgb(c.R, c.G, c.B) : Theme.AccentCyan;
                }

                _kbModeSelector.SetSelected(kbCfg.Mode, raiseEvent: false);
                _liveKbColorHex = kbCfg.ColorHex;
                UpdateLiveSwatchPreview();
                _kbBrightSlider.Value = Math.Clamp(kbCfg.BrightnessPercent, 0, 100);
                _kbBrightLabel.Text = $"{_kbBrightSlider.Value}%";
                SelectLiveKbTimeout(kbCfg.IdleTimeoutSeconds);

                var stateTag = kbStatus.IsTimedOut ? "TIMED OUT (waiting for input)" : (kbStatus.IsDeviceConnected ? "CONNECTED" : "NOT DETECTED");
                _kbDeviceStatusLabel.Text = $"Device: {kbStatus.DeviceName} | Status: {stateTag}";
                _kbDeviceStatusLabel.ForeColor = kbStatus.IsDeviceConnected ? Theme.AccentEmerald : Theme.AccentAmber;
            }

            _overrideBadge.Visible = _orchestrator.IsManualOverrideActive;

            _gpuModeSelector.SetSelected(gpuMode, raiseEvent: false);
            var safety = GpuSafetyPolicy.EvaluateDisableDiscreteGpu(adapters);
            _gpuSafetyLabel.Text = safety.CanDisable
                ? $"Safety Check OK: {safety.Reason}"
                : $"Safety Notice: {safety.Reason}";
            _gpuSafetyLabel.ForeColor = safety.CanDisable ? Theme.AccentEmerald : Theme.AccentAmber;

            _gpuAdaptersLabel.Text = adapters.Count == 0
                ? "No display adapters detected."
                : string.Join(Environment.NewLine, adapters.Select(a =>
                    $"[{a.Role,-10}] {(a.IsEnabled ? "ACTIVE  " : "DISABLED")} | {a.Name}" +
                    (a.CurrentPowerLimitWatts.HasValue ? $" ({a.CurrentPowerLimitWatts}W cap)" : string.Empty)));

            bool plSupported = dgpu is { IsEnabled: true, SupportsPowerLimit: true };
            _gpuPlSlider.Enabled = plSupported;
            _applyGpuPlBtn.Enabled = plSupported;
            if (plSupported && dgpu is not null)
            {
                int minW = Math.Max(15, dgpu.MinPowerLimitWatts ?? AeroX16Spec.DefaultGpuMinTgpWatts);
                int maxW = Math.Max(minW + 5, dgpu.MaxPowerLimitWatts ?? AeroX16Spec.DefaultGpuMaxTgpWatts);
                _gpuPlSlider.Minimum = minW;
                _gpuPlSlider.Maximum = maxW;
                int curW = Math.Clamp(dgpu.CurrentPowerLimitWatts ?? maxW, minW, maxW);
                _gpuPlSlider.Value = curW;
                _gpuPlLabel.Text = $"{curW} W";
            }
            else
            {
                _gpuPlLabel.Text = dgpu is { IsEnabled: false } ? "dGPU Off" : "N/A";
            }

            _refreshRateSelector.SetSelected(display.CurrentRefreshRateHz, raiseEvent: false);
            _brightnessSlider.Enabled = display.SupportsBrightnessControl;
            if (display.BrightnessPercent.HasValue)
            {
                _brightnessSlider.Value = Math.Clamp(display.BrightnessPercent.Value, 5, 100);
                _brightnessLabel.Text = $"{_brightnessSlider.Value}%";
            }
            else
            {
                _brightnessLabel.Text = "External";
            }

            int activeSleepMin = power.PowerSource == PowerSource.OnBattery
                ? display.DisplaySleepDcMinutes
                : display.DisplaySleepAcMinutes;
            SelectSleepOption(activeSleepMin);

            _powerPlanSelector.SetSelected(power.ActivePowerPlan, raiseEvent: false);
            Icon = Theme.CreateStatusIcon(gpuMode, power.PowerSource);
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void ApplyLiveKeyboardFromUi()
    {
        var timeoutSec = ProfileEditorPanel.KeyboardTimeoutPresets[
            Math.Clamp(_kbTimeoutCombo.SelectedIndex, 0, ProfileEditorPanel.KeyboardTimeoutPresets.Length - 1)].Seconds;

        var cfg = new KeyboardBacklightSettings
        {
            Mode = _kbModeSelector.SelectedValue,
            ColorHex = _liveKbColorHex,
            BrightnessPercent = _kbBrightSlider.Value,
            IdleTimeoutSeconds = timeoutSec
        };

        var res = _orchestrator.ApplyManualKeyboardSettings(cfg);
        SetFooter(res.Message, !res.Success);
        RefreshHardwareState();
    }

    private void UpdateLiveSwatchPreview()
    {
        var c = RgbColor.FromHex(_liveKbColorHex, RgbColor.AeroCyan);
        _kbSelectedSwatch.BackColor = Color.FromArgb(c.R, c.G, c.B);
        _kbHexLabel.Text = c.ToHex();
    }

    private void SelectLiveKbTimeout(int seconds)
    {
        for (int i = 0; i < ProfileEditorPanel.KeyboardTimeoutPresets.Length; i++)
        {
            if (ProfileEditorPanel.KeyboardTimeoutPresets[i].Seconds == seconds)
            {
                _kbTimeoutCombo.SelectedIndex = i;
                return;
            }
        }
    }

    private void RefreshGigabyteServices()
    {
        if (_simBackend is not null)
        {
            _servicesBox.Text =
                "[Simulation Mode] Example Gigabyte / GiMATE services detected on an AERO X16:\r\n" +
                "  • GigabytePowerGearService   | State: Running  | Start: Auto\r\n" +
                "  • GigabyteGProcService       | State: Running  | Start: Auto\r\n" +
                "  • GiMATE_AudioCapture        | State: Running  | Start: Auto\r\n" +
                "Click 'Stop & Disable GiMATE Services' on a real AERO X16 to halt them cleanly.";
            return;
        }

        var svcs = GigabyteServiceManager.GetGigabyteServices();
        if (svcs.Count == 0)
        {
            _servicesBox.Text = "No Gigabyte / GiMATE background services were found on this system.";
            return;
        }

        _servicesBox.Text = string.Join(Environment.NewLine, svcs.Select(s =>
            $"• {s.ServiceName,-30} | {s.Status,-9} | Start: {s.StartType,-8} | {s.DisplayName}"));
    }

    private void RegisterGlobalHotkeys()
    {
        if (_hotkeysRegistered || !_orchestrator.Settings.EnableGlobalKeyboardHotkeys) return;
        uint mods = HidNative.MOD_CONTROL | HidNative.MOD_ALT | HidNative.MOD_NOREPEAT;
        HidNative.RegisterHotKey(Handle, HotkeyToggleKb, mods, (uint)Keys.K);
        HidNative.RegisterHotKey(Handle, HotkeyKbBrightUp, mods, (uint)Keys.Up);
        HidNative.RegisterHotKey(Handle, HotkeyKbBrightDown, mods, (uint)Keys.Down);
        _hotkeysRegistered = true;
    }

    private void UnregisterGlobalHotkeys()
    {
        if (!_hotkeysRegistered || !IsHandleCreated) return;
        HidNative.UnregisterHotKey(Handle, HotkeyToggleKb);
        HidNative.UnregisterHotKey(Handle, HotkeyKbBrightUp);
        HidNative.UnregisterHotKey(Handle, HotkeyKbBrightDown);
        _hotkeysRegistered = false;
    }

    private void LoadSettingsIntoUi()
    {
        var s = _orchestrator.Settings;
        _acEditor.LoadProfile(s.PluggedInProfile);
        _dcEditor.LoadProfile(s.OnBatteryProfile);

        _autoSwitchCheck.Checked = s.AutoSwitchOnPowerChange;
        _respectOverrideCheck.Checked = s.RespectManualOverrideUntilPowerChange;
        _lowBatteryGuardCheck.Checked = s.EnableLowBatteryGuard;
        _lowBatteryNumeric.Value = Math.Clamp(s.LowBatteryThresholdPercent, 5, 50);
        _startWithWindowsCheck.Checked = s.StartWithWindows;
        _minimizeToTrayCheck.Checked = s.MinimizeToTrayOnClose;
        _kbWatchdogCheck.Checked = s.ReapplyKeyboardOnWakeAndWatchdog;
    }

    private void SaveSettingsFromUi(bool quiet)
    {
        var updated = _orchestrator.Settings.Clone();
        updated.PluggedInProfile = _acEditor.ReadProfile();
        updated.OnBatteryProfile = _dcEditor.ReadProfile();
        updated.AutoSwitchOnPowerChange = _autoSwitchCheck.Checked;
        updated.RespectManualOverrideUntilPowerChange = _respectOverrideCheck.Checked;
        updated.EnableLowBatteryGuard = _lowBatteryGuardCheck.Checked;
        updated.LowBatteryThresholdPercent = (int)_lowBatteryNumeric.Value;
        updated.ReapplyKeyboardOnWakeAndWatchdog = _kbWatchdogCheck.Checked;
        updated.MinimizeToTrayOnClose = _minimizeToTrayCheck.Checked;

        if (updated.StartWithWindows != _startWithWindowsCheck.Checked)
        {
            updated.StartWithWindows = _startWithWindowsCheck.Checked;
            if (_simBackend is null)
            {
                StartupManager.SetStartWithWindows(updated.StartWithWindows, out var msg);
                SetFooter(msg);
            }
        }

        _orchestrator.UpdateSettings(updated);
        if (!quiet)
        {
            SetFooter("Saved On-Power (AC) and Off-Power (Battery) AERO X16 profiles.");
        }
    }

    private void ShowPage(int index)
    {
        _livePage.Visible = index == 0;
        _keyboardPage.Visible = index == 1;
        _tuningPage.Visible = index == 2;
        _profilesPage.Visible = index == 3;
        _extrasPage.Visible = index == 4;
        _logPage.Visible = index == 5;

        StyleNavButton(_tabLiveBtn, index == 0);
        StyleNavButton(_tabKeyboardBtn, index == 1);
        StyleNavButton(_tabTuningBtn, index == 2);
        StyleNavButton(_tabProfilesBtn, index == 3);
        StyleNavButton(_tabExtrasBtn, index == 4);
        StyleNavButton(_tabLogBtn, index == 5);
    }

    private void OpenHardwarePreCheckDialog()
    {
        _preCheckReport = _preCheckService.RunPreCheck();
        using var dlg = new HardwarePreCheckDialog(
            _preCheckService,
            _preCheckReport,
            initiallyUnlocked: _orchestrator.Settings.Tuning.TuningUnlockedByUser);

        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _preCheckReport = dlg.LatestReport;
            var updated = _orchestrator.Settings.Clone();
            updated.HasCompletedHardwarePreCheck = true;
            updated.ConfirmedPlatformModel = $"{_preCheckReport.Manufacturer} {_preCheckReport.Model}";
            updated.ConfirmedCpuName = _preCheckReport.CpuName;

            if (dlg.ApplyRecommendedPresetRequested)
            {
                updated.Tuning = TuningSafetyPolicy.ClampToSafeBounds(
                    CpuGpuTuningSettings.CreateAeroX16SafeCoolAndFastPreset(),
                    _preCheckReport.SafeBounds);
            }
            else
            {
                updated.Tuning.TuningUnlockedByUser = dlg.UnlockTuningRequested;
            }

            _orchestrator.UpdateSettings(updated);
            _tuningPage.UpdateReport(_preCheckReport);
            _tuningPage.LoadTuning(updated.Tuning);
            SetFooter($"Hardware Pre-Check confirmed ({_preCheckReport.CpuName}). Safe tuning {(updated.Tuning.TuningUnlockedByUser ? "UNLOCKED" : "locked")}.");
        }
    }

    private void SelectProfileEditor(bool isAc)
    {
        _acEditor.Visible = isAc;
        _dcEditor.Visible = !isAc;

        _editAcBtn.BackColor = isAc ? Color.FromArgb(40, Theme.AccentCyan) : Theme.BgControl;
        _editAcBtn.FlatAppearance.BorderSize = isAc ? 2 : 1;

        _editDcBtn.BackColor = !isAc ? Color.FromArgb(40, Theme.AccentEmerald) : Theme.BgControl;
        _editDcBtn.FlatAppearance.BorderSize = !isAc ? 2 : 1;
    }

    private void PopulateRefreshRateButtons(IReadOnlyList<int> rates)
    {
        var list = (rates.Count > 0 ? rates : new[] { 60, 165 }).Distinct().OrderBy(r => r).ToList();
        var options = list.Select(r => new SegmentedOption<int>(
            r,
            $"{r} Hz",
            r <= 60 ? Theme.AccentEmerald : Theme.AccentCyan));
        _refreshRateSelector.SetOptions(options, buttonWidth: 96);
    }

    private void SelectSleepOption(int minutes)
    {
        for (int i = 0; i < SleepOptions.Length; i++)
        {
            if (SleepOptions[i].Minutes == minutes) { _sleepTimeoutCombo.SelectedIndex = i; return; }
        }
    }

    private void AppendLog(ActionLogEntry entry)
    {
        var line = $"[{entry.Timestamp:HH:mm:ss}] [{entry.Category,-8}] {entry.Message}{Environment.NewLine}";
        _logBox.SelectionStart = _logBox.TextLength;
        _logBox.SelectionLength = 0;
        _logBox.SelectionColor = entry.IsError ? Theme.AccentRose : Theme.TextPrimary;
        _logBox.AppendText(line);
        _logBox.ScrollToCaret();
    }

    private void SetFooter(string message, bool isError = false)
    {
        _statusFooter.Text = message;
        _statusFooter.ForeColor = isError ? Theme.AccentRose : Theme.TextSecondary;
    }

    private void OnMainFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_allowExit && _orchestrator.Settings.MinimizeToTrayOnClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void RunOnUi(Action action)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(action); } catch { }
        }
        else
        {
            action();
        }
    }

    private static Label CreateTelemetryBadge(string text, Color color) => new()
    {
        Text = text,
        ForeColor = color,
        BackColor = Theme.BgControl,
        Font = Theme.FontBodyBold,
        AutoSize = true,
        Padding = new Padding(9, 5, 9, 5),
        Margin = new Padding(0, 0, 7, 4)
    };

    private static Button CreateNavButton(string text, bool active)
    {
        var btn = new Button
        {
            Text = text,
            Height = 32,
            AutoSize = true,
            Padding = new Padding(10, 0, 10, 0),
            FlatStyle = FlatStyle.Flat,
            Font = Theme.FontBodyBold,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 6, 0)
        };
        StyleNavButton(btn, active);
        return btn;
    }

    private static void StyleNavButton(Button btn, bool active)
    {
        btn.BackColor = active ? Color.FromArgb(35, Theme.AccentCyan) : Theme.BgCard;
        btn.ForeColor = active ? Theme.TextPrimary : Theme.TextSecondary;
        btn.FlatAppearance.BorderColor = active ? Theme.AccentCyan : Theme.Border;
        btn.FlatAppearance.BorderSize = 1;
    }

    private static Panel CreateSpacer() => new() { Dock = DockStyle.Top, Height = 10, BackColor = Color.Transparent };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UnregisterGlobalHotkeys();
            _telemetryTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
