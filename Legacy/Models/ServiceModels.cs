using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SvcTrim.Models;

public enum TrimTier
{
    Safe = 0,
    Aggressive = 1,
    ManualUser = 2
}

public enum ServiceScope
{
    MicrosoftTrimmable = 0,
    UserProgram = 1
}

public enum ServiceStartKind
{
    Boot = 0,
    System = 1,
    Automatic = 2,
    AutomaticDelayed = 20,
    Manual = 3,
    Disabled = 4,
    Unknown = 99
}

public sealed record CatalogEntry(
    string ServiceName,
    string Category,
    TrimTier Tier,
    string ImpactSummary);

public sealed class ServiceBackupEntry
{
    public string ServiceName { get; set; } = string.Empty;
    public int OriginalStartValue { get; set; } = 3;
    public bool OriginalDelayedAutoStart { get; set; }
    public bool WasRunningInitially { get; set; }
    public DateTime CapturedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AppConfig
{
    /// <summary>
    /// Unified boot &amp; tray suppression package (contains selected Microsoft services AND manually selected User Program services).
    /// </summary>
    public HashSet<string> SuppressedServices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Services explicitly pinned as "Untouched" by the user so presets and boot guard never stop them.
    /// </summary>
    public HashSet<string> PinnedUntouchedServices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool EnforceOnBoot { get; set; }
    public bool StartMinimizedToTray { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public DateTime? LastEnforcedUtc { get; set; }
}

public sealed class CoreProtectedServiceItem
{
    public string ServiceName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public string StartTypeText { get; init; } = string.Empty;
    public string ProtectionReason { get; init; } = string.Empty;
    public string BinaryPath { get; init; } = string.Empty;
}

public sealed class ManagedServiceItem : INotifyPropertyChanged
{
    private bool _isSelected;
    private bool _isRunning;
    private string _statusText = "Stopped";
    private ServiceStartKind _startKind = ServiceStartKind.Manual;
    private string? _originalStartLabel;
    private bool _isSuppressedOnBoot;
    private bool _isPinnedUntouched;

    public required string ServiceName { get; init; }
    public required string DisplayName { get; init; }
    public required string Category { get; init; }
    public required TrimTier Tier { get; init; }
    public required ServiceScope Scope { get; init; }
    public required string Publisher { get; init; }
    public required string ImpactSummary { get; init; }
    public required string BinaryPath { get; init; }

    public string TierLabel => Tier switch
    {
        TrimTier.Safe => "Safe",
        TrimTier.Aggressive => "Aggressive",
        _ => "Manual"
    };

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isPinnedUntouched && value)
                value = false;

            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsPinnedUntouched
    {
        get => _isPinnedUntouched;
        set
        {
            if (_isPinnedUntouched != value)
            {
                _isPinnedUntouched = value;
                if (value && _isSelected)
                {
                    _isSelected = false;
                    OnPropertyChanged(nameof(IsSelected));
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(UntouchButtonLabel));
            }
        }
    }

    public string UntouchButtonLabel => _isPinnedUntouched ? "Untouched" : "Pin Untouch";

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (_isRunning != value)
            {
                _isRunning = value;
                OnPropertyChanged();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        set
        {
            if (_statusText != value)
            {
                _statusText = value;
                OnPropertyChanged();
            }
        }
    }

    public ServiceStartKind StartKind
    {
        get => _startKind;
        set
        {
            if (_startKind != value)
            {
                _startKind = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StartTypeText));
                OnPropertyChanged(nameof(IsDisabled));
            }
        }
    }

    public bool IsDisabled => _startKind == ServiceStartKind.Disabled;

    public string StartTypeText => _startKind switch
    {
        ServiceStartKind.Automatic => "Automatic",
        ServiceStartKind.AutomaticDelayed => "Auto (Delayed)",
        ServiceStartKind.Manual => "Manual",
        ServiceStartKind.Disabled => "Disabled",
        ServiceStartKind.Boot => "Boot",
        ServiceStartKind.System => "System",
        _ => "Unknown"
    };

    public string? OriginalStartLabel
    {
        get => _originalStartLabel;
        set
        {
            if (_originalStartLabel != value)
            {
                _originalStartLabel = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasBackup));
            }
        }
    }

    public bool HasBackup => !string.IsNullOrEmpty(_originalStartLabel);

    public bool IsSuppressedOnBoot
    {
        get => _isSuppressedOnBoot;
        set
        {
            if (_isSuppressedOnBoot != value)
            {
                _isSuppressedOnBoot = value;
                OnPropertyChanged();
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
