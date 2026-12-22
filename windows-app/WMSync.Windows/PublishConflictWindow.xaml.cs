using System.Windows;
using WMSync.Windows.Helpers;
using WMSync.Windows.Models;
using WMSync.Windows.Services;

namespace WMSync.Windows;

public enum PublishConflictChoice
{
    Cancel,
    PublishAnyway,
    ImportFirst
}

public partial class PublishConflictWindow : Window
{
    public PublishConflictChoice Choice { get; private set; } = PublishConflictChoice.Cancel;

    public PublishConflictWindow(
        string localDeviceName,
        string worldDisplayName,
        RemoteSnapshotInfo remoteSnapshot,
        LocalizationService loc)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DarkTitleBarHelper.EnableDarkTitleBar(this);

        var remoteDevice = !string.IsNullOrWhiteSpace(remoteSnapshot.DeviceName)
            ? remoteSnapshot.DeviceName
            : remoteSnapshot.Platform;
        var createdText = DateTimeOffset.TryParse(remoteSnapshot.CreatedAt, out var dt)
            ? dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : remoteSnapshot.CreatedAt;
        var sizeMb = remoteSnapshot.SizeBytes / (1024.0 * 1024.0);

        Title = loc.Get("ConflictTitle");
        ConflictTitleText.Text = loc.Get("ConflictTitle");
        ConflictSubtitleText.Text = loc.Format("ConflictSubtitle", remoteDevice, worldDisplayName);
        YourDeviceLabelText.Text = loc.Get("ConflictYourDevice");
        CloudSnapshotLabelText.Text = loc.Get("ConflictCloudSnapshot");
        ConflictSafetyNoteText.Text = loc.Get("ConflictSafetyNote");
        CancelButton.Content = loc.Get("BtnCancel");
        PublishAnywayButton.Content = loc.Get("BtnPublishAnyway");
        ImportFirstButton.Content = loc.Get("BtnImportFirst");

        LocalDeviceNameText.Text = localDeviceName;
        LocalWorldNameText.Text = worldDisplayName;
        CloudDeviceNameText.Text = remoteDevice;
        CloudSnapshotMetaText.Text = $"{remoteSnapshot.Platform.ToUpperInvariant()}  •  {createdText}  •  {sizeMb:F1} MB";
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Choice = PublishConflictChoice.Cancel;
        DialogResult = false;
    }

    private void OnPublishAnywayClick(object sender, RoutedEventArgs e)
    {
        Choice = PublishConflictChoice.PublishAnyway;
        DialogResult = true;
    }

    private void OnImportFirstClick(object sender, RoutedEventArgs e)
    {
        Choice = PublishConflictChoice.ImportFirst;
        DialogResult = true;
    }
}
