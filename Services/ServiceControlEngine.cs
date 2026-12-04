using System.ComponentModel;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32;
using SvcTrim.Models;

namespace SvcTrim.Services;

public sealed record ScanSnapshot(
    List<ManagedServiceItem> MicrosoftServices,
    List<ManagedServiceItem> UserProgramServices,
    List<CoreProtectedServiceItem> CoreProtectedServices);

public sealed record OperationSummary(
    int Succeeded,
    int Failed,
    List<string> Errors);

public sealed class ServiceControlEngine
{
    private readonly BackupAndConfigStore _store;

    public ServiceControlEngine(BackupAndConfigStore store)
    {
        _store = store;
    }

    public ScanSnapshot ScanSystemServices()
    {
        var config = _store.LoadConfig();
        var backups = _store.LoadBackups();

        var msServices = new List<ManagedServiceItem>();
        var userServices = new List<ManagedServiceItem>();
        var coreProtected = new List<CoreProtectedServiceItem>();

        ServiceController[] allServices;
        try
        {
            allServices = ServiceController.GetServices();
        }
        catch
        {
            allServices = [];
        }

        foreach (var sc in allServices.OrderBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            using (sc)
            {
                string svcName = sc.ServiceName;
                string displayName;
                ServiceControllerStatus status;

                try
                {
                    displayName = string.IsNullOrWhiteSpace(sc.DisplayName) ? svcName : sc.DisplayName;
                    status = sc.Status;
                }
                catch
                {
                    continue;
                }

                var (rawImagePath, startVal, delayedAuto) = ReadServiceRegistryConfig(svcName);
                var startKind = MapStartKind(startVal, delayedAuto);
                var (isMsBinary, publisher, normalizedExe) = ServiceCatalog.InspectBinaryOrigin(rawImagePath);
                string statusText = FormatStatus(status);
                string resolvedPath = string.IsNullOrEmpty(normalizedExe) ? rawImagePath : normalizedExe;

                backups.TryGetValue(svcName, out var backup);
                bool suppressed = config.SuppressedServices.Contains(svcName);
                bool pinnedUntouched = config.PinnedUntouchedServices.Contains(svcName);

                // 1. Third-party / User Program Service — Manual checkbox control + same Boot Suppression Package!
                if (!isMsBinary)
                {
                    // Guard just in case a hard-protected name ever matched
                    if (ServiceCatalog.HardProtectedServices.Contains(svcName))
                    {
                        coreProtected.Add(new CoreProtectedServiceItem
                        {
                            ServiceName = svcName,
                            DisplayName = displayName,
                            StatusText = statusText,
                            StartTypeText = FormatStartKind(startKind),
                            ProtectionReason = "Critical OS Core (Hard-Protected)",
                            BinaryPath = resolvedPath
                        });
                        continue;
                    }

                    userServices.Add(new ManagedServiceItem
                    {
                        ServiceName = svcName,
                        DisplayName = displayName,
                        Category = string.IsNullOrWhiteSpace(publisher) ? "User / Third-Party" : publisher,
                        Tier = TrimTier.ManualUser,
                        Scope = ServiceScope.UserProgram,
                        Publisher = string.IsNullOrWhiteSpace(publisher) ? "User / Third-Party App" : publisher,
                        ImpactSummary = resolvedPath,
                        BinaryPath = resolvedPath,
                        IsRunning = status == ServiceControllerStatus.Running,
                        StatusText = statusText,
                        StartKind = startKind,
                        OriginalStartLabel = backup != null ? BackupAndConfigStore.FormatBackupLabel(backup) : null,
                        IsSuppressedOnBoot = suppressed,
                        IsPinnedUntouched = pinnedUntouched,
                        // User services are NEVER auto-selected by default; only selected if already in the user's saved boot package
                        IsSelected = !pinnedUntouched && suppressed
                    });
                    continue;
                }

                // 2. Hard-protected Core Windows OS service OR unlisted Microsoft OS service
                bool isHardProtected = ServiceCatalog.HardProtectedServices.Contains(svcName);
                CatalogEntry? catalogEntry = null;
                bool inCatalog = !isHardProtected && ServiceCatalog.ByServiceName.TryGetValue(svcName, out catalogEntry);

                if (!inCatalog || catalogEntry is null)
                {
                    coreProtected.Add(new CoreProtectedServiceItem
                    {
                        ServiceName = svcName,
                        DisplayName = displayName,
                        StatusText = statusText,
                        StartTypeText = FormatStartKind(startKind),
                        ProtectionReason = isHardProtected
                            ? "Critical OS Core (Hard-Protected)"
                            : "Essential / Core Windows OS Service",
                        BinaryPath = resolvedPath
                    });
                    continue;
                }

                // 3. Verified non-essential Microsoft service from curated catalog
                msServices.Add(new ManagedServiceItem
                {
                    ServiceName = svcName,
                    DisplayName = displayName,
                    Category = catalogEntry.Category,
                    Tier = catalogEntry.Tier,
                    Scope = ServiceScope.MicrosoftTrimmable,
                    Publisher = "Microsoft Windows",
                    ImpactSummary = catalogEntry.ImpactSummary,
                    BinaryPath = resolvedPath,
                    IsRunning = status == ServiceControllerStatus.Running,
                    StatusText = statusText,
                    StartKind = startKind,
                    OriginalStartLabel = backup != null ? BackupAndConfigStore.FormatBackupLabel(backup) : null,
                    IsSuppressedOnBoot = suppressed,
                    IsPinnedUntouched = pinnedUntouched,
                    IsSelected = !pinnedUntouched && (suppressed || catalogEntry.Tier == TrimTier.Safe)
                });
            }
        }

        msServices.Sort((a, b) =>
        {
            int tierCmp = a.Tier.CompareTo(b.Tier);
            if (tierCmp != 0) return tierCmp;
            int catCmp = string.Compare(a.Category, b.Category, StringComparison.OrdinalIgnoreCase);
            if (catCmp != 0) return catCmp;
            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        userServices.Sort((a, b) =>
        {
            // Show running or suppressed user services neatly sorted by DisplayName
            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        coreProtected.Sort((a, b) =>
            string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));

        return new ScanSnapshot(msServices, userServices, coreProtected);
    }

    public void SetPinnedUntouched(string serviceName, bool pinned)
    {
        var config = _store.LoadConfig();
        if (pinned)
        {
            config.PinnedUntouchedServices.Add(serviceName);
            config.SuppressedServices.Remove(serviceName);
        }
        else
        {
            config.PinnedUntouchedServices.Remove(serviceName);
        }
        _store.SaveConfig(config);
    }

    /// <summary>
    /// Stops and suppresses selected services (both Microsoft trimmable services and manually selected User Program services)
    /// into the unified boot package, skipping any service pinned as Untouched unless forceSingleOverride is true.
    /// </summary>
    public async Task<OperationSummary> StopAndSuppressAsync(
        IEnumerable<string> targetServiceNames,
        bool disableStartup,
        bool allowManualUserServices = true,
        IProgress<string>? progress = null)
    {
        var config = _store.LoadConfig();

        var names = targetServiceNames
            .Where(n => !string.IsNullOrWhiteSpace(n) && !config.PinnedUntouchedServices.Contains(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        int succeeded = 0;
        var errors = new List<string>();
        var syncObj = new object();

        await Parallel.ForEachAsync(
            names,
            new ParallelOptions { MaxDegreeOfParallelism = 6 },
            async (svcName, ct) =>
            {
                await Task.Run(() =>
                {
                    try
                    {
                        VerifyAllowedTargetOrThrow(svcName, allowManualUserServices);
                        progress?.Report($"Stopping {svcName}...");

                        var (_, startVal, delayedAuto) = ReadServiceRegistryConfig(svcName);
                        using var sc = new ServiceController(svcName);
                        bool isRunning = sc.Status != ServiceControllerStatus.Stopped;

                        // Snapshot baseline before touching anything (works identically for MS and User services)
                        if (startVal >= 0)
                        {
                            _store.EnsureBackedUp(svcName, startVal, delayedAuto, isRunning);
                        }

                        if (disableStartup)
                        {
                            SetServiceStartupConfig(svcName, startType: 4 /* SERVICE_DISABLED */, delayedAuto: false);
                        }

                        sc.Refresh();
                        if (sc.Status != ServiceControllerStatus.Stopped &&
                            sc.Status != ServiceControllerStatus.StopPending)
                        {
                            if (sc.CanStop)
                            {
                                foreach (var dep in sc.DependentServices)
                                {
                                    using (dep)
                                    {
                                        if (dep.Status != ServiceControllerStatus.Stopped &&
                                            !config.PinnedUntouchedServices.Contains(dep.ServiceName) &&
                                            IsAllowedDependentTarget(dep.ServiceName, allowManualUserServices))
                                        {
                                            try
                                            {
                                                dep.Stop();
                                                dep.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
                                            }
                                            catch
                                            {
                                                // Best effort on dependent target
                                            }
                                        }
                                    }
                                }

                                sc.Stop();
                            }
                        }

                        if (sc.Status != ServiceControllerStatus.Stopped)
                        {
                            try
                            {
                                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(7));
                            }
                            catch (System.ServiceProcess.TimeoutException)
                            {
                                // Service received stop signal and is winding down
                            }
                        }

                        lock (syncObj)
                        {
                            succeeded++;
                            config.SuppressedServices.Add(svcName);
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (syncObj)
                        {
                            errors.Add($"{svcName}: {CleanErrorMessage(ex)}");
                        }
                    }
                }, ct);
            });

        config.LastEnforcedUtc = DateTime.UtcNow;
        _store.SaveConfig(config);

        return new OperationSummary(succeeded, errors.Count, errors);
    }

    public async Task<OperationSummary> RestoreServicesAsync(
        IEnumerable<string> serviceNames,
        bool startIfOriginallyRunning = true,
        IProgress<string>? progress = null)
    {
        var backups = _store.LoadBackups();
        var config = _store.LoadConfig();
        var names = serviceNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        int succeeded = 0;
        var errors = new List<string>();
        var syncObj = new object();

        await Parallel.ForEachAsync(
            names,
            new ParallelOptions { MaxDegreeOfParallelism = 6 },
            async (svcName, ct) =>
            {
                await Task.Run(() =>
                {
                    try
                    {
                        VerifyAllowedTargetOrThrow(svcName, allowManualUserServices: true);
                        progress?.Report($"Restoring {svcName}...");

                        int targetStart = 3; // Default Manual if never backed up
                        bool targetDelayed = false;
                        bool startNow = false;

                        if (backups.TryGetValue(svcName, out var b))
                        {
                            targetStart = b.OriginalStartValue is >= 2 and <= 4 ? b.OriginalStartValue : 3;
                            targetDelayed = b.OriginalDelayedAutoStart;
                            startNow = startIfOriginallyRunning && b.WasRunningInitially;
                        }

                        SetServiceStartupConfig(svcName, (uint)targetStart, targetDelayed);

                        if (startNow && targetStart != 4)
                        {
                            using var sc = new ServiceController(svcName);
                            if (sc.Status == ServiceControllerStatus.Stopped)
                            {
                                sc.Start();
                                try
                                {
                                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(6));
                                }
                                catch (System.ServiceProcess.TimeoutException)
                                {
                                    // Starting asynchronously
                                }
                            }
                        }

                        lock (syncObj)
                        {
                            succeeded++;
                            config.SuppressedServices.Remove(svcName);
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (syncObj)
                        {
                            errors.Add($"{svcName}: {CleanErrorMessage(ex)}");
                        }
                    }
                }, ct);
            });

        _store.SaveConfig(config);
        return new OperationSummary(succeeded, errors.Count, errors);
    }

    /// <summary>
    /// Enforces the unified boot package (both suppressed Microsoft services AND manually suppressed User Program services),
    /// always respecting PinnedUntouchedServices.
    /// </summary>
    public async Task<OperationSummary> EnforceConfiguredServicesAsync()
    {
        var config = _store.LoadConfig();
        if (config.SuppressedServices.Count == 0)
            return new OperationSummary(0, 0, []);

        return await StopAndSuppressAsync(
            config.SuppressedServices,
            disableStartup: config.EnforceOnBoot,
            allowManualUserServices: true);
    }

    private static bool IsAllowedDependentTarget(string svcName, bool allowManualUserServices)
    {
        try
        {
            VerifyAllowedTargetOrThrow(svcName, allowManualUserServices);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void VerifyAllowedTargetOrThrow(string svcName, bool allowManualUserServices)
    {
        // Rule 1: Never touch hard-protected core Windows OS services
        if (ServiceCatalog.HardProtectedServices.Contains(svcName))
            throw new InvalidOperationException("Service is on the Hard-Protected OS core list.");

        var (rawPath, _, _) = ReadServiceRegistryConfig(svcName);
        var (isMs, _, _) = ServiceCatalog.InspectBinaryOrigin(rawPath);

        if (isMs)
        {
            // Rule 2: Microsoft OS binaries are ONLY modifiable if in the verified non-essential catalog
            if (!ServiceCatalog.ByServiceName.ContainsKey(svcName))
                throw new InvalidOperationException("Core / unlisted Microsoft OS service cannot be modified.");
        }
        else
        {
            // Rule 3: User / third-party program services are ONLY modifiable when manually selected or in boot package
            if (!allowManualUserServices)
                throw new InvalidOperationException("User program service cannot be modified by automatic MS presets.");
        }
    }

    private static (string ImagePath, int StartValue, bool DelayedAutoStart) ReadServiceRegistryConfig(string serviceName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}", writable: false);
            if (key == null)
                return (string.Empty, -1, false);

            string imagePath = key.GetValue("ImagePath")?.ToString() ?? string.Empty;
            int startVal = key.GetValue("Start") is int s ? s : -1;
            bool delayed = key.GetValue("DelayedAutoStart") is int d && d == 1;
            return (imagePath, startVal, delayed);
        }
        catch
        {
            return (string.Empty, -1, false);
        }
    }

    private static ServiceStartKind MapStartKind(int startVal, bool delayed) => startVal switch
    {
        0 => ServiceStartKind.Boot,
        1 => ServiceStartKind.System,
        2 => delayed ? ServiceStartKind.AutomaticDelayed : ServiceStartKind.Automatic,
        3 => ServiceStartKind.Manual,
        4 => ServiceStartKind.Disabled,
        _ => ServiceStartKind.Unknown
    };

    private static string FormatStartKind(ServiceStartKind kind) => kind switch
    {
        ServiceStartKind.Automatic => "Automatic",
        ServiceStartKind.AutomaticDelayed => "Auto (Delayed)",
        ServiceStartKind.Manual => "Manual",
        ServiceStartKind.Disabled => "Disabled",
        ServiceStartKind.Boot => "Boot",
        ServiceStartKind.System => "System",
        _ => "Unknown"
    };

    private static string FormatStatus(ServiceControllerStatus status) => status switch
    {
        ServiceControllerStatus.Running => "Running",
        ServiceControllerStatus.Stopped => "Stopped",
        ServiceControllerStatus.Paused => "Paused",
        ServiceControllerStatus.StartPending => "Starting...",
        ServiceControllerStatus.StopPending => "Stopping...",
        _ => status.ToString()
    };

    private static string CleanErrorMessage(Exception ex)
    {
        if (ex.InnerException is Win32Exception w32)
            return w32.Message;
        return ex.Message;
    }

    #region Native SCM Configuration P/Invoke (Instant, Zero Console Flash)

    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SERVICE_CHANGE_CONFIG = 0x0002;
    private const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;
    private const uint SERVICE_CONFIG_DELAYED_AUTO_START_INFO = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_DELAYED_AUTO_START_INFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fDelayedAutostart;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint dwAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr hSCManager, string lpServiceName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfigW(
        IntPtr hService,
        uint dwServiceType,
        uint dwStartType,
        uint dwErrorControl,
        string? lpBinaryPathName,
        string? lpLoadOrderGroup,
        IntPtr lpdwTagId,
        string? lpDependencies,
        string? lpServiceStartName,
        string? lpPassword,
        string? lpDisplayName);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2W(IntPtr hService, uint dwInfoLevel, ref SERVICE_DELAYED_AUTO_START_INFO lpInfo);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr hSCObject);

    private static void SetServiceStartupConfig(string serviceName, uint startType, bool delayedAuto)
    {
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        try
        {
            IntPtr svc = OpenServiceW(scm, serviceName, SERVICE_CHANGE_CONFIG);
            if (svc == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            try
            {
                if (!ChangeServiceConfigW(
                    svc,
                    SERVICE_NO_CHANGE,
                    startType,
                    SERVICE_NO_CHANGE,
                    null, null, IntPtr.Zero, null, null, null, null))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }

                if (startType == 2 /* Automatic */)
                {
                    var info = new SERVICE_DELAYED_AUTO_START_INFO { fDelayedAutostart = delayedAuto };
                    ChangeServiceConfig2W(svc, SERVICE_CONFIG_DELAYED_AUTO_START_INFO, ref info);
                }
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    #endregion
}
