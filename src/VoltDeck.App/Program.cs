using VoltDeck.App.Services;
using VoltDeck.App.UI;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\VoltDeck_SingleInstance_Mutex_v1";

    private static string CrashLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "VoltDeck",
        "crash.log");

    [STAThread]
    private static int Main(string[] args)
    {
        bool startMinimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        bool simulate = args.Any(a => a.Equals("--simulate", StringComparison.OrdinalIgnoreCase));
        bool forcePreCheck = args.Any(a => a.Equals("--precheck", StringComparison.OrdinalIgnoreCase));
        bool smokeTest = args.Any(a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase));
        string? smokeLogPath = args
            .FirstOrDefault(a => a.StartsWith("--smoke-log=", StringComparison.OrdinalIgnoreCase))
            ?["--smoke-log=".Length..];

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportFatalException("UI thread exception", e.Exception, smokeTest, smokeLogPath);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var ex = e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "Unknown fatal error");
            ReportFatalException("Unhandled domain exception", ex, smokeTest, smokeLogPath);
        };

        try
        {
            if (smokeTest)
            {
                return RunSmokeTest(smokeLogPath);
            }

            Mutex? mutex = null;
            bool createdNew = true;
            try
            {
                mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out createdNew);
            }
            catch
            {
                // If mutex creation fails due to unusual session ACLs, allow launch instead of silently dying
                createdNew = true;
            }

            using (mutex)
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "VoltDeck is already running in the system tray.",
                        "VoltDeck",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return 0;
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
                IFanAndThermalController fanController;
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
                    fanController = simBackend;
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
                    fanController = new WindowsFanAndThermalController(gpuController);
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
                var fanEngine = new FanCurveEngine(fanController);
                var orchestrator = new ProfileOrchestrator(
                    gpuController,
                    displayController,
                    powerManager,
                    settingsStore,
                    keyboardEngine,
                    tuningController,
                    fanEngine);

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
                return 0;
            }
        }
        catch (Exception ex)
        {
            ReportFatalException("Startup failure", ex, smokeTest, smokeLogPath);
            return 1;
        }
    }

    private static int RunSmokeTest(string? smokeLogPath)
    {
        ApplicationConfiguration.Initialize();

        var lines = new List<string> { $"VoltDeck smoke test started at {DateTime.UtcNow:O}" };

        // Pass 1: Real Windows hardware controllers + Pre-Check + Dialog + MainForm (including Fans & Temps page)
        {
            var settingsStore = new JsonSettingsStore();
            var gpu = new WindowsGpuController();
            var display = new WindowsDisplayController();
            using var power = new WindowsPowerManager();
            var kb = new AeroX16HidBacklightController();
            var idle = new WindowsUserIdleProvider();
            var preCheckSvc = new WindowsPlatformPreCheckService(gpu, display, kb);
            var tuning = new WindowsTuningController();
            var fanCtrl = new WindowsFanAndThermalController(gpu);

            var report = preCheckSvc.RunPreCheck();
            var snap = fanCtrl.GetTelemetrySnapshot();
            lines.Add($"Real pre-check: Platform={report.Manufacturer} {report.Model}, CPU={report.CpuName}, Checks={report.Checks.Count}");
            lines.Add($"Real thermal backend: {snap.FanBackendName}, Fans={snap.Fans.Count}, Probes={snap.Probes.Count}");

            using (var dlg = new HardwarePreCheckDialog(preCheckSvc, report, initiallyUnlocked: false))
            {
                dlg.CreateControl();
                dlg.PerformLayout();
            }

            using var kbEngine = new KeyboardBacklightEngine(kb, idle);
            using var fanEngine = new FanCurveEngine(fanCtrl);
            using var orchestrator = new ProfileOrchestrator(gpu, display, power, settingsStore, kbEngine, tuning, fanEngine);
            using var form = new MainForm(orchestrator, gpu, display, power, preCheckSvc, report, simBackend: null);
            form.RunSmokeCheck();
            lines.Add("Real MainForm construction, all 9 pages (including Overview), and RefreshHardwareState: OK");
        }

        // Pass 2: Simulated AERO X16 hardware (exercises active dGPU, fan curves, thermal probes, tuning, and RGB)
        {
            var settingsStore = new JsonSettingsStore();
            using var sim = new SimulatedHardwareBackend();
            var report = sim.RunPreCheck();

            using (var dlg = new HardwarePreCheckDialog(sim, report, initiallyUnlocked: true))
            {
                dlg.CreateControl();
                dlg.PerformLayout();
            }

            using var kbEngine = new KeyboardBacklightEngine(sim, sim);
            using var fanEngine = new FanCurveEngine(sim);
            using var orchestrator = new ProfileOrchestrator(sim, sim, sim, settingsStore, kbEngine, sim, fanEngine);
            using var form = new MainForm(orchestrator, sim, sim, sim, sim, report, simBackend: sim);
            form.RunSmokeCheck();
            lines.Add("Simulated AERO X16 MainForm construction, all 8 pages, and RefreshHardwareState: OK");
        }

        lines.Add("SMOKE_TEST_OK");
        WriteSmokeOutput(smokeLogPath, string.Join(Environment.NewLine, lines));
        return 0;
    }

    private static void ReportFatalException(string phase, Exception ex, bool smokeTest, string? smokeLogPath)
    {
        var report = $"[{DateTime.UtcNow:O}] VoltDeck {phase}{Environment.NewLine}{ex}{Environment.NewLine}";
        try
        {
            var dir = Path.GetDirectoryName(CrashLogPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.AppendAllText(CrashLogPath, report + Environment.NewLine);
        }
        catch
        {
            // Ignore secondary logging failure
        }

        if (smokeTest)
        {
            WriteSmokeOutput(smokeLogPath, "SMOKE_TEST_FAILED" + Environment.NewLine + report);
            return;
        }

        try
        {
            MessageBox.Show(
                $"VoltDeck encountered a startup error ({phase}):\n\n{ex.GetType().Name}: {ex.Message}\n\n" +
                $"Full details were saved to:\n{CrashLogPath}",
                "VoltDeck Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        catch
        {
            // Ignore if UI cannot be shown
        }
    }

    private static void WriteSmokeOutput(string? smokeLogPath, string text)
    {
        try
        {
            Console.WriteLine(text);
        }
        catch { }

        if (!string.IsNullOrWhiteSpace(smokeLogPath))
        {
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(smokeLogPath));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(smokeLogPath, text + Environment.NewLine);
            }
            catch { }
        }
    }
}
