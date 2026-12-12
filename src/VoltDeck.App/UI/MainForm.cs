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

    // Sidebar status summary
    private readonly Label _sidePowerLabel;
    private readonly Label _sideGpuLabel;
    private readonly Label _sideTempLabel;
    private readonly Label _sideFanLabel;
    private readonly Label _sideDisplayLabel;
    private readonly Label _sideKbLabel;
    private readonly Label _overrideBadge;
    private readonly Label _statusFooter;

    // Left sidebar navigation buttons & content pages
    private readonly Button[] _navButtons;
    private readonly Control[] _pages;

    // Page 0: Overview
    private readonly OverviewPanel _overviewPage;

    // Page 1: GPU Control
    private readonly SegmentedButtonGroup<GpuMode> _gpuModeSelector;
    private readonly Label _gpuSafetyLabel;
    private readonly Label _gpuAdaptersLabel;
    private readonly TrackBar _gpuPlSlider;
    private readonly Label _gpuPlLabel;
    private readonly Button _applyGpuPlBtn;

    // Page 1: Fans & Temps
    private readonly FansAndThermalPanel _fansPage;

    // Page 2: Display & Power
    private readonly SegmentedButtonGroup<int> _refreshRateSelector;
    private readonly TrackBar _brightnessSlider;
    private readonly Label _brightnessLabel;
    private readonly ComboBox _sleepTimeoutCombo;
    private readonly SegmentedButtonGroup<WindowsPowerPlan> _powerPlanSelector;

    // Page 3: Keyboard RGB
    private readonly SegmentedButtonGroup<KeyboardBacklightMode> _kbModeSelector;
    private readonly Label _kbDeviceStatusLabel;
    private readonly Panel _kbSelectedSwatch;
    private readonly Label _kbHexLabel;
    private readonly TrackBar _kbBrightSlider;
    private readonly Label _kbBrightLabel;
    private readonly ComboBox _kbTimeoutCombo;
    private readonly CheckBox _kbWatchdogCheck;
    private string _liveKbColorHex = "#38BDF8";

    // Page 4: On / Off Profiles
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

    // Page 5: Safe Tuning
    private readonly SafeTuningPanel _tuningPage;

    // Page 6: AERO X16 Tools
    private readonly TextBox _servicesBox;

    // Page 7: Activity Log
    private readonly RichTextBox _logBox;

    private readonly System.Windows.Forms.Timer _telemetryTimer;
    private Icon? _ownedFormIcon;
    private (GpuMode Mode, PowerSource Power)? _lastIconState;
    private bool _suppressEvents;
    private bool _allowExit;
    private bool _hotkeysRegistered;

    private static readonly (string Label, int Minutes)[] SleepOptions =
    [
        ("1 minute", 1), ("2 minutes", 2), ("3 minutes", 3), ("5 minutes", 5),
        ("10 minutes", 10), ("15 minutes", 15), ("30 minutes", 30), ("Never", 0)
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

        AutoScaleMode = AutoScaleMode.Dpi;
        Text = simBackend is null
            ? $"VoltDeck — {(isAeroX16 ? "AERO X16 Edition" : "GPU & Display Power Control")}"
            : "VoltDeck — AERO X16 Edition [Simulation Mode]";

        Size = new Size(980, 740);
        MinimumSize = new Size(860, 620);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.BgWindow;
        ForeColor = Theme.TextPrimary;
        Font = Theme.FontBody;
        DoubleBuffered = true;

        var initialDisplay = _displayController.GetPrimaryDisplayInfo();

        // === BOTTOM STATUS BAR ===
        _statusFooter = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 32,
            BackColor = Theme.BgSidebar,
            ForeColor = Theme.TextSecondary,
            Font = Theme.FontSmall,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(18, 0, 18, 0),
            Text = "Ready."
        };

        // === LEFT SIDEBAR NAVIGATION ===
        var sidebar = new Panel
        {
            Dock = DockStyle.Left,
            Width = 232,
            AutoScroll = true,
            BackColor = Theme.BgSidebar,
            Padding = new Padding(16, 16, 16, 14)
        };

        var sidebarStack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            BackColor = Color.Transparent
        };
        sidebarStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // Brand header
        var brandPanel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 0, 0, 14)
        };
        var brandTitle = new Label
        {
            Text = "VOLTDECK",
            Font = Theme.FontAppBrand,
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Dock = DockStyle.Top
        };
        var brandSub = new Label
        {
            Text = isAeroX16 ? "GIGABYTE AERO X16" : model,
            Font = Theme.FontSmall,
            ForeColor = Theme.AccentCyan,
            AutoSize = true,
            Dock = DockStyle.Top,
            Padding = new Padding(0, 2, 0, 0)
        };
        brandPanel.Controls.Add(brandSub);
        brandPanel.Controls.Add(brandTitle);

        // Compact live status card inside sidebar
        var statusSummaryCard = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.BgCard,
            Padding = new Padding(12, 10, 12, 10),
            Margin = new Padding(0, 0, 0, 16)
        };
        var statusLines = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = Color.Transparent
        };
        statusLines.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _sidePowerLabel = CreateSideStatusLabel("Power: Detecting...", Theme.AccentCyan);
        _sideGpuLabel = CreateSideStatusLabel("GPU: Detecting...", Theme.AccentEmerald);
        _sideTempLabel = CreateSideStatusLabel("Temps: Reading...", Theme.AccentCyan);
        _sideFanLabel = CreateSideStatusLabel("Fans: Reading...", Theme.TextSecondary);
        _sideDisplayLabel = CreateSideStatusLabel("Display: Detecting...", Theme.TextPrimary);
        _sideKbLabel = CreateSideStatusLabel("Keyboard: Detecting...", Theme.TextSecondary);
        _overrideBadge = new Label
        {
            Text = "Manual Override Active",
            Font = Theme.FontSmall,
            ForeColor = Theme.AccentAmber,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 0),
            Visible = false
        };

        statusLines.Controls.Add(_sidePowerLabel, 0, 0);
        statusLines.Controls.Add(_sideGpuLabel, 0, 1);
        statusLines.Controls.Add(_sideTempLabel, 0, 2);
        statusLines.Controls.Add(_sideFanLabel, 0, 3);
        statusLines.Controls.Add(_sideDisplayLabel, 0, 4);
        statusLines.Controls.Add(_sideKbLabel, 0, 5);
        statusLines.Controls.Add(_overrideBadge, 0, 6);
        statusSummaryCard.Controls.Add(statusLines);

        // Vertical nav buttons
        var navStack = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };

        var navLabels = new[]
        {
            "Overview",
            "GPU Control",
            "Fans & Temps",
            "Display & Power",
            "Keyboard RGB",
            "On / Off Profiles",
            "Safe Tuning",
            "AERO X16 Tools",
            "Activity Log"
        };
        _navButtons = new Button[navLabels.Length];
        for (int i = 0; i < navLabels.Length; i++)
        {
            int idx = i;
            var btn = CreateSidebarNavButton(navLabels[i], active: i == 0);
            btn.Click += (_, _) =>
            {
                if (idx == 7) RefreshGigabyteServices();
                ShowPage(idx);
            };
            _navButtons[i] = btn;
            navStack.Controls.Add(btn);
        }

        sidebarStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sidebarStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sidebarStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sidebarStack.Controls.Add(brandPanel, 0, 0);
        sidebarStack.Controls.Add(statusSummaryCard, 0, 1);
        sidebarStack.Controls.Add(navStack, 0, 2);

        if (simBackend is not null)
        {
            var simBox = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Theme.BgCard,
                Padding = new Padding(10)
            };
            var simHdr = new Label
            {
                Text = "SIMULATION CONTROLS",
                ForeColor = Theme.AccentAmber,
                Font = Theme.FontSmall,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6)
            };
            var bAc = CreateMiniSimButton("Plug In (AC)", () => simBackend.SimulatePowerSource(PowerSource.PluggedIn, 92));
            var bDc = CreateMiniSimButton("Unplug (Battery)", () => simBackend.SimulatePowerSource(PowerSource.OnBattery, 78));
            var bLow = CreateMiniSimButton("Low Battery (15%)", () => simBackend.SimulatePowerSource(PowerSource.OnBattery, 15));
            var bHot = CreateMiniSimButton("Sim Heavy Load (86°C)", () =>
            {
                simBackend.SetSimulatedTemps(86.0, 79.0);
                _orchestrator.FanEngine?.RefreshNow();
                RefreshHardwareState();
            });
            var bIdle = CreateMiniSimButton("Trigger KB Idle Off", () =>
            {
                simBackend.SetSimulatedIdle(TimeSpan.FromMinutes(10));
                _orchestrator.KeyboardEngine?.Step(TimeSpan.FromSeconds(1));
                RefreshHardwareState();
            });
            simBox.Controls.AddRange([simHdr, bAc, bDc, bLow, bHot, bIdle]);
            sidebar.Controls.Add(simBox);
        }

        sidebar.Controls.Add(sidebarStack);

        // Subtle divider between sidebar and main canvas
        var divider = new Panel
        {
            Dock = DockStyle.Left,
            Width = 1,
            BackColor = Theme.Divider
        };

        // === RIGHT MAIN CONTENT CANVAS ===
        var contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.BgWindow,
            Padding = new Padding(28, 22, 28, 18)
        };

        // ==========================================================
        // PAGE 0: GPU CONTROL
        // ==========================================================
        var gpuPage = CreateScrollPage();
        Theme.CreatePageHeader(
            "GPU Control",
            "Switch between silent iGPU-only Eco mode and full discrete NVIDIA RTX graphics.",
            out var gpuHdr);

        var gpuModeCard = new SectionCard(
            "Graphics Mode",
            "Eco mode safely disables the discrete GPU at the Windows PnP level (~0 W draw on battery).");
        _gpuModeSelector = new SegmentedButtonGroup<GpuMode>();
        _gpuModeSelector.SetOptions(
        [
            new(GpuMode.Eco, "Eco  (dGPU Off)", Theme.AccentEmerald),
            new(GpuMode.Standard, "Standard  (Hybrid)", Theme.AccentCyan),
            new(GpuMode.Performance, "Performance", Theme.AccentRose)
        ], minButtonWidth: 185, buttonHeight: 42);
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
            AutoSize = true,
            MaximumSize = new Size(640, 0),
            Font = Theme.FontSmall,
            ForeColor = Theme.AccentEmerald,
            Margin = new Padding(0, 10, 0, 0)
        };
        gpuModeCard.Body.Controls.Add(StackVertical(_gpuModeSelector, _gpuSafetyLabel));

        var gpuTgpCard = new SectionCard(
            "NVIDIA Power Limit (TGP)",
            "Calibrated to the AERO X16 thermal envelope (35–85 W). Active when discrete GPU is enabled.");
        var plFlow = CreateHorizontalRow();
        _gpuPlSlider = new TrackBar
        {
            Minimum = AeroX16Spec.DefaultGpuMinTgpWatts,
            Maximum = AeroX16Spec.DefaultGpuMaxTgpWatts,
            Value = AeroX16Spec.DefaultGpuMaxTgpWatts,
            TickFrequency = 5,
            Width = 300,
            Height = 32,
            BackColor = Theme.BgCard
        };
        _gpuPlLabel = new Label
        {
            Text = "85 W",
            ForeColor = Theme.AccentCyan,
            Font = Theme.FontSection,
            AutoSize = true,
            Padding = new Padding(10, 6, 14, 0)
        };
        _gpuPlSlider.ValueChanged += (_, _) => _gpuPlLabel.Text = $"{_gpuPlSlider.Value} W";

        _applyGpuPlBtn = Theme.CreateActionButton("Apply Limit", Theme.AccentCyan);
        _applyGpuPlBtn.Click += async (_, _) =>
        {
            var res = await _orchestrator.ApplyManualGpuPowerLimitAsync(_gpuPlSlider.Value);
            SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };
        plFlow.Controls.AddRange([_gpuPlSlider, _gpuPlLabel, _applyGpuPlBtn]);
        gpuTgpCard.Body.Controls.Add(plFlow);

        var gpuListCard = new SectionCard("Detected Graphics Adapters");
        _gpuAdaptersLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(640, 0),
            Font = Theme.FontMono,
            ForeColor = Theme.TextSecondary
        };
        gpuListCard.Body.Controls.Add(_gpuAdaptersLabel);

        AddTopStack(gpuPage, gpuHdr, gpuModeCard, gpuTgpCard, gpuListCard);

        // ==========================================================
        // PAGE 1: DISPLAY & POWER
        // ==========================================================
        var displayPage = CreateScrollPage();
        Theme.CreatePageHeader(
            "Display & Windows Power",
            "Control your 16\" 1600p 165 Hz display refresh rate, brightness, sleep timer, and power plan.",
            out var dispHdr);

        var hzCard = new SectionCard(
            "Panel Refresh Rate",
            "Drop to 60 Hz on battery to significantly extend runtime, or run 165 Hz when plugged in.");
        _refreshRateSelector = new SegmentedButtonGroup<int>();
        PopulateRefreshRateButtons(initialDisplay.SupportedRefreshRatesHz);
        _refreshRateSelector.SelectionChanged += async (_, hz) =>
        {
            if (_suppressEvents) return;
            var res = await _orchestrator.ApplyManualRefreshRateAsync(hz);
            SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };
        hzCard.Body.Controls.Add(_refreshRateSelector);

        var brightCard = new SectionCard(
            "Brightness & Display Sleep",
            "Adjust internal panel backlight and automatic display power-off timeout.");
        var dispGrid = CreateTwoColGrid(155);

        _brightnessSlider = new TrackBar
        {
            Minimum = 5,
            Maximum = 100,
            Value = initialDisplay.BrightnessPercent ?? 75,
            TickFrequency = 10,
            Width = 310,
            Height = 32,
            BackColor = Theme.BgCard
        };
        _brightnessLabel = new Label
        {
            Text = $"{_brightnessSlider.Value}%",
            ForeColor = Theme.AccentCyan,
            Font = Theme.FontSection,
            AutoSize = true,
            Padding = new Padding(10, 6, 0, 0)
        };
        _brightnessSlider.ValueChanged += (_, _) => _brightnessLabel.Text = $"{_brightnessSlider.Value}%";
        _brightnessSlider.MouseUp += async (_, _) =>
        {
            if (_suppressEvents) return;
            var res = await _orchestrator.ApplyManualBrightnessAsync(_brightnessSlider.Value);
            SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };
        AddGridRow(dispGrid, CreateRowLabel("Screen Brightness"), CreateHorizontalRow(_brightnessSlider, _brightnessLabel));

        _sleepTimeoutCombo = Theme.CreateDarkComboBox(160);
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
        screenOffBtn.Margin = new Padding(14, 0, 0, 0);
        screenOffBtn.Click += (_, _) =>
        {
            var res = _orchestrator.TurnOffDisplayNow();
            SetFooter(res.Message, !res.Success);
        };
        AddGridRow(dispGrid, CreateRowLabel("Screen Sleep Timer"), CreateHorizontalRow(_sleepTimeoutCombo, screenOffBtn));
        brightCard.Body.Controls.Add(dispGrid);

        var planCard = new SectionCard(
            "Windows Power Plan",
            "Controls Windows CPU scheduling and idle power efficiency.");
        _powerPlanSelector = new SegmentedButtonGroup<WindowsPowerPlan>();
        _powerPlanSelector.SetOptions(
        [
            new(WindowsPowerPlan.PowerSaver, "Power Saver", Theme.AccentEmerald),
            new(WindowsPowerPlan.Balanced, "Balanced", Theme.AccentCyan),
            new(WindowsPowerPlan.HighPerformance, "High Performance", Theme.AccentRose)
        ], minButtonWidth: 185, buttonHeight: 42);
        _powerPlanSelector.SelectionChanged += async (_, plan) =>
        {
            if (_suppressEvents) return;
            var res = await _orchestrator.ApplyManualPowerPlanAsync(plan);
            SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };
        planCard.Body.Controls.Add(_powerPlanSelector);

        AddTopStack(displayPage, dispHdr, hzCard, brightCard, planCard);

        // ==========================================================
        // PAGE 2: KEYBOARD RGB
        // ==========================================================
        var kbPage = CreateScrollPage();
        Theme.CreatePageHeader(
            "Keyboard Backlighting",
            "Native HID LampArray control for the AERO X16 1-zone RGB keyboard (0414:8104, Usage Page 0x59).",
            out var kbHdr);

        var kbModeCard = new SectionCard(
            "Lighting Mode",
            "GPU Status mode automatically tints the keyboard Emerald (Eco), Cyan (Hybrid), or Coral (Performance).");
        _kbModeSelector = new SegmentedButtonGroup<KeyboardBacklightMode>();
        _kbModeSelector.SetOptions(
        [
            new(KeyboardBacklightMode.Off, "Off", Theme.TextMuted),
            new(KeyboardBacklightMode.Static, "Static", Theme.AccentCyan),
            new(KeyboardBacklightMode.Breathing, "Breathing", Theme.AccentAmber),
            new(KeyboardBacklightMode.ColorCycle, "Rainbow", Theme.AccentRose),
            new(KeyboardBacklightMode.GpuModeIndicator, "GPU Status", Theme.AccentEmerald)
        ], minButtonWidth: 112, buttonHeight: 40);
        _kbModeSelector.SelectionChanged += (_, _) =>
        {
            if (!_suppressEvents) ApplyLiveKeyboardFromUi();
        };
        _kbDeviceStatusLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(640, 0),
            Font = Theme.FontMono,
            ForeColor = Theme.TextSecondary,
            Margin = new Padding(0, 10, 0, 0)
        };
        kbModeCard.Body.Controls.Add(StackVertical(_kbModeSelector, _kbDeviceStatusLabel));

        var kbColorCard = new SectionCard(
            "Color & Brightness",
            "Pick a quick preset or custom RGB color. Brightness scales 8-bit RGB channels smoothly.");
        var swatchFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 14)
        };
        var swatchTip = new ToolTip();
        foreach (var (name, hex) in QuickSwatches)
        {
            var rgb = RgbColor.FromHex(hex, RgbColor.AeroCyan);
            var sw = new Button
            {
                Width = 40,
                Height = 34,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(rgb.R, rgb.G, rgb.B),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 8, 8)
            };
            sw.FlatAppearance.BorderColor = Theme.Border;
            var capturedHex = hex;
            swatchTip.SetToolTip(sw, $"{name} ({hex})");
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

        var customColorRow = CreateHorizontalRow();
        var customColorBtn = Theme.CreateActionButton("Pick Custom Color...", Theme.AccentCyan);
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
            Width = 34,
            Height = 34,
            BackColor = Theme.AccentCyan,
            Margin = new Padding(6, 1, 8, 0)
        };
        _kbHexLabel = new Label
        {
            Text = "#38BDF8",
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontMono,
            AutoSize = true,
            Padding = new Padding(0, 9, 0, 0)
        };
        customColorRow.Controls.AddRange([customColorBtn, _kbSelectedSwatch, _kbHexLabel]);

        var kbBrightGrid = CreateTwoColGrid(155);
        _kbBrightSlider = new TrackBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 80,
            TickFrequency = 10,
            Width = 310,
            Height = 32,
            BackColor = Theme.BgCard
        };
        _kbBrightLabel = new Label
        {
            Text = "80%",
            ForeColor = Theme.AccentCyan,
            Font = Theme.FontSection,
            AutoSize = true,
            Padding = new Padding(10, 6, 0, 0)
        };
        _kbBrightSlider.ValueChanged += (_, _) => _kbBrightLabel.Text = $"{_kbBrightSlider.Value}%";
        _kbBrightSlider.MouseUp += (_, _) =>
        {
            if (!_suppressEvents) ApplyLiveKeyboardFromUi();
        };
        AddGridRow(kbBrightGrid, CreateRowLabel("KB Brightness"), CreateHorizontalRow(_kbBrightSlider, _kbBrightLabel));
        kbColorCard.Body.Controls.Add(StackVertical(swatchFlow, customColorRow, kbBrightGrid));

        var kbTimeoutCard = new SectionCard(
            "Idle Auto-Off & Wake Restore",
            "Automatically shuts off keyboard LEDs after inactivity and wakes immediately on input.");
        var kbTimeoutGrid = CreateTwoColGrid(155);
        _kbTimeoutCombo = Theme.CreateDarkComboBox(160);
        foreach (var preset in ProfileEditorPanel.KeyboardTimeoutPresets)
            _kbTimeoutCombo.Items.Add(preset.Label);
        _kbTimeoutCombo.SelectedIndex = 2;
        _kbTimeoutCombo.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressEvents) ApplyLiveKeyboardFromUi();
        };

        var kbToggleBtn = Theme.CreateActionButton("Toggle On / Off  (Ctrl+Alt+K)", Theme.AccentAmber);
        kbToggleBtn.Margin = new Padding(14, 0, 0, 0);
        kbToggleBtn.Click += (_, _) =>
        {
            var res = _orchestrator.KeyboardEngine?.ToggleOnOff();
            if (res is not null) SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };
        AddGridRow(kbTimeoutGrid, CreateRowLabel("Idle Timeout"), CreateHorizontalRow(_kbTimeoutCombo, kbToggleBtn));

        _kbWatchdogCheck = Theme.CreateDarkCheckBox("Restore keyboard color after sleep wake & run 10s watchdog");
        _kbWatchdogCheck.Margin = new Padding(0, 10, 0, 0);
        _kbWatchdogCheck.CheckedChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            var updated = _orchestrator.Settings.Clone();
            updated.ReapplyKeyboardOnWakeAndWatchdog = _kbWatchdogCheck.Checked;
            _orchestrator.UpdateSettings(updated);
        };
        kbTimeoutCard.Body.Controls.Add(StackVertical(kbTimeoutGrid, _kbWatchdogCheck));

        AddTopStack(kbPage, kbHdr, kbModeCard, kbColorCard, kbTimeoutCard);

        // ==========================================================
        // PAGE 3: ON / OFF POWER PROFILES
        // ==========================================================
        var profilesPage = CreateScrollPage();
        Theme.CreatePageHeader(
            "On-Power & Off-Power Profiles",
            "Configure what VoltDeck automatically applies when plugged into AC vs. running on battery.",
            out var profHdr);

        var switcherCard = new SectionCard(
            "Edit Power State Profile",
            "Every setting is opt-in so VoltDeck never overrides controls you prefer to manage manually.");
        var switchRow = CreateHorizontalRow();
        _editAcBtn = Theme.CreateActionButton("On Power  (Plugged In / AC)", Theme.AccentCyan, height: 40);
        _editDcBtn = Theme.CreateActionButton("Off Power  (On Battery / DC)", Theme.AccentEmerald, height: 40);
        _editAcBtn.Click += (_, _) => SelectProfileEditor(isAc: true);
        _editDcBtn.Click += (_, _) => SelectProfileEditor(isAc: false);
        switchRow.Controls.AddRange([_editAcBtn, _editDcBtn]);
        switchRow.Margin = new Padding(0, 0, 0, 14);

        _acEditor = new ProfileEditorPanel(initialDisplay.SupportedRefreshRatesHz);
        _dcEditor = new ProfileEditorPanel(initialDisplay.SupportedRefreshRatesHz) { Visible = false };
        _acEditor.ApplyNowClicked += async (_, _) =>
        {
            SaveSettingsFromUi(quiet: true);
            var res = await _orchestrator.ApplyProfileAsync(_orchestrator.Settings.PluggedInProfile, PowerSource.PluggedIn, "Manual AC apply", clearManualOverride: true);
            SetFooter(res.Succeeded ? "Applied On-Power (AC) profile." : string.Join("; ", res.Errors), !res.Succeeded);
            RefreshHardwareState();
        };
        _dcEditor.ApplyNowClicked += async (_, _) =>
        {
            SaveSettingsFromUi(quiet: true);
            var res = await _orchestrator.ApplyProfileAsync(_orchestrator.Settings.OnBatteryProfile, PowerSource.OnBattery, "Manual Battery apply", clearManualOverride: true);
            SetFooter(res.Succeeded ? "Applied Off-Power (Battery) profile." : string.Join("; ", res.Errors), !res.Succeeded);
            RefreshHardwareState();
        };

        var editorWrap = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent
        };
        editorWrap.Controls.Add(_dcEditor);
        editorWrap.Controls.Add(_acEditor);
        switcherCard.Body.Controls.Add(StackVertical(switchRow, editorWrap));

        var autoCard = new SectionCard(
            "Automation & Guardrails",
            "Transparent switching rules — manual changes are respected until the next power transition.");
        _autoSwitchCheck = Theme.CreateDarkCheckBox("Automatically switch profiles when plugging or unplugging power");
        _respectOverrideCheck = Theme.CreateDarkCheckBox("Respect manual Live Control overrides until next AC/Battery change");
        _lowBatteryGuardCheck = Theme.CreateDarkCheckBox("Low Battery Guard: force Eco (dGPU Off) + 60 Hz + KB Off below:");
        _lowBatteryNumeric = new NumericUpDown
        {
            Minimum = 5,
            Maximum = 50,
            Value = 20,
            Width = 64,
            BackColor = Theme.BgControl,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontBody,
            Margin = new Padding(6, 2, 4, 0)
        };
        var lowBattRow = CreateHorizontalRow(_lowBatteryGuardCheck, _lowBatteryNumeric, CreateInlineUnit("%"));
        _startWithWindowsCheck = Theme.CreateDarkCheckBox("Start VoltDeck silently with Windows (elevated Task Scheduler)");
        _minimizeToTrayCheck = Theme.CreateDarkCheckBox("Minimize to system tray when closing the window");

        var saveBtn = Theme.CreateActionButton("Save All Profiles & Settings", Theme.AccentEmerald, height: 40);
        saveBtn.Margin = new Padding(0, 12, 0, 0);
        saveBtn.Click += (_, _) => SaveSettingsFromUi(quiet: false);

        autoCard.Body.Controls.Add(StackVertical(
            _autoSwitchCheck,
            _respectOverrideCheck,
            lowBattRow,
            _startWithWindowsCheck,
            _minimizeToTrayCheck,
            saveBtn));

        AddTopStack(profilesPage, profHdr, switcherCard, autoCard);

        // ==========================================================
        // PAGE 4: SAFE TUNING
        // ==========================================================
        _tuningPage = new SafeTuningPanel(_orchestrator, _preCheckReport) { Visible = false };
        _tuningPage.OpenPreCheckRequested += (_, _) => OpenHardwarePreCheckDialog();
        _tuningPage.StatusReported += (_, info) =>
        {
            SetFooter(info.Message, info.IsError);
            RefreshHardwareState();
        };

        // ==========================================================
        // PAGE 5: AERO X16 TOOLS
        // ==========================================================
        var toolsPage = CreateScrollPage();
        Theme.CreatePageHeader(
            "AERO X16 Tools & Services",
            "Stop competing GiMATE/GCC services, re-verify your hardware, and manage Windows conflicts.",
            out var toolsHdr);

        var svcCard = new SectionCard(
            "GiMATE / Gigabyte Background Services",
            "Stopping competing services frees RAM and prevents GiMATE from fighting over dGPU state & RGB.");
        _servicesBox = new TextBox
        {
            Dock = DockStyle.Top,
            Height = 148,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.BgWindow,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontMono,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 12)
        };
        var stopSvcBtn = Theme.CreateActionButton("Stop & Disable GiMATE Services", Theme.AccentRose);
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
        refreshSvcBtn.Click += (_, _) => RefreshGigabyteServices();

        svcCard.Body.Controls.Add(StackVertical(_servicesBox, CreateHorizontalRow(stopSvcBtn, startSvcBtn, refreshSvcBtn)));

        var setupCard = new SectionCard(
            "Platform Check, Hotkeys & Credits",
            $"Detected machine: {mfr} {model} ({preCheckReport.CpuName})");
        var tipsLbl = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(640, 0),
            Font = Theme.FontBody,
            ForeColor = Theme.TextSecondary,
            Margin = new Padding(0, 0, 0, 12),
            Text =
                "• Global Hotkeys:  Ctrl + Alt + K  (Toggle Keyboard Backlight)  |  Ctrl + Alt + Up / Down  (Brightness ±20%)\n" +
                "• Conflict Tip:  Turn OFF Windows Dynamic Lighting so Windows doesn't overwrite VoltDeck's RGB color.\n" +
                "• AERO X16 Target Envelope:  Ryzen AI 300 APU  •  RTX 50-Series (35–85 W TGP)  •  165 Hz 1600p IPS  •  76 Wh."
        };
        var dynLightBtn = Theme.CreateActionButton("Windows Dynamic Lighting Settings", Theme.AccentCyan);
        dynLightBtn.Click += (_, _) => GigabyteServiceManager.OpenWindowsDynamicLightingSettings();
        var rerunPreCheckBtn = Theme.CreateActionButton("Re-Run Hardware Pre-Check", Theme.AccentEmerald);
        rerunPreCheckBtn.Click += (_, _) => OpenHardwarePreCheckDialog();

        var gHelperLink = new LinkLabel
        {
            Text = "Inspired by G-Helper by @seerge — github.com/seerge/g-helper",
            AutoSize = true,
            Font = Theme.FontSmall,
            LinkColor = Theme.AccentCyan,
            ActiveLinkColor = Theme.AccentEmerald,
            VisitedLinkColor = Theme.AccentCyan,
            Margin = new Padding(0, 12, 0, 0)
        };
        gHelperLink.LinkClicked += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/seerge/g-helper") { UseShellExecute = true }); }
            catch { }
        };

        setupCard.Body.Controls.Add(StackVertical(tipsLbl, CreateHorizontalRow(rerunPreCheckBtn, dynLightBtn), gHelperLink));

        AddTopStack(toolsPage, toolsHdr, svcCard, setupCard);

        // ==========================================================
        // PAGE 6: ACTIVITY LOG
        // ==========================================================
        var logPage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgWindow, Visible = false };
        Theme.CreatePageHeader(
            "Activity Log",
            "Transparent record of every GPU, display, keyboard, and tuning action executed by VoltDeck.",
            out var logHdr);

        var logToolbar = CreateHorizontalRow();
        logToolbar.Dock = DockStyle.Top;
        logToolbar.Margin = new Padding(0, 0, 0, 12);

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
        refreshBtn.Click += (_, _) => RefreshHardwareState();
        var clearLogBtn = Theme.CreateActionButton("Clear View");
        clearLogBtn.Click += (_, _) => _logBox.Clear();
        logToolbar.Controls.AddRange([refreshBtn, clearLogBtn]);

        logPage.Controls.Add(_logBox);
        logPage.Controls.Add(logToolbar);
        logPage.Controls.Add(logHdr);

        // ==========================================================
        // PAGE 0: SYSTEM OVERVIEW & PAGE 2: FANS & TEMPERATURE PROBES
        // ==========================================================
        _overviewPage = new OverviewPanel { Visible = true };
        _fansPage = new FansAndThermalPanel { Visible = false };
        _fansPage.LoadSettings(_orchestrator.Settings.Fans);
        _fansPage.ApplyFanSettingsRequested += (_, fanCfg) =>
        {
            var res = _orchestrator.ApplyManualFanSettings(fanCfg);
            SetFooter(res.Message, !res.Success);
            RefreshThermalTelemetry();
        };
        _fansPage.RestoreAutoFansRequested += (_, _) =>
        {
            var res = _orchestrator.RestoreAutoFans();
            _fansPage.LoadSettings(_orchestrator.Settings.Fans);
            SetFooter(res.Message, !res.Success);
            RefreshThermalTelemetry();
        };
        _fansPage.RefreshSensorsRequested += (_, _) =>
        {
            RefreshThermalTelemetry();
            SetFooter("Refreshed fan RPM and temperature probes.");
        };

        _pages = [_overviewPage, gpuPage, _fansPage, displayPage, kbPage, profilesPage, _tuningPage, toolsPage, logPage];
        foreach (var page in _pages) contentHost.Controls.Add(page);

        _overviewPage.NavigateToPageRequested += (_, pageIdx) =>
        {
            if (pageIdx == 7) RefreshGigabyteServices();
            if (pageIdx >= 0 && pageIdx < _pages.Length) ShowPage(pageIdx);
        };
        _overviewPage.GpuModeSelected += async (_, mode) =>
        {
            var res = await _orchestrator.ApplyManualGpuModeAsync(mode);
            SetFooter(res.Message, !res.Success);
            RefreshHardwareState();
        };
        _overviewPage.FanModeSelected += (_, mode) =>
        {
            var res = _orchestrator.ApplyManualFanMode(mode);
            _fansPage.LoadSettings(_orchestrator.Settings.Fans);
            SetFooter(res.Message, !res.Success);
            RefreshThermalTelemetry();
        };
        _overviewPage.ApplyProfileRequested += async (_, source) =>
        {
            var prof = source == PowerSource.OnBattery
                ? _orchestrator.Settings.OnBatteryProfile
                : _orchestrator.Settings.PluggedInProfile;
            var res = await _orchestrator.ApplyProfileAsync(prof, source, "Overview Quick Action", clearManualOverride: true);
            SetFooter(res.Succeeded ? $"Applied {prof.Name} profile." : string.Join(" | ", res.Errors), !res.Succeeded);
            RefreshHardwareState();
        };
        _overviewPage.RestoreAutoFansRequested += (_, _) =>
        {
            var res = _orchestrator.RestoreAutoFans();
            _fansPage.LoadSettings(_orchestrator.Settings.Fans);
            SetFooter(res.Message, !res.Success);
            RefreshThermalTelemetry();
        };
        _overviewPage.RefreshRequested += (_, _) =>
        {
            RefreshHardwareState();
            SetFooter("Refreshed live telemetry and current settings.");
        };

        Controls.Add(contentHost);
        Controls.Add(divider);
        Controls.Add(sidebar);
        Controls.Add(_statusFooter);

        _orchestrator.ActionLogged += (_, entry) => RunOnUi(() => AppendLog(entry));
        _orchestrator.StateChanged += (_, _) => RunOnUi(RefreshHardwareState);
        if (_orchestrator.FanEngine is not null)
        {
            _orchestrator.FanEngine.TelemetryUpdated += (_, snap) => RunOnUi(() => ApplyThermalSnapshotToUi(snap));
        }

        LoadSettingsIntoUi();
        SelectProfileEditor(isAc: true);
        ShowPage(0);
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

            // Sidebar live status summary
            var powerText = power.PowerSource switch
            {
                PowerSource.PluggedIn => power.HasBattery ? $"●  AC Plugged In ({power.BatteryPercent}%)" : "●  AC Plugged In",
                PowerSource.OnBattery => power.BatteryLifeRemainingMinutes.HasValue
                    ? $"●  Battery {power.BatteryPercent}% (~{power.BatteryLifeRemainingMinutes / 60}h {power.BatteryLifeRemainingMinutes % 60}m)"
                    : $"●  Battery {power.BatteryPercent}%",
                _ => "●  Power: Unknown"
            };
            _sidePowerLabel.Text = powerText;
            _sidePowerLabel.ForeColor = power.PowerSource == PowerSource.OnBattery ? Theme.AccentAmber : Theme.AccentCyan;

            var dgpu = adapters.FirstOrDefault(a => a.Role == GpuRole.Discrete);
            if (dgpu is null)
            {
                _sideGpuLabel.Text = "●  GPU: Integrated Only";
                _sideGpuLabel.ForeColor = Theme.TextSecondary;
            }
            else if (!dgpu.IsEnabled)
            {
                _sideGpuLabel.Text = "●  dGPU: OFF  (Eco ~0 W)";
                _sideGpuLabel.ForeColor = Theme.AccentEmerald;
            }
            else
            {
                var metrics = new List<string>();
                if (dgpu.TemperatureC.HasValue) metrics.Add($"{dgpu.TemperatureC:0}°C");
                if (dgpu.PowerDrawWatts.HasValue) metrics.Add($"{dgpu.PowerDrawWatts:0.0}W");
                var metricStr = metrics.Count > 0 ? $"  ({string.Join(" / ", metrics)})" : string.Empty;
                _sideGpuLabel.Text = $"●  dGPU: ON{metricStr}";
                _sideGpuLabel.ForeColor = gpuMode == GpuMode.Performance ? Theme.AccentRose : Theme.AccentCyan;
            }

            var brightStr = display.BrightnessPercent.HasValue ? $"  •  {display.BrightnessPercent}%" : string.Empty;
            _sideDisplayLabel.Text = $"●  Display: {display.CurrentRefreshRateHz} Hz{brightStr}";

            if (_orchestrator.KeyboardEngine is not null)
            {
                var kbStatus = _orchestrator.KeyboardEngine.GetStatus();
                var kbCfg = _orchestrator.KeyboardEngine.GetCurrentSettings();

                if (kbStatus.IsTimedOut)
                {
                    _sideKbLabel.Text = "●  Keyboard: Idle Off";
                    _sideKbLabel.ForeColor = Theme.TextSecondary;
                }
                else if (kbStatus.IsManuallyOff || kbCfg.Mode == KeyboardBacklightMode.Off)
                {
                    _sideKbLabel.Text = "●  Keyboard: Off";
                    _sideKbLabel.ForeColor = Theme.TextMuted;
                }
                else
                {
                    _sideKbLabel.Text = $"●  KB: {kbCfg.Mode} ({kbCfg.BrightnessPercent}%)";
                    var c = kbStatus.EffectiveColor;
                    _sideKbLabel.ForeColor = (c.R + c.G + c.B > 60) ? Color.FromArgb(c.R, c.G, c.B) : Theme.AccentCyan;
                }

                _kbModeSelector.SetSelected(kbCfg.Mode, raiseEvent: false);
                _liveKbColorHex = kbCfg.ColorHex;
                UpdateLiveSwatchPreview();
                _kbBrightSlider.Value = Math.Clamp(kbCfg.BrightnessPercent, 0, 100);
                _kbBrightLabel.Text = $"{_kbBrightSlider.Value}%";
                SelectLiveKbTimeout(kbCfg.IdleTimeoutSeconds);

                var stateTag = kbStatus.IsTimedOut ? "TIMED OUT (waiting for input)" : (kbStatus.IsDeviceConnected ? "CONNECTED" : "NOT DETECTED");
                _kbDeviceStatusLabel.Text = $"Device: {kbStatus.DeviceName}  |  Status: {stateTag}";
                _kbDeviceStatusLabel.ForeColor = kbStatus.IsDeviceConnected ? Theme.AccentEmerald : Theme.AccentAmber;
            }

            _overrideBadge.Visible = _orchestrator.IsManualOverrideActive;

            // GPU page
            _gpuModeSelector.SetSelected(gpuMode, raiseEvent: false);
            var safety = GpuSafetyPolicy.EvaluateDisableDiscreteGpu(adapters);
            _gpuSafetyLabel.Text = safety.CanDisable
                ? $"Safety Check OK — {safety.Reason}"
                : $"Safety Notice — {safety.Reason}";
            _gpuSafetyLabel.ForeColor = safety.CanDisable ? Theme.AccentEmerald : Theme.AccentAmber;

            _gpuAdaptersLabel.Text = adapters.Count == 0
                ? "No display adapters detected."
                : string.Join(Environment.NewLine, adapters.Select(a =>
                    $"[{a.Role,-10}]  {(a.IsEnabled ? "ACTIVE  " : "DISABLED")}  |  {a.Name}" +
                    (a.CurrentPowerLimitWatts.HasValue ? $"  ({a.CurrentPowerLimitWatts} W cap)" : string.Empty)));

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

            // Display page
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

            var thermalSnap = _orchestrator.FanEngine?.RefreshNow();
            if (thermalSnap is not null)
            {
                ApplyThermalSnapshotToUi(thermalSnap);
            }

            _overviewPage.UpdateOverview(
                power,
                adapters,
                gpuMode,
                display,
                _orchestrator.KeyboardEngine?.GetCurrentSettings(),
                _orchestrator.KeyboardEngine?.GetStatus(),
                thermalSnap,
                _orchestrator.Settings,
                _preCheckReport,
                _orchestrator.IsManualOverrideActive);

            var iconState = (gpuMode, power.PowerSource);
            if (_lastIconState != iconState)
            {
                var nextIcon = Theme.CreateStatusIcon(gpuMode, power.PowerSource);
                var prevIcon = _ownedFormIcon;
                Icon = nextIcon;
                _ownedFormIcon = nextIcon;
                _lastIconState = iconState;
                prevIcon?.Dispose();
            }
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void RefreshThermalTelemetry()
    {
        if (_orchestrator.FanEngine is null) return;
        try
        {
            var snap = _orchestrator.FanEngine.RefreshNow();
            ApplyThermalSnapshotToUi(snap);
        }
        catch
        {
            // Ignore transient sensor poll failures
        }
    }

    private void ApplyThermalSnapshotToUi(ThermalTelemetrySnapshot snap)
    {
        var cpuStr = snap.CpuTemperatureC.HasValue ? $"{snap.CpuTemperatureC:0}°C" : "—";
        var gpuStr = snap.GpuTemperatureC.HasValue ? $"{snap.GpuTemperatureC:0}°C" : "Off";
        _sideTempLabel.Text = $"●  Temps: CPU {cpuStr} / GPU {gpuStr}";
        double maxTemp = Math.Max(snap.CpuTemperatureC ?? 0, snap.GpuTemperatureC ?? 0);
        _sideTempLabel.ForeColor = maxTemp >= 86 ? Theme.AccentRose
            : maxTemp >= 75 ? Theme.AccentAmber
            : Theme.AccentCyan;

        if (snap.Fans.Count >= 2 && (snap.CpuFanRpm > 0 || snap.GpuFanRpm > 0))
        {
            _sideFanLabel.Text = $"●  Fans: {snap.CpuFanRpm:N0} / {snap.GpuFanRpm:N0} RPM";
            _sideFanLabel.ForeColor = snap.ThermalFailsafeActive ? Theme.AccentRose : Theme.AccentEmerald;
        }
        else if (snap.Fans.Count > 0 && snap.Fans[0].DutyPercent.HasValue)
        {
            _sideFanLabel.Text = $"●  Fans: {snap.Fans[0].DutyPercent}% ({snap.ActiveMode})";
            _sideFanLabel.ForeColor = Theme.TextSecondary;
        }
        else
        {
            _sideFanLabel.Text = $"●  Fans: {snap.ActiveMode}";
            _sideFanLabel.ForeColor = Theme.TextSecondary;
        }

        _fansPage.UpdateTelemetry(snap);
        _overviewPage.UpdateThermalAndFanSection(
            snap,
            _gpuController.GetAdapters(),
            _gpuController.GetCurrentGpuMode(),
            _orchestrator.Settings.Fans,
            _preCheckReport);
    }

    internal void RunSmokeCheck()
    {
        CreateControl();
        PerformLayout();
        for (int i = 0; i < _pages.Length; i++)
        {
            ShowPage(i);
            _pages[i].PerformLayout();
        }
        ShowPage(0);
        RefreshHardwareState();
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
                "[Simulation Mode] Example Gigabyte / GiMATE services on an AERO X16:\r\n" +
                "  • GigabytePowerGearService   | State: Running  | Start: Auto\r\n" +
                "  • GigabyteGProcService       | State: Running  | Start: Auto\r\n" +
                "  • GiMATE_AudioCapture        | State: Running  | Start: Auto";
            return;
        }

        var svcs = GigabyteServiceManager.GetGigabyteServices();
        if (svcs.Count == 0)
        {
            _servicesBox.Text = "No Gigabyte / GiMATE background services were found on this system.";
            return;
        }

        _servicesBox.Text = string.Join(Environment.NewLine, svcs.Select(s =>
            $"• {s.ServiceName,-28} | {s.Status,-9} | Start: {s.StartType,-8} | {s.DisplayName}"));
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
        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = i == index;
            StyleSidebarButton(_navButtons[i], i == index);
        }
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

        _editAcBtn.BackColor = isAc ? Theme.Blend(Theme.BgCard, Theme.AccentCyan, 0.22) : Theme.BgControl;
        _editAcBtn.FlatAppearance.BorderSize = isAc ? 2 : 1;

        _editDcBtn.BackColor = !isAc ? Theme.Blend(Theme.BgCard, Theme.AccentEmerald, 0.22) : Theme.BgControl;
        _editDcBtn.FlatAppearance.BorderSize = !isAc ? 2 : 1;
    }

    private void PopulateRefreshRateButtons(IReadOnlyList<int> rates)
    {
        var list = (rates.Count > 0 ? rates : new[] { 60, 165 }).Distinct().OrderBy(r => r).ToList();
        var options = list.Select(r => new SegmentedOption<int>(
            r,
            $"{r} Hz",
            r <= 60 ? Theme.AccentEmerald : Theme.AccentCyan));
        _refreshRateSelector.SetOptions(options, minButtonWidth: 118, buttonHeight: 42);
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

    // === LAYOUT HELPERS ===
    private static Panel CreateScrollPage() => new()
    {
        Dock = DockStyle.Fill,
        AutoScroll = true,
        BackColor = Theme.BgWindow,
        Visible = false,
        Padding = new Padding(0, 0, 10, 12)
    };

    private static void AddTopStack(Control container, params Control[] orderedTopToBottom)
    {
        // WinForms DockStyle.Top stacks last-added at the top, so add in reverse order
        for (int i = orderedTopToBottom.Length - 1; i >= 0; i--)
        {
            var ctrl = orderedTopToBottom[i];
            ctrl.Dock = DockStyle.Top;
            container.Controls.Add(ctrl);
            if (i > 0)
            {
                container.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 14, BackColor = Color.Transparent });
            }
        }
    }

    private static TableLayoutPanel StackVertical(params Control[] items)
    {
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

        for (int i = 0; i < items.Length; i++)
        {
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (items[i].Margin.Bottom == 0 && i < items.Length - 1)
            {
                items[i].Margin = new Padding(items[i].Margin.Left, items[i].Margin.Top, items[i].Margin.Right, 8);
            }
            stack.Controls.Add(items[i], 0, i);
        }
        return stack;
    }

    private static FlowLayoutPanel CreateHorizontalRow(params Control[] items)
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
        foreach (var item in items) flow.Controls.Add(item);
        return flow;
    }

    private static TableLayoutPanel CreateTwoColGrid(int leftColWidth)
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, leftColWidth));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return grid;
    }

    private static void AddGridRow(TableLayoutPanel grid, Control left, Control right)
    {
        left.Margin = new Padding(0, 8, 12, 8);
        right.Margin = new Padding(0, 4, 0, 8);
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(left, 0, row);
        grid.Controls.Add(right, 1, row);
    }

    private static Label CreateRowLabel(string text) => new()
    {
        Text = text,
        ForeColor = Theme.TextSecondary,
        Font = Theme.FontBodyBold,
        AutoSize = true,
        Anchor = AnchorStyles.Left
    };

    private static Label CreateInlineUnit(string text) => new()
    {
        Text = text,
        ForeColor = Theme.TextSecondary,
        Font = Theme.FontBody,
        AutoSize = true,
        Padding = new Padding(2, 5, 0, 0)
    };

    private static Label CreateSideStatusLabel(string text, Color color) => new()
    {
        Text = text,
        ForeColor = color,
        Font = Theme.FontSmall,
        AutoSize = true,
        Margin = new Padding(0, 2, 0, 3)
    };

    private static Button CreateSidebarNavButton(string text, bool active)
    {
        var btn = new Button
        {
            Text = "  " + text,
            Width = 198,
            Height = 36,
            TextAlign = ContentAlignment.MiddleLeft,
            FlatStyle = FlatStyle.Flat,
            Font = Theme.FontBodyBold,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 0, 4)
        };
        StyleSidebarButton(btn, active);
        return btn;
    }

    private static void StyleSidebarButton(Button btn, bool active)
    {
        btn.BackColor = active ? Theme.Blend(Theme.BgSidebar, Theme.AccentCyan, 0.18) : Theme.BgSidebar;
        btn.ForeColor = active ? Theme.TextPrimary : Theme.TextSecondary;
        btn.FlatAppearance.BorderColor = active ? Theme.AccentCyan : Theme.BgSidebar;
        btn.FlatAppearance.BorderSize = active ? 1 : 0;
        btn.FlatAppearance.MouseOverBackColor = active
            ? Theme.Blend(Theme.BgSidebar, Theme.AccentCyan, 0.25)
            : Theme.BgCard;
    }

    private static Button CreateMiniSimButton(string text, Action onClick)
    {
        var btn = new Button
        {
            Text = text,
            Width = 178,
            Height = 28,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.BgControl,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontSmall,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 0, 4)
        };
        btn.FlatAppearance.BorderColor = Theme.Border;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UnregisterGlobalHotkeys();
            _telemetryTimer.Dispose();
            _ownedFormIcon?.Dispose();
            _ownedFormIcon = null;
        }
        base.Dispose(disposing);
    }
}
