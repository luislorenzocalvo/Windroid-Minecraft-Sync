using System.IO;

namespace WMSync.Windows.Models;

/// <summary>
/// Persisted user configuration for WMSync Windows.
/// </summary>
public sealed class AppSettings
{
    public static string DefaultBackupsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WMSync",
        "Backups");

    public string? SelectedWorldPath { get; set; }
    public string CloudWorldName { get; set; } = "MyWorld";
    public Dictionary<string, string> WorldCloudMappings { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string RemoteName { get; set; } = "onedrive";
    public string BackupsRoot { get; set; } = DefaultBackupsRoot;
    public int KeepLocalBackups { get; set; } = 3;
    public bool CreateLocalBackup { get; set; } = true;
    public bool ArchiveImportedSnapshots { get; set; } = true;
    public int KeepArchivedSnapshots { get; set; } = 1;
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = Environment.MachineName;
    public string Language { get; set; } = "auto";
    public bool HasCompletedInitialSetup { get; set; }
}
