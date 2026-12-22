using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WMSync.Windows.Helpers;
using WMSync.Windows.Models;
using WMSync.Windows.Services;

namespace WMSync.Windows;

public sealed record WorldListItem(string DisplayName, string FolderPath, ImageSource? Thumbnail, bool HasThumbnail);

public sealed record LogEntry(
    string Timestamp,
    string Level,
    string LevelTag,
    string SourceTag,
    string Message,
    Brush Foreground,
    Brush BadgeForeground);

public partial class MainWindow : Window
{
    private const string RepoUrl = "https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync";
    private const string ReleasesUrl = "https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync/releases";
    private const string IssuesUrl = "https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync/issues";
    private const string OneDriveWebUrl = "https://onedrive.live.com/";

    private static readonly Regex LeadingSourceRegex = new(@"^\[([^\]]+)\]\s*(.*)$", RegexOptions.Compiled);

    private readonly SettingsService _settingsService = new();
    private readonly WorldDiscoveryService _worldDiscovery = new();
    private readonly WorldPackageService _packageService = new();
    private readonly LocalizationService _loc = new();
    private readonly WorldSyncService _syncService;
    private readonly RcloneCloudStorageProvider _cloudProvider;
    private readonly AppSettings _settings;
    private readonly IProgress<string> _logProgress;
    private readonly IProgress<OperationPhaseUpdate> _phaseProgress;
    private readonly List<LogEntry> _allLogEntries = [];
    private readonly ObservableCollection<LogEntry> _filteredLogEntries = [];

    private static readonly Brush LogInfoBrush = MakeBrush("#CBD5E1");
    private static readonly Brush LogInfoBadge = MakeBrush("#94A3B8");
    private static readonly Brush LogSuccessBrush = MakeBrush("#A7F3D0");
    private static readonly Brush LogSuccessBadge = MakeBrush("#34D399");
    private static readonly Brush LogWarnBrush = MakeBrush("#FDE68A");
    private static readonly Brush LogWarnBadge = MakeBrush("#FBBF24");
    private static readonly Brush LogErrorBrush = MakeBrush("#FECACA");
    private static readonly Brush LogErrorBadge = MakeBrush("#F87171");

    private static readonly Brush BannerDefaultBg = MakeBrush("#EB141A24");
    private static readonly Brush BannerDefaultBorder = MakeBrush("#253041");
    private static readonly Brush BannerDefaultTitle = MakeBrush("#F1F5F9");
    private static readonly Brush BannerDefaultIcon = MakeBrush("#38BDF8");
    private static readonly Brush BannerSuccessBg = MakeBrush("#0E211C");
    private static readonly Brush BannerSuccessBorder = MakeBrush("#1D5947");
    private static readonly Brush BannerSuccessTitle = MakeBrush("#A7F3D0");
    private static readonly Brush BannerSuccessIcon = MakeBrush("#34D399");
    private static readonly Brush BannerWarnBg = MakeBrush("#241C0F");
    private static readonly Brush BannerWarnBorder = MakeBrush("#664918");
    private static readonly Brush BannerWarnTitle = MakeBrush("#FDE68A");
    private static readonly Brush BannerWarnIcon = MakeBrush("#FBBF24");
    private static readonly Brush BannerErrorBg = MakeBrush("#261317");
    private static readonly Brush BannerErrorBorder = MakeBrush("#6E232D");
    private static readonly Brush BannerErrorTitle = MakeBrush("#FECACA");
    private static readonly Brush BannerErrorIcon = MakeBrush("#F87171");

    private bool _isInitializing = true;
    private bool _isBusy;
    private bool _isCloudConnected;
    private string _activeLogFilter = "all";
    private List<DiscoveredWorld> _discoveredWorlds = [];
    private CancellationTokenSource? _operationCts;
    private CancellationTokenSource? _cloudCheckCts;
    private RemoteSnapshotInfo? _latestOtherDeviceSnapshot;
    private readonly DispatcherTimer _minecraftPollTimer;
    private bool _shimmerRunning;
    private readonly bool _shouldPromptInitialSetup;
    private bool _initialSetupHandled;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DarkTitleBarHelper.EnableDarkTitleBar(this);
        LogItemsControl.ItemsSource = _filteredLogEntries;

        _shouldPromptInitialSetup = !_settingsService.SettingsFileExists;
        _settings = _settingsService.Load();
        _loc.SetLanguage(_settings.Language);
        _cloudProvider = new RcloneCloudStorageProvider(_settings.RemoteName);
        _syncService = new WorldSyncService(_packageService);
        _logProgress = new Progress<string>(AppendLog);
        _phaseProgress = new Progress<OperationPhaseUpdate>(UpdateOperationPhase);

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
        ShowPage(0, animate: false);
        AppendLog("[WMSync] Windows client initialized.");
        DetectWorlds();
        UpdateSummaryTiles();
        RefreshLocalBackupCount();

        _minecraftPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _minecraftPollTimer.Tick += (_, _) => UpdateMinecraftWarningVisibility();
        Closed += (_, _) =>
        {
            _minecraftPollTimer.Stop();
            _cloudCheckCts?.Cancel();
            _cloudCheckCts?.Dispose();
        };
        UpdateMinecraftWarningVisibility();
        _minecraftPollTimer.Start();

        _ = RefreshCloudStatusAsync();
    }

    private static Brush MakeBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void UpdateMinecraftWarningVisibility()
    {
        CloseMinecraftBadge.Visibility = _packageService.IsMinecraftRunning()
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
        var options = new[] { 1, 2, 3, 5, 10 };
        foreach (var count in options)
        {
            KeepBackupsComboBox.Items.Add(new ComboBoxItem { Content = count.ToString(), Tag = count });
        }

        var idx = Array.IndexOf(options, _settings.KeepLocalBackups);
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

    private static (string Title, string Body) ParseBulletLine(string line)
    {
        var cleaned = line.Trim().TrimStart('•', '-', '*').Trim();
        var colonIdx = cleaned.IndexOf(':');
        var fullColonIdx = cleaned.IndexOf('：');
        var splitIdx = colonIdx >= 0 && fullColonIdx >= 0
            ? Math.Min(colonIdx, fullColonIdx)
            : Math.Max(colonIdx, fullColonIdx);

        if (splitIdx > 0 && splitIdx < cleaned.Length - 1)
        {
            return (cleaned[..splitIdx].Trim(), cleaned[(splitIdx + 1)..].Trim());
        }
        return (string.Empty, cleaned);
    }

    private void ApplyLocalization()
    {
        AppSubtitleText.Text = _loc.Get("AppSubtitle");
        NavSyncLabel.Text = _loc.Get("NavSync");
        NavSettingsLabel.Text = _loc.Get("NavSettings");
        NavLogLabel.Text = _loc.Get("NavLog");
        NavHelpLabel.Text = _loc.Get("NavHelp");
        NavContactLabel.Text = _loc.Get("NavContact");

        PageSyncTitleText.Text = _loc.Get("PageSyncTitle");
        PageSyncSubtitleText.Text = _loc.Get("PageSyncSubtitle");
        TileCloudTargetLabel.Text = _loc.Get("TileCloudTarget");
        TileActiveWorldLabel.Text = _loc.Get("TileActiveWorld");
        WorldQuickSelectTitleText.Text = _loc.Get("WorldQuickSelectTitle");
        ActionsTitleText.Text = _loc.Get("ActionsTitle");
        CloseMinecraftWarnText.Text = _loc.Get("CloseMinecraftWarn");
        BackupButtonText.Text = _loc.Get("BtnLocalBackup");
        PublishButtonText.Text = _loc.Get("BtnPublish");
        ImportButtonText.Text = _loc.Get("BtnImport");
        ImportNewBadgeText.Text = _loc.Get("BadgeNew");
        CancelButton.Content = _loc.Get("BtnCancel");
        OpenBackupsText.Text = _loc.Get("BtnOpenBackups");
        OpenWorldsText.Text = _loc.Get("BtnOpenWorlds");
        OpenOneDriveText.Text = _loc.Get("BtnOpenOneDrive");
        ViewLogButtonText.Text = _loc.Get("BtnViewLog");

        PageLogTitleText.Text = _loc.Get("PageLogTitle");
        PageLogSubtitleText.Text = _loc.Get("PageLogSubtitle");
        CopyLogButtonText.Text = _loc.Get("BtnCopyLog");
        ClearLogButtonText.Text = _loc.Get("BtnClearLog");
        LogFilterAllBtn.Content = _loc.Get("LogFilterAll");
        LogFilterOkBtn.Content = _loc.Get("LogFilterOk");
        LogFilterWarnBtn.Content = _loc.Get("LogFilterWarn");
        LogFilterErrBtn.Content = _loc.Get("LogFilterErr");
        LogFilterInfoBtn.Content = _loc.Get("LogFilterInfo");
        LogSearchPlaceholderText.Text = _loc.Get("LogSearchPlaceholder");
        LogEmptyFilterText.Text = _loc.Get("LogEmptyFilter");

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
        InstallRcloneButtonText.Text = _loc.Get("BtnInstallRclone");
        SetupWizardButtonText.Text = _loc.Get("BtnSetupWizard");
        RemoteLabelText.Text = _loc.Get("RemoteLabel");
        CloudWorldNameLabelText.Text = _loc.Get("CloudWorldNameLabel");
        DeviceNameLabelText.Text = _loc.Get("DeviceNameLabel");
        CopyDeviceIdButtonText.Text = _loc.Get("BtnCopyId");
        ArchiveImportedCheckBox.Content = _loc.Get("CheckArchiveImported");
        KeepArchiveLabelText.Text = _loc.Get("KeepArchiveLabel");
        ConnectCloudButtonText.Text = _loc.Get("BtnConnectOneDrive");
        CheckCloudButtonText.Text = _loc.Get("BtnCheckConn");
        WorldCardTitleText.Text = _loc.Get("WorldCardTitle");
        WorldCardDescText.Text = _loc.Get("WorldCardDesc");
        RefreshWorldsButtonText.Text = _loc.Get("BtnAutoDetect");
        BrowseWorldButton.Content = _loc.Get("BtnBrowseWorld");
        BackupsFolderLabelText.Text = _loc.Get("BackupsFolderLabel");
        BrowseBackupsButton.Content = _loc.Get("BtnBrowseBackups");
        KeepBackupsLabelText.Text = _loc.Get("KeepBackupsLabel");
        CreateBackupCheckBox.Content = _loc.Get("CheckCreateBackup");

        PageHelpTitleText.Text = _loc.Get("PageHelpTitle");
        PageHelpSubtitleText.Text = _loc.Get("PageHelpSubtitle");
        HelpActionsTitleText.Text = _loc.Get("HelpActionsTitle");
        HelpRecoveryTitleText.Text = _loc.Get("HelpRecoveryTitle");
        HelpFoldersTitleText.Text = _loc.Get("HelpFoldersTitle");
        HelpFoldersBodyText.Text = _loc.Get("HelpFoldersBody");

        // Populate structured 3-column Help Actions cards from existing localized text
        var actionLines = _loc.Get("HelpActionsBody").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var (a1Title, a1Body) = actionLines.Length > 0 ? ParseBulletLine(actionLines[0]) : (_loc.Get("BtnLocalBackup"), string.Empty);
        var (a2Title, a2Body) = actionLines.Length > 1 ? ParseBulletLine(actionLines[1]) : (_loc.Get("BtnPublish"), string.Empty);
        var (a3Title, a3Body) = actionLines.Length > 2 ? ParseBulletLine(actionLines[2]) : (_loc.Get("BtnImport"), string.Empty);
        HelpAction1Title.Text = string.IsNullOrEmpty(a1Title) ? _loc.Get("BtnLocalBackup") : a1Title;
        HelpAction1Body.Text = a1Body;
        HelpAction2Title.Text = string.IsNullOrEmpty(a2Title) ? _loc.Get("BtnPublish") : a2Title;
        HelpAction2Body.Text = a2Body;
        HelpAction3Title.Text = string.IsNullOrEmpty(a3Title) ? _loc.Get("BtnImport") : a3Title;
        HelpAction3Body.Text = a3Body;

        // Populate structured 2-column Safety & Recovery cards + Android note
        var recLines = _loc.Get("HelpRecoveryBody").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var (r1Title, r1Body) = recLines.Length > 0 ? ParseBulletLine(recLines[0]) : ("ImportRecovery", string.Empty);
        var (r2Title, r2Body) = recLines.Length > 1 ? ParseBulletLine(recLines[1]) : ("Rollback", string.Empty);
        HelpRec1Title.Text = r1Title;
        HelpRec1Body.Text = r1Body;
        HelpRec2Title.Text = r2Title;
        HelpRec2Body.Text = r2Body;
        if (recLines.Length > 2)
        {
            HelpRecNoteBody.Text = recLines[2].TrimStart('•', '-', '*').Trim();
            HelpRecNoteCard.Visibility = Visibility.Visible;
        }
        else
        {
            HelpRecNoteCard.Visibility = Visibility.Collapsed;
        }

        PageContactTitleText.Text = _loc.Get("PageContactTitle");
        PageContactSubtitleText.Text = _loc.Get("PageContactSubtitle");
        ContactRepoTitleText.Text = _loc.Get("ContactRepoTitle");
        ContactRepoDescText.Text = _loc.Get("ContactRepoDesc");
        OpenRepoButtonText.Text = _loc.Get("BtnOpenRepo");
        OpenReleasesButtonText.Text = _loc.Get("BtnOpenReleases");
        OpenIssuesButtonText.Text = _loc.Get("BtnReportIssue");

        UpdateCloudBadge();
        UpdateSummaryTiles();
        UpdateWorldsCountLabel();
        RefreshLocalBackupCount();
        UpdateImportNewBadgeUi();
        ApplyLogFilter();
    }

    private void ShowPage(int index, bool animate = true)
    {
        PageSync.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageLog.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageHelp.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        PageContact.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;

        // Per-tab themed Sidebar active/inactive styles
        NavSyncButton.Style = (Style)FindResource(index == 0 ? "SidebarSyncActiveStyle" : "SidebarSyncInactiveStyle");
        NavSettingsButton.Style = (Style)FindResource(index == 1 ? "SidebarSettingsActiveStyle" : "SidebarSettingsInactiveStyle");
        NavLogButton.Style = (Style)FindResource(index == 2 ? "SidebarLogsActiveStyle" : "SidebarLogsInactiveStyle");
        NavHelpButton.Style = (Style)FindResource(index == 3 ? "SidebarHelpActiveStyle" : "SidebarHelpInactiveStyle");
        NavContactButton.Style = (Style)FindResource(index == 4 ? "SidebarContactActiveStyle" : "SidebarContactInactiveStyle");

        UpdateNavIconsState(index);
        WorkspaceBackdrop.SetActiveTab(index);
        ApplyCardBorderTheme(index);

        if (animate)
        {
            var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var slide = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            PageHostGrid.BeginAnimation(OpacityProperty, fade);
            PageSlideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
        }
    }

    private void UpdateNavIconsState(int activeIndex)
    {
        // 1. Ender Chest (opens lid smoothly + reveals glowing seam & sparkles)
        var syncActive = activeIndex == 0;
        var lidAnim = new DoubleAnimation(syncActive ? -1.0 : 0.0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        EnderLidShift.BeginAnimation(TranslateTransform.YProperty, lidAnim);
        EnderGlowSeam.Visibility = syncActive ? Visibility.Visible : Visibility.Collapsed;
        EnderClosedSeam.Visibility = syncActive ? Visibility.Collapsed : Visibility.Visible;
        EnderSpark1.Visibility = syncActive ? Visibility.Visible : Visibility.Collapsed;
        EnderSpark2.Visibility = syncActive ? Visibility.Visible : Visibility.Collapsed;
        EnderLidTop.Fill = MakeBrush(syncActive ? "#2B6166" : "#1E464A");
        EnderLidBody.Fill = MakeBrush(syncActive ? "#193C40" : "#142F32");
        EnderLidAccent1.Fill = MakeBrush(syncActive ? "#2DD4BF" : "#1F5E5B");
        EnderLidAccent2.Fill = MakeBrush(syncActive ? "#34D399" : "#1A4E4C");
        EnderLowerBody.Fill = MakeBrush(syncActive ? "#153336" : "#102528");
        EnderEye1.Fill = MakeBrush(syncActive ? "#34D399" : "#216E67");
        EnderEye2.Fill = MakeBrush(syncActive ? "#2DD4BF" : "#1D5954");
        EnderEye3.Fill = MakeBrush(syncActive ? "#67E8F9" : "#174845");
        Canvas.SetTop(EnderLatch, syncActive ? 4 : 5);
        Canvas.SetTop(EnderLatchTop, syncActive ? 4 : 5);
        Canvas.SetTop(EnderLatchShadow, syncActive ? 7 : 8);
        EnderLatch.Fill = MakeBrush(syncActive ? "#E2E8F0" : "#94A3B8");
        EnderLatchTop.Fill = MakeBrush(syncActive ? "#FFFFFF" : "#CBD5E1");

        // 2. Command Block (brightens terracotta frame & bezel when active)
        var settingsActive = activeIndex == 1;
        CmdOutline.Fill = MakeBrush(settingsActive ? "#6E452B" : "#573621");
        CmdFace.Fill = MakeBrush(settingsActive ? "#CE936A" : "#B8805B");
        var bezelColor = MakeBrush(settingsActive ? "#94A3B8" : "#7B8798");
        CmdBezel1.Fill = bezelColor;
        CmdBezel2.Fill = bezelColor;
        CmdBezel3.Fill = bezelColor;

        // 3. Explorer Map (vibrant parchment, biome, river & red X when active)
        var logsActive = activeIndex == 2;
        MapBorder.Fill = MakeBrush(logsActive ? "#6E5535" : "#4E3E2A");
        MapPaper.Fill = MakeBrush(logsActive ? "#EFE1C2" : "#C8B897");
        MapFold.Fill = MakeBrush(logsActive ? "#DECBA4" : "#B3A17E");
        MapLand1.Fill = MakeBrush(logsActive ? "#22C55E" : "#58824B");
        MapLand2.Fill = MakeBrush(logsActive ? "#4ADE80" : "#4C7341");
        MapRiver1.Fill = MakeBrush(logsActive ? "#38BDF8" : "#457E9E");
        MapRiver2.Fill = MakeBrush(logsActive ? "#0EA5E9" : "#3C6E8A");
        MapRiver3.Fill = MakeBrush(logsActive ? "#38BDF8" : "#457E9E");
        var mapX = MakeBrush(logsActive ? "#EF4444" : "#A63A3A");
        MapX1.Fill = mapX;
        MapX2.Fill = mapX;
        MapX4.Fill = mapX;
        MapX5.Fill = mapX;
        MapX3.Fill = MakeBrush(logsActive ? "#F87171" : "#B54747");
        NavLogCountText.Foreground = MakeBrush(logsActive ? "#F3E2B8" : "#64748B");

        // 4. Minecraft Book (closed leather -> open two-page spread with emerald ribbon)
        var helpActive = activeIndex == 3;
        BookClosedIcon.Visibility = helpActive ? Visibility.Collapsed : Visibility.Visible;
        BookOpenIcon.Visibility = helpActive ? Visibility.Visible : Visibility.Collapsed;

        // 5. Iron Compass (smoothly rotates magnetic needle toward north when active)
        var contactActive = activeIndex == 4;
        var needleAnim = new DoubleAnimation(contactActive ? 12.0 : 36.0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        CompassNeedleRotate.BeginAnimation(RotateTransform.AngleProperty, needleAnim);
        CompassBezel.Fill = MakeBrush(contactActive ? "#94A3B8" : "#74849B");
        CompassBezel.Stroke = MakeBrush(contactActive ? "#E2E8F0" : "#475569");
        CompassNorthTip.Fill = MakeBrush(contactActive ? "#F87171" : "#EF4444");
        CompassSouthTip.Fill = MakeBrush(contactActive ? "#CBD5E1" : "#94A3B8");
    }

    private void ApplyCardBorderTheme(int index)
    {
        var borderHex = index switch
        {
            0 => "#20454C",
            1 => "#4B3629",
            2 => "#49422D",
            3 => "#523826",
            _ => "#4F2D36"
        };
        var cardBorder = MakeBrush(borderHex);

        Tile1Border.BorderBrush = cardBorder;
        Tile2Border.BorderBrush = cardBorder;
        WorldSelectorCard.BorderBrush = cardBorder;
        WorldActionsCard.BorderBrush = cardBorder;
        SettingsLangCard.BorderBrush = cardBorder;
        SettingsCloudCard.BorderBrush = cardBorder;
        SettingsWorldCard.BorderBrush = cardBorder;
        LogToolbarBorder.BorderBrush = cardBorder;
        LogConsoleBorder.BorderBrush = cardBorder;
        HelpCard1.BorderBrush = cardBorder;
        HelpCard2.BorderBrush = cardBorder;
        HelpCard3.BorderBrush = cardBorder;
        ContactCard.BorderBrush = cardBorder;
    }

    private void UpdateOperationPhase(OperationPhaseUpdate update)
    {
        if (!_isBusy) return;
        OperationPhaseText.Text = _loc.Get(update.PhaseKey);
        if (update.TotalSteps > 0)
        {
            OperationStepText.Text = _loc.Format("PhaseStepFormat", update.CurrentStep, update.TotalSteps);
            var ratio = Math.Clamp((double)update.CurrentStep / update.TotalSteps, 0.08, 1.0);
            var trackWidth = ShimmerTrack.ActualWidth > 4 ? ShimmerTrack.ActualWidth - 2 : 520.0;
            var anim = new DoubleAnimation(trackWidth * ratio, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            PhaseFillBar.BeginAnimation(WidthProperty, anim);
        }
        else
        {
            OperationStepText.Text = string.Empty;
            PhaseFillBar.BeginAnimation(WidthProperty, null);
            PhaseFillBar.Width = 0;
        }
    }

    private void StartShimmerAnimation()
    {
        if (_shimmerRunning) return;
        _shimmerRunning = true;
        var travel = Math.Max(420.0, ShimmerTrack.ActualWidth > 0 ? ShimmerTrack.ActualWidth + 20 : 540.0);
        var anim = new DoubleAnimation
        {
            From = -120,
            To = travel,
            Duration = TimeSpan.FromSeconds(1.35),
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        ShimmerTranslate.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private void StopShimmerAnimation()
    {
        if (!_shimmerRunning) return;
        _shimmerRunning = false;
        ShimmerTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        ShimmerTranslate.X = -120;
    }

    private void OnNavSyncClick(object sender, RoutedEventArgs e) => ShowPage(0);
    private void OnNavSettingsClick(object sender, RoutedEventArgs e) => ShowPage(1);
    private void OnNavLogClick(object sender, RoutedEventArgs e) => ShowPage(2);
    private void OnNavHelpClick(object sender, RoutedEventArgs e) => ShowPage(3);
    private void OnNavContactClick(object sender, RoutedEventArgs e) => ShowPage(4);
    private void OnViewLogClick(object sender, RoutedEventArgs e) => ShowPage(2);

    private void OnCloudStatusPillClick(object sender, RoutedEventArgs e)
    {
        if (!_isCloudConnected)
        {
            OpenSetupWizard();
        }
        else
        {
            ShowPage(1);
        }
    }

    private void OnOpenSetupWizardClick(object sender, RoutedEventArgs e) => OpenSetupWizard();

    private void OpenSetupWizard()
    {
        var wizard = new SetupWizardWindow(
            _settings,
            _discoveredWorlds,
            _cloudProvider,
            _worldDiscovery,
            _isCloudConnected,
            _loc)
        {
            Owner = this
        };

        if (wizard.ShowDialog() == true)
        {
            _isInitializing = true;
            try
            {
                _settings.RemoteName = wizard.ResultRemoteName;
                RemoteNameBox.Text = wizard.ResultRemoteName;
                _cloudProvider.SetRemoteName(_settings.RemoteName);
                _isCloudConnected = wizard.ResultIsConnected;

                if (!string.IsNullOrWhiteSpace(wizard.ResultWorldPath))
                {
                    _settings.SelectedWorldPath = wizard.ResultWorldPath;
                }
                if (!string.IsNullOrWhiteSpace(wizard.ResultCloudWorldName))
                {
                    _settings.CloudWorldName = wizard.ResultCloudWorldName;
                    CloudWorldNameBox.Text = wizard.ResultCloudWorldName;
                    if (!string.IsNullOrWhiteSpace(_settings.SelectedWorldPath))
                    {
                        _settings.WorldCloudMappings ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        _settings.WorldCloudMappings[WorldNameHelper.NormalizeWorldPath(_settings.SelectedWorldPath)] = _settings.CloudWorldName;
                    }
                }
                _settingsService.Save(_settings);
            }
            finally
            {
                _isInitializing = false;
            }

            DetectWorlds();
            UpdateCloudBadge();
            UpdateSummaryTiles();
            RefreshLocalBackupCount();
            AppendLog($"[Wizard] Setup completed -> {_settings.RemoteName}:MinecraftSync/{_settings.CloudWorldName}");
            _ = CheckForRemoteUpdatesAsync();
        }
    }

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

    private void UpdateWorldsCountLabel()
    {
        WorldsCountText.Text = _loc.Format("WorldsDetected", WorldsComboBox.Items.Count);
    }

    private void RefreshLocalBackupCount()
    {
        var count = _syncService.ListLocalBackups(_settings).Count;
        RestoreBackupButtonText.Text = $"{_loc.Get("BtnRestoreBackup")} ({count})";
        RestoreBackupButton.IsEnabled = !_isBusy && count > 0;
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
                    WorldPathBox.Text = worlds[matchingIndex].FolderPath;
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
                WorldPathBox.Text = _settings.SelectedWorldPath;
                SyncCloudWorldNameForSelectedWorld(_settings.SelectedWorldPath, label);
                _settingsService.Save(_settings);
                return;
            }

            if (worlds.Count > 0)
            {
                WorldsComboBox.SelectedIndex = 0;
                _settings.SelectedWorldPath = worlds[0].FolderPath;
                WorldPathBox.Text = worlds[0].FolderPath;
                SyncCloudWorldNameForSelectedWorld(worlds[0].FolderPath, worlds[0].DisplayName);
                _settingsService.Save(_settings);
                AppendLog($"[Discovery] Found {worlds.Count} world(s). Selected: {worlds[0].DisplayName} (cloud: {_settings.CloudWorldName})");
            }
            else
            {
                WorldPathBox.Text = _loc.Get("ActiveWorldNone");
                AppendLog("[Discovery] No Bedrock worlds found in default AppData paths.");
            }
        }
        finally
        {
            _isInitializing = false;
            UpdateSummaryTiles();
            UpdateWorldsCountLabel();
            RefreshLocalBackupCount();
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

        if (_isCloudConnected)
        {
            if (!_settings.HasCompletedInitialSetup)
            {
                _settings.HasCompletedInitialSetup = true;
                _settingsService.Save(_settings);
            }
            await CheckForRemoteUpdatesAsync();
        }
        else
        {
            _latestOtherDeviceSnapshot = null;
            UpdateImportNewBadgeUi();

            if (!_initialSetupHandled && (_shouldPromptInitialSetup || !_settings.HasCompletedInitialSetup))
            {
                _initialSetupHandled = true;
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (!IsLoaded) return;
                    OpenSetupWizard();
                    _settings.HasCompletedInitialSetup = true;
                    _settingsService.Save(_settings);
                }, DispatcherPriority.ApplicationIdle);
            }
        }
    }

    private async Task CheckForRemoteUpdatesAsync()
    {
        _cloudCheckCts?.Cancel();
        _cloudCheckCts?.Dispose();
        _cloudCheckCts = null;

        if (!_isCloudConnected || string.IsNullOrWhiteSpace(_settings.CloudWorldName))
        {
            _latestOtherDeviceSnapshot = null;
            UpdateImportNewBadgeUi();
            return;
        }

        var cts = new CancellationTokenSource();
        _cloudCheckCts = cts;
        var token = cts.Token;

        try
        {
            var snapshots = await _syncService.ListRemoteSnapshotsAsync(_settings, _cloudProvider, token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            _latestOtherDeviceSnapshot = snapshots.FirstOrDefault(s => !s.IsCurrentDevice);
            UpdateImportNewBadgeUi();
        }
        catch
        {
            if (!token.IsCancellationRequested)
            {
                _latestOtherDeviceSnapshot = null;
                UpdateImportNewBadgeUi();
            }
        }
    }

    private void UpdateImportNewBadgeUi()
    {
        Dispatcher.Invoke(() =>
        {
            if (_latestOtherDeviceSnapshot is not null && _isCloudConnected)
            {
                var device = !string.IsNullOrWhiteSpace(_latestOtherDeviceSnapshot.DeviceName)
                    ? _latestOtherDeviceSnapshot.DeviceName
                    : _latestOtherDeviceSnapshot.Platform;
                var created = DateTimeOffset.TryParse(_latestOtherDeviceSnapshot.CreatedAt, out var dt)
                    ? dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                    : _latestOtherDeviceSnapshot.CreatedAt;

                ImportNewBadge.Visibility = Visibility.Visible;
                ImportButton.ToolTip = _loc.Format("BadgeNewTooltip", device, created);

                var pulse = new DoubleAnimation(0.45, 1.0, TimeSpan.FromSeconds(1.2))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };
                ImportNewDot.BeginAnimation(OpacityProperty, pulse);
            }
            else
            {
                ImportNewDot.BeginAnimation(OpacityProperty, null);
                ImportNewBadge.Visibility = Visibility.Collapsed;
                ImportButton.ToolTip = null;
            }
        });
    }

    private void UpdateCloudBadge()
    {
        CloudStatusButton.ApplyTemplate();
        var pillBorder = CloudStatusButton.Template.FindName("CloudStatusPillBorder", CloudStatusButton) as Border;
        var dot = CloudStatusButton.Template.FindName("CloudStatusDot", CloudStatusButton) as System.Windows.Shapes.Ellipse;
        var text = CloudStatusButton.Template.FindName("CloudBadgeText", CloudStatusButton) as TextBlock;
        if (text is null || dot is null || pillBorder is null)
        {
            return;
        }

        var hasRclone = RcloneCloudStorageProvider.ResolveRcloneExecutable() is not null;
        InstallRcloneButton.Visibility = hasRclone ? Visibility.Collapsed : Visibility.Visible;

        if (_isCloudConnected)
        {
            pillBorder.Background = MakeBrush("#0F241E");
            pillBorder.BorderBrush = MakeBrush("#1B4D3E");
            dot.Fill = MakeBrush("#10B981");
            text.Text = $"{_loc.Get("StatusConnected")} ({_settings.RemoteName}:)";
            text.Foreground = MakeBrush("#6EE7B7");
        }
        else
        {
            pillBorder.Background = MakeBrush("#261D10");
            pillBorder.BorderBrush = MakeBrush("#593F16");
            dot.Fill = MakeBrush("#F59E0B");
            text.Text = hasRclone ? _loc.Get("StatusNotConnected") : _loc.Get("StatusRcloneMissing");
            text.Foreground = MakeBrush("#FCD34D");
        }
    }

    private async void OnInstallRcloneClick(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync("Install rclone", async ct =>
        {
            _phaseProgress.Report(new OperationPhaseUpdate(1, 1, "PhaseInstallingRclone"));
            AppendLog("[Cloud] Downloading and installing rclone.exe from downloads.rclone.org...");
            var installedPath = await RcloneCloudStorageProvider.InstallRcloneAsync(ct);
            AppendLog($"[Cloud] Installed rclone.exe at: {installedPath}");
            Dispatcher.Invoke(UpdateCloudBadge);
        });
    }

    private async void OnConnectCloudClick(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync("Connect OneDrive", async ct =>
        {
            _phaseProgress.Report(new OperationPhaseUpdate(1, 1, "PhaseConnectingCloud"));
            _cloudProvider.SetRemoteName(_settings.RemoteName);
            AppendLog($"[Cloud] Starting OneDrive authorization for '{_settings.RemoteName}:'...");
            _isCloudConnected = await _cloudProvider.ConnectAsync(ct);
            UpdateCloudBadge();
            AppendLog(_isCloudConnected
                ? "[Cloud] OneDrive connected and verified."
                : "[Cloud] Authorization completed, but connection check failed.");
            if (_isCloudConnected)
            {
                _ = CheckForRemoteUpdatesAsync();
            }
        });
    }

    private async void OnCheckCloudClick(object sender, RoutedEventArgs e)
        => await RunOperationAsync("Check Connection", async _ =>
        {
            _phaseProgress.Report(new OperationPhaseUpdate(1, 1, "PhaseCheckingCloud"));
            await RefreshCloudStatusAsync();
        });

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
            _ = CheckForRemoteUpdatesAsync();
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
            RefreshLocalBackupCount();
            AppendLog($"[Settings] Backups root updated: {dialog.FolderName}");
        }
    }

    private async void OnCopyDeviceIdClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_settings.DeviceId))
        {
            Clipboard.SetText(_settings.DeviceId);
            CopyDeviceIdButtonText.Text = _loc.Get("BtnCopied");
            await Task.Delay(1500);
            CopyDeviceIdButtonText.Text = _loc.Get("BtnCopyId");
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
            // Load via MemoryStream so WPF never locks world_icon.jpeg on disk during Import/Restore.
            var bytes = File.ReadAllBytes(iconPath);
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 180;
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
            WorldPathBox.Text = item.FolderPath;
            SyncCloudWorldNameForSelectedWorld(item.FolderPath, item.DisplayName);
            _settingsService.Save(_settings);
            UpdateSummaryTiles();
            RefreshLocalBackupCount();
            _latestOtherDeviceSnapshot = null;
            UpdateImportNewBadgeUi();
            _ = CheckForRemoteUpdatesAsync();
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
        RefreshLocalBackupCount();
    }

    private void UpdateSummaryTiles()
    {
        var remote = string.IsNullOrWhiteSpace(_settings.RemoteName) ? "onedrive" : _settings.RemoteName;
        var cloudWorld = string.IsNullOrWhiteSpace(_settings.CloudWorldName) ? "(unset)" : _settings.CloudWorldName;
        SummaryRemoteText.Text = $"{remote}:MinecraftSync/{cloudWorld}";

        SummaryWorldText.Text = string.IsNullOrWhiteSpace(_settings.SelectedWorldPath)
            ? _loc.Get("ActiveWorldNone")
            : WorldDiscoveryService.GetWorldDisplayName(_settings.SelectedWorldPath);
    }

    private void OnLogLevelFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string level)
        {
            _activeLogFilter = level;
            var normal = (Style)FindResource("FilterPillButtonStyle");
            var active = (Style)FindResource("FilterPillActiveButtonStyle");
            LogFilterAllBtn.Style = level == "all" ? active : normal;
            LogFilterOkBtn.Style = level == "success" ? active : normal;
            LogFilterWarnBtn.Style = level == "warning" ? active : normal;
            LogFilterErrBtn.Style = level == "error" ? active : normal;
            LogFilterInfoBtn.Style = level == "info" ? active : normal;
            ApplyLogFilter();
        }
    }

    private void OnLogFilterChanged(object sender, TextChangedEventArgs e)
    {
        var hasText = !string.IsNullOrEmpty(LogSearchBox.Text);
        LogSearchPlaceholderText.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        LogSearchClearButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        ApplyLogFilter();
    }

    private void OnClearLogSearchClick(object sender, RoutedEventArgs e) => LogSearchBox.Text = string.Empty;

    private void ApplyLogFilter()
    {
        var query = LogSearchBox.Text?.Trim() ?? string.Empty;
        _filteredLogEntries.Clear();

        foreach (var entry in _allLogEntries)
        {
            if (_activeLogFilter != "all" && !string.Equals(entry.Level, _activeLogFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (!string.IsNullOrEmpty(query) &&
                !entry.Message.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !entry.SourceTag.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !entry.Timestamp.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            _filteredLogEntries.Add(entry);
        }

        NavLogCountText.Text = _allLogEntries.Count.ToString();
        LogCountSummaryText.Text = _loc.Format("LogShowingCount", _filteredLogEntries.Count, _allLogEntries.Count);
        LogEmptyFilterText.Visibility = (_allLogEntries.Count > 0 && _filteredLogEntries.Count == 0)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnClearLogClick(object sender, RoutedEventArgs e)
    {
        _allLogEntries.Clear();
        ApplyLogFilter();
    }

    private void OnCopyLogClick(object sender, RoutedEventArgs e)
    {
        var text = string.Join(Environment.NewLine, _filteredLogEntries.Select(entry => $"{entry.Timestamp} {entry.LevelTag.Trim()} {entry.SourceTag} {entry.Message}"));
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
    {
        await RunOperationAsync("Backup", async ct =>
        {
            await _syncService.BackupAsync(_settings, _logProgress, ct, _phaseProgress);
            Dispatcher.Invoke(RefreshLocalBackupCount);
        });
    }

    private async void OnRestoreBackupClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy || string.IsNullOrWhiteSpace(_settings.SelectedWorldPath))
        {
            return;
        }

        var backups = _syncService.ListLocalBackups(_settings);
        var worldName = WorldDiscoveryService.GetWorldDisplayName(_settings.SelectedWorldPath);
        var modal = new RestoreBackupWindow(worldName, backups, _loc) { Owner = this };
        if (modal.ShowDialog() != true || modal.SelectedBackup is null)
        {
            return;
        }

        var confirm = MessageBox.Show(
            this,
            _loc.Format("ConfirmRestoreBody", worldName, modal.SelectedBackup.Name),
            _loc.Get("RestoreTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var backupPath = modal.SelectedBackup.FolderPath;
        await RunOperationAsync("Restore", async ct =>
        {
            await _syncService.RestoreLocalBackupAsync(_settings, backupPath, _logProgress, ct, _phaseProgress);
            Dispatcher.Invoke(RefreshLocalBackupCount);
        });
    }

    private async void OnPublishClick(object sender, RoutedEventArgs e)
    {
        await RunOperationAsync("Publish", async ct =>
        {
            if (_isCloudConnected && !string.IsNullOrWhiteSpace(_settings.CloudWorldName) && !_packageService.IsMinecraftRunning())
            {
                try
                {
                    _phaseProgress.Report(new OperationPhaseUpdate(0, 0, "PhaseCheckingCloud"));
                    var snapshots = await _syncService.ListRemoteSnapshotsAsync(_settings, _cloudProvider, ct);
                    var other = snapshots.FirstOrDefault(s => !s.IsCurrentDevice);
                    if (other is not null)
                    {
                        var localName = string.IsNullOrWhiteSpace(_settings.SelectedWorldPath)
                            ? _settings.CloudWorldName
                            : WorldDiscoveryService.GetWorldDisplayName(_settings.SelectedWorldPath);
                        var deviceName = string.IsNullOrWhiteSpace(_settings.DeviceName)
                            ? Environment.MachineName
                            : _settings.DeviceName;

                        var choice = Dispatcher.Invoke(() =>
                        {
                            var conflict = new PublishConflictWindow(deviceName, localName, other, _loc) { Owner = this };
                            conflict.ShowDialog();
                            return conflict.Choice;
                        });

                        if (choice == PublishConflictChoice.Cancel)
                        {
                            throw new OperationCanceledException("Publish cancelled due to existing cloud snapshot.");
                        }
                        if (choice == PublishConflictChoice.ImportFirst)
                        {
                            await ExecuteImportFlowAsync(ct);
                            return;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    AppendLog($"[Publish] Warning: could not check for remote conflicts ({ex.Message}). Continuing...");
                }
            }

            await _syncService.PublishAsync(_settings, _cloudProvider, _logProgress, ct, _phaseProgress);
            Dispatcher.Invoke(RefreshLocalBackupCount);
            _ = CheckForRemoteUpdatesAsync();
        });
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
        => await RunOperationAsync("Import", ExecuteImportFlowAsync);

    private async Task ExecuteImportFlowAsync(CancellationToken ct)
    {
        _phaseProgress.Report(new OperationPhaseUpdate(0, 0, "PhaseCheckingCloud"));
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

            await _syncService.ImportAsync(_settings, _cloudProvider, _logProgress, ct, chosen.McworldName, _phaseProgress);
            Dispatcher.Invoke(RefreshLocalBackupCount);
            _ = CheckForRemoteUpdatesAsync();
            return;
        }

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
                picked.McworldName,
                _phaseProgress);
            _settingsService.Save(_settings);
            Dispatcher.Invoke(() =>
            {
                DetectWorlds();
                RefreshLocalBackupCount();
            });
            _ = CheckForRemoteUpdatesAsync();
            return;
        }

        await _syncService.ImportAsync(_settings, _cloudProvider, _logProgress, ct, phaseProgress: _phaseProgress);
    }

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
                BannerSuccessBorder,
                BannerSuccessTitle,
                BannerSuccessIcon,
                "IconCheckCircle",
                _loc.Get("StatusSuccessTitle"),
                $"{name} — OK",
                null);
        }
        catch (OperationCanceledException)
        {
            AppendLog($"[Cancelled] {name} was cancelled by the user.");
            SetStatusBanner(
                BannerWarnBg,
                BannerWarnBorder,
                BannerWarnTitle,
                BannerWarnIcon,
                "IconAlertTriangle",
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
                BannerErrorBorder,
                BannerErrorTitle,
                BannerErrorIcon,
                "IconXCircle",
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
        InstallRcloneButton.IsEnabled = !busy;
        SetupWizardButton.IsEnabled = !busy;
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
        if (busy)
        {
            OperationPhaseText.Text = _loc.Get("PhasePreparing");
            OperationStepText.Text = string.Empty;
            PhaseFillBar.BeginAnimation(WidthProperty, null);
            PhaseFillBar.Width = 0;
            StartShimmerAnimation();
        }
        else
        {
            StopShimmerAnimation();
            PhaseFillBar.BeginAnimation(WidthProperty, null);
            PhaseFillBar.Width = 0;
            OperationStepText.Text = string.Empty;
        }
        RefreshLocalBackupCount();
    }

    private void SetStatusBanner(
        Brush background,
        Brush border,
        Brush titleBrush,
        Brush iconBrush,
        string iconKey,
        string title,
        string body,
        string? fix)
    {
        StatusBannerBorder.Background = background;
        StatusBannerBorder.BorderBrush = border;
        StatusBannerTitleText.Foreground = titleBrush;
        StatusBannerIcon.Stroke = iconBrush;
        StatusBannerIcon.Data = (Geometry)FindResource(iconKey);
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
        var stamp = DateTime.Now.ToString("HH:mm:ss");
        var level = "info";
        var tag = "INFO";
        var fg = LogInfoBrush;
        var badgeFg = LogInfoBadge;

        if (message.Contains("[ERROR]", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("failed", StringComparison.OrdinalIgnoreCase))
        {
            level = "error";
            tag = "ERR ";
            fg = LogErrorBrush;
            badgeFg = LogErrorBadge;
        }
        else if (message.Contains("Warning", StringComparison.OrdinalIgnoreCase) ||
                 message.Contains("[Cancelled]", StringComparison.OrdinalIgnoreCase) ||
                 message.Contains("[Cancel]", StringComparison.OrdinalIgnoreCase))
        {
            level = "warning";
            tag = "WARN";
            fg = LogWarnBrush;
            badgeFg = LogWarnBadge;
        }
        else if (message.Contains("Completed", StringComparison.OrdinalIgnoreCase) ||
                 message.Contains("connected and verified", StringComparison.OrdinalIgnoreCase) ||
                 message.Contains("Connected via", StringComparison.OrdinalIgnoreCase))
        {
            level = "success";
            tag = "OK  ";
            fg = LogSuccessBrush;
            badgeFg = LogSuccessBadge;
        }

        var sourceTag = "[WMSync]";
        var body = message;
        var match = LeadingSourceRegex.Match(message);
        if (match.Success)
        {
            sourceTag = $"[{match.Groups[1].Value}]";
            body = match.Groups[2].Value;
        }

        _allLogEntries.Add(new LogEntry(stamp, level, tag, sourceTag, body, fg, badgeFg));
        ApplyLogFilter();
        LogScrollViewer.ScrollToEnd();
    }
}
