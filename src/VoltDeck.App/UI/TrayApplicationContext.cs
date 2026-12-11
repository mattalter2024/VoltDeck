using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App.UI;

/// <summary>
/// Keeps VoltDeck resident in the Windows system tray with quick GPU mode toggles,
/// keyboard backlight toggle, instant AC/Battery profile switching, and dynamic status icons.
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly ProfileOrchestrator _orchestrator;
    private readonly IGpuController _gpuController;
    private readonly IPowerManager _powerManager;
    private readonly MainForm _mainForm;
    private readonly NotifyIcon _trayIcon;

    public TrayApplicationContext(
        ProfileOrchestrator orchestrator,
        IGpuController gpuController,
        IDisplayController displayController,
        IPowerManager powerManager,
        IPlatformPreCheckService preCheckService,
        HardwarePreCheckReport preCheckReport,
        SimulatedHardwareBackend? simBackend,
        bool startMinimized)
    {
        _orchestrator = orchestrator;
        _gpuController = gpuController;
        _powerManager = powerManager;

        _mainForm = new MainForm(
            orchestrator,
            gpuController,
            displayController,
            powerManager,
            preCheckService,
            preCheckReport,
            simBackend);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open VoltDeck (AERO X16)", null, (_, _) => ShowMainWindow());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("GPU: Eco (Disable dGPU)", null, async (_, _) => await _orchestrator.ApplyManualGpuModeAsync(GpuMode.Eco));
        menu.Items.Add("GPU: Standard (Hybrid)", null, async (_, _) => await _orchestrator.ApplyManualGpuModeAsync(GpuMode.Standard));
        menu.Items.Add("GPU: Performance", null, async (_, _) => await _orchestrator.ApplyManualGpuModeAsync(GpuMode.Performance));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Keyboard: Toggle Backlight On / Off", null, (_, _) => _orchestrator.KeyboardEngine?.ToggleOnOff());
        menu.Items.Add("Apply On-Power (AC) Profile", null, async (_, _) =>
            await _orchestrator.ApplyProfileAsync(_orchestrator.Settings.PluggedInProfile, PowerSource.PluggedIn, "Tray menu", true));
        menu.Items.Add("Apply Off-Power (Battery) Profile", null, async (_, _) =>
            await _orchestrator.ApplyProfileAsync(_orchestrator.Settings.OnBatteryProfile, PowerSource.OnBattery, "Tray menu", true));
        menu.Items.Add("Turn Display Off Now", null, (_, _) => _orchestrator.TurnOffDisplayNow());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit VoltDeck", null, (_, _) => ExitApplication());

        _trayIcon = new NotifyIcon
        {
            Text = "VoltDeck — AERO X16 Power & RGB Control",
            Icon = Theme.CreateStatusIcon(GpuMode.Standard, PowerSource.PluggedIn),
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowMainWindow();
        };

        _orchestrator.StateChanged += (_, _) => UpdateTrayVisuals();

        _ = Task.Run(async () =>
        {
            await _orchestrator.InitializeAsync(applyInitialProfile: false);
            UpdateTrayVisuals();
        });

        if (!startMinimized)
        {
            ShowMainWindow();
        }
    }

    private void ShowMainWindow()
    {
        if (!_mainForm.Visible)
        {
            _mainForm.Show();
        }
        if (_mainForm.WindowState == FormWindowState.Minimized)
        {
            _mainForm.WindowState = FormWindowState.Normal;
        }
        _mainForm.RefreshHardwareState();
        _mainForm.Activate();
    }

    private void UpdateTrayVisuals()
    {
        try
        {
            var mode = _gpuController.GetCurrentGpuMode();
            var power = _powerManager.GetPowerStatus();
            var icon = Theme.CreateStatusIcon(mode, power.PowerSource);
            var tip = $"VoltDeck AERO X16 | {power.PowerSource} ({power.BatteryPercent}%) | GPU: {mode}";
            if (tip.Length > 63) tip = tip[..63];

            if (_mainForm.IsHandleCreated && _mainForm.InvokeRequired)
            {
                _mainForm.BeginInvoke(() =>
                {
                    _trayIcon.Icon = icon;
                    _trayIcon.Text = tip;
                });
            }
            else
            {
                _trayIcon.Icon = icon;
                _trayIcon.Text = tip;
            }
        }
        catch
        {
            // Ignore transient tray refresh errors during shutdown
        }
    }

    private void ExitApplication()
    {
        // Clean exit confirms the system did not crash under current tuning
        _orchestrator.ConfirmTuningStable();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _mainForm.AllowExit();
        _mainForm.Close();
        _orchestrator.Dispose();
        _powerManager.Dispose();
        ExitThread();
    }
}
