using System.Drawing;
using VoltDeck.App.Native;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;

namespace VoltDeck.App.UI;

/// <summary>
/// Spacious, DPI-safe First-Run Hardware & Platform Pre-Check confirmation modal.
/// Verifies AERO X16 platform, AMD Ryzen CPU, HVCI/SMU status, GPU safety, display, and keyboard.
/// </summary>
internal sealed class HardwarePreCheckDialog : Form
{
    private readonly IPlatformPreCheckService _preCheckService;
    private readonly Panel _checksHost;
    private readonly Label _platformBanner;
    private readonly Label _tuningSummaryLabel;
    private readonly CheckBox _unlockTuningCheck;
    private readonly Button _presetBtn;

    public HardwarePreCheckReport LatestReport { get; private set; }
    public bool UnlockTuningRequested => _unlockTuningCheck.Checked;
    public bool ApplyRecommendedPresetRequested { get; private set; }

    public HardwarePreCheckDialog(
        IPlatformPreCheckService preCheckService,
        HardwarePreCheckReport initialReport,
        bool initiallyUnlocked)
    {
        _preCheckService = preCheckService;
        LatestReport = initialReport;

        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "VoltDeck — First-Run Hardware & Platform Pre-Check";
        Size = new Size(800, 720);
        MinimumSize = new Size(740, 640);
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.BgWindow;
        ForeColor = Theme.TextPrimary;
        Font = Theme.FontBody;

        // === TOP HEADER ===
        var header = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.BgSidebar,
            Padding = new Padding(24, 18, 24, 16)
        };

        var headerStack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = Color.Transparent
        };
        headerStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var title = new Label
        {
            Text = "Hardware & Platform Pre-Check",
            Font = Theme.FontPageTitle,
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4)
        };

        _platformBanner = new Label
        {
            Font = Theme.FontBodyBold,
            ForeColor = Theme.AccentCyan,
            AutoSize = true,
            MaximumSize = new Size(720, 0),
            Margin = new Padding(0, 0, 0, 4)
        };

        var subtitle = new Label
        {
            Text = "Review your detected laptop hardware below before unlocking safe AMD CPU / NVIDIA GPU tuning.",
            Font = Theme.FontSmall,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            MaximumSize = new Size(720, 0)
        };

        headerStack.Controls.Add(title, 0, 0);
        headerStack.Controls.Add(_platformBanner, 0, 1);
        headerStack.Controls.Add(subtitle, 0, 2);
        header.Controls.Add(headerStack);

        // === SCROLLABLE CHECKLIST ===
        _checksHost = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(24, 16, 24, 16),
            BackColor = Theme.BgWindow
        };

        // === BOTTOM CONFIRMATION FOOTER ===
        var bottomPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.BgSidebar,
            Padding = new Padding(24, 14, 24, 18)
        };

        var bottomStack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = Color.Transparent
        };
        bottomStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _tuningSummaryLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(720, 0),
            Font = Theme.FontSmall,
            ForeColor = Theme.TextSecondary,
            Margin = new Padding(0, 0, 0, 10)
        };

        _unlockTuningCheck = Theme.CreateDarkCheckBox(
            "I confirm this hardware detection matches my laptop and want to unlock safe clamped CPU/GPU tuning");
        _unlockTuningCheck.Checked = initiallyUnlocked || initialReport.CpuVendor == CpuVendor.Amd;
        _unlockTuningCheck.Margin = new Padding(0, 0, 0, 12);

        var btnRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true
        };

        var confirmBtn = Theme.CreateActionButton("Confirm & Continue", Theme.AccentCyan, height: 38);
        confirmBtn.Click += (_, _) =>
        {
            ApplyRecommendedPresetRequested = false;
            DialogResult = DialogResult.OK;
            Close();
        };

        _presetBtn = Theme.CreateActionButton("Confirm + AERO X16 Cool/Fast Preset", Theme.AccentEmerald, height: 38);
        _presetBtn.Click += (_, _) =>
        {
            _unlockTuningCheck.Checked = true;
            ApplyRecommendedPresetRequested = true;
            DialogResult = DialogResult.OK;
            Close();
        };

        var rescanBtn = Theme.CreateActionButton("Re-Scan Hardware", height: 38);
        rescanBtn.Click += (_, _) =>
        {
            LatestReport = _preCheckService.RunPreCheck();
            RenderReport(LatestReport);
        };

        btnRow.Controls.AddRange([confirmBtn, _presetBtn, rescanBtn]);

        bottomStack.Controls.Add(_tuningSummaryLabel, 0, 0);
        bottomStack.Controls.Add(_unlockTuningCheck, 0, 1);
        bottomStack.Controls.Add(btnRow, 0, 2);
        bottomPanel.Controls.Add(bottomStack);

        Controls.Add(_checksHost);
        Controls.Add(header);
        Controls.Add(bottomPanel);

        HandleCreated += (_, _) => DwmNative.EnableDarkTitleBar(Handle);
        RenderReport(LatestReport);
    }

    private void RenderReport(HardwarePreCheckReport report)
    {
        _platformBanner.Text = $"{report.Manufacturer} {report.Model}   •   {report.CpuName} ({report.CpuPhysicalCores}C / {report.CpuLogicalProcessors}T)";

        _checksHost.SuspendLayout();
        _checksHost.Controls.Clear();

        // Add cards in reverse DockStyle.Top order so first item appears at top
        for (int i = report.Checks.Count - 1; i >= 0; i--)
        {
            var item = report.Checks[i];
            var (tagText, tagColor) = item.Severity switch
            {
                PreCheckSeverity.Pass => ("PASS", Theme.AccentEmerald),
                PreCheckSeverity.Blocked => ("BLOCK", Theme.AccentRose),
                _ => ("WARN", Theme.AccentAmber)
            };

            var card = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.BgCard,
                Padding = new Padding(14, 12, 14, 12)
            };

            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                BackColor = Color.Transparent
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 68));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var badge = new Label
            {
                Text = tagText,
                Font = Theme.FontSmall,
                ForeColor = tagColor,
                BackColor = Theme.Blend(Theme.BgCard, tagColor, 0.18),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(56, 24),
                Margin = new Padding(0, 2, 10, 0)
            };

            var textStack = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                BackColor = Color.Transparent
            };
            textStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var titleLbl = new Label
            {
                Text = $"{item.Category}  —  {item.Title}",
                Font = Theme.FontBodyBold,
                ForeColor = Theme.TextPrimary,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 3)
            };
            var detailLbl = new Label
            {
                Text = item.Detail,
                Font = Theme.FontSmall,
                ForeColor = Theme.TextSecondary,
                AutoSize = true,
                MaximumSize = new Size(600, 0)
            };

            textStack.Controls.Add(titleLbl, 0, 0);
            textStack.Controls.Add(detailLbl, 0, 1);

            grid.Controls.Add(badge, 0, 0);
            grid.Controls.Add(textStack, 1, 0);
            card.Controls.Add(grid);

            _checksHost.Controls.Add(card);
            if (i > 0)
            {
                _checksHost.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10, BackColor = Color.Transparent });
            }
        }

        _checksHost.ResumeLayout();

        var b = report.SafeBounds;
        _tuningSummaryLabel.Text =
            $"{b.TuningSummaryNote}\n" +
            $"Clamped Safe Limits:  AMD CO [{b.MinCurveOptimizerOffset}..{b.MaxCurveOptimizerOffset}]  •  " +
            $"CPU TDP [{b.MinCpuTdpWatts}..{b.MaxCpuTdpWatts} W]  •  Tctl [{b.MinCpuTempLimitC}..{b.MaxCpuTempLimitC}°C]  •  " +
            $"NVIDIA Core [{b.MinGpuCoreOffsetMHz:+#;-#;0}..{b.MaxGpuCoreOffsetMHz:+#;-#;0} MHz]  •  Mem [0..+{b.MaxGpuMemOffsetMHz} MHz]";

        _presetBtn.Enabled = report.CpuVendor == CpuVendor.Amd || b.GpuClockTuningSupported || b.GpuClockCapSupported;
    }
}
