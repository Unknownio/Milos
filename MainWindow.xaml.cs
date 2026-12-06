using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Milos.Models;
using Milos.Services;

namespace Milos;

public partial class MainWindow : Window
{
    private enum ActiveTab { Microsoft, UserPrograms, CoreProtected }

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
        SecurityHelper.ApplyWin11DarkWindowChrome(new WindowInteropHelper(this).Handle);
    }

    private void InitializeCategories()
    {
        _isLoadingUi = true;
        CategoryFilterBox.Items.Clear();
        CategoryFilterBox.Items.Add("All categories");
        foreach (var cat in ServiceCatalog.Entries.Select(e => e.Category).Distinct())
            CategoryFilterBox.Items.Add(cat);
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

            var prevMs = _msItems.Count > 0
                ? _msItems.Where(i => i.IsSelected).Select(i => i.ServiceName).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : null;
            var prevUser = _userItems.Count > 0
                ? _userItems.Where(i => i.IsSelected).Select(i => i.ServiceName).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : null;

            var snapshot = _app.Engine.ScanSystemServices();

            _msItems.Clear();
            foreach (var item in snapshot.MicrosoftServices)
            {
                if (prevMs != null && !item.IsPinnedUntouched)
                    item.IsSelected = prevMs.Contains(item.ServiceName);
                _msItems.Add(item);
            }

            _userItems.Clear();
            foreach (var item in snapshot.UserProgramServices)
            {
                if (prevUser != null && !item.IsPinnedUntouched)
                    item.IsSelected = prevUser.Contains(item.ServiceName);
                _userItems.Add(item);
            }

            _coreItems.Clear();
            foreach (var item in snapshot.CoreProtectedServices)
                _coreItems.Add(item);

            UpdateHeaderCounters(cfg);

            TabMsBtn.Content = $"Microsoft ({_msItems.Count})";
            TabUserBtn.Content = $"User Programs ({_userItems.Count})";
            TabCoreBtn.Content = $"Core OS ({_coreItems.Count})";

            UpdateSelectedButtonCount();
            _msView.Refresh();
            _userView.Refresh();
            _coreView.Refresh();

            SetStatus(customStatusMessage ??
                $"Scanned {_msItems.Count} Microsoft services ({_msItems.Count(x => x.IsRunning)} running) and {_userItems.Count} program services ({_userItems.Count(x => x.IsRunning)} running).",
                isBusy: false);
        }
        finally
        {
            _isLoadingUi = false;
        }
    }

    private void UpdateHeaderCounters(AppConfig cfg)
    {
        int runningMs = _msItems.Count(x => x.IsRunning);
        RunningMsCountText.Text = runningMs.ToString();
        RunningMsCountText.Foreground = new SolidColorBrush(runningMs == 0
            ? System.Windows.Media.Color.FromRgb(124, 212, 112)
            : System.Windows.Media.Color.FromRgb(229, 174, 82));
        RunningUserCountText.Text = _userItems.Count(x => x.IsRunning).ToString();
        BootPackageCountText.Text = cfg.SuppressedServices.Count.ToString();
        PinnedUntouchedCountText.Text = cfg.PinnedUntouchedServices.Count.ToString();
    }

    private string Query => SearchBox.Text?.Trim() ?? string.Empty;

    private bool FilterMsItem(object obj)
    {
        if (obj is not ManagedServiceItem item) return false;
        if (CategoryFilterBox.SelectedIndex > 0 && CategoryFilterBox.SelectedItem is string cat &&
            !string.Equals(item.Category, cat, StringComparison.OrdinalIgnoreCase))
            return false;
        string q = Query;
        return q.Length == 0
            || item.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.ServiceName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.ImpactSummary.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.Category.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private bool FilterUserItem(object obj)
    {
        if (obj is not ManagedServiceItem item) return false;
        string q = Query;
        return q.Length == 0
            || item.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.ServiceName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.BinaryPath.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private bool FilterCoreItem(object obj)
    {
        if (obj is not CoreProtectedServiceItem item) return false;
        string q = Query;
        return q.Length == 0
            || item.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.ServiceName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || item.ProtectionReason.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateSelectedButtonCount()
    {
        int msSel = _msItems.Count(x => x.IsSelected && !x.IsPinnedUntouched);
        int userSel = _userItems.Count(x => x.IsSelected && !x.IsPinnedUntouched);
        string verb = DisableStartupCheck?.IsChecked == true ? "Stop & Block Boot" : "Stop Selected";

        StopSelectedBtnLabel.Text = (msSel, userSel) switch
        {
            ( > 0, > 0) => $"{verb} ({msSel} MS + {userSel} User)",
            (0, > 0) => $"{verb} ({userSel} User)",
            ( > 0, 0) => $"{verb} ({msSel} MS)",
            _ => verb
        };

        StopSelectedBtn.IsEnabled = !_isBusy && msSel + userSel > 0;
        RestoreSelectedBtn.IsEnabled = !_isBusy && msSel + userSel > 0;
        RestoreAllBtn.IsEnabled = !_isBusy;
    }

    private void SetStatus(string text, bool isBusy)
    {
        _isBusy = isBusy;
        StatusFooterText.Text = text;
        StatusFooterDot.Fill = new SolidColorBrush(isBusy
            ? System.Windows.Media.Color.FromRgb(76, 194, 255)
            : System.Windows.Media.Color.FromRgb(108, 203, 95));
        UpdateSelectedButtonCount();
    }

    private bool RequireElevationOrPrompt()
    {
        if (SecurityHelper.IsAdministrator())
            return true;

        var res = System.Windows.MessageBox.Show(this,
            "Changing services or boot tasks needs Administrator rights.\n\nRelaunch Milos as Administrator now?",
            "Administrator required", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res == MessageBoxResult.Yes)
            ElevateButton_Click(this, new RoutedEventArgs());
        return false;
    }

    #region Presets, pins, tabs

    private void SelectSafePreset_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _msItems)
            item.IsSelected = !item.IsPinnedUntouched && item.Tier == TrimTier.Safe;
        UpdateSelectedButtonCount();
        SetStatus("Selected Safe Microsoft preset. User Program picks unchanged.", false);
    }

    private void SelectAggressivePreset_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _msItems)
            item.IsSelected = !item.IsPinnedUntouched;
        UpdateSelectedButtonCount();
        SetStatus("Selected Aggressive Microsoft preset. User Program picks unchanged.", false);
    }

    private IEnumerable<ManagedServiceItem> ActiveItems =>
        _activeTab == ActiveTab.UserPrograms ? _userItems : _msItems;

    private void SelectRunning_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in ActiveItems)
            item.IsSelected = !item.IsPinnedUntouched && item.IsRunning;
        UpdateSelectedButtonCount();
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in ActiveItems)
            item.IsSelected = false;
        UpdateSelectedButtonCount();
    }

    private void ToggleAllVisible(ICollectionView view, object sender)
    {
        if (sender is not System.Windows.Controls.CheckBox cb) return;
        bool check = cb.IsChecked == true;
        foreach (var obj in view)
            if (obj is ManagedServiceItem item && !item.IsPinnedUntouched)
                item.IsSelected = check;
        UpdateSelectedButtonCount();
    }

    private void MsHeaderSelectAllCheck_Click(object sender, RoutedEventArgs e) => ToggleAllVisible(_msView, sender);
    private void UserHeaderSelectAllCheck_Click(object sender, RoutedEventArgs e) => ToggleAllVisible(_userView, sender);
    private void RowSelectionCheckBox_Click(object sender, RoutedEventArgs e) => UpdateSelectedButtonCount();

    private void ToggleUntouchPin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: ManagedServiceItem item }) return;

        bool pin = !item.IsPinnedUntouched;
        item.IsPinnedUntouched = pin;
        if (pin) item.IsSuppressedOnBoot = false;

        _app.Engine.SetPinnedUntouched(item.ServiceName, pin);
        UpdateHeaderCounters(_app.Store.LoadConfig());
        UpdateSelectedButtonCount();
        SetStatus(pin
            ? $"Pinned '{item.DisplayName}'. Presets and boot guard will skip it."
            : $"Unpinned '{item.DisplayName}'.", false);
    }

    private void CategoryFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoadingUi) _msView.Refresh();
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

        void Style(System.Windows.Controls.Button b, bool on)
        {
            b.Background = on ? activeBg : System.Windows.Media.Brushes.Transparent;
            b.Foreground = on ? activeFg : inactiveFg;
        }

        Style(TabMsBtn, tab == ActiveTab.Microsoft);
        Style(TabUserBtn, tab == ActiveTab.UserPrograms);
        Style(TabCoreBtn, tab == ActiveTab.CoreProtected);
    }

    private void TabMsBtn_Click(object sender, RoutedEventArgs e) => ActivateTab(ActiveTab.Microsoft);
    private void TabUserBtn_Click(object sender, RoutedEventArgs e) => ActivateTab(ActiveTab.UserPrograms);
    private void TabCoreBtn_Click(object sender, RoutedEventArgs e) => ActivateTab(ActiveTab.CoreProtected);

    #endregion

    #region Actions

    private List<string> GetAllSelectedTargets() =>
        _msItems.Concat(_userItems)
            .Where(x => x.IsSelected && !x.IsPinnedUntouched)
            .Select(x => x.ServiceName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private bool ShouldDisableStartup =>
        DisableStartupCheck.IsChecked == true || BootKeepOffSwitch.IsChecked == true;

    private async void StopSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !RequireElevationOrPrompt()) return;
        var targets = GetAllSelectedTargets();
        if (targets.Count == 0) return;

        var sw = Stopwatch.StartNew();
        SetStatus($"Stopping {targets.Count} services...", isBusy: true);
        var progress = new Progress<string>(msg => StatusFooterText.Text = msg);

        var summary = await _app.Engine.StopAndSuppressAsync(targets, ShouldDisableStartup, true, progress);
        ReloadAllData(summary.Failed == 0
            ? $"Stopped {summary.Succeeded} services and saved them to the boot list ({sw.Elapsed.TotalSeconds:F1}s)."
            : $"Stopped {summary.Succeeded}, {summary.Failed} failed: {summary.Errors.FirstOrDefault()}");
    }

    private async void RestoreSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !RequireElevationOrPrompt()) return;
        var targets = GetAllSelectedTargets();
        if (targets.Count == 0) return;

        SetStatus($"Restoring {targets.Count} services...", isBusy: true);
        var progress = new Progress<string>(msg => StatusFooterText.Text = msg);
        var summary = await _app.Engine.RestoreServicesAsync(targets, true, progress);
        ReloadAllData(summary.Failed == 0
            ? $"Restored {summary.Succeeded} services."
            : $"Restored {summary.Succeeded}, {summary.Failed} failed: {summary.Errors.FirstOrDefault()}");
    }

    private async void RestoreAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !RequireElevationOrPrompt()) return;

        var all = _app.Store.LoadBackups().Keys
            .Union(_app.Store.LoadConfig().SuppressedServices, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (all.Count == 0)
        {
            SetStatus("Nothing has been changed yet.", false);
            return;
        }

        if (System.Windows.MessageBox.Show(this,
                $"Restore all {all.Count} changed services to their original settings?",
                "Restore all defaults", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        SetStatus($"Restoring {all.Count} services...", isBusy: true);
        var summary = await _app.Engine.RestoreServicesAsync(all, true);
        ReloadAllData($"Restored {summary.Succeeded} services from backup.");
    }

    private async void SingleRowAction_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || sender is not System.Windows.Controls.Button { Tag: ManagedServiceItem item }) return;
        if (item.IsPinnedUntouched || !RequireElevationOrPrompt()) return;

        if (!item.IsRunning && item.IsDisabled)
        {
            SetStatus($"Restoring {item.DisplayName}...", isBusy: true);
            var s = await _app.Engine.RestoreServicesAsync([item.ServiceName], true);
            ReloadAllData(s.Failed == 0 ? $"Restored {item.DisplayName}." : $"Failed: {s.Errors.FirstOrDefault()}");
        }
        else
        {
            SetStatus($"Stopping {item.DisplayName}...", isBusy: true);
            var s = await _app.Engine.StopAndSuppressAsync([item.ServiceName], ShouldDisableStartup, true);
            ReloadAllData(s.Failed == 0 ? $"Stopped {item.DisplayName} and added it to the boot list." : $"Failed: {s.Errors.FirstOrDefault()}");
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
        }
        else
        {
            BootKeepOffSwitch.IsChecked = !enable;
            System.Windows.MessageBox.Show(this, message, "Boot guard", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        SetStatus(message, false);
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
        if (!_isBusy) ReloadAllData();
    }

    private void ElevateButton_Click(object sender, RoutedEventArgs e)
    {
        if (SecurityHelper.TryRelaunchAsAdministrator("--force-show"))
            _app.ShutdownCompletely();
    }

    private void OpenBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_app.Store.StorageDirectory);
            Process.Start(new ProcessStartInfo { FileName = _app.Store.StorageDirectory, UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.F5 && !_isBusy)
        {
            ReloadAllData();
            e.Handled = true;
        }
        else if (e.Key == Key.F && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (_app.IsShuttingDown) return;

        if (_app.Store.LoadConfig().MinimizeToTrayOnClose)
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
