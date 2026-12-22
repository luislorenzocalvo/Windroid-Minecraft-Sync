using System.Windows;
using System.Windows.Media;
using WMSync.Windows.Helpers;
using WMSync.Windows.Models;
using WMSync.Windows.Services;

namespace WMSync.Windows;

public sealed record SnapshotPickerItem(
    RemoteSnapshotInfo Info,
    string DeviceLabel,
    string PlatformBadge,
    Brush BadgeBackground,
    Brush BadgeBorder,
    Brush BadgeForeground,
    string MetaLabel);

public partial class SnapshotPickerWindow : Window
{
    private static readonly Brush AndroidBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0E2B22"));
    private static readonly Brush AndroidBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E634D"));
    private static readonly Brush AndroidFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6EE7B7"));
    private static readonly Brush WindowsBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#102840"));
    private static readonly Brush WindowsBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E568A"));
    private static readonly Brush WindowsFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7DD3FC"));

    public RemoteSnapshotInfo? SelectedSnapshot { get; private set; }

    public SnapshotPickerWindow(IReadOnlyList<RemoteSnapshotInfo> snapshots, LocalizationService loc)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DarkTitleBarHelper.EnableDarkTitleBar(this);

        Title = loc.Get("PickerTitle");
        PickerTitleText.Text = loc.Get("PickerTitle");
        PickerSubtitleText.Text = loc.Get("PickerSubtitle");
        PickerFooterNoteText.Text = loc.Get("PickerFooterNote");
        CancelButton.Content = loc.Get("BtnCancel");
        ImportSelectedButton.Content = loc.Get("BtnImportSelected");

        var items = snapshots.Select(s =>
        {
            var isAndroid = string.Equals(s.Platform, "android", StringComparison.OrdinalIgnoreCase);
            var shortId = string.IsNullOrWhiteSpace(s.DeviceId)
                ? "legacy"
                : s.DeviceId.Length > 6 ? s.DeviceId[..6] : s.DeviceId;
            var name = !string.IsNullOrWhiteSpace(s.DeviceName) ? s.DeviceName : s.Platform;
            var sizeMb = s.SizeBytes / (1024.0 * 1024.0);
            var createdText = DateTimeOffset.TryParse(s.CreatedAt, out var dt)
                ? dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
                : s.CreatedAt;

            var worldPrefix = !string.IsNullOrWhiteSpace(s.CloudWorldName)
                ? $"[{s.CloudWorldName}]  "
                : string.Empty;

            return new SnapshotPickerItem(
                Info: s,
                DeviceLabel: $"{worldPrefix}{name}  ({shortId})",
                PlatformBadge: s.Platform.ToUpperInvariant(),
                BadgeBackground: isAndroid ? AndroidBg : WindowsBg,
                BadgeBorder: isAndroid ? AndroidBorder : WindowsBorder,
                BadgeForeground: isAndroid ? AndroidFg : WindowsFg,
                MetaLabel: $"{createdText}  •  {sizeMb:F2} MB");
        }).ToList();

        SnapshotsListBox.ItemsSource = items;
        if (items.Count > 0)
        {
            SnapshotsListBox.SelectedIndex = 0;
        }
    }

    private void OnImportSelectedClick(object sender, RoutedEventArgs e)
    {
        if (SnapshotsListBox.SelectedItem is SnapshotPickerItem item)
        {
            SelectedSnapshot = item.Info;
            DialogResult = true;
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        SelectedSnapshot = null;
        DialogResult = false;
    }
}
