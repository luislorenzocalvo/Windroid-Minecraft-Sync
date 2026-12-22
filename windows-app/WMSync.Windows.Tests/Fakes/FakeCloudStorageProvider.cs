using System.IO;
using WMSync.Windows.Services;

namespace WMSync.Windows.Tests.Fakes;

/// <summary>
/// Disk-backed fake ICloudStorageProvider for deterministic integration testing.
/// </summary>
public sealed class FakeCloudStorageProvider : ICloudStorageProvider
{
    private readonly string _remoteRoot;

    public FakeCloudStorageProvider(string remoteRoot)
    {
        _remoteRoot = remoteRoot;
        Directory.CreateDirectory(_remoteRoot);
    }

    public string ProviderId => "fake-cloud";
    public string DisplayName => "FakeCloud (Test)";
    public bool Connected { get; set; } = true;

    public Task<bool> IsConnectedAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(Connected);

    public Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        Connected = true;
        return Task.FromResult(true);
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        Connected = false;
        return Task.CompletedTask;
    }

    public Task EnsureDirectoryAsync(string remoteFolder, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Resolve(remoteFolder));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> ListRemoteDirectoriesAsync(string remoteFolder, CancellationToken cancellationToken = default)
    {
        var dir = Resolve(remoteFolder);
        if (!Directory.Exists(dir))
        {
            return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }

        var dirs = Directory.GetDirectories(dir)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Task.FromResult<IReadOnlyList<string>>(dirs);
    }

    public Task<IReadOnlyList<RemoteFileEntry>> ListRemoteFilesAsync(string remoteFolder, CancellationToken cancellationToken = default)
    {
        var dir = Resolve(remoteFolder);
        if (!Directory.Exists(dir))
        {
            return Task.FromResult<IReadOnlyList<RemoteFileEntry>>(Array.Empty<RemoteFileEntry>());
        }

        var entries = Directory.GetFiles(dir)
            .Select(f => new FileInfo(f))
            .Select(fi => new RemoteFileEntry(fi.Name, fi.Length, fi.LastWriteTimeUtc))
            .ToList();

        return Task.FromResult<IReadOnlyList<RemoteFileEntry>>(entries);
    }

    public Task UploadFileAsync(string localPath, string remotePath, CancellationToken cancellationToken = default)
    {
        var dest = Resolve(remotePath);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(localPath, dest, overwrite: true);
        return Task.CompletedTask;
    }

    public Task DownloadFileAsync(string remotePath, string localPath, CancellationToken cancellationToken = default)
    {
        var src = Resolve(remotePath);
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        File.Copy(src, localPath, overwrite: true);
        return Task.CompletedTask;
    }

    public Task MoveRemoteFileAsync(string sourceRemotePath, string targetRemotePath, CancellationToken cancellationToken = default)
    {
        var src = Resolve(sourceRemotePath);
        var dst = Resolve(targetRemotePath);
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        File.Move(src, dst, overwrite: true);
        return Task.CompletedTask;
    }

    public Task DeleteRemoteFileAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        var target = Resolve(remotePath);
        if (File.Exists(target))
        {
            File.Delete(target);
        }
        return Task.CompletedTask;
    }

    public Task VerifyRemoteMatchesLocalAsync(string localPath, string remotePath, CancellationToken cancellationToken = default)
    {
        var srcSize = new FileInfo(localPath).Length;
        var dstSize = new FileInfo(Resolve(remotePath)).Length;
        if (srcSize != dstSize)
        {
            throw new InvalidOperationException($"Remote size mismatch: {srcSize} vs {dstSize}");
        }
        return Task.CompletedTask;
    }

    public string Resolve(string relativePath)
        => Path.Combine(_remoteRoot, relativePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
}
