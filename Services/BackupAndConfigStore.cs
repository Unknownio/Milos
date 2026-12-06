using System.Text.Json;
using Milos.Models;

namespace Milos.Services;

public sealed class BackupAndConfigStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _sync = new();
    public string StorageDirectory { get; }
    public string ConfigPath => Path.Combine(StorageDirectory, "config.json");
    public string BackupPath => Path.Combine(StorageDirectory, "baseline_backup.json");

    public BackupAndConfigStore()
    {
        string commonBase = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string localBase = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        string commonDir = Path.Combine(commonBase, "Milos");
        string localDir = Path.Combine(localBase, "Milos");

        if (SecurityHelper.IsAdministrator())
        {
            Directory.CreateDirectory(commonDir);
            StorageDirectory = commonDir;
            MigrateLegacyFolderIfNeeded(Path.Combine(commonBase, "SvcTrim"), commonDir);
        }
        else if (Directory.Exists(commonDir))
        {
            StorageDirectory = commonDir;
        }
        else
        {
            Directory.CreateDirectory(localDir);
            StorageDirectory = localDir;
            MigrateLegacyFolderIfNeeded(Path.Combine(localBase, "SvcTrim"), localDir);
        }
    }

    private static void MigrateLegacyFolderIfNeeded(string legacyDir, string newDir)
    {
        try
        {
            if (!Directory.Exists(legacyDir))
                return;

            foreach (string fileName in new[] { "config.json", "baseline_backup.json" })
            {
                string src = Path.Combine(legacyDir, fileName);
                string dst = Path.Combine(newDir, fileName);
                if (File.Exists(src) && !File.Exists(dst))
                {
                    File.Copy(src, dst, overwrite: false);
                }
            }
        }
        catch
        {
            // Ignore migration errors if locked or inaccessible
        }
    }

    public AppConfig LoadConfig()
    {
        lock (_sync)
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    string json = File.ReadAllText(ConfigPath);
                    var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOpts);
                    if (loaded != null)
                    {
                        loaded.SuppressedServices = new HashSet<string>(
                            loaded.SuppressedServices ?? [],
                            StringComparer.OrdinalIgnoreCase);
                        loaded.PinnedUntouchedServices = new HashSet<string>(
                            loaded.PinnedUntouchedServices ?? [],
                            StringComparer.OrdinalIgnoreCase);
                        return loaded;
                    }
                }
            }
            catch
            {
                // Return fresh config if unreadable
            }
            return new AppConfig();
        }
    }

    public void SaveConfig(AppConfig config)
    {
        lock (_sync)
        {
            Directory.CreateDirectory(StorageDirectory);
            string tempPath = ConfigPath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(config, JsonOpts));
            File.Move(tempPath, ConfigPath, overwrite: true);
        }
    }

    public Dictionary<string, ServiceBackupEntry> LoadBackups()
    {
        lock (_sync)
        {
            try
            {
                if (File.Exists(BackupPath))
                {
                    string json = File.ReadAllText(BackupPath);
                    var list = JsonSerializer.Deserialize<List<ServiceBackupEntry>>(json, JsonOpts);
                    if (list != null)
                    {
                        return list
                            .Where(x => !string.IsNullOrWhiteSpace(x.ServiceName))
                            .ToDictionary(x => x.ServiceName, x => x, StringComparer.OrdinalIgnoreCase);
                    }
                }
            }
            catch
            {
                // Ignore corrupt backup read
            }
            return new Dictionary<string, ServiceBackupEntry>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public void EnsureBackedUp(string serviceName, int currentStartValue, bool delayedAutoStart, bool isRunning)
    {
        lock (_sync)
        {
            var backups = LoadBackups();
            if (backups.ContainsKey(serviceName))
                return;

            backups[serviceName] = new ServiceBackupEntry
            {
                ServiceName = serviceName,
                OriginalStartValue = currentStartValue,
                OriginalDelayedAutoStart = delayedAutoStart,
                WasRunningInitially = isRunning,
                CapturedUtc = DateTime.UtcNow
            };

            SaveBackupsInternal(backups);
        }
    }

    private void SaveBackupsInternal(Dictionary<string, ServiceBackupEntry> backups)
    {
        Directory.CreateDirectory(StorageDirectory);
        string tempPath = BackupPath + ".tmp";
        var ordered = backups.Values.OrderBy(x => x.ServiceName, StringComparer.OrdinalIgnoreCase).ToList();
        File.WriteAllText(tempPath, JsonSerializer.Serialize(ordered, JsonOpts));
        File.Move(tempPath, BackupPath, overwrite: true);
    }

    public static string FormatBackupLabel(ServiceBackupEntry entry)
    {
        return entry.OriginalStartValue switch
        {
            2 => entry.OriginalDelayedAutoStart ? "Auto (Delayed)" : "Automatic",
            3 => "Manual",
            4 => "Disabled",
            _ => $"Mode {entry.OriginalStartValue}"
        };
    }
}
