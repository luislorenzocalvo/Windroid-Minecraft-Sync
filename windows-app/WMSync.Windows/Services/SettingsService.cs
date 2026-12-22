using System.IO;
using System.Text.Json;
using WMSync.Windows.Models;

namespace WMSync.Windows.Services;

/// <summary>
/// Loads and persists AppSettings in %APPDATA%\WMSync\settings.json.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsPath;

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _settingsPath = Path.Combine(appData, "WMSync", "settings.json");
    }

    public bool SettingsFileExists => File.Exists(_settingsPath);

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(_settingsPath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

            var needsSave = false;

            // Ensure case-insensitive dictionary after JSON deserialization.
            settings.WorldCloudMappings = settings.WorldCloudMappings is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(settings.WorldCloudMappings, StringComparer.OrdinalIgnoreCase);

            // Migrate legacy single-world CloudWorldName into WorldCloudMappings.
            if (settings.WorldCloudMappings.Count == 0 &&
                !string.IsNullOrWhiteSpace(settings.SelectedWorldPath) &&
                !string.IsNullOrWhiteSpace(settings.CloudWorldName))
            {
                var normalizedPath = WorldNameHelper.NormalizeWorldPath(settings.SelectedWorldPath);
                settings.WorldCloudMappings[normalizedPath] = settings.CloudWorldName.Trim();
                needsSave = true;
            }

            // Migrate old default BackupsRoot out of OneDrive Known Folder Move (OneDrive locks .pending_* folders).
            if (!string.IsNullOrWhiteSpace(settings.BackupsRoot) &&
                settings.BackupsRoot.Contains("OneDrive", StringComparison.OrdinalIgnoreCase) &&
                settings.BackupsRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .EndsWith("MinecraftBackups", StringComparison.OrdinalIgnoreCase))
            {
                settings.BackupsRoot = AppSettings.DefaultBackupsRoot;
                needsSave = true;
            }

            if (string.IsNullOrWhiteSpace(settings.DeviceId))
            {
                settings.DeviceId = Guid.NewGuid().ToString("N")[..12];
                needsSave = true;
            }

            if (string.IsNullOrWhiteSpace(settings.DeviceName))
            {
                settings.DeviceName = Environment.MachineName;
                needsSave = true;
            }

            if (settings.KeepArchivedSnapshots < 1)
            {
                settings.KeepArchivedSnapshots = 1;
                needsSave = true;
            }

            if (needsSave)
            {
                Save(settings);
            }

            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var dir = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(_settingsPath, json);
    }
}
