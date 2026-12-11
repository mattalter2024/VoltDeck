using System.Drawing;
using VoltDeck.App.UI.Controls;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App.UI;

/// <summary>
/// Spacious, DPI-safe Safe CPU & GPU Undervolting / Efficiency OC page gated by Hardware Pre-Check
/// and protected by clamped hardware limits + automatic BSOD Crash-Guard recovery.
/// </summary>
internal sealed class SafeTuningPanel : Panel
{
    private readonly ProfileOrchestrator _orchestrator;
    private HardwarePreCheckReport _report;

    // Status & crash guard banner
    private readonly Label _bannerLabel;
    private readonly Button _confirmStableBtn;
    private readonly Button _openPreCheckBtn;

    // AMD CPU controls
    private readonly CheckBox _applyBoostCheck;
    private readonly ComboBox _boostModeCombo;
    private readonly CheckBox _applyCoCheck;
    private readonly TrackBar _coSlider;
    private readonly Label _coLabel;
    private readonly CheckBox _applyTdpCheck;
    private readonly NumericUpDown _splNum;
    private readonly NumericUpDown _spptNum;
    private readonly CheckBox _applyTempCheck;
    private readonly NumericUpDown _tempNum;

    // NVIDIA GPU controls
    private readonly CheckBox _applyGpuOffsetCheck;
    private readonly TrackBar _gpuCoreSlider;
    private readonly Label _gpuCoreLabel;
    private readonly TrackBar _gpuMemSlider;
    private readonly Label _gpuMemLabel;
    private readonly CheckBox _applyGpuCapCheck;
    private readonly TrackBar _gpuCapSlider;
    private readonly Label _gpuCapLabel;

    // Actions
    private readonly Button _applyBtn;
    private readonly Button _presetBtn;
    private readonly Button _resetBtn;

    public event EventHandler? OpenPreCheckRequested;
    public event EventHandler<(string Message, bool IsError)>? StatusReported;

    public SafeTuningPanel(ProfileOrchestrator orchestrator, HardwarePreCheckReport report)
    {
        _orchestrator = orchestrator;
        _report = report;

        Dock = DockStyle.Fill;
        AutoScroll = true;
        BackColor = Theme.BgWindow;
        Padding = new Padding(0, 0, 10, 12);

        Theme.CreatePageHeader(
            "Safe CPU & GPU Tuning",
            "Hardware-verified AMD Ryzen undervolting, TDP limits, and NVIDIA RTX VF curve tuning with BSOD Crash-Guard.",
            out var pageHdr);

        // === STATUS / CRASH-GUARD CARD ===
        var bannerCard = new SectionCard("Safety & Hardware Verification Status");
        _bannerLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(640, 0),
            Font = Theme.FontBody,
            ForeColor = Theme.TextSecondary,
            Margin = new Padding(0, 0, 0, 12)
        };
        _confirmStableBtn = Theme.CreateActionButton("Mark Current Tuning Stable", Theme.AccentEmerald);
        _confirmStableBtn.Visible = false;
        _confirmStableBtn.Click += (_, _) =>
        {
            _orchestrator.ConfirmTuningStable();
            RefreshBannerAndLocks();
            StatusReported?.Invoke(this, ("Marked current CPU/GPU tuning stable (Crash-Guard cleared).", false));
        };

        _openPreCheckBtn = Theme.CreateActionButton("Open Hardware Pre-Check", Theme.AccentCyan);
        _openPreCheckBtn.Click += (_, _) => OpenPreCheckRequested?.Invoke(this, EventArgs.Empty);

        bannerCard.Body.Controls.Add(StackVertical(_bannerLabel, WrapInline(_confirmStableBtn, _openPreCheckBtn)));

        // === CARD 1: AMD RYZEN CPU ===
        var cpuCard = new SectionCard(
            "AMD Ryzen CPU — Undervolt, TDP & Boost",
            "Negative Curve Optimizer lowers voltage so Precision Boost 2 sustains higher clocks at cooler temps.");

        var cpuGrid = CreateTwoColGrid(250);

        _applyBoostCheck = Theme.CreateDarkCheckBox("Windows CPU Boost Policy");
        _applyBoostCheck.CheckedChanged += (_, _) => UpdateControlStates();
        _boostModeCombo = Theme.CreateDarkComboBox(245);
        _boostModeCombo.Items.AddRange(["Disabled (Coolest / Silent)", "Enabled", "Aggressive (Stock AC)", "Efficient Enabled", "Efficient Aggressive"]);
        _boostModeCombo.SelectedIndex = 4;
        AddRow(cpuGrid, _applyBoostCheck, _boostModeCombo);

        _applyCoCheck = Theme.CreateDarkCheckBox("Curve Optimizer (Undervolt)");
        _applyCoCheck.CheckedChanged += (_, _) => UpdateControlStates();
        _coSlider = new TrackBar
        {
            Minimum = -30,
            Maximum = 0,
            Value = -10,
            TickFrequency = 5,
            Width = 225,
            Height = 30,
            BackColor = Theme.BgCard
        };
        _coLabel = new Label
        {
            Text = "-10  (All-Core UV)",
            ForeColor = Theme.AccentEmerald,
            Font = Theme.FontBodyBold,
            AutoSize = true,
            Padding = new Padding(8, 6, 0, 0)
        };
        _coSlider.ValueChanged += (_, _) => _coLabel.Text = _coSlider.Value == 0 ? "0  (Stock)" : $"{_coSlider.Value}  (All-Core UV)";
        AddRow(cpuGrid, _applyCoCheck, WrapInline(_coSlider, _coLabel));

        _applyTdpCheck = Theme.CreateDarkCheckBox("APU Power Limits (SPL / sPPT)");
        _applyTdpCheck.CheckedChanged += (_, _) => UpdateControlStates();
        _splNum = CreateNumeric(15, 54, 35);
        _spptNum = CreateNumeric(15, 54, 45);
        AddRow(cpuGrid, _applyTdpCheck, WrapInline(
            CreateSmallLabel("Sustained:"), _splNum, CreateSmallLabel("W    Boost:"), _spptNum, CreateSmallLabel("W")));

        _applyTempCheck = Theme.CreateDarkCheckBox("CPU Temp Limit (Tctl)");
        _applyTempCheck.CheckedChanged += (_, _) => UpdateControlStates();
        _tempNum = CreateNumeric(75, 95, 85);
        AddRow(cpuGrid, _applyTempCheck, WrapInline(_tempNum, CreateSmallLabel("°C  (safe range 75–95 °C)")));

        cpuCard.Body.Controls.Add(cpuGrid);

        // === CARD 2: NVIDIA RTX GPU ===
        var gpuCard = new SectionCard(
            "NVIDIA RTX GPU — VF Curve Shift & Clock Ceiling",
            "Positive core offset at a fixed TGP (or peak clock cap) delivers higher clocks at lower voltage. Skipped in Eco mode.");

        var gpuGrid = CreateTwoColGrid(250);

        _applyGpuOffsetCheck = Theme.CreateDarkCheckBox("NVIDIA VF Clock Offsets (NVML)");
        _applyGpuOffsetCheck.CheckedChanged += (_, _) => UpdateControlStates();
        _gpuCoreSlider = new TrackBar
        {
            Minimum = -150,
            Maximum = 175,
            Value = 0,
            TickFrequency = 25,
            Width = 225,
            Height = 30,
            BackColor = Theme.BgCard
        };
        _gpuCoreLabel = new Label
        {
            Text = "Core: 0 MHz",
            ForeColor = Theme.AccentCyan,
            Font = Theme.FontBodyBold,
            AutoSize = true,
            Padding = new Padding(8, 6, 0, 0)
        };
        _gpuCoreSlider.ValueChanged += (_, _) => _gpuCoreLabel.Text = $"Core: {_gpuCoreSlider.Value:+#;-#;0} MHz";
        AddRow(gpuGrid, _applyGpuOffsetCheck, WrapInline(_gpuCoreSlider, _gpuCoreLabel));

        _gpuMemSlider = new TrackBar
        {
            Minimum = 0,
            Maximum = 500,
            Value = 0,
            TickFrequency = 50,
            Width = 225,
            Height = 30,
            BackColor = Theme.BgCard
        };
        _gpuMemLabel = new Label
        {
            Text = "Mem: +0 MHz",
            ForeColor = Theme.AccentCyan,
            Font = Theme.FontBodyBold,
            AutoSize = true,
            Padding = new Padding(8, 6, 0, 0)
        };
        _gpuMemSlider.ValueChanged += (_, _) => _gpuMemLabel.Text = $"Mem: +{_gpuMemSlider.Value} MHz";
        AddRow(gpuGrid, CreateSmallLabel("GDDR7 Memory Offset (0..+500)"), WrapInline(_gpuMemSlider, _gpuMemLabel));

        _applyGpuCapCheck = Theme.CreateDarkCheckBox("Peak Core Clock Cap (Undervolt)");
        _applyGpuCapCheck.CheckedChanged += (_, _) => UpdateControlStates();
        _gpuCapSlider = new TrackBar
        {
            Minimum = 1200,
            Maximum = 2700,
            Value = 2400,
            TickFrequency = 150,
            Width = 225,
            Height = 30,
            BackColor = Theme.BgCard
        };
        _gpuCapLabel = new Label
        {
            Text = "Max: 2400 MHz",
            ForeColor = Theme.AccentAmber,
            Font = Theme.FontBodyBold,
            AutoSize = true,
            Padding = new Padding(8, 6, 0, 0)
        };
        _gpuCapSlider.ValueChanged += (_, _) => _gpuCapLabel.Text = $"Max: {_gpuCapSlider.Value} MHz";
        AddRow(gpuGrid, _applyGpuCapCheck, WrapInline(_gpuCapSlider, _gpuCapLabel));

        gpuCard.Body.Controls.Add(gpuGrid);

        // === ACTION ROW ===
        var actionPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 4, 0, 12)
        };

        _applyBtn = Theme.CreateActionButton("Apply Safe Tuning", Theme.AccentEmerald, height: 40);
        _applyBtn.Click += async (_, _) => await ApplyFromUiAsync();

        _presetBtn = Theme.CreateActionButton("Load AERO X16 Cool + Fast Preset", Theme.AccentCyan, height: 40);
        _presetBtn.Click += (_, _) =>
        {
            var preset = TuningSafetyPolicy.ClampToSafeBounds(
                CpuGpuTuningSettings.CreateAeroX16SafeCoolAndFastPreset(),
                _report.SafeBounds);
            preset.TuningUnlockedByUser = _orchestrator.Settings.Tuning.TuningUnlockedByUser;
            LoadTuning(preset);
            StatusReported?.Invoke(this, ("Loaded AERO X16 Safe Cool+Fast preset — click 'Apply Safe Tuning' to activate.", false));
        };

        _resetBtn = Theme.CreateActionButton("Reset All to Stock", Theme.AccentRose, height: 40);
        _resetBtn.Click += async (_, _) =>
        {
            var res = await _orchestrator.ResetTuningToStockAsync(_report);
            LoadTuning(_orchestrator.Settings.Tuning);
            RefreshBannerAndLocks();
            StatusReported?.Invoke(this, (res.Message, !res.Success));
        };

        actionPanel.Controls.AddRange([_applyBtn, _presetBtn, _resetBtn]);

        // Add top-to-bottom in reverse DockStyle.Top order
        Control[] ordered = [pageHdr, bannerCard, cpuCard, gpuCard, actionPanel];
        for (int i = ordered.Length - 1; i >= 0; i--)
        {
            ordered[i].Dock = DockStyle.Top;
            Controls.Add(ordered[i]);
            if (i > 0)
            {
                Controls.Add(new Panel { Dock = DockStyle.Top, Height = 14, BackColor = Color.Transparent });
            }
        }

        UpdateReport(_report);
        LoadTuning(_orchestrator.Settings.Tuning);
    }

    public void UpdateReport(HardwarePreCheckReport report)
    {
        _report = report;
        var b = report.SafeBounds;

        _coSlider.Minimum = b.MinCurveOptimizerOffset;
        _coSlider.Maximum = b.MaxCurveOptimizerOffset;
        _splNum.Minimum = b.MinCpuTdpWatts;
        _splNum.Maximum = b.MaxCpuTdpWatts;
        _spptNum.Minimum = b.MinCpuTdpWatts;
        _spptNum.Maximum = b.MaxCpuTdpWatts;
        _tempNum.Minimum = b.MinCpuTempLimitC;
        _tempNum.Maximum = b.MaxCpuTempLimitC;

        _gpuCoreSlider.Minimum = b.MinGpuCoreOffsetMHz;
        _gpuCoreSlider.Maximum = b.MaxGpuCoreOffsetMHz;
        _gpuMemSlider.Minimum = b.MinGpuMemOffsetMHz;
        _gpuMemSlider.Maximum = b.MaxGpuMemOffsetMHz;
        _gpuCapSlider.Minimum = b.MinGpuClockCapMHz;
        _gpuCapSlider.Maximum = b.MaxGpuClockCapMHz;

        RefreshBannerAndLocks();
    }

    public void LoadTuning(CpuGpuTuningSettings t)
    {
        var safe = TuningSafetyPolicy.ClampToSafeBounds(t, _report.SafeBounds);

        _applyBoostCheck.Checked = safe.ApplyCpuBoostMode;
        _boostModeCombo.SelectedIndex = Math.Clamp((int)safe.CpuBoostMode, 0, 4);

        _applyCoCheck.Checked = safe.ApplyCpuUndervolt;
        _coSlider.Value = Math.Clamp(safe.CurveOptimizerAllCore, _coSlider.Minimum, _coSlider.Maximum);
        _coLabel.Text = _coSlider.Value == 0 ? "0  (Stock)" : $"{_coSlider.Value}  (All-Core UV)";

        _applyTdpCheck.Checked = safe.ApplyCpuTdpLimits;
        _splNum.Value = Math.Clamp(safe.CpuSustainedPowerWatts, (int)_splNum.Minimum, (int)_splNum.Maximum);
        _spptNum.Value = Math.Clamp(safe.CpuBoostPowerWatts, (int)_spptNum.Minimum, (int)_spptNum.Maximum);

        _applyTempCheck.Checked = safe.ApplyCpuTempLimit;
        _tempNum.Value = Math.Clamp(safe.CpuTempLimitC, (int)_tempNum.Minimum, (int)_tempNum.Maximum);

        _applyGpuOffsetCheck.Checked = safe.ApplyGpuClockOffsets;
        _gpuCoreSlider.Value = Math.Clamp(safe.GpuCoreClockOffsetMHz, _gpuCoreSlider.Minimum, _gpuCoreSlider.Maximum);
        _gpuCoreLabel.Text = $"Core: {_gpuCoreSlider.Value:+#;-#;0} MHz";
        _gpuMemSlider.Value = Math.Clamp(safe.GpuMemoryClockOffsetMHz, _gpuMemSlider.Minimum, _gpuMemSlider.Maximum);
        _gpuMemLabel.Text = $"Mem: +{_gpuMemSlider.Value} MHz";

        _applyGpuCapCheck.Checked = safe.ApplyGpuCoreClockCap;
        _gpuCapSlider.Value = Math.Clamp(safe.GpuMaxCoreClockMHz, _gpuCapSlider.Minimum, _gpuCapSlider.Maximum);
        _gpuCapLabel.Text = $"Max: {_gpuCapSlider.Value} MHz";

        RefreshBannerAndLocks();
    }

    private async Task ApplyFromUiAsync()
    {
        var requested = new CpuGpuTuningSettings
        {
            TuningUnlockedByUser = _orchestrator.Settings.Tuning.TuningUnlockedByUser,
            ApplyCpuBoostMode = _applyBoostCheck.Checked,
            CpuBoostMode = (CpuBoostMode)Math.Clamp(_boostModeCombo.SelectedIndex, 0, 4),
            ApplyCpuUndervolt = _applyCoCheck.Checked,
            CurveOptimizerAllCore = _coSlider.Value,
            ApplyCpuTdpLimits = _applyTdpCheck.Checked,
            CpuSustainedPowerWatts = (int)_splNum.Value,
            CpuBoostPowerWatts = (int)_spptNum.Value,
            ApplyCpuTempLimit = _applyTempCheck.Checked,
            CpuTempLimitC = (int)_tempNum.Value,
            ApplyGpuClockOffsets = _applyGpuOffsetCheck.Checked,
            GpuCoreClockOffsetMHz = _gpuCoreSlider.Value,
            GpuMemoryClockOffsetMHz = _gpuMemSlider.Value,
            ApplyGpuCoreClockCap = _applyGpuCapCheck.Checked,
            GpuMaxCoreClockMHz = _gpuCapSlider.Value
        };

        var res = await _orchestrator.ApplyTuningAsync(requested, _report);
        RefreshBannerAndLocks();

        var summary = res.Succeeded
            ? (res.AppliedActions.Count > 0 ? string.Join(" | ", res.AppliedActions) : "Saved safe tuning settings.")
            : string.Join("; ", res.Errors);
        StatusReported?.Invoke(this, (summary, !res.Succeeded));
    }

    private void RefreshBannerAndLocks()
    {
        bool unlocked = _orchestrator.Settings.Tuning.TuningUnlockedByUser;
        bool crashGuardPending = _orchestrator.Settings.PendingTuningCrashGuard;

        if (_orchestrator.CrashGuardTrippedOnStartup && !crashGuardPending)
        {
            _bannerLabel.Text =
                "CRASH-GUARD RECOVERY: The previous session ended unexpectedly while custom tuning was active. " +
                "VoltDeck automatically disabled CPU undervolt & GPU clock offsets on startup to prevent boot loops.";
            _bannerLabel.ForeColor = Theme.AccentRose;
            _confirmStableBtn.Visible = false;
        }
        else if (!unlocked)
        {
            _bannerLabel.Text =
                "SAFE TUNING LOCKED: Run and confirm the Hardware Pre-Check first so VoltDeck verifies your " +
                "AMD CPU & NVIDIA GPU eligibility and sets clamped safety limits.";
            _bannerLabel.ForeColor = Theme.AccentAmber;
            _confirmStableBtn.Visible = false;
        }
        else if (crashGuardPending)
        {
            _bannerLabel.Text =
                "CRASH-GUARD ARMED: Test your laptop under normal load or a game, then click 'Mark Current Tuning Stable'. " +
                "If Windows crashes before confirmation, VoltDeck automatically reverts to stock on reboot.";
            _bannerLabel.ForeColor = Theme.AccentEmerald;
            _confirmStableBtn.Visible = true;
        }
        else
        {
            _bannerLabel.Text = $"VERIFIED HARDWARE: {_report.CpuName}\n{_report.SafeBounds.TuningSummaryNote}";
            _bannerLabel.ForeColor = Theme.TextSecondary;
            _confirmStableBtn.Visible = false;
        }

        UpdateControlStates();
    }

    private void UpdateControlStates()
    {
        bool unlocked = _orchestrator.Settings.Tuning.TuningUnlockedByUser;
        var b = _report.SafeBounds;

        _applyBoostCheck.Enabled = unlocked && b.CpuBoostControlSupported;
        _boostModeCombo.Enabled = _applyBoostCheck.Enabled && _applyBoostCheck.Checked;

        _applyCoCheck.Enabled = unlocked && b.CpuUndervoltSupported;
        _coSlider.Enabled = _applyCoCheck.Enabled && _applyCoCheck.Checked;

        _applyTdpCheck.Enabled = unlocked && b.CpuTdpSupported;
        _splNum.Enabled = _applyTdpCheck.Enabled && _applyTdpCheck.Checked;
        _spptNum.Enabled = _applyTdpCheck.Enabled && _applyTdpCheck.Checked;

        _applyTempCheck.Enabled = unlocked && b.CpuTdpSupported;
        _tempNum.Enabled = _applyTempCheck.Enabled && _applyTempCheck.Checked;

        _applyGpuOffsetCheck.Enabled = unlocked && b.GpuClockTuningSupported;
        _gpuCoreSlider.Enabled = _applyGpuOffsetCheck.Enabled && _applyGpuOffsetCheck.Checked;
        _gpuMemSlider.Enabled = _applyGpuOffsetCheck.Enabled && _applyGpuOffsetCheck.Checked;

        _applyGpuCapCheck.Enabled = unlocked && b.GpuClockCapSupported;
        _gpuCapSlider.Enabled = _applyGpuCapCheck.Enabled && _applyGpuCapCheck.Checked;

        _applyBtn.Enabled = unlocked;
        _presetBtn.Enabled = unlocked;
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

    private static void AddRow(TableLayoutPanel grid, Control left, Control right)
    {
        left.Margin = new Padding(0, 8, 12, 8);
        right.Margin = new Padding(0, 5, 0, 8);
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(left, 0, row);
        grid.Controls.Add(right, 1, row);
    }

    private static TableLayoutPanel StackVertical(params Control[] items)
    {
        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = Color.Transparent
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < items.Length; i++)
        {
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.Controls.Add(items[i], 0, i);
        }
        return stack;
    }

    private static NumericUpDown CreateNumeric(int min, int max, int val) => new()
    {
        Minimum = min,
        Maximum = max,
        Value = Math.Clamp(val, min, max),
        Width = 68,
        BackColor = Theme.BgControl,
        ForeColor = Theme.TextPrimary,
        Font = Theme.FontBody
    };

    private static Label CreateSmallLabel(string text) => new()
    {
        Text = text,
        ForeColor = Theme.TextSecondary,
        Font = Theme.FontSmall,
        AutoSize = true,
        Padding = new Padding(4, 6, 4, 0)
    };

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
}
