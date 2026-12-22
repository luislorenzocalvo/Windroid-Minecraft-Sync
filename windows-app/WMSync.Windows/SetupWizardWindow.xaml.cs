using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WMSync.Windows.Helpers;
using WMSync.Windows.Models;
using WMSync.Windows.Services;

namespace WMSync.Windows;

public partial class SetupWizardWindow : Window
{
    private readonly AppSettings _settings;
    private readonly RcloneCloudStorageProvider _cloudProvider;
    private readonly WorldDiscoveryService _worldDiscovery;
    private readonly LocalizationService _loc;
    private List<DiscoveredWorld> _worlds;
    private int _step = 1;
    private bool _isAuthed;
    private bool _isConnecting;
    private bool _isUpdating;

    private static readonly Brush GreenBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34D399"));
    private static readonly Brush AmberBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F59E0B"));
    private static readonly Brush ActivePillBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#17283D"));
    private static readonly Brush ActivePillBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0EA5E9"));
    private static readonly Brush DonePillBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F241E"));
    private static readonly Brush DonePillBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1D5947"));
    private static readonly Brush IdlePillBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#141A24"));
    private static readonly Brush IdlePillBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#212B3B"));

    public string ResultRemoteName { get; private set; }
    public string? ResultWorldPath { get; private set; }
    public string ResultCloudWorldName { get; private set; }
    public bool ResultIsConnected => _isAuthed;

    public SetupWizardWindow(
        AppSettings settings,
        IReadOnlyList<DiscoveredWorld> worlds,
        RcloneCloudStorageProvider cloudProvider,
        WorldDiscoveryService worldDiscovery,
        bool isInitiallyConnected,
        LocalizationService loc)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DarkTitleBarHelper.EnableDarkTitleBar(this);

        _settings = settings;
        _worlds = worlds.ToList();
        _cloudProvider = cloudProvider;
        _worldDiscovery = worldDiscovery;
        _loc = loc;
        _isAuthed = isInitiallyConnected;

        ResultRemoteName = settings.RemoteName;
        ResultWorldPath = settings.SelectedWorldPath;
        ResultCloudWorldName = settings.CloudWorldName;

        Title = loc.Get("WizardTitle");
        WizardTitleText.Text = loc.Get("WizardTitle");
        WizardSubtitleText.Text = loc.Get("WizardSubtitle");
        Step1LabelText.Text = loc.Get("WizardStep1");
        Step2LabelText.Text = loc.Get("WizardStep2");
        Step3LabelText.Text = loc.Get("WizardStep3");
        Step1DescText.Text = loc.Get("WizardStep1Desc");
        RecheckButton.Content = loc.Get("WizardRecheck");
        InstallRcloneButton.Content = loc.Get("BtnInstallRclone");
        Step2DescText.Text = loc.Get("WizardStep2Desc");
        RemoteLabelText.Text = loc.Get("RemoteLabel");
        ConnectButton.Content = loc.Get("BtnConnectOneDrive");
        Step3DescText.Text = loc.Get("WizardStep3Desc");
        SelectWorldLabelText.Text = loc.Get("WorldQuickSelectTitle");
        CloudFolderLabelText.Text = loc.Get("CloudWorldNameLabel");
        TargetPreviewLabelText.Text = loc.Get("WizardTargetPreview");
        CancelButton.Content = loc.Get("BtnCancel");
        BackButton.Content = loc.Get("BtnBack");
        NextButton.Content = loc.Get("BtnNext");
        FinishButton.Content = loc.Get("BtnFinish");

        _isUpdating = true;
        RemoteNameBox.Text = settings.RemoteName;
        CloudWorldNameBox.Text = settings.CloudWorldName;
        PopulateWorldsCombo();
        _isUpdating = false;

        RunEnvironmentCheck();
        UpdateAuthUi();
        UpdateTargetPreview();
        UpdateStepUi();
    }

    private void RunEnvironmentCheck()
    {
        var rclonePath = RcloneCloudStorageProvider.ResolveRcloneExecutable();
        if (rclonePath is not null)
        {
            RcloneStatusDot.Fill = GreenBrush;
            RcloneStatusDetailText.Text = _loc.Get("WizardRcloneFound");
            InstallRcloneButton.Visibility = Visibility.Collapsed;
            RcloneInstallErrorText.Visibility = Visibility.Collapsed;
        }
        else
        {
            RcloneStatusDot.Fill = AmberBrush;
            RcloneStatusDetailText.Text = _loc.Get("WizardRcloneMissing");
            InstallRcloneButton.Visibility = Visibility.Visible;
        }

        if (_worlds.Count > 0)
        {
            WorldsStatusDot.Fill = GreenBrush;
            WorldsStatusDetailText.Text = _loc.Format("WizardWorldsFound", _worlds.Count);
        }
        else
        {
            WorldsStatusDot.Fill = AmberBrush;
            WorldsStatusDetailText.Text = _loc.Get("WizardWorldsNone");
        }
    }

    private void PopulateWorldsCombo()
    {
        WorldsComboBox.Items.Clear();
        foreach (var w in _worlds)
        {
            WorldsComboBox.Items.Add(new ComboBoxItem
            {
                Content = w.DisplayName,
                Tag = w.FolderPath
            });
        }

        if (_worlds.Count > 0)
        {
            var idx = _worlds.FindIndex(w =>
                string.Equals(w.FolderPath, _settings.SelectedWorldPath, StringComparison.OrdinalIgnoreCase));
            WorldsComboBox.SelectedIndex = idx >= 0 ? idx : 0;
        }
    }

    private void UpdateAuthUi()
    {
        AuthStatusDot.Fill = _isAuthed ? GreenBrush : AmberBrush;
        AuthStatusText.Text = _isAuthed
            ? _loc.Get("WizardConnected")
            : _loc.Get("WizardNotConnected");
        UpdateButtons();
    }

    private void UpdateTargetPreview()
    {
        var remote = string.IsNullOrWhiteSpace(RemoteNameBox.Text) ? "onedrive" : RemoteNameBox.Text.Trim().TrimEnd(':');
        var folder = string.IsNullOrWhiteSpace(CloudWorldNameBox.Text) ? "MyWorld" : CloudWorldNameBox.Text.Trim();
        TargetPreviewValueText.Text = $"{remote}:MinecraftSync/{folder}/snapshots/";
    }

    private void UpdateStepUi()
    {
        Step1Panel.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step2Panel.Visibility = _step == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step3Panel.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;

        ApplyPill(Step1Pill, Step1Badge, Step1NumText, Step1LabelText, 1);
        ApplyPill(Step2Pill, Step2Badge, Step2NumText, Step2LabelText, 2);
        ApplyPill(Step3Pill, Step3Badge, Step3NumText, Step3LabelText, 3);

        BackButton.Visibility = _step > 1 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Visibility = _step < 3 ? Visibility.Visible : Visibility.Collapsed;
        FinishButton.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;

        UpdateButtons();
    }

    private void ApplyPill(Border pill, Border badge, TextBlock numText, TextBlock labelText, int index)
    {
        if (_step == index)
        {
            pill.Background = ActivePillBg;
            pill.BorderBrush = ActivePillBorder;
            badge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0284C7"));
            numText.Text = index.ToString();
            numText.Foreground = Brushes.White;
            labelText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F0F9FF"));
        }
        else if (_step > index)
        {
            pill.Background = DonePillBg;
            pill.BorderBrush = DonePillBorder;
            badge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#059669"));
            numText.Text = "✓";
            numText.Foreground = Brushes.White;
            labelText.Foreground = GreenBrush;
        }
        else
        {
            pill.Background = IdlePillBg;
            pill.BorderBrush = IdlePillBorder;
            badge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E2736"));
            numText.Text = index.ToString();
            numText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
            labelText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#64748B"));
        }
    }

    private void UpdateButtons()
    {
        if (_step == 2)
        {
            NextButton.IsEnabled = !_isConnecting && _isAuthed && !string.IsNullOrWhiteSpace(RemoteNameBox.Text);
        }
        else if (_step == 3)
        {
            FinishButton.IsEnabled = !string.IsNullOrWhiteSpace(RemoteNameBox.Text) &&
                                     !string.IsNullOrWhiteSpace(CloudWorldNameBox.Text);
        }
        else
        {
            NextButton.IsEnabled = true;
        }
    }

    private async void OnInstallRcloneClick(object sender, RoutedEventArgs e)
    {
        InstallRcloneButton.IsEnabled = false;
        InstallRcloneButton.Content = _loc.Get("StatusInstallingRclone");
        RecheckButton.IsEnabled = false;
        NextButton.IsEnabled = false;
        RcloneInstallProgressBar.Visibility = Visibility.Visible;
        RcloneInstallErrorText.Visibility = Visibility.Collapsed;

        try
        {
            await RcloneCloudStorageProvider.InstallRcloneAsync();
            RunEnvironmentCheck();
        }
        catch (Exception ex)
        {
            var friendly = ErrorHelper.Classify(ex, _loc);
            RcloneInstallErrorText.Text = $"{friendly.Summary} ({ex.Message})";
            RcloneInstallErrorText.Visibility = Visibility.Visible;
            InstallRcloneButton.Content = _loc.Get("BtnInstallRclone");
            InstallRcloneButton.IsEnabled = true;
        }
        finally
        {
            RecheckButton.IsEnabled = true;
            NextButton.IsEnabled = true;
            RcloneInstallProgressBar.Visibility = Visibility.Collapsed;
            UpdateButtons();
        }
    }

    private void OnRecheckClick(object sender, RoutedEventArgs e)
    {
        _worlds = _worldDiscovery.DiscoverWorlds().ToList();
        _isUpdating = true;
        PopulateWorldsCombo();
        _isUpdating = false;
        RunEnvironmentCheck();
    }

    private void OnRemoteChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdating) return;
        UpdateTargetPreview();
        UpdateButtons();
    }

    private async void OnConnectClick(object sender, RoutedEventArgs e)
    {
        if (_isConnecting) return;
        var remote = string.IsNullOrWhiteSpace(RemoteNameBox.Text) ? "onedrive" : RemoteNameBox.Text.Trim().TrimEnd(':');

        _isConnecting = true;
        ConnectButton.IsEnabled = false;
        BackButton.IsEnabled = false;
        NextButton.IsEnabled = false;
        AuthProgressBar.Visibility = Visibility.Visible;
        AuthErrorText.Visibility = Visibility.Collapsed;

        try
        {
            _cloudProvider.SetRemoteName(remote);
            _isAuthed = await _cloudProvider.ConnectAsync();
            if (!_isAuthed)
            {
                AuthErrorText.Text = _loc.Get("ErrCloudNotConnected");
                AuthErrorText.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            var friendly = ErrorHelper.Classify(ex, _loc);
            AuthErrorText.Text = $"{friendly.Summary} {friendly.Solution}";
            AuthErrorText.Visibility = Visibility.Visible;
            _isAuthed = false;
        }
        finally
        {
            _isConnecting = false;
            ConnectButton.IsEnabled = true;
            BackButton.IsEnabled = true;
            AuthProgressBar.Visibility = Visibility.Collapsed;
            UpdateAuthUi();
        }
    }

    private void OnWorldChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdating) return;
        if (WorldsComboBox.SelectedItem is ComboBoxItem item && item.Tag is string folderPath)
        {
            var displayName = WorldDiscoveryService.GetWorldDisplayName(folderPath);
            var resolved = WorldNameHelper.ResolveCloudWorldName(_settings, folderPath, displayName, _worlds);
            _isUpdating = true;
            CloudWorldNameBox.Text = resolved;
            _isUpdating = false;
            UpdateTargetPreview();
            UpdateButtons();
        }
    }

    private void OnCloudWorldNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdating) return;
        UpdateTargetPreview();
        UpdateButtons();
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (_step > 1)
        {
            _step--;
            UpdateStepUi();
        }
    }

    private void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (_step < 3)
        {
            _step++;
            UpdateStepUi();
        }
    }

    private void OnFinishClick(object sender, RoutedEventArgs e)
    {
        ResultRemoteName = string.IsNullOrWhiteSpace(RemoteNameBox.Text) ? "onedrive" : RemoteNameBox.Text.Trim().TrimEnd(':');
        ResultWorldPath = (WorldsComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? _settings.SelectedWorldPath;
        ResultCloudWorldName = CloudWorldNameBox.Text.Trim();
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
