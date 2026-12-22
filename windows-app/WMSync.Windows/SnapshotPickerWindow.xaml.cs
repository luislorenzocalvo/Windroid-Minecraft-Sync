using System.Windows;
using WMSync.Windows.Models;
using WMSync.Windows.Services;

namespace WMSync.Windows;

public sealed record SnapshotPickerItem(
    RemoteSnapshotInfo Info,
    string DeviceLabel,
    string PlatformBadge,
    string MetaLabel);

public partial class SnapshotPickerWindow : Window
{
    public RemoteSnapshotInfo? SelectedSnapshot { get; private set; }

    public SnapshotPickerWindow(IReadOnlyList<RemoteSnapshotInfo> snapshots, LocalizationService loc)
    {
        InitializeComponent();

        Title = loc.Get("PickerTitle");
        PickerTitleText.Text = loc.Get("PickerTitle");
        PickerSubtitleText.Text = loc.Get("PickerSubtitle");
        CancelButton.Content = loc.Get("BtnCancel");
        ImportSelectedButton.Content = loc.Get("BtnImportSelected");

        var items = snapshots.Select(s =>
        {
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
                DeviceLabel: $"{worldPrefix}{name}  (ID: {shortId})",
                PlatformBadge: s.Platform.ToUpperInvariant(),
                MetaLabel: $"{createdText}  •  {sizeMb:F2} MB  •  {s.McworldName}");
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
