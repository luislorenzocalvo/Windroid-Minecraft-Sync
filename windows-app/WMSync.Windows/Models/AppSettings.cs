using System.IO;

namespace WMSync.Windows.Models;

/// <summary>
/// Persisted user configuration for WMSync Windows.
/// </summary>
public sealed class AppSettings
{
    public string? SelectedWorldPath { get; set; }
    public string CloudWorldName { get; set; } = "MyWorld";
    public string RemoteName { get; set; } = "onedrive";
    public string BackupsRoot { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "MinecraftBackups");
    public int KeepLocalBackups { get; set; } = 3;
    public bool CreateLocalBackup { get; set; } = true;
    public string Language { get; set; } = "auto";
}
