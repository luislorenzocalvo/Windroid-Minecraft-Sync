using System.Windows;
using Microsoft.Win32;
using WMSync.Windows.Services;

namespace WMSync.Windows;

public partial class MainWindow : Window
{
    private readonly WorldDiscoveryService _worldDiscovery = new();
    private string? _selectedWorldPath;

    public MainWindow()
    {
        InitializeComponent();
        AppendLog("[WMSync] Windows v1 scaffold initialized.");
        DetectWorlds();
    }

    private void DetectWorlds()
    {
        var worlds = _worldDiscovery.DiscoverWorlds();
        if (worlds.Count > 0)
        {
            var first = worlds[0];
            _selectedWorldPath = first.FolderPath;
            WorldPathText.Text = $"World: {first.DisplayName} ({first.FolderPath})";
            AppendLog($"[Discovery] Found {worlds.Count} world(s). Selected: {first.DisplayName}");
        }
        else
        {
            WorldPathText.Text = "World folder: No Bedrock world auto-detected. Use Browse Folder.";
            AppendLog("[Discovery] No Bedrock worlds found in default AppData paths.");
        }
    }

    private void OnConnectCloudClick(object sender, RoutedEventArgs e)
    {
        AppendLog("[Cloud] Provider connection flow will be wired after choosing rclone vs Graph API.");
    }

    private void OnAutoDetectWorldClick(object sender, RoutedEventArgs e)
    {
        DetectWorlds();
    }

    private void OnBrowseWorldClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select a Minecraft Bedrock World Folder (must contain level.dat and db/)"
        };

        if (dialog.ShowDialog() == true)
        {
            _selectedWorldPath = dialog.FolderName;
            WorldPathText.Text = $"World folder: {_selectedWorldPath}";
            AppendLog($"[World] Selected manually: {_selectedWorldPath}");
        }
    }

    private void OnBackupClick(object sender, RoutedEventArgs e)
    {
        AppendLog($"[Backup] Backup requested for: {_selectedWorldPath ?? "(none)"} (pending v1 wiring).");
    }

    private void OnPublishClick(object sender, RoutedEventArgs e)
    {
        AppendLog($"[Publish] Publish requested for: {_selectedWorldPath ?? "(none)"} (pending v1 wiring).");
    }

    private void OnImportClick(object sender, RoutedEventArgs e)
    {
        AppendLog($"[Import] Import requested for: {_selectedWorldPath ?? "(none)"} (pending v1 wiring).");
    }

    private void AppendLog(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {message}";
        ActivityLogBox.AppendText(string.IsNullOrEmpty(ActivityLogBox.Text) ? line : Environment.NewLine + line);
        ActivityLogBox.ScrollToEnd();
    }
}
