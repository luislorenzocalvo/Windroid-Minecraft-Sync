using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using WMSync.Windows.Models;
using WMSync.Windows.Services;

namespace WMSync.Windows;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly WorldDiscoveryService _worldDiscovery = new();
    private readonly WorldPackageService _packageService = new();
    private readonly WorldSyncService _syncService;
    private readonly RcloneCloudStorageProvider _cloudProvider;
    private readonly AppSettings _settings;
    private readonly IProgress<string> _logProgress;
    private bool _isInitializing = true;
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();

        _settings = _settingsService.Load();
        _cloudProvider = new RcloneCloudStorageProvider(_settings.RemoteName);
        _syncService = new WorldSyncService(_packageService);
        _logProgress = new Progress<string>(AppendLog);

        RemoteNameBox.Text = _settings.RemoteName;
        CloudWorldNameBox.Text = _settings.CloudWorldName;
        CreateBackupCheckBox.IsChecked = _settings.CreateLocalBackup;

        _isInitializing = false;

        AppendLog("[WMSync] Windows v1 initialized.");
        DetectWorlds();
        UpdateSummaryTiles();
        _ = RefreshCloudStatusAsync();
    }

    private void DetectWorlds()
    {
        _isInitializing = true;
        try
        {
            var worlds = _worldDiscovery.DiscoverWorlds().ToList();
            WorldsComboBox.Items.Clear();

            foreach (var w in worlds)
            {
                WorldsComboBox.Items.Add(new ComboBoxItem
                {
                    Content = $"{w.DisplayName} ({w.FolderName})",
                    Tag = w.FolderPath
                });
            }

            if (!string.IsNullOrWhiteSpace(_settings.SelectedWorldPath))
            {
                var matchingIndex = worlds.FindIndex(w =>
                    string.Equals(w.FolderPath, _settings.SelectedWorldPath, StringComparison.OrdinalIgnoreCase));

                if (matchingIndex >= 0)
                {
                    WorldsComboBox.SelectedIndex = matchingIndex;
                    WorldPathText.Text = $"World folder: {worlds[matchingIndex].FolderPath}";
                    AppendLog($"[Discovery] Found {worlds.Count} world(s). Restored: {worlds[matchingIndex].DisplayName}");
                    return;
                }

                // Keep a manually browsed path if it is not in default AppData folders.
                WorldsComboBox.Items.Add(new ComboBoxItem
                {
                    Content = $"Custom ({System.IO.Path.GetFileName(_settings.SelectedWorldPath)})",
                    Tag = _settings.SelectedWorldPath
                });
                WorldsComboBox.SelectedIndex = WorldsComboBox.Items.Count - 1;
                WorldPathText.Text = $"World folder: {_settings.SelectedWorldPath}";
                return;
            }

            if (worlds.Count > 0)
            {
                WorldsComboBox.SelectedIndex = 0;
                _settings.SelectedWorldPath = worlds[0].FolderPath;
                WorldPathText.Text = $"World folder: {worlds[0].FolderPath}";
                _settingsService.Save(_settings);
                AppendLog($"[Discovery] Found {worlds.Count} world(s). Selected: {worlds[0].DisplayName}");
            }
            else
            {
                WorldPathText.Text = "World folder: No Bedrock world auto-detected. Use Browse Folder.";
                AppendLog("[Discovery] No Bedrock worlds found in default AppData paths.");
            }
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private async Task RefreshCloudStatusAsync()
    {
        _cloudProvider.SetRemoteName(_settings.RemoteName);
        var connected = await _cloudProvider.IsConnectedAsync();
        if (connected)
        {
            CloudStatusDot.Fill = (Brush)FindResource("EmeraldBrush");
            CloudBadgeText.Text = $"Connected ({_settings.RemoteName}:)";
            CloudBadgeText.Foreground = (Brush)FindResource("EmeraldBrush");
            AppendLog($"[Cloud] Connected via {_cloudProvider.DisplayName}.");
        }
        else
        {
            var hasRclone = RcloneCloudStorageProvider.ResolveRcloneExecutable() is not null;
            CloudStatusDot.Fill = (Brush)FindResource("AmberBrush");
            CloudBadgeText.Text = hasRclone ? "Not connected" : "rclone.exe missing";
            CloudBadgeText.Foreground = (Brush)FindResource("TextMutedBrush");
            AppendLog(hasRclone
                ? $"[Cloud] Remote '{_settings.RemoteName}:' is not connected yet. Click Connect OneDrive."
                : "[Cloud] rclone.exe was not found. Install rclone or place rclone.exe next to the app.");
        }
    }

    private async void OnConnectCloudClick(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync("Connect OneDrive", async () =>
        {
            _cloudProvider.SetRemoteName(_settings.RemoteName);
            AppendLog($"[Cloud] Starting OneDrive authorization for '{_settings.RemoteName}:'...");
            var ok = await _cloudProvider.ConnectAsync();
            if (ok)
            {
                CloudStatusDot.Fill = (Brush)FindResource("EmeraldBrush");
                CloudBadgeText.Text = $"Connected ({_settings.RemoteName}:)";
                CloudBadgeText.Foreground = (Brush)FindResource("EmeraldBrush");
                AppendLog("[Cloud] OneDrive connected and verified.");
            }
            else
            {
                AppendLog("[Cloud] Authorization completed, but connection check failed.");
            }
        });
    }

    private async void OnCheckCloudClick(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync("Check Connection", RefreshCloudStatusAsync);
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
            _settings.SelectedWorldPath = dialog.FolderName;
            _settingsService.Save(_settings);
            DetectWorlds();
            AppendLog($"[World] Selected manually: {dialog.FolderName}");
        }
    }

    private void OnWorldSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (WorldsComboBox.SelectedItem is ComboBoxItem item && item.Tag is string path)
        {
            _settings.SelectedWorldPath = path;
            WorldPathText.Text = $"World folder: {path}";
            _settingsService.Save(_settings);
            UpdateSummaryTiles();
        }
    }

    private void OnSettingsFieldChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _settings.RemoteName = string.IsNullOrWhiteSpace(RemoteNameBox.Text) ? "onedrive" : RemoteNameBox.Text.Trim();
        _settings.CloudWorldName = CloudWorldNameBox.Text.Trim();
        _settings.CreateLocalBackup = CreateBackupCheckBox.IsChecked ?? true;
        _cloudProvider.SetRemoteName(_settings.RemoteName);
        _settingsService.Save(_settings);
        UpdateSummaryTiles();
    }

    private void UpdateSummaryTiles()
    {
        var remote = string.IsNullOrWhiteSpace(_settings.RemoteName) ? "onedrive" : _settings.RemoteName;
        var cloudWorld = string.IsNullOrWhiteSpace(_settings.CloudWorldName) ? "(unset)" : _settings.CloudWorldName;
        SummaryRemoteText.Text = $"{remote}:MinecraftSync/{cloudWorld}";

        SummaryWorldText.Text = string.IsNullOrWhiteSpace(_settings.SelectedWorldPath)
            ? "None selected"
            : System.IO.Path.GetFileName(_settings.SelectedWorldPath);

        SummaryBackupText.Text = _settings.CreateLocalBackup
            ? $"ImportRecovery + Keep {_settings.KeepLocalBackups} Backups"
            : "ImportRecovery Only";
    }

    private void OnClearLogClick(object sender, RoutedEventArgs e)
    {
        ActivityLogBox.Clear();
    }

    private async void OnBackupClick(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync("Backup", () => _syncService.BackupAsync(_settings, _logProgress));
    }

    private async void OnPublishClick(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync("Publish", () => _syncService.PublishAsync(_settings, _cloudProvider, _logProgress));
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync("Import", () => _syncService.ImportAsync(_settings, _cloudProvider, _logProgress));
    }

    private async Task RunOperationAsync(string name, Func<Task> action)
    {
        if (_isBusy) return;
        SetBusy(true);
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] {name}: {ex.Message}");
            MessageBox.Show(this, ex.Message, $"WMSync — {name} Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        ConnectCloudButton.IsEnabled = !busy;
        CheckCloudButton.IsEnabled = !busy;
        RefreshWorldsButton.IsEnabled = !busy;
        BrowseWorldButton.IsEnabled = !busy;
        BackupButton.IsEnabled = !busy;
        PublishButton.IsEnabled = !busy;
        ImportButton.IsEnabled = !busy;
        OperationProgressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AppendLog(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {message}";
        ActivityLogBox.AppendText(string.IsNullOrEmpty(ActivityLogBox.Text) ? line : Environment.NewLine + line);
        ActivityLogBox.ScrollToEnd();
    }
}
