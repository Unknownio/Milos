using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using SvcTrim.Models;
using SvcTrim.Services;

namespace SvcTrim;

public partial class TrayFlyoutWindow : Window
{
    private readonly App _app;
    private bool _updatingUi;

    public TrayFlyoutWindow(App app)
    {
        _app = app;
        InitializeComponent();
    }

    private void Window_SourceInitialized(object sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        SecurityHelper.ApplyWin11DarkWindowChrome(hwnd, smallRounded: true);
    }

    public void ShowNearCursor()
    {
        RefreshQuickStatus();

        // Ensure layout height is measured before positioning above taskbar
        Show();
        UpdateLayout();

        var cursorPx = System.Windows.Forms.Control.MousePosition;
        var screen = System.Windows.Forms.Screen.FromPoint(cursorPx);
        var workAreaPx = screen.WorkingArea;

        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        double cursorDipX = cursorPx.X / dpiX;
        double cursorDipY = cursorPx.Y / dpiY;

        double workLeft = workAreaPx.Left / dpiX;
        double workTop = workAreaPx.Top / dpiY;
        double workRight = workAreaPx.Right / dpiX;
        double workBottom = workAreaPx.Bottom / dpiY;

        double targetLeft = cursorDipX - (ActualWidth / 2.0);
        double targetTop = cursorDipY - ActualHeight - 10;

        // Clamp inside monitor working area (never overlap taskbar or clip off-screen)
        if (targetLeft + ActualWidth > workRight - 8)
            targetLeft = workRight - ActualWidth - 8;
        if (targetLeft < workLeft + 8)
            targetLeft = workLeft + 8;

        if (targetTop + ActualHeight > workBottom - 8)
            targetTop = workBottom - ActualHeight - 8;
        if (targetTop < workTop + 8)
            targetTop = workTop + 8;

        Left = targetLeft;
        Top = targetTop;
        Activate();
    }

    private void RefreshQuickStatus()
    {
        _updatingUi = true;
        try
        {
            bool isAdmin = SecurityHelper.IsAdministrator();
            AdminBadgeText.Text = isAdmin ? "ADMIN" : "PREVIEW";
            AdminBadgeText.Foreground = isAdmin
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(124, 212, 112))
                : new SolidColorBrush(System.Windows.Media.Color.FromRgb(227, 179, 65));

            var snapshot = _app.Engine.ScanSystemServices();
            var cfg = _app.Store.LoadConfig();
            int runningMs = snapshot.MicrosoftServices.Count(s => s.IsRunning);
            int pkgCount = cfg.SuppressedServices.Count;

            StatusSummaryText.Text = $"{runningMs} MS running · {pkgCount} in boot package";

            BootEnforceSwitch.IsChecked = cfg.EnforceOnBoot && BootSchedulerService.IsBootTaskRegistered();
        }
        finally
        {
            _updatingUi = false;
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        Hide();
    }

    private async void StopSafeButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        await _app.ExecuteQuickPresetFromTrayAsync(TrimTier.Safe);
    }

    private async void StopAggressiveButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        await _app.ExecuteQuickPresetFromTrayAsync(TrimTier.Aggressive);
    }

    private async void ReenforceButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        await _app.ExecuteReenforceFromTrayAsync();
    }

    private async void RestoreAllButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        await _app.ExecuteRestoreAllFromTrayAsync();
    }

    private void BootEnforceSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingUi) return;

        if (!SecurityHelper.IsAdministrator())
        {
            BootEnforceSwitch.IsChecked = false;
            Hide();
            _app.PromptElevationOrShowMain();
            return;
        }

        bool target = BootEnforceSwitch.IsChecked == true;
        var (ok, msg) = BootSchedulerService.SetBootEnforcementEnabled(target);
        if (ok)
        {
            var cfg = _app.Store.LoadConfig();
            cfg.EnforceOnBoot = target;
            _app.Store.SaveConfig(cfg);
            _app.NotifyMainWindowStateChanged(msg);
        }
        else
        {
            BootEnforceSwitch.IsChecked = !target;
            _app.ShowTrayBalloon("Boot Enforcement", msg);
        }
    }

    private void OpenMainWindowButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _app.ShowAndActivateMainWindow();
    }

    private void ExitAppButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _app.ShutdownCompletely();
    }
}
