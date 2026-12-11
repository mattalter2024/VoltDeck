using System.Drawing;
using VoltDeck.App.UI.Controls;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App.UI;

/// <summary>
/// Dedicated Fans & Temps page: live CPU/GPU fan RPM & duty gauges, color-coded multi-sensor
/// temperature probes, fan mode selector, and interactive G-Helper-style CPU/GPU curve editor.
/// </summary>
internal sealed class FansAndThermalPanel : Panel
{
    private readonly Label _backendBadgeLabel;
    private readonly Label _failsafeBanner;
    private readonly TableLayoutPanel _fansHost;
    private readonly TableLayoutPanel _probesHost;

    private readonly SegmentedButtonGroup<FanControlMode> _fanModeSelector;
    private readonly CheckBox _restoreAutoOnExitCheck;
    private readonly CheckBox _linkCurvesCheck;
    private readonly ComboBox _hysteresisCombo;

    private readonly Button _cpuCurveTabBtn;
    private readonly Button _gpuCurveTabBtn;
    private readonly FanCurveChartControl _curveChart;
    private readonly Label _curveSummaryLabel;

    private FanCurveSettings _workingSettings = new();
    private ThermalTelemetrySnapshot? _lastSnapshot;
    private bool _editingGpuCurve;
    private bool _suppressEvents;

    private static readonly int[] HysteresisOptions = [0, 2, 3, 5];

    public FansAndThermalPanel()
    {
        Dock = DockStyle.Fill;
        AutoScroll = true;
        BackColor = Theme.BgWindow;
        Padding = new Padding(0, 0, 10, 12);

        Theme.CreatePageHeader(
            "Fans & Temperature Probes",
            "Live CPU/GPU fan RPM telemetry, multi-sensor temperature probes, and custom thermal fan curves with BIOS Auto failsafe.",
            out var header);

        // ==========================================================
        // CARD 1: LIVE FAN STATUS
        // ==========================================================
        var fanStatusCard = new SectionCard(
            "Live Fan Status",
            "Real-time fan tachometer (RPM) and duty cycle read from Gigabyte ACPI-WMI / system sensors.");

        _backendBadgeLabel = new Label
        {
            AutoSize = true,
            Font = Theme.FontSmall,
            ForeColor = Theme.AccentCyan,
            Text = "Backend: Initializing...",
            Margin = new Padding(0, 0, 0, 8)
        };

        _failsafeBanner = new Label
        {
            AutoSize = true,
            Font = Theme.FontBodyBold,
            ForeColor = Theme.AccentRose,
            Text = "THERMAL FAILSAFE ACTIVE — High temperature detected; cooling floor enforced.",
            Visible = false,
            Margin = new Padding(0, 0, 0, 8)
        };

        _fansHost = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Theme.BgCard,
            Margin = new Padding(0)
        };
        _fansHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _fansHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        fanStatusCard.Body.Controls.Add(StackVertical(_backendBadgeLabel, _failsafeBanner, _fansHost));

        // ==========================================================
        // CARD 2: LIVE TEMPERATURE PROBES
        // ==========================================================
        var probesCard = new SectionCard(
            "Temperature Probes",
            "Live thermal readings across CPU, NVIDIA dGPU (skipped in Eco mode), NVMe storage, ACPI thermal zones, and battery.");

        _probesHost = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Theme.BgCard,
            Margin = new Padding(0)
        };
        _probesHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _probesHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        probesCard.Body.Controls.Add(_probesHost);

        // ==========================================================
        // CARD 3: FAN MODE & SAFETY CONTROLS
        // ==========================================================
        var modeCard = new SectionCard(
            "Cooling Mode & Safety",
            "Switch between BIOS Automatic control, quiet/turbo presets, or your custom curves below.");

        _fanModeSelector = new SegmentedButtonGroup<FanControlMode>();
        _fanModeSelector.SetOptions(
            [
                new(FanControlMode.Auto, "Auto (BIOS)", Theme.AccentCyan),
                new(FanControlMode.Silent, "Silent", Theme.AccentEmerald),
                new(FanControlMode.Balanced, "Balanced", Theme.AccentCyan),
                new(FanControlMode.Turbo, "Turbo 100%", Theme.AccentRose),
                new(FanControlMode.CustomCurve, "Custom Curve", Theme.AccentAmber)
            ],
            minButtonWidth: 118,
            buttonHeight: 42);
        _fanModeSelector.SelectionChanged += (_, mode) =>
        {
            if (_suppressEvents) return;
            _workingSettings.Mode = mode;
            ApplyFanSettingsRequested?.Invoke(this, ReadSettings());
        };

        var applyBtn = Theme.CreateActionButton("Apply Fan Curve Now", Theme.AccentCyan);
        applyBtn.Click += (_, _) =>
        {
            _workingSettings.Mode = FanControlMode.CustomCurve;
            _suppressEvents = true;
            _fanModeSelector.SetSelected(FanControlMode.CustomCurve, raiseEvent: false);
            _suppressEvents = false;
            ApplyFanSettingsRequested?.Invoke(this, ReadSettings());
        };

        var restoreAutoBtn = Theme.CreateActionButton("Restore BIOS Auto", Theme.AccentEmerald);
        restoreAutoBtn.Click += (_, _) => RestoreAutoFansRequested?.Invoke(this, EventArgs.Empty);

        var refreshBtn = Theme.CreateActionButton("Refresh Sensors");
        refreshBtn.Click += (_, _) => RefreshSensorsRequested?.Invoke(this, EventArgs.Empty);

        _restoreAutoOnExitCheck = new CheckBox
        {
            Text = "Always restore BIOS Auto fan control on exit (recommended)",
            AutoSize = true,
            Checked = true,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontBody,
            Margin = new Padding(0, 8, 16, 4)
        };
        _restoreAutoOnExitCheck.CheckedChanged += (_, _) => OnOptionToggled();

        _linkCurvesCheck = new CheckBox
        {
            Text = "Link GPU fan speed to CPU curve (shared heatpipe)",
            AutoSize = true,
            ForeColor = Theme.TextPrimary,
            Font = Theme.FontBody,
            Margin = new Padding(0, 4, 16, 4)
        };
        _linkCurvesCheck.CheckedChanged += (_, _) => OnOptionToggled();

        var hystLabel = new Label
        {
            Text = "Ramp-down Hysteresis:",
            AutoSize = true,
            ForeColor = Theme.TextSecondary,
            Font = Theme.FontBodyBold,
            Padding = new Padding(0, 5, 6, 0)
        };
        _hysteresisCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 110,
            BackColor = Theme.BgControl,
            ForeColor = Theme.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        foreach (var h in HysteresisOptions)
            _hysteresisCombo.Items.Add(h == 0 ? "0°C (Instant)" : $"{h}°C");
        _hysteresisCombo.SelectedIndex = 2; // 3C default
        _hysteresisCombo.SelectedIndexChanged += (_, _) => OnOptionToggled();

        var hystRow = CreateFlowRow(hystLabel, _hysteresisCombo);

        modeCard.Body.Controls.Add(StackVertical(
            _fanModeSelector,
            CreateFlowRow(applyBtn, restoreAutoBtn, refreshBtn),
            _restoreAutoOnExitCheck,
            _linkCurvesCheck,
            hystRow));

        // ==========================================================
        // CARD 4: INTERACTIVE FAN CURVE EDITOR
        // ==========================================================
        var curveCard = new SectionCard(
            "Custom Fan Curve Editor",
            "Drag any control point to tune temperature vs. fan speed. A safety floor automatically enforces ≥85% cooling at high temperatures.");

        _cpuCurveTabBtn = Theme.CreateActionButton("CPU Fan Curve", Theme.AccentCyan);
        _cpuCurveTabBtn.Click += (_, _) => SelectCurveTab(isGpu: false);

        _gpuCurveTabBtn = Theme.CreateActionButton("GPU Fan Curve", Theme.AccentEmerald);
        _gpuCurveTabBtn.Click += (_, _) => SelectCurveTab(isGpu: true);

        var quietPresetBtn = Theme.CreateActionButton("Quiet Preset");
        quietPresetBtn.Click += (_, _) => LoadCurvePreset("quiet");

        var balPresetBtn = Theme.CreateActionButton("Balanced Preset");
        balPresetBtn.Click += (_, _) => LoadCurvePreset("balanced");

        var coolPresetBtn = Theme.CreateActionButton("Cool Gaming");
        coolPresetBtn.Click += (_, _) => LoadCurvePreset("gaming");

        var maxPresetBtn = Theme.CreateActionButton("Max Cooling", Theme.AccentRose);
        maxPresetBtn.Click += (_, _) => LoadCurvePreset("max");

        _curveChart = new FanCurveChartControl
        {
            Dock = DockStyle.Top,
            Height = 250,
            Margin = new Padding(0, 8, 0, 8)
        };
        _curveChart.CurveChanged += (_, _) =>
        {
            SaveChartIntoWorkingSettings();
            UpdateCurveSummaryLabel();
        };

        _curveSummaryLabel = new Label
        {
            AutoSize = true,
            Font = Theme.FontMono,
            ForeColor = Theme.TextSecondary,
            Margin = new Padding(0, 4, 0, 0)
        };

        var tabAndPresetRow = CreateFlowRow(
            _cpuCurveTabBtn, _gpuCurveTabBtn,
            new Panel { Width = 14, Height = 1, BackColor = Theme.BgCard },
            quietPresetBtn, balPresetBtn, coolPresetBtn, maxPresetBtn);

        curveCard.Body.Controls.Add(StackVertical(tabAndPresetRow, _curveChart, _curveSummaryLabel));

        AddTopStack(this, header, fanStatusCard, probesCard, modeCard, curveCard);

        SelectCurveTab(isGpu: false);
        UpdateCurveSummaryLabel();
    }

    public event EventHandler<FanCurveSettings>? ApplyFanSettingsRequested;
    public event EventHandler? RestoreAutoFansRequested;
    public event EventHandler? RefreshSensorsRequested;

    public void LoadSettings(FanCurveSettings settings)
    {
        _suppressEvents = true;
        try
        {
            _workingSettings = settings.Clone();
            _fanModeSelector.SetSelected(_workingSettings.Mode, raiseEvent: false);
            _restoreAutoOnExitCheck.Checked = _workingSettings.RestoreAutoOnExit;
            _linkCurvesCheck.Checked = _workingSettings.LinkCpuAndGpuCurves;

            int hIdx = Array.IndexOf(HysteresisOptions, _workingSettings.HysteresisC);
            _hysteresisCombo.SelectedIndex = hIdx >= 0 ? hIdx : 2;

            LoadWorkingCurveIntoChart();
            UpdateCurveSummaryLabel();
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    public FanCurveSettings ReadSettings()
    {
        SaveChartIntoWorkingSettings();
        var s = _workingSettings.Clone();
        s.Mode = _fanModeSelector.SelectedValue;
        s.RestoreAutoOnExit = _restoreAutoOnExitCheck.Checked;
        s.LinkCpuAndGpuCurves = _linkCurvesCheck.Checked;
        int idx = Math.Clamp(_hysteresisCombo.SelectedIndex, 0, HysteresisOptions.Length - 1);
        s.HysteresisC = HysteresisOptions[idx];
        return s;
    }

    public void UpdateTelemetry(ThermalTelemetrySnapshot snapshot)
    {
        _lastSnapshot = snapshot;

        _backendBadgeLabel.Text = snapshot.SupportsFanControl
            ? $"Backend: {snapshot.FanBackendName}  •  Active Mode: {snapshot.ActiveMode}"
            : $"Backend: {snapshot.FanBackendName}  •  Live telemetry active (BIOS manages fan speeds)";
        _backendBadgeLabel.ForeColor = snapshot.SupportsFanControl ? Theme.AccentEmerald : Theme.AccentAmber;
        _failsafeBanner.Visible = snapshot.ThermalFailsafeActive;

        // Update live temperature indicator on chart
        _curveChart.LiveTemperatureC = _editingGpuCurve ? snapshot.GpuTemperatureC : snapshot.CpuTemperatureC;

        // Rebuild fan cards cleanly
        _fansHost.SuspendLayout();
        try
        {
            ClearAndDisposeChildren(_fansHost);
            _fansHost.RowStyles.Clear();
            _fansHost.RowCount = 0;

            var fans = snapshot.Fans.Count > 0
                ? snapshot.Fans
                : [new FanChannelStatus("fan-none", "System Fan", 0, null, false, "No tachometer reported")];

            for (int i = 0; i < fans.Count; i++)
            {
                int row = i / 2;
                int col = i % 2;
                if (col == 0)
                {
                    _fansHost.RowCount++;
                    _fansHost.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                }

                var tile = BuildFanTile(fans[i]);
                tile.Margin = new Padding(col == 0 ? 0 : 6, 0, col == 0 ? 6 : 0, 8);
                _fansHost.Controls.Add(tile, col, row);
            }
        }
        finally
        {
            _fansHost.ResumeLayout(true);
        }

        // Rebuild temperature probe tiles
        _probesHost.SuspendLayout();
        try
        {
            ClearAndDisposeChildren(_probesHost);
            _probesHost.RowStyles.Clear();
            _probesHost.RowCount = 0;

            var probes = snapshot.Probes.Count > 0
                ? snapshot.Probes
                : [new ThermalProbeReading("probe-none", "Thermal Sensors", ThermalProbeKind.Other, null, "Unavailable", false, "No thermal probes exposed")];

            for (int i = 0; i < probes.Count; i++)
            {
                int row = i / 2;
                int col = i % 2;
                if (col == 0)
                {
                    _probesHost.RowCount++;
                    _probesHost.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                }

                var tile = BuildProbeTile(probes[i]);
                tile.Margin = new Padding(col == 0 ? 0 : 6, 0, col == 0 ? 6 : 0, 8);
                _probesHost.Controls.Add(tile, col, row);
            }
        }
        finally
        {
            _probesHost.ResumeLayout(true);
        }
    }

    private void SelectCurveTab(bool isGpu)
    {
        SaveChartIntoWorkingSettings();
        _editingGpuCurve = isGpu;

        _cpuCurveTabBtn.BackColor = !isGpu ? Theme.Blend(Theme.BgCard, Theme.AccentCyan, 0.22) : Theme.BgControl;
        _cpuCurveTabBtn.FlatAppearance.BorderSize = !isGpu ? 2 : 1;

        _gpuCurveTabBtn.BackColor = isGpu ? Theme.Blend(Theme.BgCard, Theme.AccentEmerald, 0.22) : Theme.BgControl;
        _gpuCurveTabBtn.FlatAppearance.BorderSize = isGpu ? 2 : 1;

        LoadWorkingCurveIntoChart();
        _curveChart.LiveTemperatureC = _lastSnapshot is null
            ? null
            : (_editingGpuCurve ? _lastSnapshot.GpuTemperatureC : _lastSnapshot.CpuTemperatureC);
        UpdateCurveSummaryLabel();
    }

    private void LoadCurvePreset(string preset)
    {
        if (_editingGpuCurve)
        {
            _workingSettings.GpuCurve = preset switch
            {
                "quiet" => FanCurveSettings.CreateQuietGpuCurve(),
                "gaming" => FanCurveSettings.CreateCoolGamingGpuCurve(),
                "max" => FanCurveSettings.CreateMaxCoolingCurve(),
                _ => FanCurveSettings.CreateBalancedGpuCurve()
            };
        }
        else
        {
            _workingSettings.CpuCurve = preset switch
            {
                "quiet" => FanCurveSettings.CreateQuietCpuCurve(),
                "gaming" => FanCurveSettings.CreateCoolGamingCpuCurve(),
                "max" => FanCurveSettings.CreateMaxCoolingCurve(),
                _ => FanCurveSettings.CreateBalancedCpuCurve()
            };
        }

        LoadWorkingCurveIntoChart();
        UpdateCurveSummaryLabel();
    }

    private void LoadWorkingCurveIntoChart()
    {
        var points = _editingGpuCurve ? _workingSettings.GpuCurve : _workingSettings.CpuCurve;
        _curveChart.SetCurve(points, _editingGpuCurve);
    }

    private void SaveChartIntoWorkingSettings()
    {
        if (_curveChart is null) return;
        var curve = _curveChart.GetCurve();
        if (_editingGpuCurve) _workingSettings.GpuCurve = curve;
        else _workingSettings.CpuCurve = curve;
    }

    private void UpdateCurveSummaryLabel()
    {
        var pts = _curveChart.GetCurve();
        var tag = _editingGpuCurve ? "GPU Curve" : "CPU Curve";
        _curveSummaryLabel.Text = $"{tag}:  " + string.Join("   |   ", pts.Select(p => $"{p.TemperatureC}°C → {p.FanSpeedPercent}%"));
    }

    private void OnOptionToggled()
    {
        if (_suppressEvents) return;
        ApplyFanSettingsRequested?.Invoke(this, ReadSettings());
    }

    private static Panel BuildFanTile(FanChannelStatus fan)
    {
        int duty = Math.Clamp(fan.DutyPercent ?? (fan.Rpm > 0 ? (int)Math.Round(fan.Rpm / 60.0) : 0), 0, 100);
        Color accent = duty >= 85 ? Theme.AccentRose : duty >= 55 ? Theme.AccentAmber : Theme.AccentCyan;

        var tile = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 96,
            BackColor = Theme.BgControl,
            Padding = new Padding(12, 10, 12, 10)
        };
        tile.Paint += (s, e) =>
        {
            if (s is Control c)
            {
                using var pen = new Pen(Theme.Border, 1f);
                e.Graphics.DrawRectangle(pen, 0, 0, c.Width - 1, c.Height - 1);
            }
        };

        var nameLbl = new Label
        {
            Text = fan.Name,
            Font = Theme.FontBodyBold,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Location = new Point(12, 9)
        };

        string rpmText = fan.Rpm > 0
            ? $"{fan.Rpm:N0} RPM"
            : (fan.DutyPercent.HasValue ? $"{fan.DutyPercent}% Duty" : "0 RPM (Idle / BIOS)");
        var rpmLbl = new Label
        {
            Text = rpmText,
            Font = Theme.FontSection,
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Location = new Point(12, 29)
        };

        var detailLbl = new Label
        {
            Text = fan.DutyPercent.HasValue ? $"{fan.DutyPercent}%  •  {fan.ModeLabel}" : fan.ModeLabel,
            Font = Theme.FontSmall,
            ForeColor = Theme.TextMuted,
            AutoSize = true,
            Location = new Point(12, 54)
        };

        var bar = CreateMeterBar(duty, accent);
        bar.Dock = DockStyle.Bottom;

        tile.Controls.AddRange([nameLbl, rpmLbl, detailLbl, bar]);
        return tile;
    }

    private static Panel BuildProbeTile(ThermalProbeReading probe)
    {
        double temp = probe.TemperatureC ?? 0;
        Color color = !probe.IsAvailable || !probe.TemperatureC.HasValue
            ? Theme.TextMuted
            : temp >= 86 ? Theme.AccentRose
            : temp >= 75 ? Theme.AccentAmber
            : temp >= 60 ? Theme.AccentCyan
            : Theme.AccentEmerald;

        int fillPct = probe.IsAvailable && probe.TemperatureC.HasValue
            ? Math.Clamp((int)Math.Round((temp - 20.0) / 80.0 * 100.0), 4, 100)
            : 0;

        var tile = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 82,
            BackColor = Theme.BgControl,
            Padding = new Padding(12, 9, 12, 9)
        };
        tile.Paint += (s, e) =>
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
            Height = 28,
            BackColor = Theme.BgControl
        };

        var tempLbl = new Label
        {
            Text = probe.IsAvailable && probe.TemperatureC.HasValue ? $"{probe.TemperatureC.Value:0.0} °C" : "—",
            Font = Theme.FontSection,
            ForeColor = color,
            AutoSize = true,
            Dock = DockStyle.Right,
            TextAlign = ContentAlignment.MiddleRight
        };

        var nameLbl = new Label
        {
            Text = probe.Name,
            Font = Theme.FontBodyBold,
            ForeColor = Theme.TextPrimary,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };

        topRow.Controls.Add(nameLbl);
        topRow.Controls.Add(tempLbl);

        var srcLbl = new Label
        {
            Text = string.IsNullOrEmpty(probe.StatusNote) ? probe.Source : $"{probe.Source}  •  {probe.StatusNote}",
            Font = Theme.FontSmall,
            ForeColor = Theme.TextMuted,
            Dock = DockStyle.Top,
            Height = 20,
            AutoEllipsis = true
        };

        var bar = CreateMeterBar(fillPct, color);
        bar.Dock = DockStyle.Bottom;

        tile.Controls.Add(srcLbl);
        tile.Controls.Add(topRow);
        tile.Controls.Add(bar);
        return tile;
    }

    private static Panel CreateMeterBar(int percent, Color fillColor)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        var p = new Panel { Height = 8, BackColor = Theme.BgWindow };
        p.Paint += (s, e) =>
        {
            if (s is not Control c) return;
            using var bg = new SolidBrush(Theme.BgWindow);
            e.Graphics.FillRectangle(bg, 0, 0, c.Width, c.Height);
            int w = (int)Math.Round(c.Width * (clamped / 100.0));
            if (w > 0)
            {
                using var fg = new SolidBrush(fillColor);
                e.Graphics.FillRectangle(fg, 0, 0, w, c.Height);
            }
        };
        return p;
    }

    private static void ClearAndDisposeChildren(Control container)
    {
        while (container.Controls.Count > 0)
        {
            var c = container.Controls[0];
            container.Controls.RemoveAt(0);
            c.Dispose();
        }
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
