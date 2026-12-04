using System.Diagnostics;
using SvcTrim.Models;

namespace SvcTrim.Services;

public static class ServiceCatalog
{
    /// <summary>
    /// Core Windows OS services that must NEVER be stopped or disabled under any circumstance.
    /// Protects RPC, login, networking, audio, Windows Defender, AppX/Store, and input.
    /// </summary>
    public static readonly HashSet<string> HardProtectedServices = new(StringComparer.OrdinalIgnoreCase)
    {
        // Core RPC, Kernel/Session Brokers & Accounts
        "RpcSs", "DcomLaunch", "RpcEptMapper", "LSM", "SamSs", "EventLog", "EventSystem",
        "PlugPlay", "Power", "ProfSvc", "UserManager", "BrokerInfrastructure",
        "SystemEventsBroker", "CoreMessagingRegistrar", "StateRepository", "Appinfo",
        "gpsvc", "Schedule", "TimeBrokerSvc", "Themes", "FontCache", "TextInputManagementService",

        // Networking, DNS, DHCP, Wi-Fi & Firewall
        "BFE", "mpssvc", "Dhcp", "Dnscache", "Nsi", "Netman", "NlaSvc", "netprofm",
        "WlanSvc", "Wcmsvc", "WinHttpAutoProxySvc", "iphlpsvc",

        // Audio & Multimedia
        "Audiosrv", "AudioEndpointBuilder", "MMCSS", "FrameServer",

        // Security, Cryptography & AppX / Installer
        "CryptSvc", "KeyIso", "VaultSvc", "WinDefend", "SecurityHealthService",
        "WdNisSvc", "wscsvc", "AppXSvc", "ClipSVC", "LicenseManager",
        "TrustedInstaller", "msiserver", "wuauserv", "UsoSvc", "BITS"
    };

    /// <summary>
    /// Curated catalog of genuine non-essential Microsoft services in Windows 10 & Windows 11.
    /// Every entry is verified at runtime to ensure its binary resides inside the Windows OS directory
    /// and is authored by Microsoft before it can ever appear as trimmable.
    /// </summary>
    public static readonly IReadOnlyList<CatalogEntry> Entries =
    [
        // --- Telemetry & Diagnostics (Safe) ---
        new("DiagTrack", "Telemetry & Diagnostics", TrimTier.Safe,
            "Primary Microsoft Connected User Experiences background telemetry uploader."),
        new("dmwappushservice", "Telemetry & Diagnostics", TrimTier.Safe,
            "WAP Push message routing helper used by Microsoft telemetry services."),
        new("WerSvc", "Telemetry & Diagnostics", TrimTier.Safe,
            "Windows Error Reporting — uploads crash dumps and diagnostic reports to Microsoft."),
        new("wercplsupport", "Telemetry & Diagnostics", TrimTier.Safe,
            "Legacy Problem Reports Control Panel viewing support."),
        new("diagsvc", "Telemetry & Diagnostics", TrimTier.Safe,
            "Diagnostic Execution Service for Microsoft remote diagnostic actions."),
        new("InventorySvc", "Telemetry & Diagnostics", TrimTier.Safe,
            "Scans installed software and hardware for Microsoft compatibility telemetry."),
        new("wisvc", "Telemetry & Diagnostics", TrimTier.Safe,
            "Windows Insider Service — only needed if enrolled in Insider preview builds."),

        // --- Cloud, Retail & Mixed Reality Bloat (Safe) ---
        new("RetailDemo", "Retail & Bloat", TrimTier.Safe,
            "In-store retail kiosk demo loop built into consumer Windows installations."),
        new("MapsBroker", "Retail & Bloat", TrimTier.Safe,
            "Downloaded Maps Manager — background updater for offline Bing Maps."),
        new("WalletService", "Retail & Bloat", TrimTier.Safe,
            "Legacy Microsoft Wallet background service."),
        new("lfsvc", "Retail & Bloat", TrimTier.Safe,
            "Geolocation Service — tracks device location in the background for MS apps."),
        new("AssignedAccessManagerSvc", "Retail & Bloat", TrimTier.Safe,
            "Single-app enterprise kiosk mode manager."),
        new("SharedRealitySvc", "Retail & Bloat", TrimTier.Safe,
            "Windows Mixed Reality spatial data tracking."),
        new("MixedRealityOpenXRSvc", "Retail & Bloat", TrimTier.Safe,
            "Windows Mixed Reality OpenXR headset service (not SteamVR/Meta)."),
        new("spectrum", "Retail & Bloat", TrimTier.Safe,
            "Windows Perception spatial tracking for HoloLens / Mixed Reality."),
        new("perceptionsimulation", "Retail & Bloat", TrimTier.Safe,
            "Mixed Reality perception simulation service."),

        // --- Xbox Services (Safe — clearly marked for Game Pass users) ---
        new("XblAuthManager", "Xbox & MS Gaming", TrimTier.Safe,
            "Xbox Live Auth Manager — safe to stop unless you use the Xbox App or PC Game Pass."),
        new("XblGameSave", "Xbox & MS Gaming", TrimTier.Safe,
            "Xbox Live Game Save cloud sync — only used by Xbox / Game Pass titles, never Steam."),
        new("XboxNetApiSvc", "Xbox & MS Gaming", TrimTier.Safe,
            "Xbox Live Networking Service — used only for Xbox Party / Xbox Live multiplayer."),
        new("XboxGipSvc", "Xbox & MS Gaming", TrimTier.Safe,
            "Xbox Accessory Management for proprietary Xbox Wireless Adapter peripherals."),

        // --- Legacy Telephony, Fax & Network (Safe) ---
        new("Fax", "Print, Fax & Hardware", TrimTier.Safe,
            "Legacy dial-up phone line Fax send and receive service."),
        new("PhoneSvc", "Print, Fax & Hardware", TrimTier.Safe,
            "Telephony line state service (does NOT affect PC audio, mic, Discord, or Zoom)."),
        new("TapiSrv", "Print, Fax & Hardware", TrimTier.Safe,
            "Legacy Windows 95/XP dial-up modem Telephony API."),
        new("SmsRouter", "Print, Fax & Hardware", TrimTier.Safe,
            "Cellular modem SMS message routing service."),
        new("RemoteRegistry", "Remote & Legacy", TrimTier.Safe,
            "Allows remote network users to modify your Windows Registry; disabling improves security."),
        new("TrkWks", "Remote & Legacy", TrimTier.Safe,
            "Distributed Link Tracking Client — tracks moved shortcuts across corporate domains."),
        new("seclogon", "Remote & Legacy", TrimTier.Safe,
            "Secondary Logon — legacy 'Run as different user' credential helper."),
        new("WebClient", "Remote & Legacy", TrimTier.Safe,
            "Legacy WebDAV remote folder mounting client."),
        new("WMPNetworkSvc", "Remote & Legacy", TrimTier.Safe,
            "Legacy Windows Media Player UPnP home library sharing."),
        new("icssvc", "Remote & Legacy", TrimTier.Safe,
            "Windows Mobile Hotspot — only needed if turning this PC into a Wi-Fi hotspot."),

        // --- Aggressive / Gaming Tier (Higher RAM & Disk savings, explicit feature trade-offs) ---
        new("SysMain", "Disk & Search", TrimTier.Aggressive,
            "Superfetch — preloads apps into RAM with background disk I/O; unneeded on fast SSDs."),
        new("WSearch", "Disk & Search", TrimTier.Aggressive,
            "Windows Search indexer — stops background disk indexing spikes (disables indexed file search)."),
        new("DoSvc", "Telemetry & Diagnostics", TrimTier.Aggressive,
            "Delivery Optimization — peer-to-peer background bandwidth sharing for Windows Updates."),
        new("DPS", "Telemetry & Diagnostics", TrimTier.Aggressive,
            "Diagnostic Policy Service — needed only when running built-in Windows Troubleshooters."),
        new("WdiServiceHost", "Telemetry & Diagnostics", TrimTier.Aggressive,
            "Diagnostic Service Host for Windows Troubleshooter background monitors."),
        new("WdiSystemHost", "Telemetry & Diagnostics", TrimTier.Aggressive,
            "Diagnostic System Host for Windows Troubleshooter system checks."),
        new("PcaSvc", "Telemetry & Diagnostics", TrimTier.Aggressive,
            "Program Compatibility Assistant — monitors legacy installers for compatibility prompts."),
        new("Spooler", "Print, Fax & Hardware", TrimTier.Aggressive,
            "Print Spooler — stops background print service; disable if you do not print documents."),
        new("PrintNotify", "Print, Fax & Hardware", TrimTier.Aggressive,
            "Legacy printer extension dialog notifications."),
        new("StiSvc", "Print, Fax & Hardware", TrimTier.Aggressive,
            "Windows Image Acquisition — flatbed scanner import (standard webcams still work)."),
        new("WbioSrvc", "Print, Fax & Hardware", TrimTier.Aggressive,
            "Windows Biometric Service — disable on desktops without fingerprint / Windows Hello face."),
        new("WPDBusEnum", "Print, Fax & Hardware", TrimTier.Aggressive,
            "Portable Device Enumerator — legacy removable media player sync."),
        new("SCardSvr", "Print, Fax & Hardware", TrimTier.Aggressive,
            "Smart Card — enterprise physical smart-card login reader."),
        new("ScDeviceEnum", "Print, Fax & Hardware", TrimTier.Aggressive,
            "Smart Card Device Enumeration service."),
        new("SCPolicySvc", "Print, Fax & Hardware", TrimTier.Aggressive,
            "Smart Card Removal Policy service."),
        new("SensorService", "Print, Fax & Hardware", TrimTier.Aggressive,
            "Tablet rotation & ambient light sensor manager (unused on standard desktops)."),
        new("SensorDataService", "Print, Fax & Hardware", TrimTier.Aggressive,
            "Delivers data from physical tablet/laptop orientation sensors."),
        new("SensrSvc", "Print, Fax & Hardware", TrimTier.Aggressive,
            "Monitors ambient light sensors for screen auto-brightness."),
        new("TermService", "Remote & Legacy", TrimTier.Aggressive,
            "Remote Desktop Services — disable if you never RDP into this machine."),
        new("SessionEnv", "Remote & Legacy", TrimTier.Aggressive,
            "Remote Desktop Configuration session manager."),
        new("UmRdpService", "Remote & Legacy", TrimTier.Aggressive,
            "Remote Desktop Device Redirector port mapping."),
        new("fdPHost", "Remote & Legacy", TrimTier.Aggressive,
            "Function Discovery Provider Host — local network WS-Discovery device probing."),
        new("FDResPub", "Remote & Legacy", TrimTier.Aggressive,
            "Function Discovery Resource Publication — advertises PC resources on LAN."),
        new("SSDPSRV", "Remote & Legacy", TrimTier.Aggressive,
            "SSDP Discovery — discovers UPnP home media devices on local network."),
        new("upnphost", "Remote & Legacy", TrimTier.Aggressive,
            "UPnP Device Host — hosts UPnP device discovery endpoints on LAN.")
    ];

    public static readonly Dictionary<string, CatalogEntry> ByServiceName =
        Entries.ToDictionary(e => e.ServiceName, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Verifies that a service's executable path genuinely belongs to Microsoft Windows OS
    /// (inside C:\Windows\System32 or SysWOW64) and NOT a user program, game, anti-cheat, or 3rd-party driver.
    /// </summary>
    public static (bool IsMicrosoftSystemBinary, string PublisherLabel, string NormalizedExecutable) InspectBinaryOrigin(string? rawImagePath)
    {
        if (string.IsNullOrWhiteSpace(rawImagePath))
            return (false, "Unknown", string.Empty);

        string expanded = Environment.ExpandEnvironmentVariables(rawImagePath.Trim());
        if (expanded.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            expanded = Path.Combine(winDir, expanded[@"\SystemRoot\".Length..]);
        }

        string exePath = ExtractExecutablePath(expanded);
        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        bool insideWindowsDir = exePath.StartsWith(windowsDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        if (!insideWindowsDir)
        {
            string pub = TryGetCompanyName(exePath) ?? "Third-Party / User Program";
            return (false, pub, exePath);
        }

        // Exclude WindowsApps or installer caches if any service lives there
        string? company = TryGetCompanyName(exePath);
        if (!string.IsNullOrWhiteSpace(company))
        {
            bool isMs = company.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
            return (isMs, company, exePath);
        }

        // svchost.exe or core system32 binaries always resolve to Microsoft Corporation;
        // if file metadata is inaccessible, verify standard svchost/system32 path.
        string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        bool inSystem32 = exePath.StartsWith(system32 + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        return (inSystem32, inSystem32 ? "Microsoft Windows OS" : "Unknown", exePath);
    }

    private static string ExtractExecutablePath(string commandLine)
    {
        if (commandLine.StartsWith('"'))
        {
            int endQuote = commandLine.IndexOf('"', 1);
            if (endQuote > 1)
                return commandLine[1..endQuote];
        }

        int exeIdx = commandLine.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
            return commandLine[..(exeIdx + 4)].Trim();

        int spaceIdx = commandLine.IndexOf(' ');
        return spaceIdx > 0 ? commandLine[..spaceIdx] : commandLine;
    }

    private static string? TryGetCompanyName(string exePath)
    {
        try
        {
            if (File.Exists(exePath))
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                if (!string.IsNullOrWhiteSpace(info.CompanyName))
                    return info.CompanyName.Trim();
            }
        }
        catch
        {
            // Ignore locked or protected file metadata errors
        }
        return null;
    }
}
