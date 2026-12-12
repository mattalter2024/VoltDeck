using System.Drawing;
using VoltDeck.App.UI.Controls;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App.UI;

/// <summary>
/// Clean, at-a-glance Overview landing page showing live CPU & GPU temperatures,
/// dual-fan RPM & duty speeds, active fan curve settings & live graphs, and a full
/// summary of current hardware, display, keyboard, profile, and tuning settings.
/// </summary>
internal sealed class OverviewPanel : Panel
{
    private sealed class MetricTile
    {
        public Panel Container { get; }
        public Label TitleLabel { get; }
        public Label ValueLabel { get; }
        public Label SubLabel { get; }
        public Panel BarPanel { get; }
        public int FillPercent { get; set; }
        public Color FillColor { get; set; } = Theme.AccentCyan;

        public MetricTile(string title, Color initialColor)
        {
            FillColor = initialColor;
            Container = new Panel
            {
                Dock = DockStyle.Fill,
                Height = 96,
                BackColor = Theme.BgControl,
                Padding = new Padding(14, 10, 14, 10)
            };
            Container.Paint += (s, e) =>
            {
                if (s is Control c)
                {
                    using var pen = new Pen(Theme.Border, 1f);
                    e.Graphics.DrawRectangle(pen, 0, 0, c.Width - 1, c.Height - 1);
                }
            };

            var topRow = new Panel
            {
                Dock = DockStyle.Top,
                Height = 30,
                BackColor = Theme.BgControl
            };

            ValueLabel = new Label
            {
                Text = "—",
                Font = Theme.FontPageTitle,
                ForeColor = initialColor,
                AutoSize = true,
                Dock = DockStyle.Right,
                TextAlign = ContentAlignment.MiddleRight
            };

            TitleLabel = new Label
            {
                Text = title,
                Font = Theme.FontBodyBold,
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };

            topRow.Controls.Add(TitleLabel);
            topRow.Controls.Add(ValueLabel);

            SubLabel = new Label
            {
                Text = "Reading sensor...",
                Font = Theme.FontSmall,
                ForeColor = Theme.TextMuted,
                Dock = DockStyle.Top,
                Height = 22,
                AutoEllipsis = true
            };

            BarPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 8,
                BackColor = Theme.BgWindow
            };
            BarPanel.Paint += (s, e) =>
            {
                if (s is not Control c) return;
                using var bg = new SolidBrush(Theme.BgWindow);
                e.Graphics.FillRectangle(bg, 0, 0, c.Width, c.Height);
                int w = (int)Math.Round(c.Width * (Math.Clamp(FillPercent, 0, 100) / 100.0));
                if (w > 0)
                {
                    using var fg = new SolidBrush(FillColor);
                    e.Graphics.FillRectangle(fg, 0, 0, w, c.Height);
                }
            };

            Container.Controls.Add(SubLabel);
            Container.Controls.Add(topRow);
            Container.Controls.Add(BarPanel);
        }

        public void Set(string value, string subtitle, int fillPercent, Color accentColor)
        {
            ValueLabel.Text = value;
            ValueLabel.ForeColor = accentColor;
            SubLabel.Text = subtitle;
            FillPercent = Math.Clamp(fillPercent, 0, 100);
            FillColor = accentColor;
            BarPanel.Invalidate();
        }
    }

    // Live Thermal & Fan tiles
    private readonly MetricTile _cpuTempTile;
    private readonly MetricTile _gpuTempTile;
    private readonly MetricTile _cpuFanTile;
    private readonly MetricTile _gpuFanTile;
    private readonly Label _extraProbesLabel;

    // Fan Curve Overview card
    private readonly Label _fanCurveStatusLabel;
    private readonly Label _fanFailsafeLabel;
    private readonly FanCurveChartControl _cpuCurvePreview;
    private readonly FanCurveChartControl _gpuCurvePreview;
    private readonly Label _cpuCurvePointsLabel;
    private readonly Label _gpuCurvePointsLabel;

    // Current Settings summary labels
    private readonly Label _valPower;
    private readonly Label _valAutomation;
    private readonly Label _valGpu;
    private readonly Label _valDisplay;
    private readonly Label _valKeyboard;
    private readonly Panel _kbSwatchMini;
    private readonly Label _valTuning;

    public OverviewPanel()
    {
        Dock = DockStyle.Fill;
        AutoScroll = true;
        BackColor = Theme.BgWindow;
        Padding = new Padding(0, 0, 10, 12);

        Theme.CreatePageHeader(
            "System Overview",
            "Live CPU & GPU temperatures, fan RPMs, active fan curve settings, and current power configuration at a glance.",
            out var header);

        // ==========================================================
        // CARD 1: LIVE CPU / GPU TEMPERATURES & FAN SPEEDS
        // ==========================================================
        var liveCard = new SectionCard(
            "Live Thermals & Fan Speeds",
            "Real-time CPU & GPU temperature probes and dual-fan tachometer telemetry.");

        var metricsGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = Theme.BgCard,
            Margin = new Padding(0)
        };
        metricsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        metricsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        metricsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        metricsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _cpuTempTile = new MetricTile("CPU Temperature", Theme.AccentCyan);
        _gpuTempTile = new MetricTile("GPU Temperature", Theme.AccentEmerald);
        _cpuFanTile = new MetricTile("CPU Fan (FAN1)", Theme.AccentCyan);
        _gpuFanTile = new MetricTile("GPU Fan (FAN2)", Theme.AccentEmerald);

        _cpuTempTile.Container.Margin = new Padding(0, 0, 6, 10);
        _gpuTempTile.Container.Margin = new Padding(6, 0, 0, 10);
        _cpuFanTile.Container.Margin = new Padding(0, 0, 6, 4);
        _gpuFanTile.Container.Margin = new Padding(6, 0, 0, 4);

        metricsGrid.Controls.Add(_cpuTempTile.Container, 0, 0);
        metricsGrid.Controls.Add(_gpuTempTile.Container, 1, 0);
        metricsGrid.Controls.Add(_cpuFanTile.Container, 0, 1);
        metricsGrid.Controls.Add(_gpuFanTile.Container, 1, 1);

        _extraProbesLabel = new Label
        {
            AutoSize = true,
            Font = Theme.FontSmall,
            ForeColor = Theme.TextSecondary,
            Text = "Additional probes: Scanning...",
            Margin = new Padding(0, 8, 0, 4)
        };

        var openFansBtn = Theme.CreateActionButton("Open Fans & Temps →", Theme.AccentCyan);
        openFansBtn.Click += (_, _) => NavigateToPageRequested?.Invoke(this, 2);

        var restoreAutoBtn = Theme.CreateActionButton("Restore BIOS Auto Fans", Theme.AccentEmerald);
        restoreAutoBtn.Click += (_, _) => RestoreAutoFansRequested?.Invoke(this, EventArgs.Empty);

        var refreshBtn = Theme.CreateActionButton("Refresh Now");
        refreshBtn.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);

        liveCard.Body.Controls.Add(StackVertical(
            metricsGrid,
            _extraProbesLabel,
            CreateFlowRow(openFansBtn, restoreAutoBtn, refreshBtn)));

        // ==========================================================
        // CARD 2: ACTIVE FAN CURVE SETTINGS
        // ==========================================================
        var curveCard = new SectionCard(
            "Current Fan Curve Settings",
            "Active cooling mode, hysteresis, safety rules, and live CPU & GPU fan curve graphs.");

        _fanCurveStatusLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(660, 0),
            Font = Theme.FontBody,
            ForeColor = Theme.TextPrimary,
            Text = "Mode: Auto (BIOS)  •  Hysteresis: 3°C  •  Restore Auto on Exit: ON"
        };

        _fanFailsafeLabel = new Label
        {
            AutoSize = true,
            Font = Theme.FontBodyBold,
            ForeColor = Theme.AccentRose,
            Text = "THERMAL FAILSAFE ACTIVE — High temperature floor enforced.",
            Visible = false
        };

        var curvesGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = Theme.BgCard,
            Margin = new Padding(0, 4, 0, 4)
        };
        curvesGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        curvesGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        curvesGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        curvesGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        curvesGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var cpuCurveHdr = new Label
        {
            Text = "CPU FAN CURVE",
            Font = Theme.FontSmall,
            ForeColor = Theme.AccentCyan,
            AutoSize = true,
            Margin = new Padding(0, 0, 6, 4)
        };
        var gpuCurveHdr = new Label
        {
            Text = "GPU FAN CURVE",
            Font = Theme.FontSmall,
            ForeColor = Theme.AccentEmerald,
            AutoSize = true,
            Margin = new Padding(6, 0, 0, 4)
        };

        _cpuCurvePreview = new FanCurveChartControl
        {
            Dock = DockStyle.Fill,
            Height = 158,
            ReadOnly = true,
            Margin = new Padding(0, 0, 6, 4)
        };
        _gpuCurvePreview = new FanCurveChartControl
        {
            Dock = DockStyle.Fill,
            Height = 158,
            ReadOnly = true,
            IsGpuCurve = true,
            Margin = new Padding(6, 0, 0, 4)
        };

        _cpuCurvePointsLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(320, 0),
            Font = Theme.FontMono,
            ForeColor = Theme.TextMuted,
            Margin = new Padding(0, 2, 6, 4)
        };
        _gpuCurvePointsLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(320, 0),
            Font = Theme.FontMono,
            ForeColor = Theme.TextMuted,
            Margin = new Padding(6, 2, 0, 4)
        };

        curvesGrid.Controls.Add(cpuCurveHdr, 0, 0);
        curvesGrid.Controls.Add(gpuCurveHdr, 1, 0);
        curvesGrid.Controls.Add(_cpuCurvePreview, 0, 1);
        curvesGrid.Controls.Add(_gpuCurvePreview, 1, 1);
        curvesGrid.Controls.Add(_cpuCurvePointsLabel, 0, 2);
        curvesGrid.Controls.Add(_gpuCurvePointsLabel, 1, 2);

        var editCurvesBtn = Theme.CreateActionButton("Edit Fan Curves →", Theme.AccentCyan);
        editCurvesBtn.Click += (_, _) => NavigateToPageRequested?.Invoke(this, 2);

        var modeAutoBtn = Theme.CreateActionButton("Auto (BIOS)");
        modeAutoBtn.Click += (_, _) => FanModeSelected?.Invoke(this, FanControlMode.Auto);

        var modeCustomBtn = Theme.CreateActionButton("Use Custom Curve", Theme.AccentAmber);
        modeCustomBtn.Click += (_, _) => FanModeSelected?.Invoke(this, FanControlMode.CustomCurve);

        var modeTurboBtn = Theme.CreateActionButton("Turbo 100%", Theme.AccentRose);
        modeTurboBtn.Click += (_, _) => FanModeSelected?.Invoke(this, FanControlMode.Turbo);

        curveCard.Body.Controls.Add(StackVertical(
            _fanCurveStatusLabel,
            _fanFailsafeLabel,
            curvesGrid,
            CreateFlowRow(editCurvesBtn, modeAutoBtn, modeCustomBtn, modeTurboBtn)));

        // ==========================================================
        // CARD 3: CURRENT SETTINGS SUMMARY
        // ==========================================================
        var settingsCard = new SectionCard(
            "Current Settings Summary",
            "Active hardware state across power, graphics, display, keyboard RGB, and safe CPU/GPU tuning.");

        var summaryGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Theme.BgCard,
            Margin = new Padding(0)
        };
        summaryGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165));
        summaryGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _valPower = CreateValueLabel("Detecting...");
        _valAutomation = CreateValueLabel("Detecting...");
        _valGpu = CreateValueLabel("Detecting...");
        _valDisplay = CreateValueLabel("Detecting...");
        _valKeyboard = CreateValueLabel("Detecting...");
        _valTuning = CreateValueLabel("Detecting...");

        _kbSwatchMini = new Panel
        {
            Width = 14,
            Height = 14,
            BackColor = Theme.AccentCyan,
            Margin = new Padding(0, 3, 8, 0)
        };
        var kbValRow = CreateFlowRow(_kbSwatchMini, _valKeyboard);

        AddSummaryRow(summaryGrid, "Power & Plan", _valPower);
        AddSummaryRow(summaryGrid, "Profile Automation", _valAutomation);
        AddSummaryRow(summaryGrid, "Graphics (GPU)", _valGpu);
        AddSummaryRow(summaryGrid, "Display Panel", _valDisplay);
        AddSummaryRow(summaryGrid, "Keyboard RGB", kbValRow);
        AddSummaryRow(summaryGrid, "Safe Tuning", _valTuning);

        var jumpGpuBtn = Theme.CreateActionButton("GPU Control →");
        jumpGpuBtn.Click += (_, _) => NavigateToPageRequested?.Invoke(this, 1);

        var jumpDisplayBtn = Theme.CreateActionButton("Display →");
        jumpDisplayBtn.Click += (_, _) => NavigateToPageRequested?.Invoke(this, 3);

        var jumpKbBtn = Theme.CreateActionButton("Keyboard RGB →");
        jumpKbBtn.Click += (_, _) => NavigateToPageRequested?.Invoke(this, 4);

        var jumpProfilesBtn = Theme.CreateActionButton("AC / Battery Profiles →");
        jumpProfilesBtn.Click += (_, _) => NavigateToPageRequested?.Invoke(this, 5);

        var jumpTuningBtn = Theme.CreateActionButton("Safe Tuning →");
        jumpTuningBtn.Click += (_, _) => NavigateToPageRequested?.Invoke(this, 6);

        settingsCard.Body.Controls.Add(StackVertical(
            summaryGrid,
            CreateFlowRow(jumpGpuBtn, jumpDisplayBtn, jumpKbBtn, jumpProfilesBtn, jumpTuningBtn)));

        // ==========================================================
        // CARD 4: QUICK ACTIONS
        // ==========================================================
        var quickCard = new SectionCard(
            "Quick Actions",
            "Instant one-click GPU and power profile toggles without leaving the Overview.");

        var qEco = Theme.CreateActionButton("GPU: Eco (dGPU Off)", Theme.AccentEmerald);
        qEco.Click += (_, _) => GpuModeSelected?.Invoke(this, GpuMode.Eco);

        var qStd = Theme.CreateActionButton("GPU: Standard (Hybrid)", Theme.AccentCyan);
        qStd.Click += (_, _) => GpuModeSelected?.Invoke(this, GpuMode.Standard);

        var qPerf = Theme.CreateActionButton("GPU: Performance", Theme.AccentRose);
        qPerf.Click += (_, _) => GpuModeSelected?.Invoke(this, GpuMode.Performance);

        var qAc = Theme.CreateActionButton("Apply AC Profile", Theme.AccentCyan);
        qAc.Click += (_, _) => ApplyProfileRequested?.Invoke(this, PowerSource.PluggedIn);

        var qDc = Theme.CreateActionButton("Apply Battery Profile", Theme.AccentEmerald);
        qDc.Click += (_, _) => ApplyProfileRequested?.Invoke(this, PowerSource.OnBattery);

        quickCard.Body.Controls.Add(CreateFlowRow(qEco, qStd, qPerf, qAc, qDc));

        AddTopStack(this, header, liveCard, curveCard, settingsCard, quickCard);
    }

    public event EventHandler<int>? NavigateToPageRequested;
    public event EventHandler<GpuMode>? GpuModeSelected;
    public event EventHandler<FanControlMode>? FanModeSelected;
    public event EventHandler<PowerSource>? ApplyProfileRequested;
    public event EventHandler? RestoreAutoFansRequested;
    public event EventHandler? RefreshRequested;

    public void UpdateOverview(
        PowerStatusInfo power,
        IReadOnlyList<GpuAdapterInfo> adapters,
        GpuMode gpuMode,
        DisplayInfo display,
        KeyboardBacklightSettings? kbCfg,
        KeyboardBacklightStatus? kbStatus,
        ThermalTelemetrySnapshot? thermal,
        AppSettings settings,
        HardwarePreCheckReport preCheck,
        bool isManualOverride)
    {
        // --- 1. Live Thermals & Fans ---
        UpdateThermalAndFanSection(thermal, adapters, gpuMode, settings.Fans, preCheck);

        // --- 2. Current Settings Summary ---
        string powerSrc = power.PowerSource switch
        {
            PowerSource.PluggedIn => power.HasBattery ? $"Plugged In (AC) • {power.BatteryPercent}%{(power.IsCharging ? " Charging" : "")}" : "Plugged In (AC)",
            PowerSource.OnBattery => power.BatteryLifeRemainingMinutes.HasValue
                ? $"On Battery • {power.BatteryPercent}% (~{power.BatteryLifeRemainingMinutes / 60}h {power.BatteryLifeRemainingMinutes % 60}m left)"
                : $"On Battery • {power.BatteryPercent}%",
            _ => "Unknown"
        };
        _valPower.Text = $"{powerSrc}   |   Plan: {power.ActivePowerPlan}";
        _valPower.ForeColor = power.PowerSource == PowerSource.OnBattery ? Theme.AccentAmber : Theme.AccentCyan;

        var autoParts = new List<string>
        {
            settings.AutoSwitchOnPowerChange ? "Auto AC/Battery Switch: ON" : "Auto AC/Battery Switch: OFF",
            settings.EnableLowBatteryGuard ? $"Low-Battery Guard: ≤{settings.LowBatteryThresholdPercent}%" : "Low-Battery Guard: OFF"
        };
        if (isManualOverride) autoParts.Add("Manual Override Active");
        _valAutomation.Text = string.Join("   •   ", autoParts);
        _valAutomation.ForeColor = isManualOverride ? Theme.AccentAmber : Theme.TextPrimary;

        var dgpu = adapters.FirstOrDefault(a => a.Role == GpuRole.Discrete);
        if (dgpu is null)
        {
            _valGpu.Text = $"{gpuMode}   •   Integrated GPU only";
            _valGpu.ForeColor = Theme.TextSecondary;
        }
        else if (!dgpu.IsEnabled)
        {
            _valGpu.Text = $"Eco (dGPU Disabled ~0 W)   •   {dgpu.Name} is OFF";
            _valGpu.ForeColor = Theme.AccentEmerald;
        }
        else
        {
            var capStr = dgpu.CurrentPowerLimitWatts.HasValue ? $"   •   TGP Cap: {dgpu.CurrentPowerLimitWatts} W" : "";
            var drawStr = dgpu.PowerDrawWatts.HasValue ? $" ({dgpu.PowerDrawWatts:0.0} W)" : "";
            _valGpu.Text = $"{gpuMode}   •   {dgpu.Name}{drawStr}{capStr}";
            _valGpu.ForeColor = gpuMode == GpuMode.Performance ? Theme.AccentRose : Theme.AccentCyan;
        }

        int activeSleep = power.PowerSource == PowerSource.OnBattery ? display.DisplaySleepDcMinutes : display.DisplaySleepAcMinutes;
        string sleepStr = activeSleep == 0 ? "Never" : $"{activeSleep} min";
        string brightStr = display.BrightnessPercent.HasValue ? $"{display.BrightnessPercent}%" : "External";
        _valDisplay.Text = $"{display.Width}×{display.Height} @ {display.CurrentRefreshRateHz} Hz   •   Brightness: {brightStr}   •   Sleep: {sleepStr}";

        if (kbCfg is not null && kbStatus is not null)
        {
            string timeoutStr = kbCfg.IdleTimeoutSeconds == 0 ? "Never" : $"{kbCfg.IdleTimeoutSeconds}s idle";
            string kbState = kbStatus.IsTimedOut ? " (Idle Off)" : (kbStatus.IsManuallyOff ? " (Manually Off)" : "");
            _valKeyboard.Text = $"{kbCfg.Mode}{kbState}   •   {kbCfg.ColorHex} @ {kbCfg.BrightnessPercent}%   •   Timeout: {timeoutStr}";
            var c = kbStatus.EffectiveColor;
            _kbSwatchMini.BackColor = (c.R + c.G + c.B > 12) ? Color.FromArgb(c.R, c.G, c.B) : Theme.BgWindow;
        }
        else
        {
            _valKeyboard.Text = "Not initialized";
        }

        var t = settings.Tuning;
        if (!t.TuningUnlockedByUser)
        {
            _valTuning.Text = $"Locked (Stock)   •   CPU Boost: {t.CpuBoostMode}   •   Confirm Pre-Check to unlock undervolt/OC";
            _valTuning.ForeColor = Theme.TextSecondary;
        }
        else
        {
            var tuningParts = new List<string> { $"CPU Boost: {t.CpuBoostMode}" };
            if (t.ApplyCpuUndervolt) tuningParts.Add($"AMD CO: {t.CurveOptimizerAllCore}");
            if (t.ApplyCpuTdpLimits) tuningParts.Add($"TDP: {t.CpuSustainedPowerWatts}W/{t.CpuBoostPowerWatts}W");
            if (t.ApplyCpuTempLimit) tuningParts.Add($"Tctl: {t.CpuTempLimitC}°C");
            if (t.ApplyGpuClockOffsets) tuningParts.Add($"GPU: {t.GpuCoreClockOffsetMHz:+#;-#;0}/{t.GpuMemoryClockOffsetMHz:+#;-#;0} MHz");
            if (t.ApplyGpuCoreClockCap) tuningParts.Add($"GPU Cap: {t.GpuMaxCoreClockMHz} MHz");
            if (settings.PendingTuningCrashGuard) tuningParts.Add("Crash-Guard Armed");
            _valTuning.Text = string.Join("   •   ", tuningParts);
            _valTuning.ForeColor = settings.PendingTuningCrashGuard ? Theme.AccentAmber : Theme.AccentEmerald;
        }
    }

    public void UpdateThermalAndFanSection(
        ThermalTelemetrySnapshot? thermal,
        IReadOnlyList<GpuAdapterInfo> adapters,
        GpuMode gpuMode,
        FanCurveSettings fanSettings,
        HardwarePreCheckReport preCheck)
    {
        var dgpu = adapters.FirstOrDefault(a => a.Role == GpuRole.Discrete);
        bool dgpuOff = gpuMode == GpuMode.Eco || dgpu is { IsEnabled: false };

        // CPU Temp Tile
        var cpuProbe = thermal?.Probes.FirstOrDefault(p => p.Kind == ThermalProbeKind.Cpu);
        if (cpuProbe is { IsAvailable: true, TemperatureC: not null })
        {
            double t = cpuProbe.TemperatureC.Value;
            _cpuTempTile.Set(
                $"{t:0.0} °C",
                $"{cpuProbe.Source}  •  {Shorten(preCheck.CpuName, 36)}",
                TempToPercent(t),
                TempColor(t));
        }
        else
        {
            _cpuTempTile.Set("—", cpuProbe?.StatusNote ?? "No CPU thermal sensor exposed", 0, Theme.TextMuted);
        }

        // GPU Temp Tile
        var gpuProbe = thermal?.Probes.FirstOrDefault(p => p.Kind == ThermalProbeKind.Gpu);
        double? gpuTemp = gpuProbe is { IsAvailable: true } ? gpuProbe.TemperatureC : dgpu?.TemperatureC;
        if (dgpuOff)
        {
            _gpuTempTile.Set("OFF (Eco)", "Discrete GPU disabled (~0 W battery savings)", 0, Theme.AccentEmerald);
        }
        else if (gpuTemp.HasValue)
        {
            string src = gpuProbe?.Source ?? "NVIDIA dGPU";
            _gpuTempTile.Set(
                $"{gpuTemp.Value:0.0} °C",
                dgpu is not null ? $"{src}  •  {Shorten(dgpu.Name, 32)}" : src,
                TempToPercent(gpuTemp.Value),
                TempColor(gpuTemp.Value));
        }
        else
        {
            _gpuTempTile.Set("—", gpuProbe?.StatusNote ?? "GPU sleeping / no sensor", 0, Theme.TextMuted);
        }

        // CPU & GPU Fan Tiles
        var cpuFan = thermal?.Fans.Count > 0 ? thermal.Fans[0] : null;
        var gpuFan = thermal?.Fans.Count > 1 ? thermal.Fans[1] : null;

        if (cpuFan is not null)
        {
            int duty = cpuFan.DutyPercent ?? (cpuFan.Rpm > 0 ? (int)Math.Round(cpuFan.Rpm / 60.0) : 0);
            string val = cpuFan.Rpm > 0 ? $"{cpuFan.Rpm:N0} RPM" : (cpuFan.DutyPercent.HasValue ? $"{cpuFan.DutyPercent}%" : "0 RPM");
            string sub = cpuFan.DutyPercent.HasValue ? $"{cpuFan.DutyPercent}% duty  •  {cpuFan.ModeLabel}" : cpuFan.ModeLabel;
            _cpuFanTile.Set(val, sub, duty, DutyColor(duty));
        }
        else
        {
            _cpuFanTile.Set("BIOS Auto", "Waiting for fan telemetry...", 0, Theme.TextMuted);
        }

        if (gpuFan is not null)
        {
            int duty = gpuFan.DutyPercent ?? (gpuFan.Rpm > 0 ? (int)Math.Round(gpuFan.Rpm / 60.0) : 0);
            string val = gpuFan.Rpm > 0 ? $"{gpuFan.Rpm:N0} RPM" : (dgpuOff ? "0 RPM (Eco)" : (gpuFan.DutyPercent.HasValue ? $"{gpuFan.DutyPercent}%" : "0 RPM"));
            string sub = gpuFan.DutyPercent.HasValue ? $"{gpuFan.DutyPercent}% duty  •  {gpuFan.ModeLabel}" : gpuFan.ModeLabel;
            _gpuFanTile.Set(val, sub, duty, dgpuOff && gpuFan.Rpm == 0 ? Theme.AccentEmerald : DutyColor(duty));
        }
        else
        {
            _gpuFanTile.Set(dgpuOff ? "0 RPM (Eco)" : "BIOS Auto", "No secondary fan tachometer reported", 0, Theme.TextMuted);
        }

        // Extra probes line (NVMe, Chassis, Battery)
        var extras = thermal?.Probes
            .Where(p => p.Kind is not ThermalProbeKind.Cpu and not ThermalProbeKind.Gpu && p.IsAvailable && p.TemperatureC.HasValue)
            .Select(p => $"{p.Name}: {p.TemperatureC:0}°C")
            .ToList() ?? [];

        _extraProbesLabel.Text = extras.Count > 0
            ? "Additional Probes:   " + string.Join("   •   ", extras)
            : $"Thermal Backend: {thermal?.FanBackendName ?? "Windows Standard Sensors"}";

        // Active Fan Curve summary & live graphs
        var activeMode = thermal?.ActiveMode ?? fanSettings.Mode;
        var cpuCurve = ResolveDisplayCurve(activeMode, fanSettings, isGpu: false);
        var gpuCurve = ResolveDisplayCurve(activeMode, fanSettings, isGpu: true);

        string targetStr = thermal?.TargetCpuDutyPercent.HasValue == true
            ? $"   •   Live Target: CPU {thermal.TargetCpuDutyPercent}% / GPU {thermal.TargetGpuDutyPercent ?? thermal.TargetCpuDutyPercent}%"
            : "";

        _fanCurveStatusLabel.Text =
            $"Active Mode: {activeMode}   •   Hysteresis: {fanSettings.HysteresisC}°C   •   " +
            $"Curves: {(fanSettings.LinkCpuAndGpuCurves ? "Linked (GPU follows CPU)" : "Independent")}   •   " +
            $"Exit Failsafe: {(fanSettings.RestoreAutoOnExit ? "Restore BIOS Auto" : "Keep Manual")}{targetStr}";
        _fanFailsafeLabel.Visible = thermal?.ThermalFailsafeActive == true;

        _cpuCurvePreview.SetCurve(cpuCurve, isGpu: false);
        _cpuCurvePreview.LiveTemperatureC = thermal?.CpuTemperatureC;
        _gpuCurvePreview.SetCurve(fanSettings.LinkCpuAndGpuCurves ? cpuCurve : gpuCurve, isGpu: true);
        _gpuCurvePreview.LiveTemperatureC = dgpuOff ? null : gpuTemp;

        _cpuCurvePointsLabel.Text = string.Join("  |  ", cpuCurve.Select(p => $"{p.TemperatureC}°C→{p.FanSpeedPercent}%"));
        var displayGpuCurve = fanSettings.LinkCpuAndGpuCurves ? cpuCurve : gpuCurve;
        _gpuCurvePointsLabel.Text = string.Join("  |  ", displayGpuCurve.Select(p => $"{p.TemperatureC}°C→{p.FanSpeedPercent}%"));
    }

    private static List<FanCurvePoint> ResolveDisplayCurve(FanControlMode mode, FanCurveSettings cfg, bool isGpu) => mode switch
    {
        FanControlMode.Silent => isGpu ? FanCurveSettings.CreateQuietGpuCurve() : FanCurveSettings.CreateQuietCpuCurve(),
        FanControlMode.Turbo => FanCurveSettings.CreateMaxCoolingCurve(),
        FanControlMode.CustomCurve => isGpu ? cfg.GpuCurve : cfg.CpuCurve,
        _ => isGpu ? FanCurveSettings.CreateBalancedGpuCurve() : FanCurveSettings.CreateBalancedCpuCurve()
    };

    private static int TempToPercent(double tempC) =>
        Math.Clamp((int)Math.Round((tempC - 20.0) / 80.0 * 100.0), 4, 100);

    private static Color TempColor(double tempC) =>
        tempC >= 86 ? Theme.AccentRose :
        tempC >= 75 ? Theme.AccentAmber :
        tempC >= 60 ? Theme.AccentCyan :
        Theme.AccentEmerald;

    private static Color DutyColor(int duty) =>
        duty >= 85 ? Theme.AccentRose :
        duty >= 55 ? Theme.AccentAmber :
        Theme.AccentCyan;

    private static string Shorten(string text, int maxLen) =>
        string.IsNullOrWhiteSpace(text) ? "Unknown" : (text.Length <= maxLen ? text : text[..(maxLen - 1)] + "…");

    private static Label CreateValueLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(500, 0),
        Font = Theme.FontBody,
        ForeColor = Theme.TextPrimary
    };

    private static void AddSummaryRow(TableLayoutPanel grid, string label, Control valueControl)
    {
        var key = new Label
        {
            Text = label,
            AutoSize = true,
            Font = Theme.FontBodyBold,
            ForeColor = Theme.TextSecondary,
            Margin = new Padding(0, 6, 12, 6)
        };
        valueControl.Margin = new Padding(0, 6, 0, 6);
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(key, 0, row);
        grid.Controls.Add(valueControl, 1, row);
    }

    private static void AddTopStack(Control container, params Control[] orderedTopToBottom)
    {
        for (int i = orderedTopToBottom.Length - 1; i >= 0; i--)
        {
            var ctrl = orderedTopToBottom[i];
            ctrl.Dock = DockStyle.Top;
            container.Controls.Add(ctrl);
            if (i > 0)
            {
                container.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 14, BackColor = Theme.BgWindow });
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
            BackColor = Theme.BgCard,
            Margin = new Padding(0)
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < items.Length; i++)
        {
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (items[i].Margin.Bottom == 0 && i < items.Length - 1)
            {
                items[i].Margin = new Padding(items[i].Margin.Left, items[i].Margin.Top, items[i].Margin.Right, 10);
            }
            stack.Controls.Add(items[i], 0, i);
        }
        return stack;
    }

    private static FlowLayoutPanel CreateFlowRow(params Control[] items)
    {
        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            BackColor = Theme.BgCard,
            Margin = new Padding(0)
        };
        foreach (var item in items) flow.Controls.Add(item);
        return flow;
    }
}
