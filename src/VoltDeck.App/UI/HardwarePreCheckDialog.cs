using System.Drawing;
using VoltDeck.App.Native;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;

namespace VoltDeck.App.UI;

/// <summary>
/// First-run Hardware & Platform Pre-Check confirmation dialog.
/// Verifies the laptop platform (Gigabyte AERO X16), AMD Ryzen CPU eligibility, HVCI/SMU status,
/// hybrid GPU safety, display panel, and HID LampArray keyboard before unlocking safe undervolting/OC.
/// </summary>
internal sealed class HardwarePreCheckDialog : Form
{
    private readonly IPlatformPreCheckService _preCheckService;
    private readonly FlowLayoutPanel _checksPanel;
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

        Text = "VoltDeck — First-Run Hardware & Platform Pre-Check";
        Size = new Size(720, 680);
        MinimumSize = new Size(680, 620);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Theme.BgWindow;
        ForeColor = Theme.TextPrimary;
        Font = Theme.FontBody;

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 86,
            BackColor = Theme.BgCard,
            Padding = new Padding(16, 12, 16, 10)
        };

        var title = new Label
        {
            Text = "HARDWARE & PLATFORM PRE-CHECK",
            Font = Theme.FontTitle,
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Location = new Point(16, 10)
        };

        _platformBanner = new Label
        {
            Font = Theme.FontBodyBold,
            ForeColor = Theme.AccentCyan,
            AutoSize = true,
            Location = new Point(16, 42)
        };

        var subtitle = new Label
        {
            Text = "Confirm your detected platform, AMD CPU, and NVIDIA GPU before enabling safe undervolt/OC controls.",
            Font = Theme.FontSmall,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Location = new Point(16, 62)
        };
        header.Controls.AddRange([title, _platformBanner, subtitle]);

        _checksPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(14, 10, 14, 10),
            BackColor = Theme.BgWindow
        };

        var bottomPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 165,
            BackColor = Theme.BgCard,
            Padding = new Padding(16, 10, 16, 12)
        };

        _tuningSummaryLabel = new Label
        {
            Location = new Point(16, 10),
            Size = new Size(668, 54),
            Font = Theme.FontSmall,
            ForeColor = Theme.TextSecondary
        };

        _unlockTuningCheck = Theme.CreateDarkCheckBox(
            "I confirm this hardware detection matches my laptop and want to unlock safe clamped CPU/GPU tuning");
        _unlockTuningCheck.Location = new Point(16, 70);
        _unlockTuningCheck.Checked = initiallyUnlocked || initialReport.CpuVendor == CpuVendor.Amd;

        var btnRow = new FlowLayoutPanel
        {
            Location = new Point(14, 106),
            Size = new Size(675, 42),
            BackColor = Color.Transparent,
            FlowDirection = FlowDirection.LeftToRight
        };

        var confirmBtn = Theme.CreateActionButton("Confirm & Continue", Theme.AccentCyan);
        confirmBtn.Width = 175;
        confirmBtn.Height = 36;
        confirmBtn.Click += (_, _) =>
        {
            ApplyRecommendedPresetRequested = false;
            DialogResult = DialogResult.OK;
            Close();
        };

        _presetBtn = Theme.CreateActionButton("Confirm + Safe AERO X16 Cool/Fast Preset", Theme.AccentEmerald);
        _presetBtn.Width = 285;
        _presetBtn.Height = 36;
        _presetBtn.Click += (_, _) =>
        {
            _unlockTuningCheck.Checked = true;
            ApplyRecommendedPresetRequested = true;
            DialogResult = DialogResult.OK;
            Close();
        };

        var rescanBtn = Theme.CreateActionButton("Re-Scan Hardware");
        rescanBtn.Width = 145;
        rescanBtn.Height = 36;
        rescanBtn.Click += (_, _) =>
        {
            LatestReport = _preCheckService.RunPreCheck();
            RenderReport(LatestReport);
        };

        btnRow.Controls.AddRange([confirmBtn, _presetBtn, rescanBtn]);
        bottomPanel.Controls.AddRange([_tuningSummaryLabel, _unlockTuningCheck, btnRow]);

        Controls.Add(_checksPanel);
        Controls.Add(header);
        Controls.Add(bottomPanel);

        HandleCreated += (_, _) => DwmNative.EnableDarkTitleBar(Handle);
        RenderReport(LatestReport);
    }

    private void RenderReport(HardwarePreCheckReport report)
    {
        _platformBanner.Text = $"{report.Manufacturer} {report.Model}  |  {report.CpuName} ({report.CpuPhysicalCores}C/{report.CpuLogicalProcessors}T)";

        _checksPanel.SuspendLayout();
        _checksPanel.Controls.Clear();

        foreach (var item in report.Checks)
        {
            var row = new Panel
            {
                Width = 656,
                Height = 62,
                BackColor = Theme.BgCard,
                Margin = new Padding(0, 0, 0, 8),
                Padding = new Padding(10)
            };

            var (tagText, tagColor) = item.Severity switch
            {
                PreCheckSeverity.Pass => ("PASS", Theme.AccentEmerald),
                PreCheckSeverity.Blocked => ("BLOCK", Theme.AccentRose),
                _ => ("WARN", Theme.AccentAmber)
            };

            var badge = new Label
            {
                Text = tagText,
                Font = Theme.FontSmall,
                ForeColor = tagColor,
                BackColor = Color.FromArgb(35, tagColor),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(54, 22),
                Location = new Point(10, 10)
            };

            var titleLbl = new Label
            {
                Text = $"[{item.Category}] {item.Title}",
                Font = Theme.FontBodyBold,
                ForeColor = Theme.TextPrimary,
                AutoSize = true,
                Location = new Point(74, 9)
            };

            var detailLbl = new Label
            {
                Text = item.Detail,
                Font = Theme.FontSmall,
                ForeColor = Theme.TextSecondary,
                Size = new Size(568, 30),
                Location = new Point(74, 29)
            };

            row.Controls.AddRange([badge, titleLbl, detailLbl]);
            _checksPanel.Controls.Add(row);
        }

        _checksPanel.ResumeLayout();

        var b = report.SafeBounds;
        _tuningSummaryLabel.Text =
            $"{b.TuningSummaryNote}\n" +
            $"Verified Clamped Safe Limits: AMD CO [{b.MinCurveOptimizerOffset}..{b.MaxCurveOptimizerOffset}], " +
            $"CPU TDP [{b.MinCpuTdpWatts}..{b.MaxCpuTdpWatts} W], Tctl [{b.MinCpuTempLimitC}..{b.MaxCpuTempLimitC}°C]  |  " +
            $"NVIDIA Core [{b.MinGpuCoreOffsetMHz:+#;-#;0}..{b.MaxGpuCoreOffsetMHz:+#;-#;0} MHz], Mem [0..+{b.MaxGpuMemOffsetMHz} MHz].";

        _presetBtn.Enabled = report.CpuVendor == CpuVendor.Amd || b.GpuClockTuningSupported || b.GpuClockCapSupported;
    }
}
