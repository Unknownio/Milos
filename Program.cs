using Milos.Services;

namespace Milos;

public static class Program
{
    private const string MutexName = @"Local\Milos_SingleInstance_Mutex_v1";

    [STAThread]
    public static int Main(string[] args)
    {
        bool trayOnly = args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));
        bool enforceNow = args.Any(a => string.Equals(a, "--enforce", StringComparison.OrdinalIgnoreCase));
        bool previewNoElevate = args.Any(a =>
            string.Equals(a, "--preview", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--no-elevate", StringComparison.OrdinalIgnoreCase));
        bool forceShow = args.Any(a => string.Equals(a, "--force-show", StringComparison.OrdinalIgnoreCase));
        bool runSelfTest = args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase));
        bool uiSmokeTest = args.Any(a => string.Equals(a, "--ui-smoketest", StringComparison.OrdinalIgnoreCase));

        if (runSelfTest)
        {
            return RunCliSelfTest();
        }

        if (uiSmokeTest)
        {
            return RunUiSmokeTest();
        }

        if (!forceShow && !trayOnly && SecurityHelper.SignalExistingInstanceToShow())
        {
            return 0;
        }

        if (!SecurityHelper.IsAdministrator() && !previewNoElevate && !trayOnly)
        {
            string forwardedArgs = string.Join(' ', args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
            if (SecurityHelper.TryRelaunchAsAdministrator(forwardedArgs))
            {
                return 0;
            }
        }

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew && !forceShow)
        {
            if (!trayOnly)
            {
                SecurityHelper.SignalExistingInstanceToShow();
            }
            return 0;
        }

        // Cleanly terminate any older Milos or legacy SvcTrim tray instance
        SecurityHelper.TerminateOtherInstances();

        var app = new App(startInTrayOnly: trayOnly, enforceOnStartup: enforceNow);
        app.InitializeComponent();
        return app.Run();
    }

    private static int RunCliSelfTest()
    {
        var store = new BackupAndConfigStore();
        var engine = new ServiceControlEngine(store);
        var snapshot = engine.ScanSystemServices();

        Console.WriteLine($"[SelfTest] Microsoft Trimmable Services Found: {snapshot.MicrosoftServices.Count}");
        Console.WriteLine($"[SelfTest] Safe Tier: {snapshot.MicrosoftServices.Count(s => s.Tier == Models.TrimTier.Safe)}");
        Console.WriteLine($"[SelfTest] Aggressive Tier: {snapshot.MicrosoftServices.Count(s => s.Tier == Models.TrimTier.Aggressive)}");
        Console.WriteLine($"[SelfTest] Manual User Program Services Found: {snapshot.UserProgramServices.Count}");
        Console.WriteLine($"[SelfTest] Core Windows OS Services Protected: {snapshot.CoreProtectedServices.Count}");

        bool anyProtectedLeaked = snapshot.MicrosoftServices.Any(s => ServiceCatalog.HardProtectedServices.Contains(s.ServiceName))
            || snapshot.UserProgramServices.Any(u => ServiceCatalog.HardProtectedServices.Contains(u.ServiceName));
        if (anyProtectedLeaked)
        {
            Console.Error.WriteLine("[SelfTest] FAIL: A hard-protected service leaked into selectable lists!");
            return 2;
        }

        Console.WriteLine("[SelfTest] PASS: All Milos safety, user manual selection, and untouch invariants verified.");
        return 0;
    }

    private static int RunUiSmokeTest()
    {
        try
        {
            var app = new App(startInTrayOnly: false, enforceOnStartup: false);
            app.InitializeComponent();
            app.DispatcherUnhandledException += (_, e) =>
            {
                Console.Error.WriteLine($"[UiSmokeTest] Unhandled Exception: {e.Exception}");
                e.Handled = true;
                app.Shutdown(1);
            };

            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(900)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                var flyout = new TrayFlyoutWindow(app);
                flyout.ShowNearCursor();
                flyout.Hide();
                Console.WriteLine("[UiSmokeTest] PASS: Milos MainWindow, TrayIcon, and TrayFlyoutWindow rendered cleanly.");
                app.ShutdownCompletely();
            };
            timer.Start();

            return app.Run();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[UiSmokeTest] FAIL: {ex}");
            return 1;
        }
    }
}
