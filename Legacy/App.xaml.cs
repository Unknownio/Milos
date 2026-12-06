using System.Windows;
using System.Windows.Threading;
using SvcTrim.Models;
using SvcTrim.Services;

namespace SvcTrim;

public partial class App : System.Windows.Application
{
    private readonly bool _startInTrayOnly;
    private readonly bool _enforceOnStartup;

    private System.Windows.Forms.NotifyIcon? _notifyIcon;
    private System.Drawing.Icon? _trayIconHandle;
    private MainWindow? _mainWindow;
    private TrayFlyoutWindow? _trayFlyout;
    private CancellationTokenSource? _pipeServerCts;
    private DispatcherTimer? _watchdogTimer;
    private bool _shownMinimizeHint;

    public BackupAndConfigStore Store { get; }
    public ServiceControlEngine Engine { get; }
    public bool IsShuttingDown { get; private set; }

    public App() : this(false, false)
    {
    }

    public App(bool startInTrayOnly, bool enforceOnStartup)
    {
        _startInTrayOnly = startInTrayOnly;
        _enforceOnStartup = enforceOnStartup;

        Store = new BackupAndConfigStore();
        Engine = new ServiceControlEngine(Store);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        InitializeTrayIcon();

        _pipeServerCts = SecurityHelper.StartSingleInstancePipeServer(() =>
        {
            Dispatcher.Invoke(ShowAndActivateMainWindow);
        });

        StartBackgroundGuardTimer();

        if (!_startInTrayOnly)
        {
            ShowAndActivateMainWindow();
        }

        if (_enforceOnStartup && SecurityHelper.IsAdministrator())
        {
            var summary = await Engine.EnforceConfiguredServicesAsync();
            if (summary.Succeeded > 0)
            {
                NotifyMainWindowStateChanged($"Boot guard enforced {summary.Succeeded} suppressed Microsoft services.");
            }
        }
    }

    private void InitializeTrayIcon()
    {
        try
        {
            var resInfo = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (resInfo != null)
            {
                using var s = resInfo.Stream;
                _trayIconHandle = new System.Drawing.Icon(s);
            }
        }
        catch
        {
            // Fallback to default application icon
        }

        _trayIconHandle ??= System.Drawing.SystemIcons.Shield;

        _notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = _trayIconHandle,
            Text = "SvcTrim — Microsoft Service Control",
            Visible = true
        };

        _notifyIcon.MouseUp += (_, args) =>
        {
            if (args.Button == System.Windows.Forms.MouseButtons.Right)
            {
                Dispatcher.Invoke(ShowTrayFlyoutMenu);
            }
            else if (args.Button == System.Windows.Forms.MouseButtons.Left)
            {
                Dispatcher.Invoke(() =>
                {
                    if (_trayFlyout is { IsVisible: true })
                    {
                        _trayFlyout.Hide();
                        return;
                    }
                    ShowAndActivateMainWindow();
                });
            }
        };
    }

    private void StartBackgroundGuardTimer()
    {
        // Periodically verify suppressed services haven't been silently restarted by Windows Update triggers
        _watchdogTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(10)
        };
        _watchdogTimer.Tick += async (_, _) =>
        {
            if (!SecurityHelper.IsAdministrator()) return;
            var cfg = Store.LoadConfig();
            if (cfg.EnforceOnBoot && cfg.SuppressedServices.Count > 0)
            {
                await Engine.EnforceConfiguredServicesAsync();
            }
        };
        _watchdogTimer.Start();
    }

    private void ShowTrayFlyoutMenu()
    {
        _trayFlyout ??= new TrayFlyoutWindow(this);
        _trayFlyout.ShowNearCursor();
    }

    public void ShowAndActivateMainWindow()
    {
        if (_mainWindow == null)
        {
            _mainWindow = new MainWindow(this);
            _mainWindow.Show();
        }
        else
        {
            if (!_mainWindow.IsVisible)
                _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
                _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.ReloadAllData();
        }

        _mainWindow.Activate();
        _mainWindow.Focus();
    }

    public void PromptElevationOrShowMain()
    {
        ShowAndActivateMainWindow();
        if (!SecurityHelper.IsAdministrator())
        {
            var res = System.Windows.MessageBox.Show(
                _mainWindow!,
                "Administrator permission is required to stop Windows services from the taskbar menu.\n\nRelaunch SvcTrim as Administrator now?",
                "SvcTrim — Administrator Required",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (res == MessageBoxResult.Yes && SecurityHelper.TryRelaunchAsAdministrator("--force-show"))
            {
                ShutdownCompletely();
            }
        }
    }

    public async Task ExecuteQuickPresetFromTrayAsync(TrimTier maxTier)
    {
        if (!SecurityHelper.IsAdministrator())
        {
            PromptElevationOrShowMain();
            return;
        }

        var snapshot = Engine.ScanSystemServices();
        var cfg = Store.LoadConfig();

        // Combine MS preset services (skipping PinnedUntouched) + any manually saved User Program services in the boot package
        var msTargets = snapshot.MicrosoftServices
            .Where(s => s.Tier <= maxTier && !s.IsPinnedUntouched)
            .Select(s => s.ServiceName);

        var savedUserTargets = snapshot.UserProgramServices
            .Where(u => cfg.SuppressedServices.Contains(u.ServiceName) && !u.IsPinnedUntouched)
            .Select(u => u.ServiceName);

        var targets = msTargets.Concat(savedUserTargets).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var summary = await Engine.StopAndSuppressAsync(targets, disableStartup: true, allowManualUserServices: true);
        string label = maxTier == TrimTier.Safe ? "Safe Trim" : "Aggressive Trim";
        string msg = $"Applied {label} (+ saved User package): {summary.Succeeded} services stopped & suppressed.";
        NotifyMainWindowStateChanged(msg);
        ShowTrayBalloon("SvcTrim", msg);
    }

    public async Task ExecuteReenforceFromTrayAsync()
    {
        if (!SecurityHelper.IsAdministrator())
        {
            PromptElevationOrShowMain();
            return;
        }

        var cfg = Store.LoadConfig();
        if (cfg.SuppressedServices.Count == 0)
        {
            ShowTrayBalloon("SvcTrim", "No suppressed services saved yet. Choose Apply Safe Trim or select services first.");
            return;
        }

        var summary = await Engine.EnforceConfiguredServicesAsync();
        string msg = $"Re-enforced {summary.Succeeded} suppressed Microsoft services.";
        NotifyMainWindowStateChanged(msg);
        ShowTrayBalloon("SvcTrim", msg);
    }

    public async Task ExecuteRestoreAllFromTrayAsync()
    {
        if (!SecurityHelper.IsAdministrator())
        {
            PromptElevationOrShowMain();
            return;
        }

        var backups = Store.LoadBackups();
        var cfg = Store.LoadConfig();
        var all = backups.Keys.Union(cfg.SuppressedServices, StringComparer.OrdinalIgnoreCase).ToList();
        if (all.Count == 0)
        {
            ShowTrayBalloon("SvcTrim", "All services are already at their baseline Windows settings.");
            return;
        }

        var summary = await Engine.RestoreServicesAsync(all, startIfOriginallyRunning: true);
        string msg = $"Restored {summary.Succeeded} services to original Windows settings.";
        NotifyMainWindowStateChanged(msg);
        ShowTrayBalloon("SvcTrim", msg);
    }

    public void NotifyMainWindowStateChanged(string statusMessage)
    {
        if (_mainWindow is { IsVisible: true })
        {
            _mainWindow.ReloadAllData(statusMessage);
        }
    }

    public void NotifyMinimizedToTrayOnce()
    {
        if (_shownMinimizeHint) return;
        _shownMinimizeHint = true;
        ShowTrayBalloon("SvcTrim is running in the tray", "Right-click the SvcTrim taskbar icon anytime for quick controls.");
    }

    public void ShowTrayBalloon(string title, string message)
    {
        if (_notifyIcon is { Visible: true })
        {
            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = message;
            _notifyIcon.BalloonTipIcon = System.Windows.Forms.ToolTipIcon.None;
            _notifyIcon.ShowBalloonTip(2500);
        }
    }

    public void ShutdownCompletely()
    {
        if (IsShuttingDown) return;
        IsShuttingDown = true;

        _watchdogTimer?.Stop();
        _pipeServerCts?.Cancel();

        if (_notifyIcon != null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }

        _trayIconHandle?.Dispose();
        _trayFlyout?.Close();
        _mainWindow?.Close();

        Shutdown(0);
    }
}
