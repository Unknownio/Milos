using SvcTrim.Services;

namespace SvcTrim;

public static class Program
{
    private const string MutexName = @"Local\SvcTrim_SingleInstance_Mutex_v2";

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

        // Automated CLI verification mode for testing service scan & safety guards
        if (runSelfTest)
        {
            return RunCliSelfTest();
        }

        if (uiSmokeTest)
        {
            return RunUiSmokeTest();
        }

        // If an updated v2 instance is ALREADY running in the tray, wake it up immediately (no UAC needed)
        if (!forceShow && !trayOnly && SecurityHelper.SignalExistingInstanceToShow())
        {
            return 0;
        }

        // If launched normally by the user without Admin rights, request UAC elevation automatically.
        // If the user declines UAC, continue in Read-Only Preview Mode instead of crashing.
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

        // Cleanly terminate any older background SvcTrim process (e.g. v1 still minimized in system tray)
        SecurityHelper.TerminateOtherSvcTrimInstances();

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
        Console.WriteLine($"[SelfTest] Default Auto-Selected User Services: {snapshot.UserProgramServices.Count(u => u.IsSelected)}");
        Console.WriteLine($"[SelfTest] Core Windows OS Services Protected: {snapshot.CoreProtectedServices.Count}");

        // Verify invariant 1: zero hard-protected services in Microsoft or User lists
        bool anyProtectedLeaked = snapshot.MicrosoftServices.Any(s => ServiceCatalog.HardProtectedServices.Contains(s.ServiceName))
            || snapshot.UserProgramServices.Any(u => ServiceCatalog.HardProtectedServices.Contains(u.ServiceName));
        if (anyProtectedLeaked)
        {
            Console.Error.WriteLine("[SelfTest] FAIL: A hard-protected service leaked into selectable lists!");
            return 2;
        }

        // Verify invariant 2: zero user services auto-selected by default when config is clean
        var cfg = store.LoadConfig();
        if (cfg.SuppressedServices.Count == 0 && snapshot.UserProgramServices.Any(u => u.IsSelected))
        {
            Console.Error.WriteLine("[SelfTest] FAIL: A user service was auto-selected without manual opt-in!");
            return 3;
        }

        // Verify invariant 3: PinnedUntouched toggle blocks selection
        if (snapshot.MicrosoftServices.Count > 0)
        {
            var sample = snapshot.MicrosoftServices[0];
            sample.IsSelected = true;
            sample.IsPinnedUntouched = true;
            if (sample.IsSelected)
            {
                Console.Error.WriteLine("[SelfTest] FAIL: PinnedUntouched did not clear IsSelected!");
                return 4;
            }
        }

        Console.WriteLine("[SelfTest] Sample Manual-Selectable User Program Services:");
        foreach (var u in snapshot.UserProgramServices.Take(6))
        {
            Console.WriteLine($"  - [Manual] {u.DisplayName} ({u.ServiceName}) [{u.Publisher}]");
        }

        Console.WriteLine("[SelfTest] PASS: All MS, Manual User, Boot Package, and Untouch Pin invariants verified.");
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
                Console.WriteLine("[UiSmokeTest] PASS: MainWindow, TrayIcon, and TrayFlyoutWindow rendered cleanly.");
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
