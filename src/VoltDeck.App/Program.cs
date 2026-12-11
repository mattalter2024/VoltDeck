using VoltDeck.App.Services;
using VoltDeck.App.UI;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Global\VoltDeck_SingleInstance_Mutex_v1";

    [STAThread]
    private static void Main(string[] args)
    {
        bool startMinimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        bool simulate = args.Any(a => a.Equals("--simulate", StringComparison.OrdinalIgnoreCase));
        bool forcePreCheck = args.Any(a => a.Equals("--precheck", StringComparison.OrdinalIgnoreCase));

        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "VoltDeck is already running in the system tray.",
                "VoltDeck",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var settingsStore = new JsonSettingsStore();
        var settings = settingsStore.Load();
        bool useSimulation = simulate || settings.SimulationMode;

        IGpuController gpuController;
        IDisplayController displayController;
        IPowerManager powerManager;
        IKeyboardBacklightController keyboardController;
        IUserIdleTimeProvider idleProvider;
        IPlatformPreCheckService preCheckService;
        ITuningController tuningController;
        SimulatedHardwareBackend? simBackend = null;

        if (useSimulation)
        {
            simBackend = new SimulatedHardwareBackend();
            gpuController = simBackend;
            displayController = simBackend;
            powerManager = simBackend;
            keyboardController = simBackend;
            idleProvider = simBackend;
            preCheckService = simBackend;
            tuningController = simBackend;
        }
        else
        {
            gpuController = new WindowsGpuController();
            displayController = new WindowsDisplayController();
            powerManager = new WindowsPowerManager();
            keyboardController = new AeroX16HidBacklightController();
            idleProvider = new WindowsUserIdleProvider();
            preCheckService = new WindowsPlatformPreCheckService(gpuController, displayController, keyboardController);
            tuningController = new WindowsTuningController();
        }

        // Run platform & hardware pre-check immediately on startup
        var preCheckReport = preCheckService.RunPreCheck();

        // On first run (or if hardware changed / --precheck passed), prompt the user to confirm detected hardware
        bool hardwareChanged = settings.HasCompletedHardwarePreCheck &&
                               !string.IsNullOrEmpty(settings.ConfirmedCpuName) &&
                               !settings.ConfirmedCpuName.Equals(preCheckReport.CpuName, StringComparison.OrdinalIgnoreCase);

        if ((!settings.HasCompletedHardwarePreCheck || hardwareChanged || forcePreCheck) && !startMinimized)
        {
            using var preCheckDlg = new HardwarePreCheckDialog(
                preCheckService,
                preCheckReport,
                initiallyUnlocked: settings.Tuning.TuningUnlockedByUser);

            if (preCheckDlg.ShowDialog() == DialogResult.OK)
            {
                preCheckReport = preCheckDlg.LatestReport;
                settings.HasCompletedHardwarePreCheck = true;
                settings.ConfirmedPlatformModel = $"{preCheckReport.Manufacturer} {preCheckReport.Model}";
                settings.ConfirmedCpuName = preCheckReport.CpuName;

                if (preCheckDlg.ApplyRecommendedPresetRequested)
                {
                    settings.Tuning = TuningSafetyPolicy.ClampToSafeBounds(
                        CpuGpuTuningSettings.CreateAeroX16SafeCoolAndFastPreset(),
                        preCheckReport.SafeBounds);
                }
                else
                {
                    settings.Tuning.TuningUnlockedByUser = preCheckDlg.UnlockTuningRequested;
                }

                settingsStore.Save(settings);
            }
        }

        var keyboardEngine = new KeyboardBacklightEngine(keyboardController, idleProvider);
        var orchestrator = new ProfileOrchestrator(
            gpuController,
            displayController,
            powerManager,
            settingsStore,
            keyboardEngine,
            tuningController);

        var context = new TrayApplicationContext(
            orchestrator,
            gpuController,
            displayController,
            powerManager,
            preCheckService,
            preCheckReport,
            simBackend,
            startMinimized);

        Application.Run(context);
    }
}
