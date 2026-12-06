using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SvcTrim.Models;
using SvcTrim.Services;

namespace SvcTrim;

public partial class MainWindow : Window
{
    private enum ActiveTab
    {
        Microsoft = 0,
        UserPrograms = 1,
        CoreProtected = 2
    }

    private readonly App _app;
    private readonly ObservableCollection<ManagedServiceItem> _msItems = [];
    private readonly ObservableCollection<ManagedServiceItem> _userItems = [];
    private readonly ObservableCollection<CoreProtectedServiceItem> _coreItems = [];

    private readonly ICollectionView _msView;
    private readonly ICollectionView _userView;
    private readonly ICollectionView _coreView;

    private ActiveTab _activeTab = ActiveTab.Microsoft;
    private bool _isLoadingUi;
    private bool _isBusy;

    public MainWindow(App app)
    {
        _app = app;
        InitializeComponent();

        _msView = CollectionViewSource.GetDefaultView(_msItems);
        _msView.Filter = FilterMsItem;
        MsGrid.ItemsSource = _msView;

        _userView = CollectionViewSource.GetDefaultView(_userItems);
        _userView.Filter = FilterUserItem;
        UserGrid.ItemsSource = _userView;

        _coreView = CollectionViewSource.GetDefaultView(_coreItems);
        _coreView.Filter = FilterCoreItem;
        CoreGrid.ItemsSource = _coreView;

        InitializeCategories();
        ApplyPrivilegeState();
        ReloadAllData();
    }

    private void Window_SourceInitialized(object sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        SecurityHelper.ApplyWin11DarkWindowChrome(hwnd, smallRounded: false);
    }

    private void InitializeCategories()
    {
        _isLoadingUi = true;
        CategoryFilterBox.Items.Clear();
        CategoryFilterBox.Items.Add("All Categories");
        foreach (var cat in ServiceCatalog.Entries.Select(e => e.Category).Distinct())
        {
            CategoryFilterBox.Items.Add(cat);
        }
        CategoryFilterBox.SelectedIndex = 0;
        _isLoadingUi = false;
    }

    private void ApplyPrivilegeState()
    {
        bool isAdmin = SecurityHelper.IsAdministrator();
        ElevatedPill.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        NonAdminBanner.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;
    }

    public void ReloadAllData(string? customStatusMessage = null)
    {
        _isLoadingUi = true;
        try
        {
            var cfg = _app.Store.LoadConfig();
            BootKeepOffSwitch.IsChecked = cfg.EnforceOnBoot && BootSchedulerService.IsBootTaskRegistered();
            CloseToTrayCheck.IsChecked = cfg.MinimizeToTrayOnClose;

            var prevMsSelected = _msItems.Count > 0
                ? _msItems.Where(i => i.IsSelected).Select(i => i.ServiceName).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : null;

            var prevUserSelected = _userItems.Count > 0
                ? _userItems.Where(i => i.IsSelected).Select(i => i.ServiceName).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : null;

            var snapshot = _app.Engine.ScanSystemServices();

            _msItems.Clear();
            foreach (var item in snapshot.MicrosoftServices)
            {
                if (prevMsSelected != null && !item.IsPinnedUntouched)
                    item.IsSelected = prevMsSelected.Contains(item.ServiceName);
                _msItems.Add(item);
            }

            _userItems.Clear();
            foreach (var item in snapshot.UserProgramServices)
            {
                if (prevUserSelected != null && !item.IsPinnedUntouched)
                    item.IsSelected = prevUserSelected.Contains(item.ServiceName);
                _userItems.Add(item);
            }

            _coreItems.Clear();
            foreach (var item in snapshot.CoreProtectedServices)
            {
                _coreItems.Add(item);
            }

            UpdateHeaderCounters(cfg);

            TabMsBtn.Content = $"Microsoft Services ({_msItems.Count})";
            TabUserBtn.Content = $"User Programs - Manual ({_userItems.Count})";
            TabCoreBtn.Content = $"Core OS Locked ({_coreItems.Count})";

            UpdateSelectedButtonCount();
            _msView.Refresh();
            _userView.Refresh();
            _coreView.Refresh();

            if (!string.IsNullOrWhiteSpace(customStatusMessage))
            {
                SetStatus(customStatusMessage, isBusy: false);
            }
            else
            {
                int runningMs = _msItems.Count(x => x.IsRunning);
                int runningUser = _userItems.Count(x => x.IsRunning);
                SetStatus(
                    $"Scanned {_msItems.Count} MS services ({runningMs} running) and {_userItems.Count} User Program services ({runningUser} running).",
                    isBusy: false);
            }
        }
        finally
        {
            _isLoadingUi = false;
        }
    }

    private void UpdateHeaderCounters(AppConfig cfg)
    {
        int runningMs = _msItems.Count(x => x.IsRunning);
        int runningUser = _userItems.Count(x => x.IsRunning);
        int bootPkgCount = cfg.SuppressedServices.Count;
        int pinnedCount = cfg.PinnedUntouchedServices.Count;

        RunningMsCountText.Text = runningMs.ToString();
        RunningMsCountText.Foreground = runningMs == 0
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(124, 212, 112))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(229, 174, 82));

        RunningUserCountText.Text = runningUser.ToString();
        BootPackageCountText.Text = bootPkgCount.ToString();
        PinnedUntouchedCountText.Text = pinnedCount.ToString();
    }

    private bool FilterMsItem(object obj)
    {
        if (obj is not ManagedServiceItem item)
            return false;

        if (CategoryFilterBox.SelectedIndex > 0 &&
            CategoryFilterBox.SelectedItem is string selectedCat &&
            !string.Equals(item.Category, selectedCat, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string query = SearchBox.Text?.Trim() ?? string.Empty;
        if (query.Length > 0)
        {
            return item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.ServiceName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.ImpactSummary.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Category.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private bool FilterUserItem(object obj)
    {
        if (obj is not ManagedServiceItem item)
            return false;

        string query = SearchBox.Text?.Trim() ?? string.Empty;
        if (query.Length > 0)
        {
            return item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.ServiceName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.Publisher.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.BinaryPath.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private bool FilterCoreItem(object obj)
    {
        if (obj is not CoreProtectedServiceItem item)
            return false;

        string query = SearchBox.Text?.Trim() ?? string.Empty;
        if (query.Length > 0)
        {
            return item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.ServiceName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.ProtectionReason.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private void UpdateSelectedButtonCount()
    {
        int msSel = _msItems.Count(x => x.IsSelected && !x.IsPinnedUntouched);
        int userSel = _userItems.Count(x => x.IsSelected && !x.IsPinnedUntouched);
        int total = msSel + userSel;
        string verb = DisableStartupCheck?.IsChecked == true ? "Stop & Block Boot" : "Stop Selected";

        if (msSel > 0 && userSel > 0)
            StopSelectedBtnLabel.Text = $"{verb} ({msSel} MS + {userSel} User)";
        else if (userSel > 0)
            StopSelectedBtnLabel.Text = $"{verb} ({userSel} User)";
        else if (msSel > 0)
            StopSelectedBtnLabel.Text = $"{verb} ({msSel} MS)";
        else
            StopSelectedBtnLabel.Text = verb;

        StopSelectedBtn.IsEnabled = !_isBusy && total > 0;
        RestoreSelectedBtn.IsEnabled = !_isBusy && total > 0;
        RestoreAllBtn.IsEnabled = !_isBusy;
    }

    private void SetStatus(string text, bool isBusy)
    {
        _isBusy = isBusy;
        StatusFooterText.Text = text;
        StatusFooterDot.Fill = isBusy
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 194, 255))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(108, 203, 95));
        UpdateSelectedButtonCount();
    }

    private bool RequireElevationOrPrompt()
    {
        if (SecurityHelper.IsAdministrator())
            return true;

        var res = System.Windows.MessageBox.Show(
            this,
            "Modifying Windows or User Program services and boot tasks requires Administrator permission.\n\nWould you like to relaunch SvcTrim as Administrator now?",
            "Administrator Permission Required",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (res == MessageBoxResult.Yes)
        {
            ElevateButton_Click(this, new RoutedEventArgs());
        }
        return false;
    }

    #region Presets, Pin Untouch & Tab Switching

    private void SelectSafePreset_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _msItems)
            item.IsSelected = !item.IsPinnedUntouched && item.Tier == TrimTier.Safe;

        UpdateSelectedButtonCount();
        int skipped = _msItems.Count(x => x.IsPinnedUntouched && x.Tier == TrimTier.Safe);
        SetStatus(
            skipped > 0
                ? $"Selected Safe MS Preset ({skipped} pinned Untouched skipped; manual User selections preserved)."
                : "Selected Safe MS Preset (manual User Program selections preserved).",
            false);
    }

    private void SelectAggressivePreset_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _msItems)
            item.IsSelected = !item.IsPinnedUntouched;

        UpdateSelectedButtonCount();
        int skipped = _msItems.Count(x => x.IsPinnedUntouched);
        SetStatus(
            skipped > 0
                ? $"Selected Aggressive MS Preset ({skipped} pinned Untouched skipped; manual User selections preserved)."
                : "Selected Aggressive MS Preset (manual User Program selections preserved).",
            false);
    }

    private void SelectRunning_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab == ActiveTab.UserPrograms)
        {
            foreach (var item in _userItems)
                item.IsSelected = !item.IsPinnedUntouched && item.IsRunning;
            SetStatus("Selected currently running User Program services (excluding Pinned Untouched).", false);
        }
        else
        {
            foreach (var item in _msItems)
                item.IsSelected = !item.IsPinnedUntouched && item.IsRunning;
            SetStatus("Selected currently running Microsoft services (excluding Pinned Untouched).", false);
        }
        UpdateSelectedButtonCount();
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab == ActiveTab.UserPrograms)
        {
            foreach (var item in _userItems)
                item.IsSelected = false;
        }
        else
        {
            foreach (var item in _msItems)
                item.IsSelected = false;
        }
        UpdateSelectedButtonCount();
    }

    private void MsHeaderSelectAllCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.CheckBox cb) return;
        bool check = cb.IsChecked == true;
        foreach (var obj in _msView)
        {
            if (obj is ManagedServiceItem item && !item.IsPinnedUntouched)
                item.IsSelected = check;
        }
        UpdateSelectedButtonCount();
    }

    private void UserHeaderSelectAllCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.CheckBox cb) return;
        bool check = cb.IsChecked == true;
        foreach (var obj in _userView)
        {
            if (obj is ManagedServiceItem item && !item.IsPinnedUntouched)
                item.IsSelected = check;
        }
        UpdateSelectedButtonCount();
    }

    private void RowSelectionCheckBox_Click(object sender, RoutedEventArgs e)
    {
        UpdateSelectedButtonCount();
    }

    private void ToggleUntouchPin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not ManagedServiceItem item)
            return;

        bool newPinState = !item.IsPinnedUntouched;
        item.IsPinnedUntouched = newPinState;
        if (newPinState)
            item.IsSuppressedOnBoot = false;

        _app.Engine.SetPinnedUntouched(item.ServiceName, newPinState);
        UpdateHeaderCounters(_app.Store.LoadConfig());
        UpdateSelectedButtonCount();

        SetStatus(
            newPinState
                ? $"Pinned '{item.DisplayName}' as Untouched — presets and boot guard will never stop it."
                : $"Unpinned '{item.DisplayName}' — can now be selected or trimmed.",
            false);
    }

    private void CategoryFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingUi) return;
        _msView.Refresh();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoadingUi) return;
        _msView.Refresh();
        _userView.Refresh();
        _coreView.Refresh();
    }

    private void ActivateTab(ActiveTab tab)
    {
        _activeTab = tab;
        MsGrid.Visibility = tab == ActiveTab.Microsoft ? Visibility.Visible : Visibility.Collapsed;
        UserGrid.Visibility = tab == ActiveTab.UserPrograms ? Visibility.Visible : Visibility.Collapsed;
        CoreGrid.Visibility = tab == ActiveTab.CoreProtected ? Visibility.Visible : Visibility.Collapsed;
        CategoryFilterBox.IsEnabled = tab == ActiveTab.Microsoft;

        var activeBg = new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 51, 51));
        var activeFg = new SolidColorBrush(System.Windows.Media.Color.FromRgb(242, 242, 242));
        var inactiveFg = new SolidColorBrush(System.Windows.Media.Color.FromRgb(166, 166, 166));

        TabMsBtn.Background = tab == ActiveTab.Microsoft ? activeBg : System.Windows.Media.Brushes.Transparent;
        TabMsBtn.Foreground = tab == ActiveTab.Microsoft ? activeFg : inactiveFg;

        TabUserBtn.Background = tab == ActiveTab.UserPrograms ? activeBg : System.Windows.Media.Brushes.Transparent;
        TabUserBtn.Foreground = tab == ActiveTab.UserPrograms ? activeFg : inactiveFg;

        TabCoreBtn.Background = tab == ActiveTab.CoreProtected ? activeBg : System.Windows.Media.Brushes.Transparent;
        TabCoreBtn.Foreground = tab == ActiveTab.CoreProtected ? activeFg : inactiveFg;
    }

    private void TabMsBtn_Click(object sender, RoutedEventArgs e) => ActivateTab(ActiveTab.Microsoft);
    private void TabUserBtn_Click(object sender, RoutedEventArgs e) => ActivateTab(ActiveTab.UserPrograms);
    private void TabCoreBtn_Click(object sender, RoutedEventArgs e) => ActivateTab(ActiveTab.CoreProtected);

    #endregion

    #region Execution & Boot Guard Handlers

    private List<string> GetAllSelectedTargets()
    {
        return _msItems.Where(x => x.IsSelected && !x.IsPinnedUntouched).Select(x => x.ServiceName)
            .Concat(_userItems.Where(x => x.IsSelected && !x.IsPinnedUntouched).Select(x => x.ServiceName))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async void StopSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !RequireElevationOrPrompt()) return;

        var targets = GetAllSelectedTargets();
        if (targets.Count == 0) return;

        bool disableStartup = DisableStartupCheck.IsChecked == true || BootKeepOffSwitch.IsChecked == true;
        var sw = Stopwatch.StartNew();

        SetStatus($"Stopping {targets.Count} selected services (MS + manual User) & updating boot package...", isBusy: true);
        var progress = new Progress<string>(msg => StatusFooterText.Text = msg);

        var summary = await _app.Engine.StopAndSuppressAsync(
            targets,
            disableStartup,
            allowManualUserServices: true,
            progress);
        sw.Stop();

        string resultMsg = summary.Failed == 0
            ? $"Stopped & saved {summary.Succeeded} services into boot package in {sw.Elapsed.TotalSeconds:F1}s."
            : $"Processed {summary.Succeeded} services ({summary.Failed} busy/protected: {summary.Errors.FirstOrDefault()}).";

        ReloadAllData(resultMsg);
    }

    private async void RestoreSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !RequireElevationOrPrompt()) return;

        var targets = GetAllSelectedTargets();
        if (targets.Count == 0) return;

        SetStatus($"Restoring {targets.Count} services to original startup mode...", isBusy: true);
        var progress = new Progress<string>(msg => StatusFooterText.Text = msg);

        var summary = await _app.Engine.RestoreServicesAsync(targets, startIfOriginallyRunning: true, progress);
        string msg = summary.Failed == 0
            ? $"Restored {summary.Succeeded} services to original startup settings."
            : $"Restored {summary.Succeeded} services ({summary.Failed} errors: {summary.Errors.FirstOrDefault()}).";

        ReloadAllData(msg);
    }

    private async void RestoreAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !RequireElevationOrPrompt()) return;

        var backups = _app.Store.LoadBackups();
        var config = _app.Store.LoadConfig();
        var allTouched = backups.Keys
            .Union(config.SuppressedServices, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (allTouched.Count == 0)
        {
            SetStatus("No Microsoft or User services have been modified yet.", isBusy: false);
            return;
        }

        var confirm = System.Windows.MessageBox.Show(
            this,
            $"Restore all {allTouched.Count} backed-up Microsoft and User Program services to their original settings?",
            "Restore All Defaults",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        SetStatus($"Restoring all {allTouched.Count} services from baseline backup...", isBusy: true);
        var summary = await _app.Engine.RestoreServicesAsync(allTouched, startIfOriginallyRunning: true);

        ReloadAllData($"Restored {summary.Succeeded} services from baseline backup.");
    }

    private async void SingleRowAction_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || sender is not System.Windows.Controls.Button btn || btn.Tag is not ManagedServiceItem item)
            return;

        if (item.IsPinnedUntouched)
        {
            SetStatus($"'{item.DisplayName}' is pinned as Untouched. Unpin it first to modify.", false);
            return;
        }

        if (!RequireElevationOrPrompt())
            return;

        bool shouldRestore = !item.IsRunning && item.IsDisabled;
        if (shouldRestore)
        {
            SetStatus($"Restoring {item.DisplayName}...", isBusy: true);
            var summary = await _app.Engine.RestoreServicesAsync([item.ServiceName], startIfOriginallyRunning: true);
            ReloadAllData(summary.Failed == 0
                ? $"Restored {item.DisplayName}."
                : $"Failed to restore {item.ServiceName}: {summary.Errors.FirstOrDefault()}");
        }
        else
        {
            bool disableStartup = DisableStartupCheck.IsChecked == true || BootKeepOffSwitch.IsChecked == true;
            SetStatus($"Stopping {item.DisplayName}...", isBusy: true);
            var summary = await _app.Engine.StopAndSuppressAsync(
                [item.ServiceName],
                disableStartup,
                allowManualUserServices: true);
            ReloadAllData(summary.Failed == 0
                ? $"Stopped {item.DisplayName} and added to boot package."
                : $"Could not stop {item.ServiceName}: {summary.Errors.FirstOrDefault()}");
        }
    }

    private void BootKeepOffSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;

        if (!RequireElevationOrPrompt())
        {
            BootKeepOffSwitch.IsChecked = false;
            return;
        }

        bool enable = BootKeepOffSwitch.IsChecked == true;
        var (ok, message) = BootSchedulerService.SetBootEnforcementEnabled(enable);
        if (ok)
        {
            var cfg = _app.Store.LoadConfig();
            cfg.EnforceOnBoot = enable;
            _app.Store.SaveConfig(cfg);
            SetStatus(message, isBusy: false);
        }
        else
        {
            BootKeepOffSwitch.IsChecked = !enable;
            SetStatus(message, isBusy: false);
            System.Windows.MessageBox.Show(this, message, "Boot Enforcement Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CloseToTrayCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;
        var cfg = _app.Store.LoadConfig();
        cfg.MinimizeToTrayOnClose = CloseToTrayCheck.IsChecked == true;
        _app.Store.SaveConfig(cfg);
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isBusy)
            ReloadAllData();
    }

    private void ElevateButton_Click(object sender, RoutedEventArgs e)
    {
        if (SecurityHelper.TryRelaunchAsAdministrator("--force-show"))
        {
            _app.ShutdownCompletely();
        }
    }

    private void OpenBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_app.Store.StorageDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _app.Store.StorageDirectory,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell open error
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.F5 && !_isBusy)
        {
            ReloadAllData();
            e.Handled = true;
        }
        else if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (_app.IsShuttingDown)
            return;

        var cfg = _app.Store.LoadConfig();
        if (cfg.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            _app.NotifyMinimizedToTrayOnce();
        }
        else
        {
            _app.ShutdownCompletely();
        }
    }

    #endregion
}
