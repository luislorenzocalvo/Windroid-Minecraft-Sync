using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;

namespace WMSync.Windows.Services;

/// <summary>
/// Cloud storage provider backed by rclone CLI (supports OneDrive and future rclone remotes).
/// </summary>
public sealed class RcloneCloudStorageProvider : ICloudStorageProvider
{
    private string _remoteName;

    public RcloneCloudStorageProvider(string remoteName = "onedrive")
    {
        _remoteName = NormalizeRemote(remoteName);
    }

    public string ProviderId => "rclone";
    public string DisplayName => $"rclone ({_remoteName}:)";

    public void SetRemoteName(string remoteName)
    {
        _remoteName = NormalizeRemote(remoteName);
    }

    public string BuildRemotePath(string relativePath)
    {
        var clean = relativePath.TrimStart('/');
        return $"{_remoteName}:{clean}";
    }

    public async Task<bool> IsConnectedAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var exe = ResolveRcloneExecutable();
            if (exe is null)
            {
                return false;
            }

            var result = await RunRcloneAsync(exe, ["lsd", $"{_remoteName}:"], cancellationToken);
            return result.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        var exe = ResolveRcloneExecutable()
            ?? throw new FileNotFoundException("rclone.exe was not found next to the app, in PATH, or in WinGet packages.");

        // If the remote already works, no interactive authorization is needed.
        if (await IsConnectedAsync(cancellationToken))
        {
            return true;
        }

        // Launch browser-based OAuth via rclone authorize "onedrive" and extract the JSON token.
        var auth = await RunRcloneAsync(exe, ["authorize", "onedrive"], cancellationToken);
        if (auth.ExitCode != 0)
        {
            throw new InvalidOperationException($"rclone authorize failed: {auth.StdErr}");
        }

        var tokenJson = ExtractJsonObject(auth.StdOut);
        if (string.IsNullOrWhiteSpace(tokenJson))
        {
            throw new InvalidOperationException("Could not parse OAuth token returned by rclone authorize.");
        }

        // Create/update the personal OneDrive remote automatically without terminal prompts.
        var create = await RunRcloneAsync(
            exe,
            ["config", "create", _remoteName, "onedrive", $"token={tokenJson}", "drive_type=personal"],
            cancellationToken);

        if (create.ExitCode != 0)
        {
            throw new InvalidOperationException($"rclone config create failed: {create.StdErr}");
        }

        return await IsConnectedAsync(cancellationToken);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        var exe = ResolveRcloneExecutable();
        if (exe is null)
        {
            return;
        }

        await RunRcloneAsync(exe, ["config", "delete", _remoteName], cancellationToken);
    }

    public async Task EnsureDirectoryAsync(string remoteFolder, CancellationToken cancellationToken = default)
    {
        var exe = RequireRcloneExecutable();
        var result = await RunRcloneAsync(exe, ["mkdir", BuildRemotePath(remoteFolder)], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"rclone mkdir failed: {result.StdErr}");
        }
    }

    public async Task<IReadOnlyList<string>> ListRemoteDirectoriesAsync(string remoteFolder, CancellationToken cancellationToken = default)
    {
        var exe = RequireRcloneExecutable();
        var result = await RunRcloneAsync(exe, ["lsjson", BuildRemotePath(remoteFolder), "--dirs-only"], cancellationToken);
        if (result.ExitCode != 0)
        {
            if (result.StdErr.Contains("directory not found", StringComparison.OrdinalIgnoreCase) ||
                result.StdErr.Contains("not found", StringComparison.OrdinalIgnoreCase))
            {
                return Array.Empty<string>();
            }
            throw new InvalidOperationException($"rclone lsjson --dirs-only failed: {result.StdErr}");
        }

        var json = result.StdOut.Trim();
        if (string.IsNullOrWhiteSpace(json) || json == "[]")
        {
            return Array.Empty<string>();
        }

        using var doc = JsonDocument.Parse(json);
        var list = new List<string>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var name = item.TryGetProperty("Name", out var nameProp) ? nameProp.GetString() : null;
            if (!string.IsNullOrWhiteSpace(name))
            {
                list.Add(name);
            }
        }

        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    public async Task<IReadOnlyList<RemoteFileEntry>> ListRemoteFilesAsync(string remoteFolder, CancellationToken cancellationToken = default)
    {
        var exe = RequireRcloneExecutable();
        var result = await RunRcloneAsync(exe, ["lsjson", BuildRemotePath(remoteFolder), "--files-only"], cancellationToken);
        if (result.ExitCode != 0)
        {
            // Return empty if the directory has not been created yet.
            if (result.StdErr.Contains("directory not found", StringComparison.OrdinalIgnoreCase) ||
                result.StdErr.Contains("not found", StringComparison.OrdinalIgnoreCase))
            {
                return Array.Empty<RemoteFileEntry>();
            }
            throw new InvalidOperationException($"rclone lsjson failed: {result.StdErr}");
        }

        var json = result.StdOut.Trim();
        if (string.IsNullOrWhiteSpace(json) || json == "[]")
        {
            return Array.Empty<RemoteFileEntry>();
        }

        using var doc = JsonDocument.Parse(json);
        var list = new List<RemoteFileEntry>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var name = item.GetProperty("Name").GetString() ?? string.Empty;
            var size = item.TryGetProperty("Size", out var sizeProp) ? sizeProp.GetInt64() : 0L;
            var modStr = item.TryGetProperty("ModTime", out var modProp) ? modProp.GetString() : null;
            var modAt = DateTimeOffset.TryParse(modStr, out var parsed) ? parsed : DateTimeOffset.MinValue;
            list.Add(new RemoteFileEntry(name, size, modAt));
        }

        return list;
    }

    public async Task UploadFileAsync(string localPath, string remotePath, CancellationToken cancellationToken = default)
    {
        var exe = RequireRcloneExecutable();
        var result = await RunRcloneAsync(exe, ["copyto", localPath, BuildRemotePath(remotePath)], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"rclone upload failed: {result.StdErr}");
        }
    }

    public async Task DownloadFileAsync(string remotePath, string localPath, CancellationToken cancellationToken = default)
    {
        var exe = RequireRcloneExecutable();
        var dir = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var result = await RunRcloneAsync(exe, ["copyto", BuildRemotePath(remotePath), localPath], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"rclone download failed: {result.StdErr}");
        }
    }

    public async Task MoveRemoteFileAsync(string sourceRemotePath, string targetRemotePath, CancellationToken cancellationToken = default)
    {
        var exe = RequireRcloneExecutable();
        var result = await RunRcloneAsync(exe, ["moveto", BuildRemotePath(sourceRemotePath), BuildRemotePath(targetRemotePath)], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"rclone moveto failed: {result.StdErr}");
        }
    }

    public async Task DeleteRemoteFileAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        var exe = RequireRcloneExecutable();
        var result = await RunRcloneAsync(exe, ["deletefile", BuildRemotePath(remotePath)], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"rclone deletefile failed: {result.StdErr}");
        }
    }

    public async Task VerifyRemoteMatchesLocalAsync(string localPath, string remotePath, CancellationToken cancellationToken = default)
    {
        var exe = RequireRcloneExecutable();
        var localSize = new FileInfo(localPath).Length;
        var remoteFull = BuildRemotePath(remotePath);

        var info = await RunRcloneAsync(exe, ["lsjson", remoteFull], cancellationToken);
        if (info.ExitCode != 0)
        {
            throw new InvalidOperationException($"Remote verification failed for '{remoteFull}': {info.StdErr}");
        }

        using var doc = JsonDocument.Parse(info.StdOut);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"Remote file not found after upload: '{remoteFull}'.");
        }

        var remoteSize = doc.RootElement[0].GetProperty("Size").GetInt64();
        if (remoteSize != localSize)
        {
            throw new InvalidOperationException($"Remote size mismatch for '{remoteFull}' (expected {localSize} bytes, got {remoteSize} bytes).");
        }

        // Compare server-side QuickXorHash when supported by the backend (OneDrive).
        var localHash = await RunRcloneAsync(exe, ["hashsum", "quickxor", localPath], cancellationToken);
        var remoteHash = await RunRcloneAsync(exe, ["hashsum", "quickxor", remoteFull], cancellationToken);
        if (localHash.ExitCode == 0 && remoteHash.ExitCode == 0)
        {
            var localQx = localHash.StdOut.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            var remoteQx = remoteHash.StdOut.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(localQx) &&
                !string.IsNullOrWhiteSpace(remoteQx) &&
                !string.Equals(localQx, remoteQx, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Remote QuickXor hash mismatch for '{remoteFull}'.");
            }
        }
    }

    public static string GetManagedRclonePath()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WMSync",
            "tools",
            "rclone.exe");

    public static async Task<string> InstallRcloneAsync(CancellationToken cancellationToken = default)
    {
        const string downloadUrl = "https://downloads.rclone.org/rclone-current-windows-amd64.zip";
        var targetPath = GetManagedRclonePath();
        var toolsDir = Path.GetDirectoryName(targetPath)!;
        Directory.CreateDirectory(toolsDir);

        var tempZip = Path.Combine(Path.GetTempPath(), $"wmsync_rclone_{Guid.NewGuid():N}.zip");
        var pendingExe = Path.Combine(toolsDir, $".pending_rclone_{Guid.NewGuid():N}.exe");

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("WMSync-Windows");

            await using (var responseStream = await http.GetStreamAsync(downloadUrl, cancellationToken))
            await using (var fileStream = File.Create(tempZip))
            {
                await responseStream.CopyToAsync(fileStream, cancellationToken);
            }

            using (var archive = ZipFile.OpenRead(tempZip))
            {
                var entry = archive.Entries.FirstOrDefault(e =>
                    e.FullName.Equals("rclone.exe", StringComparison.OrdinalIgnoreCase) ||
                    e.FullName.EndsWith("/rclone.exe", StringComparison.OrdinalIgnoreCase) ||
                    e.FullName.EndsWith("\\rclone.exe", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("Downloaded rclone archive does not contain rclone.exe.");

                entry.ExtractToFile(pendingExe, overwrite: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(pendingExe, targetPath, overwrite: true);

            var verify = await RunRcloneAsync(targetPath, ["version"], cancellationToken);
            if (verify.ExitCode != 0)
            {
                throw new InvalidOperationException($"Installed rclone.exe failed verification: {verify.StdErr}");
            }

            return targetPath;
        }
        finally
        {
            if (File.Exists(tempZip))
            {
                try { File.Delete(tempZip); } catch { }
            }
            if (File.Exists(pendingExe))
            {
                try { File.Delete(pendingExe); } catch { }
            }
        }
    }

    public static string? ResolveRcloneExecutable()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "rclone.exe");
        if (File.Exists(bundled))
        {
            return bundled;
        }

        var managed = GetManagedRclonePath();
        if (File.Exists(managed))
        {
            return managed;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "rclone.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var wingetPackages = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (Directory.Exists(wingetPackages))
        {
            var match = Directory.EnumerateFiles(wingetPackages, "rclone.exe", SearchOption.AllDirectories)
                .FirstOrDefault(p => p.Contains("Rclone.Rclone", StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private static string RequireRcloneExecutable()
        => ResolveRcloneExecutable()
           ?? throw new FileNotFoundException("rclone.exe was not found. Install rclone or place rclone.exe next to WMSync.Windows.exe.");

    private static string NormalizeRemote(string remoteName)
        => remoteName.Trim().TrimEnd(':');

    private static string? ExtractJsonObject(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return null;
        }
        return text[start..(end + 1)];
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunRcloneAsync(
        string exe,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };
        process.Start();

        using var reg = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore if process already exited.
            }
        });

        var stdOutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        return (process.ExitCode, await stdOutTask, await stdErrTask);
    }
}
