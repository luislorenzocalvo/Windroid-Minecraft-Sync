using System.Windows;
using System.Windows.Media;
using WMSync.Windows.Helpers;
using WMSync.Windows.Models;
using WMSync.Windows.Services;

namespace WMSync.Windows;

public sealed record LocalBackupListItem(
    LocalBackupInfo Info,
    string DisplayName,
    string SectionLabel,
    Brush SectionBrush,
    string TimestampLabel,
    string RecoveryTag,
    Visibility RecoveryBadgeVisibility);

public partial class RestoreBackupWindow : Window
{
    private static readonly Brush RecoveryBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6EE7B7"));
    private static readonly Brush TimestampedBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));

    public LocalBackupInfo? SelectedBackup { get; private set; }

    public RestoreBackupWindow(
        string worldDisplayName,
        IReadOnlyList<LocalBackupInfo> backups,
        LocalizationService loc)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DarkTitleBarHelper.EnableDarkTitleBar(this);

        Title = loc.Get("RestoreTitle");
        RestoreTitleText.Text = loc.Get("RestoreTitle");
        RestoreSubtitleText.Text = loc.Format("RestoreSubtitle", worldDisplayName);
        EmptyStateText.Text = loc.Get("RestoreEmpty");
        SafetyNoteText.Text = loc.Get("RestoreSafetyNote");
        CancelButton.Content = loc.Get("BtnCancel");
        RestoreSelectedButton.Content = loc.Get("BtnRestoreSelected");

        var recoverySection = loc.Get("RestoreSectionRecovery");
        var timestampedSection = loc.Get("RestoreSectionTimestamped");
        var instantTag = loc.Get("RestoreInstantTag");

        var items = backups.Select(b => new LocalBackupListItem(
            Info: b,
            DisplayName: b.Name,
            SectionLabel: b.IsImportRecovery ? recoverySection : timestampedSection,
            SectionBrush: b.IsImportRecovery ? RecoveryBrush : TimestampedBrush,
            TimestampLabel: b.ModifiedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
            RecoveryTag: instantTag,
            RecoveryBadgeVisibility: b.IsImportRecovery ? Visibility.Visible : Visibility.Collapsed)).ToList();

        if (items.Count == 0)
        {
            EmptyStateText.Visibility = Visibility.Visible;
            BackupsListBox.Visibility = Visibility.Collapsed;
            RestoreSelectedButton.IsEnabled = false;
        }
        else
        {
            BackupsListBox.ItemsSource = items;
            BackupsListBox.SelectedIndex = 0;
        }
    }

    private void OnRestoreSelectedClick(object sender, RoutedEventArgs e)
    {
        if (BackupsListBox.SelectedItem is LocalBackupListItem item)
        {
            SelectedBackup = item.Info;
            DialogResult = true;
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        SelectedBackup = null;
        DialogResult = false;
    }
}
