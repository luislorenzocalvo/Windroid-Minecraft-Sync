namespace WMSync.Windows.Services;

/// <summary>
/// Provider-agnostic cloud storage contract so WMSync can support OneDrive,
/// Google Drive, WebDAV/Nextcloud, or rclone backends without changing UI/sync logic.
/// </summary>
public interface ICloudStorageProvider
{
    string ProviderId { get; }
    string DisplayName { get; }

    Task<bool> IsConnectedAsync(CancellationToken cancellationToken = default);
    Task<bool> ConnectAsync(CancellationToken cancellationToken = default);
    Task DisconnectAsync(CancellationToken cancellationToken = default);

    Task EnsureDirectoryAsync(string remoteFolder, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> ListRemoteDirectoriesAsync(string remoteFolder, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RemoteFileEntry>> ListRemoteFilesAsync(string remoteFolder, CancellationToken cancellationToken = default);
    Task UploadFileAsync(string localPath, string remotePath, CancellationToken cancellationToken = default);
    Task DownloadFileAsync(string remotePath, string localPath, CancellationToken cancellationToken = default);
    Task MoveRemoteFileAsync(string sourceRemotePath, string targetRemotePath, CancellationToken cancellationToken = default);
    Task DeleteRemoteFileAsync(string remotePath, CancellationToken cancellationToken = default);
    Task VerifyRemoteMatchesLocalAsync(string localPath, string remotePath, CancellationToken cancellationToken = default);
}

public sealed record RemoteFileEntry(
    string Name,
    long SizeBytes,
    DateTimeOffset ModifiedAt,
    string? QuickXorHash = null
);
