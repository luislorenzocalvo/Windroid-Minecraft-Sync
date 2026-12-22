using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WMSync.Windows.Models;
using WMSync.Windows.Services;

namespace WMSync.Windows;

public sealed record WorldListItem(string DisplayName, string FolderPath, ImageSource? Thumbnail, bool HasThumbnail);
public sealed record LogEntry(string Timestamp, string Message, Brush Foreground);

public partial class MainWindow : Window
{
    private const string RepoUrl = "https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync";
    private const string ReleasesUrl = "https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync/releases";
    private const string IssuesUrl = "https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync/issues";
    private const string OneDriveWebUrl = "https://onedrive.live.com/";

    private readonly SettingsService _settingsService = new();
    private readonly WorldDiscoveryService _worldDiscovery = new();
    private readonly WorldPackageService _packageService = new();
    private readonly LocalizationService _loc = new();
    private readonly WorldSyncService _syncService;
    private readonly RcloneCloudStorageProvider _cloudProvider;
    private readonly AppSettings _settings;
    private readonly IProgress<string> _logProgress;
    private readonly ObservableCollection<LogEntry> _logEntries = [];
    private static readonly Brush LogInfoBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CBD5E1"));
    private static readonly Brush LogSuccessBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4ADE80"));
    private static readonly Brush LogWarnBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FBBF24"));
    private static readonly Brush LogErrorBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F87171"));
    private static readonly Brush BannerDefaultBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#171C22"));
    private static readonly Brush BannerSuccessBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F241A"));
    private static readonly Brush BannerWarnBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#261E0F"));
    private static readonly Brush BannerErrorBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A1215"));
    private bool _isInitializing = true;
    private bool _isBusy;
    private bool _isCloudConnected;
    private List<DiscoveredWorld> _discoveredWorlds = [];
    private CancellationTokenSource? _operationCts;
    private readonly DispatcherTimer _minecraftPollTimer;

    public MainWindow()
    {
        InitializeComponent();
        LogItemsControl.ItemsSource = _logEntries;

        _settings = _settingsService.Load();
        _loc.SetLanguage(_settings.Language);
        _cloudProvider = new RcloneCloudStorageProvider(_settings.RemoteName);
        _syncService = new WorldSyncService(_packageService);
        _logProgress = new Progress<string>(AppendLog);

        InitializeLanguageCombo();
        InitializeKeepBackupsCombo();
        InitializeKeepArchiveCombo();

        RemoteNameBox.Text = _settings.RemoteName;
        CloudWorldNameBox.Text = _settings.CloudWorldName;
        DeviceNameBox.Text = _settings.DeviceName;
        DeviceIdText.Text = $"ID: {_settings.DeviceId}";
        ArchiveImportedCheckBox.IsChecked = _settings.ArchiveImportedSnapshots;
        BackupsFolderBox.Text = _settings.BackupsRoot;
        CreateBackupCheckBox.IsChecked = _settings.CreateLocalBackup;

        _isInitializing = false;

        ApplyLocalization();
        ShowPage(0);
        AppendLog("[WMSync] Windows v1 initialized.");
        DetectWorlds();
        UpdateSummaryTiles();

        _minecraftPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _minecraftPollTimer.Tick += (_, _) => UpdateMinecraftWarningVisibility();
        Closed += (_, _) => _minecraftPollTimer.Stop();
        UpdateMinecraftWarningVisibility();
        _minecraftPollTimer.Start();

        _ = RefreshCloudStatusAsync();
    }

    private void UpdateMinecraftWarningVisibility()
    {
        CloseMinecraftWarnText.Visibility = _packageService.IsMinecraftRunning()
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void InitializeLanguageCombo()
    {
        LanguageComboBox.Items.Clear();
        foreach (var lang in LocalizationService.SupportedLanguages)
        {
            LanguageComboBox.Items.Add(new ComboBoxItem
            {
                Content = lang.NativeName,
                Tag = lang.Code
            });
        }

        for (var i = 0; i < LanguageComboBox.Items.Count; i++)
        {
            if (LanguageComboBox.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag as string, _loc.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
            {
                LanguageComboBox.SelectedIndex = i;
                break;
            }
        }
    }

    private void InitializeKeepBackupsCombo()
    {
        KeepBackupsComboBox.Items.Clear();
        foreach (var count in new[] { 1, 2, 3, 5, 10 })
        {
            KeepBackupsComboBox.Items.Add(new ComboBoxItem { Content = count.ToString(), Tag = count });
        }

        var idx = Array.IndexOf(new[] { 1, 2, 3, 5, 10 }, _settings.KeepLocalBackups);
        KeepBackupsComboBox.SelectedIndex = idx >= 0 ? idx : 2;
    }

    private void InitializeKeepArchiveCombo()
    {
        KeepArchiveComboBox.Items.Clear();
        var options = new[] { 1, 2, 3, 5 };
        foreach (var count in options)
        {
            KeepArchiveComboBox.Items.Add(new ComboBoxItem { Content = count.ToString(), Tag = count });
        }

        var idx = Array.IndexOf(options, _settings.KeepArchivedSnapshots);
        KeepArchiveComboBox.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private void ApplyLocalization()
    {
        AppSubtitleText.Text = _loc.Get("AppSubtitle");
        NavSyncButton.Content = _loc.Get("NavSync");
        NavSettingsButton.Content = _loc.Get("NavSettings");
        NavLogButton.Content = _loc.Get("NavLog");
        NavHelpButton.Content = _loc.Get("NavHelp");
        NavContactButton.Content = _loc.Get("NavContact");

        PageSyncTitleText.Text = _loc.Get("PageSyncTitle");
        PageSyncSubtitleText.Text = _loc.Get("PageSyncSubtitle");
        TileCloudTargetLabel.Text = _loc.Get("TileCloudTarget");
        TileActiveWorldLabel.Text = _loc.Get("TileActiveWorld");
        TileRecoveryPolicyLabel.Text = _loc.Get("TileRecoveryPolicy");
        WorldQuickSelectTitleText.Text = _loc.Get("WorldQuickSelectTitle");
        ActionsTitleText.Text = _loc.Get("ActionsTitle");
        CloseMinecraftWarnText.Text = _loc.Get("CloseMinecraftWarn");
        BackupButton.Content = _loc.Get("BtnLocalBackup");
        PublishButton.Content = _loc.Get("BtnPublish");
        ImportButton.Content = _loc.Get("BtnImport");
        CancelButton.Content = _loc.Get("BtnCancel");
        QuickFoldersTitleText.Text = _loc.Get("QuickFoldersTitle");
        OpenBackupsFolderButton.Content = _loc.Get("BtnOpenBackups");
        OpenWorldsFolderButton.Content = _loc.Get("BtnOpenWorlds");
        OpenOneDriveButton.Content = _loc.Get("BtnOpenOneDrive");
        ViewLogButton.Content = _loc.Get("BtnViewLog");
        PageLogTitleText.Text = _loc.Get("PageLogTitle");
        PageLogSubtitleText.Text = _loc.Get("PageLogSubtitle");
        CopyLogButton.Content = _loc.Get("BtnCopyLog");
        ClearLogButton.Content = _loc.Get("BtnClearLog");

        if (StatusBannerFixText.Visibility != Visibility.Visible)
        {
            StatusBannerTitleText.Text = "WMSync";
            StatusBannerBodyText.Text = _loc.Get("StatusReady");
        }

        PageSettingsTitleText.Text = _loc.Get("PageSettingsTitle");
        PageSettingsSubtitleText.Text = _loc.Get("PageSettingsSubtitle");
        LangCardTitleText.Text = _loc.Get("LangCardTitle");
        LangLabelText.Text = _loc.Get("LangLabel");
        CloudCardTitleText.Text = _loc.Get("CloudCardTitle");
        CloudCardDescText.Text = _loc.Get("CloudCardDesc");
        RemoteLabelText.Text = _loc.Get("RemoteLabel");
        CloudWorldNameLabelText.Text = _loc.Get("CloudWorldNameLabel");
        DeviceNameLabelText.Text = _loc.Get("DeviceNameLabel");
        ArchiveImportedCheckBox.Content = _loc.Get("CheckArchiveImported");
        KeepArchiveLabelText.Text = _loc.Get("KeepArchiveLabel");
        ConnectCloudButton.Content = _loc.Get("BtnConnectOneDrive");
        CheckCloudButton.Content = _loc.Get("BtnCheckConn");
        WorldCardTitleText.Text = _loc.Get("WorldCardTitle");
        WorldCardDescText.Text = _loc.Get("WorldCardDesc");
        RefreshWorldsButton.Content = _loc.Get("BtnAutoDetect");
        BrowseWorldButton.Content = _loc.Get("BtnBrowseWorld");
        BackupsFolderLabelText.Text = _loc.Get("BackupsFolderLabel");
        BrowseBackupsButton.Content = _loc.Get("BtnBrowseBackups");
        KeepBackupsLabelText.Text = _loc.Get("KeepBackupsLabel");
        CreateBackupCheckBox.Content = _loc.Get("CheckCreateBackup");

        PageHelpTitleText.Text = _loc.Get("PageHelpTitle");
        PageHelpSubtitleText.Text = _loc.Get("PageHelpSubtitle");
        HelpActionsTitleText.Text = _loc.Get("HelpActionsTitle");
        HelpActionsBodyText.Text = _loc.Get("HelpActionsBody");
        HelpRecoveryTitleText.Text = _loc.Get("HelpRecoveryTitle");
        HelpRecoveryBodyText.Text = _loc.Get("HelpRecoveryBody");
        HelpFoldersTitleText.Text = _loc.Get("HelpFoldersTitle");
        HelpFoldersBodyText.Text = _loc.Get("HelpFoldersBody");

        PageContactTitleText.Text = _loc.Get("PageContactTitle");
        PageContactSubtitleText.Text = _loc.Get("PageContactSubtitle");
        ContactRepoTitleText.Text = _loc.Get("ContactRepoTitle");
        ContactRepoDescText.Text = _loc.Get("ContactRepoDesc");
        OpenRepoButton.Content = _loc.Get("BtnOpenRepo");
        OpenReleasesButton.Content = _loc.Get("BtnOpenReleases");
        OpenIssuesButton.Content = _loc.Get("BtnReportIssue");

        UpdateCloudBadge();
        UpdateSummaryTiles();
    }

    private void ShowPage(int index)
    {
        PageSync.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageLog.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageHelp.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        PageContact.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;

        var normal = (Style)FindResource("SidebarButtonStyle");
        var active = (Style)FindResource("SidebarActiveButtonStyle");
        NavSyncButton.Style = index == 0 ? active : normal;
        NavSettingsButton.Style = index == 1 ? active : normal;
        NavLogButton.Style = index == 2 ? active : normal;
        NavHelpButton.Style = index == 3 ? active : normal;
        NavContactButton.Style = index == 4 ? active : normal;
    }

    private void OnNavSyncClick(object sender, RoutedEventArgs e) => ShowPage(0);
    private void OnNavSettingsClick(object sender, RoutedEventArgs e) => ShowPage(1);
    private void OnNavLogClick(object sender, RoutedEventArgs e) => ShowPage(2);
    private void OnNavHelpClick(object sender, RoutedEventArgs e) => ShowPage(3);
    private void OnNavContactClick(object sender, RoutedEventArgs e) => ShowPage(4);
    private void OnViewLogClick(object sender, RoutedEventArgs e) => ShowPage(2);

    private void SyncCloudWorldNameForSelectedWorld(string? worldPath, string? displayName = null)
    {
        if (string.IsNullOrWhiteSpace(worldPath))
        {
            return;
        }

        var name = string.IsNullOrWhiteSpace(displayName)
            ? WorldDiscoveryService.GetWorldDisplayName(worldPath)
            : displayName;
        var resolved = WorldNameHelper.ResolveCloudWorldName(_settings, worldPath, name, _discoveredWorlds);
        _settings.CloudWorldName = resolved;

        var prevInit = _isInitializing;
        _isInitializing = true;
        try
        {
            CloudWorldNameBox.Text = resolved;
        }
        finally
        {
            _isInitializing = prevInit;
        }
    }

    private void DetectWorlds()
    {
        _isInitializing = true;
        try
        {
            var worlds = _worldDiscovery.DiscoverWorlds().ToList();
            _discoveredWorlds = worlds;
            WorldsComboBox.Items.Clear();

            foreach (var w in worlds)
            {
                var thumb = LoadWorldThumbnail(w.IconPath);
                WorldsComboBox.Items.Add(new WorldListItem(w.DisplayName, w.FolderPath, thumb, thumb is not null));
            }

            if (!string.IsNullOrWhiteSpace(_settings.SelectedWorldPath))
            {
                var matchingIndex = worlds.FindIndex(w =>
                    string.Equals(w.FolderPath, _settings.SelectedWorldPath, StringComparison.OrdinalIgnoreCase));

                if (matchingIndex >= 0)
                {
                    WorldsComboBox.SelectedIndex = matchingIndex;
                    WorldPathText.Text = worlds[matchingIndex].FolderPath;
                    SyncCloudWorldNameForSelectedWorld(worlds[matchingIndex].FolderPath, worlds[matchingIndex].DisplayName);
                    _settingsService.Save(_settings);
                    AppendLog($"[Discovery] Found {worlds.Count} world(s). Active: {worlds[matchingIndex].DisplayName} (cloud: {_settings.CloudWorldName})");
                    return;
                }

                var customDisplay = WorldDiscoveryService.GetWorldDisplayName(_settings.SelectedWorldPath);
                var customThumb = LoadWorldThumbnail(WorldDiscoveryService.GetWorldIconPath(_settings.SelectedWorldPath));
                var label = string.IsNullOrWhiteSpace(customDisplay) ? _loc.Get("ActiveWorldCustom") : customDisplay;
                WorldsComboBox.Items.Add(new WorldListItem(
                    label,
                    _settings.SelectedWorldPath,
                    customThumb,
                    customThumb is not null));
                WorldsComboBox.SelectedIndex = WorldsComboBox.Items.Count - 1;
                WorldPathText.Text = _settings.SelectedWorldPath;
                SyncCloudWorldNameForSelectedWorld(_settings.SelectedWorldPath, label);
                _settingsService.Save(_settings);
                return;
            }

            if (worlds.Count > 0)
            {
                WorldsComboBox.SelectedIndex = 0;
                _settings.SelectedWorldPath = worlds[0].FolderPath;
                WorldPathText.Text = worlds[0].FolderPath;
                SyncCloudWorldNameForSelectedWorld(worlds[0].FolderPath, worlds[0].DisplayName);
                _settingsService.Save(_settings);
                AppendLog($"[Discovery] Found {worlds.Count} world(s). Selected: {worlds[0].DisplayName} (cloud: {_settings.CloudWorldName})");
            }
            else
            {
                WorldPathText.Text = _loc.Get("ActiveWorldNone");
                AppendLog("[Discovery] No Bedrock worlds found in default AppData paths.");
            }
        }
        finally
        {
            _isInitializing = false;
            UpdateSummaryTiles();
        }
    }

    private async Task RefreshCloudStatusAsync()
    {
        _cloudProvider.SetRemoteName(_settings.RemoteName);
        _isCloudConnected = await _cloudProvider.IsConnectedAsync();
        UpdateCloudBadge();
        AppendLog(_isCloudConnected
            ? $"[Cloud] Connected via {_cloudProvider.DisplayName}."
            : "[Cloud] Remote is not connected yet.");
    }

    private void UpdateCloudBadge()
    {
        if (_isCloudConnected)
        {
            CloudStatusDot.Fill = (Brush)FindResource("EmeraldBrush");
            CloudBadgeText.Text = $"{_loc.Get("StatusConnected")} ({_settings.RemoteName}:)";
            CloudBadgeText.Foreground = (Brush)FindResource("EmeraldBrush");
        }
        else
        {
            var hasRclone = RcloneCloudStorageProvider.ResolveRcloneExecutable() is not null;
            CloudStatusDot.Fill = (Brush)FindResource("AmberBrush");
            CloudBadgeText.Text = hasRclone ? _loc.Get("StatusNotConnected") : _loc.Get("StatusRcloneMissing");
            CloudBadgeText.Foreground = (Brush)FindResource("TextMutedBrush");
        }
    }

    private async void OnConnectCloudClick(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync("Connect OneDrive", async ct =>
        {
            _cloudProvider.SetRemoteName(_settings.RemoteName);
            AppendLog($"[Cloud] Starting OneDrive authorization for '{_settings.RemoteName}:'...");
            _isCloudConnected = await _cloudProvider.ConnectAsync(ct);
            UpdateCloudBadge();
            AppendLog(_isCloudConnected
                ? "[Cloud] OneDrive connected and verified."
                : "[Cloud] Authorization completed, but connection check failed.");
        });
    }

    private async void OnCheckCloudClick(object sender, RoutedEventArgs e)
        => await RunOperationAsync("Check Connection", _ => RefreshCloudStatusAsync());

    private void OnAutoDetectWorldClick(object sender, RoutedEventArgs e) => DetectWorlds();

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
            AppendLog($"[World] Selected manually: {WorldDiscoveryService.GetWorldDisplayName(dialog.FolderName)}");
        }
    }

    private void OnBrowseBackupsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Backups & ImportRecovery Root Folder"
        };

        if (dialog.ShowDialog() == true)
        {
            _settings.BackupsRoot = dialog.FolderName;
            BackupsFolderBox.Text = dialog.FolderName;
            _settingsService.Save(_settings);
            AppendLog($"[Settings] Backups root updated: {dialog.FolderName}");
        }
    }

    private static ImageSource? LoadWorldThumbnail(string? iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath) || !File.Exists(iconPath))
        {
            return null;
        }

        try
        {
            // Load via MemoryStream so WPF never locks world_icon.jpeg on disk during Import.
            var bytes = File.ReadAllBytes(iconPath);
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 148;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private void OnWorldSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (WorldsComboBox.SelectedItem is WorldListItem item)
        {
            _settings.SelectedWorldPath = item.FolderPath;
            WorldPathText.Text = item.FolderPath;
            SyncCloudWorldNameForSelectedWorld(item.FolderPath, item.DisplayName);
            _settingsService.Save(_settings);
            UpdateSummaryTiles();
        }
    }

    private void OnLanguageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (LanguageComboBox.SelectedItem is ComboBoxItem item && item.Tag is string code)
        {
            _settings.Language = code;
            _loc.SetLanguage(code);
            _settingsService.Save(_settings);
            ApplyLocalization();
        }
    }

    private void OnKeepBackupsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (KeepBackupsComboBox.SelectedItem is ComboBoxItem item && item.Tag is int count)
        {
            _settings.KeepLocalBackups = count;
            _settingsService.Save(_settings);
            UpdateSummaryTiles();
        }
    }

    private void OnKeepArchiveChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        if (KeepArchiveComboBox.SelectedItem is ComboBoxItem item && item.Tag is int count)
        {
            _settings.KeepArchivedSnapshots = count;
            _settingsService.Save(_settings);
        }
    }

    private void OnSettingsFieldChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _settings.RemoteName = string.IsNullOrWhiteSpace(RemoteNameBox.Text) ? "onedrive" : RemoteNameBox.Text.Trim();
        _settings.CloudWorldName = CloudWorldNameBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(_settings.SelectedWorldPath) && !string.IsNullOrWhiteSpace(_settings.CloudWorldName))
        {
            _settings.WorldCloudMappings ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _settings.WorldCloudMappings[WorldNameHelper.NormalizeWorldPath(_settings.SelectedWorldPath)] = _settings.CloudWorldName;
        }
        _settings.DeviceName = string.IsNullOrWhiteSpace(DeviceNameBox.Text) ? Environment.MachineName : DeviceNameBox.Text.Trim();
        _settings.ArchiveImportedSnapshots = ArchiveImportedCheckBox.IsChecked ?? true;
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
            ? _loc.Get("ActiveWorldNone")
            : WorldDiscoveryService.GetWorldDisplayName(_settings.SelectedWorldPath);

        SummaryBackupText.Text = _settings.CreateLocalBackup
            ? _loc.Format("PolicyWithBackup", _settings.KeepLocalBackups)
            : _loc.Get("PolicyRecoveryOnly");
    }

    private void OnClearLogClick(object sender, RoutedEventArgs e) => _logEntries.Clear();

    private void OnCopyLogClick(object sender, RoutedEventArgs e)
    {
        var text = string.Join(Environment.NewLine, _logEntries.Select(entry => $"{entry.Timestamp} {entry.Message}"));
        if (!string.IsNullOrEmpty(text))
        {
            Clipboard.SetText(text);
        }
    }
    private void OnOpenRepoClick(object sender, RoutedEventArgs e) => OpenUrl(RepoUrl);
    private void OnOpenReleasesClick(object sender, RoutedEventArgs e) => OpenUrl(ReleasesUrl);
    private void OnOpenIssuesClick(object sender, RoutedEventArgs e) => OpenUrl(IssuesUrl);
    private void OnOpenOneDriveClick(object sender, RoutedEventArgs e) => OpenUrl(OneDriveWebUrl);

    private void OnOpenBackupsFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var worldBackups = !string.IsNullOrWhiteSpace(_settings.CloudWorldName)
                ? Path.Combine(_settings.BackupsRoot, _settings.CloudWorldName.Trim())
                : _settings.BackupsRoot;
            var target = Directory.Exists(worldBackups) ? worldBackups : _settings.BackupsRoot;
            Directory.CreateDirectory(target);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] Could not open backups folder: {ex.Message}");
        }
    }

    private void OnOpenWorldsFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var worldsRoot = _worldDiscovery.FindWorldsRootDirectory(_settings.SelectedWorldPath);
            if (string.IsNullOrWhiteSpace(worldsRoot))
            {
                AppendLog("[Discovery] Warning: Minecraft Bedrock worlds folder was not found.");
                MessageBox.Show(this, _loc.Get("ActiveWorldNone"), "WMSync", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{worldsRoot}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] Could not open Minecraft worlds folder: {ex.Message}");
        }
    }

    private static void OpenUrl(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private async void OnBackupClick(object sender, RoutedEventArgs e)
        => await RunOperationAsync("Backup", ct => _syncService.BackupAsync(_settings, _logProgress, ct));

    private async void OnPublishClick(object sender, RoutedEventArgs e)
        => await RunOperationAsync("Publish", ct => _syncService.PublishAsync(_settings, _cloudProvider, _logProgress, ct));

    private async void OnImportClick(object sender, RoutedEventArgs e)
        => await RunOperationAsync("Import", async ct =>
        {
            var snapshots = string.IsNullOrWhiteSpace(_settings.CloudWorldName)
                ? []
                : await _syncService.ListRemoteSnapshotsAsync(_settings, _cloudProvider, ct);
            var otherDevices = snapshots.Where(s => !s.IsCurrentDevice).ToList();

            if (otherDevices.Count > 0)
            {
                RemoteSnapshotInfo chosen;
                if (otherDevices.Count > 1)
                {
                    RemoteSnapshotInfo? picked = null;
                    Dispatcher.Invoke(() =>
                    {
                        var picker = new SnapshotPickerWindow(otherDevices, _loc) { Owner = this };
                        if (picker.ShowDialog() == true)
                        {
                            picked = picker.SelectedSnapshot;
                        }
                    });

                    if (picked is null)
                    {
                        throw new OperationCanceledException("Snapshot selection cancelled.");
                    }
                    chosen = picked;
                }
                else
                {
                    chosen = otherDevices[0];
                }

                // Warn if the cloud snapshot display name does not match the selected local world.
                if (!string.IsNullOrWhiteSpace(_settings.SelectedWorldPath) &&
                    !string.IsNullOrWhiteSpace(chosen.WorldDisplayName))
                {
                    var localName = WorldDiscoveryService.GetWorldDisplayName(_settings.SelectedWorldPath);
                    var cloudName = chosen.WorldDisplayName.Trim();
                    if (!string.IsNullOrWhiteSpace(localName) &&
                        !string.Equals(cloudName, localName, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(chosen.CloudWorldName, localName, StringComparison.OrdinalIgnoreCase))
                    {
                        var confirmed = Dispatcher.Invoke(() =>
                            MessageBox.Show(
                                this,
                                _loc.Format("ConfirmWorldMismatchBody", cloudName, localName),
                                _loc.Get("ConfirmWorldMismatchTitle"),
                                MessageBoxButton.YesNo,
                                MessageBoxImage.Warning) == MessageBoxResult.Yes);
                        if (!confirmed)
                        {
                            throw new OperationCanceledException("Import cancelled due to world mismatch.");
                        }
                    }
                }

                await _syncService.ImportAsync(_settings, _cloudProvider, _logProgress, ct, chosen.McworldName);
                return;
            }

            // No ready snapshots from other devices in the current world folder: scan all cloud worlds.
            var allSnapshots = await _syncService.ListAllRemoteSnapshotsAsync(_settings, _cloudProvider, ct);
            var allOtherDevices = allSnapshots.Where(s => !s.IsCurrentDevice).ToList();
            if (allOtherDevices.Count > 0)
            {
                RemoteSnapshotInfo? picked = null;
                Dispatcher.Invoke(() =>
                {
                    var picker = new SnapshotPickerWindow(allOtherDevices, _loc) { Owner = this };
                    if (picker.ShowDialog() == true)
                    {
                        picked = picker.SelectedSnapshot;
                    }
                });

                if (picked is null)
                {
                    throw new OperationCanceledException("Snapshot selection cancelled.");
                }

                var confirmNew = Dispatcher.Invoke(() =>
                    MessageBox.Show(
                        this,
                        _loc.Format("ConfirmImportNewWorldBody", picked.CloudWorldName),
                        _loc.Get("ConfirmImportNewWorldTitle"),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question) == MessageBoxResult.Yes);
                if (!confirmNew)
                {
                    throw new OperationCanceledException("Import as new world cancelled.");
                }

                var worldsRoot = _worldDiscovery.FindWorldsRootDirectory(_settings.SelectedWorldPath)
                    ?? throw new DirectoryNotFoundException("Could not locate the Minecraft Bedrock minecraftWorlds folder on this PC.");

                await _syncService.ImportAsNewWorldAsync(
                    _settings,
                    _cloudProvider,
                    picked.CloudWorldName,
                    worldsRoot,
                    _logProgress,
                    ct,
                    picked.McworldName);
                _settingsService.Save(_settings);
                Dispatcher.Invoke(DetectWorlds);
                return;
            }

            // Fall back to standard ImportAsync so the user receives the normal descriptive message.
            await _syncService.ImportAsync(_settings, _cloudProvider, _logProgress, ct);
        });

    private void OnCancelOperationClick(object sender, RoutedEventArgs e)
    {
        if (_operationCts is null || _operationCts.IsCancellationRequested) return;
        CancelButton.IsEnabled = false;
        CancelButton.Content = _loc.Get("StatusCancelling");
        AppendLog("[Cancel] Cancelling current operation...");
        _operationCts.Cancel();
    }

    private async Task RunOperationAsync(string name, Func<CancellationToken, Task> action)
    {
        if (_isBusy) return;
        _operationCts = new CancellationTokenSource();
        SetBusy(true);
        try
        {
            await action(_operationCts.Token);
            SetStatusBanner(
                BannerSuccessBg,
                LogSuccessBrush,
                _loc.Get("StatusSuccessTitle"),
                $"{name} — OK",
                null);
        }
        catch (OperationCanceledException)
        {
            AppendLog($"[Cancelled] {name} was cancelled by the user.");
            SetStatusBanner(
                BannerWarnBg,
                LogWarnBrush,
                _loc.Get("StatusCancelledTitle"),
                name,
                null);
        }
        catch (Exception ex)
        {
            var friendly = ErrorHelper.Classify(ex, _loc);
            AppendLog($"[ERROR] {name}: {friendly.Summary}");
            AppendLog($"[ERROR] {_loc.Get("SuggestedFixLabel")} {friendly.Solution}");
            AppendLog($"[ERROR] Detail: {friendly.TechnicalDetails}");

            SetStatusBanner(
                BannerErrorBg,
                LogErrorBrush,
                _loc.Get("StatusErrorTitle"),
                friendly.Summary,
                $"{_loc.Get("SuggestedFixLabel")} {friendly.Solution}");

            MessageBox.Show(
                this,
                $"{friendly.Summary}\n\n{_loc.Get("SuggestedFixLabel")} {friendly.Solution}",
                $"WMSync — {name}",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            _operationCts.Dispose();
            _operationCts = null;
            CancelButton.Content = _loc.Get("BtnCancel");
            SetBusy(false);
            UpdateMinecraftWarningVisibility();
        }
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        ConnectCloudButton.IsEnabled = !busy;
        CheckCloudButton.IsEnabled = !busy;
        RefreshWorldsButton.IsEnabled = !busy;
        BrowseWorldButton.IsEnabled = !busy;
        BrowseBackupsButton.IsEnabled = !busy;
        BackupButton.IsEnabled = !busy;
        PublishButton.IsEnabled = !busy;
        ImportButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        OperationStatusRow.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetStatusBanner(Brush background, Brush borderAndTitle, string title, string body, string? fix)
    {
        StatusBannerBorder.Background = background;
        StatusBannerBorder.BorderBrush = borderAndTitle;
        StatusBannerTitleText.Foreground = borderAndTitle;
        StatusBannerTitleText.Text = title;
        StatusBannerBodyText.Text = body;
        if (!string.IsNullOrWhiteSpace(fix))
        {
            StatusBannerFixText.Text = fix;
            StatusBannerFixText.Visibility = Visibility.Visible;
        }
        else
        {
            StatusBannerFixText.Text = string.Empty;
            StatusBannerFixText.Visibility = Visibility.Collapsed;
        }
    }

    private void AppendLog(string message)
    {
        var brush = LogInfoBrush;
        if (message.Contains("[ERROR]", StringComparison.OrdinalIgnoreCase))
        {
            brush = LogErrorBrush;
        }
        else if (message.Contains("[Cancel", StringComparison.OrdinalIgnoreCase) ||
                 message.Contains("Warning", StringComparison.OrdinalIgnoreCase))
        {
            brush = LogWarnBrush;
        }
        else if (message.Contains("Completed", StringComparison.OrdinalIgnoreCase) ||
                 message.Contains("connected and verified", StringComparison.OrdinalIgnoreCase) ||
                 message.Contains("successfully", StringComparison.OrdinalIgnoreCase))
        {
            brush = LogSuccessBrush;
        }

        _logEntries.Add(new LogEntry(DateTime.Now.ToString("HH:mm:ss"), message, brush));
        LogScrollViewer.ScrollToEnd();
    }
}
