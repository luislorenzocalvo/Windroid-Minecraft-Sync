using System.IO;
using System.Text.Json;
using WMSync.Windows.Models;

namespace WMSync.Windows.Services;

/// <summary>
/// Orchestrates Backup, Publish, and Import workflows using ICloudStorageProvider and WorldPackageService.
/// </summary>
public sealed class WorldSyncService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly WorldPackageService _pkg;

    public WorldSyncService(WorldPackageService packageService)
    {
        _pkg = packageService;
    }

    public async Task BackupAsync(
        AppSettings settings,
        IProgress<string> log,
        CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worldPath = RequireValidWorldAndClosedGame(settings);
            var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
            var backupDir = CreateTimestampedBackup(worldPath, settings, stamp, log, cancellationToken);
            var pruned = _pkg.PruneOldBackups(Path.GetDirectoryName(backupDir)!, settings.KeepLocalBackups);
            if (pruned > 0)
            {
                log.Report($"[Backup] Pruned {pruned} old backup(s), keeping {settings.KeepLocalBackups}.");
            }
            log.Report("[Backup] Completed successfully.");
        }, cancellationToken);
    }

    public async Task PublishAsync(
        AppSettings settings,
        ICloudStorageProvider cloud,
        IProgress<string> log,
        CancellationToken cancellationToken = default)
    {
        var worldPath = RequireValidWorldAndClosedGame(settings);
        var worldName = RequireCloudWorldName(settings);

        if (!await cloud.IsConnectedAsync(cancellationToken))
        {
            throw new InvalidOperationException($"Cloud provider '{cloud.DisplayName}' is not connected.");
        }

        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
        var stageDir = Path.Combine(Path.GetTempPath(), $"WMSync_Publish_{stamp}");
        Directory.CreateDirectory(stageDir);

        try
        {
            var sourceForPack = worldPath;
            if (settings.CreateLocalBackup)
            {
                sourceForPack = await Task.Run(() => CreateTimestampedBackup(worldPath, settings, stamp, log, cancellationToken), cancellationToken);
            }

            var versionName = $"{worldName}_version_{stamp}";
            var mcworldLeaf = $"{versionName}.mcworld";
            var manifestLeaf = $"{mcworldLeaf}.manifest.json";
            var readyLeaf = $"{mcworldLeaf}.READY";

            var localMcworld = Path.Combine(stageDir, mcworldLeaf);
            var localManifest = Path.Combine(stageDir, manifestLeaf);
            var localReady = Path.Combine(stageDir, readyLeaf);

            log.Report("[Publish] Packaging and verifying .mcworld locally...");
            await Task.Run(() => _pkg.CreateVerifiedMcworld(sourceForPack, localMcworld, stageDir, cancellationToken), cancellationToken);

            var sizeBytes = new FileInfo(localMcworld).Length;
            var sha256 = _pkg.ComputeSha256(localMcworld);
            var createdAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");

            var manifest = new WorldManifest(
                SchemaVersion: 1,
                Operation: "windows_publish",
                CreatedAt: createdAt,
                Platform: "windows",
                World: new WorldMetadata(worldName, Path.GetFileName(worldPath)),
                Snapshot: new SnapshotInfo(mcworldLeaf, sizeBytes, sha256, "mcworld"));
            File.WriteAllText(localManifest, JsonSerializer.Serialize(manifest, JsonOptions));

            var ready = new ReadyMarker("READY", 1, mcworldLeaf, sha256, manifestLeaf, createdAt);
            File.WriteAllText(localReady, JsonSerializer.Serialize(ready, JsonOptions));

            var remoteReleases = $"MinecraftSync/{worldName}/releases";
            log.Report($"[Publish] Ensuring remote directory '{remoteReleases}'...");
            await cloud.EnsureDirectoryAsync(remoteReleases, cancellationToken);

            log.Report($"[Publish] Uploading {mcworldLeaf}...");
            await cloud.UploadFileAsync(localMcworld, $"{remoteReleases}/{mcworldLeaf}", cancellationToken);
            await cloud.VerifyRemoteMatchesLocalAsync(localMcworld, $"{remoteReleases}/{mcworldLeaf}", cancellationToken);

            log.Report($"[Publish] Uploading {manifestLeaf}...");
            await cloud.UploadFileAsync(localManifest, $"{remoteReleases}/{manifestLeaf}", cancellationToken);
            await cloud.VerifyRemoteMatchesLocalAsync(localManifest, $"{remoteReleases}/{manifestLeaf}", cancellationToken);

            log.Report($"[Publish] Publishing {readyLeaf}...");
            await cloud.UploadFileAsync(localReady, $"{remoteReleases}/{readyLeaf}", cancellationToken);
            await cloud.VerifyRemoteMatchesLocalAsync(localReady, $"{remoteReleases}/{readyLeaf}", cancellationToken);

            if (settings.CreateLocalBackup)
            {
                var backupsDir = Path.Combine(settings.BackupsRoot, worldName, "initial");
                var pruned = _pkg.PruneOldBackups(backupsDir, settings.KeepLocalBackups);
                if (pruned > 0) log.Report($"[Backup] Pruned {pruned} old backup(s).");
            }

            log.Report($"[Publish] Completed and verified in cloud: {remoteReleases}/{mcworldLeaf}");
        }
        finally
        {
            if (Directory.Exists(stageDir))
            {
                try { Directory.Delete(stageDir, recursive: true); } catch { }
            }
        }
    }

    public async Task ImportAsync(
        AppSettings settings,
        ICloudStorageProvider cloud,
        IProgress<string> log,
        CancellationToken cancellationToken = default)
    {
        var worldPath = RequireValidWorldAndClosedGame(settings);
        var worldName = RequireCloudWorldName(settings);

        if (!await cloud.IsConnectedAsync(cancellationToken))
        {
            throw new InvalidOperationException($"Cloud provider '{cloud.DisplayName}' is not connected.");
        }

        var remoteIncoming = $"MinecraftSync/{worldName}/incoming";
        var remoteProcessed = $"{remoteIncoming}/processed";
        log.Report($"[Import] Listing remote packages in '{remoteIncoming}'...");
        var entries = await cloud.ListRemoteFilesAsync(remoteIncoming, cancellationToken);

        var byName = entries.ToDictionary(e => e.Name, StringComparer.Ordinal);
        var mcworlds = entries
            .Where(e => e.Name.EndsWith(".mcworld", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.ModifiedAt)
            .ToList();

        if (mcworlds.Count == 0)
        {
            throw new InvalidOperationException($"No .mcworld files found in '{remoteIncoming}'.");
        }

        RemoteFileEntry? selected = null;
        var skipped = new List<string>();
        foreach (var item in mcworlds)
        {
            if (byName.ContainsKey($"{item.Name}.READY"))
            {
                selected ??= item;
            }
            else
            {
                skipped.Add(item.Name);
            }
        }

        if (selected is null)
        {
            throw new InvalidOperationException($"Found .mcworld files ({string.Join(", ", skipped)}), but none have a .READY marker.");
        }
        if (skipped.Count > 0)
        {
            log.Report($"[Import] Warning: skipped incomplete packages without .READY: {string.Join(", ", skipped)}");
        }

        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
        var stageDir = Path.Combine(Path.GetTempPath(), $"WMSync_Import_{stamp}");
        Directory.CreateDirectory(stageDir);

        try
        {
            var mcworldName = selected.Name;
            var manifestName = $"{mcworldName}.manifest.json";
            var readyName = $"{mcworldName}.READY";

            if (!byName.ContainsKey(manifestName))
            {
                throw new InvalidDataException($"Missing required '{manifestName}' alongside '{mcworldName}.READY'.");
            }

            var localMcworld = Path.Combine(stageDir, mcworldName);
            var localManifest = Path.Combine(stageDir, manifestName);
            var localReady = Path.Combine(stageDir, readyName);

            log.Report($"[Import] Downloading {mcworldName}, manifest, and READY...");
            await cloud.DownloadFileAsync($"{remoteIncoming}/{mcworldName}", localMcworld, cancellationToken);
            await cloud.DownloadFileAsync($"{remoteIncoming}/{manifestName}", localManifest, cancellationToken);
            await cloud.DownloadFileAsync($"{remoteIncoming}/{readyName}", localReady, cancellationToken);

            log.Report("[Import] Verifying v0.3.2 contract (SHA-256, size, and ZIP structure)...");
            await Task.Run(() =>
            {
                _pkg.VerifyPackageContract(localMcworld, localManifest, localReady, requireContract: true);
                _pkg.AssertZipReadable(localMcworld);
            }, cancellationToken);

            if (settings.CreateLocalBackup)
            {
                await Task.Run(() => CreateTimestampedBackup(worldPath, settings, stamp, log, cancellationToken), cancellationToken);
            }

            var recoveryPath = Path.Combine(settings.BackupsRoot, worldName, "ImportRecovery");
            log.Report($"[Import] Updating durable ImportRecovery at '{recoveryPath}'...");
            await Task.Run(() => _pkg.UpdateImportRecovery(worldPath, recoveryPath, stamp, cancellationToken), cancellationToken);

            log.Report("[Import] Installing world with rollback protection...");
            await Task.Run(() => _pkg.ImportMcworldSafely(localMcworld, worldPath, stamp), cancellationToken);

            log.Report($"[Import] Archiving remote package to '{remoteProcessed}'...");
            try
            {
                await cloud.EnsureDirectoryAsync(remoteProcessed, cancellationToken);
                var baseArchived = $"{Path.GetFileNameWithoutExtension(mcworldName)}_{stamp}.mcworld";
                await cloud.MoveRemoteFileAsync($"{remoteIncoming}/{mcworldName}", $"{remoteProcessed}/{baseArchived}", cancellationToken);
                await cloud.MoveRemoteFileAsync($"{remoteIncoming}/{manifestName}", $"{remoteProcessed}/{baseArchived}.manifest.json", cancellationToken);
                await cloud.MoveRemoteFileAsync($"{remoteIncoming}/{readyName}", $"{remoteProcessed}/{baseArchived}.READY", cancellationToken);

                // Keep only the latest 1 processed package (3 files) in incoming/processed.
                var keepSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    baseArchived,
                    $"{baseArchived}.manifest.json",
                    $"{baseArchived}.READY"
                };
                var existingProcessed = await cloud.ListRemoteFilesAsync(remoteProcessed, cancellationToken);
                foreach (var oldEntry in existingProcessed)
                {
                    if (!keepSet.Contains(oldEntry.Name))
                    {
                        await cloud.DeleteRemoteFileAsync($"{remoteProcessed}/{oldEntry.Name}", cancellationToken);
                    }
                }
            }
            catch (Exception ex)
            {
                log.Report($"[Import] Warning: world imported, but remote archiving failed: {ex.Message}");
            }

            log.Report("[Import] Completed and verified successfully.");
        }
        finally
        {
            if (Directory.Exists(stageDir))
            {
                try { Directory.Delete(stageDir, recursive: true); } catch { }
            }
        }
    }

    private string RequireValidWorldAndClosedGame(AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.SelectedWorldPath))
        {
            throw new InvalidOperationException("Select a Minecraft Bedrock world folder first.");
        }

        _pkg.AssertWorldValid(settings.SelectedWorldPath);
        var runningProcess = _pkg.GetRunningMinecraftProcessInfo();
        if (runningProcess is not null)
        {
            throw new InvalidOperationException($"Minecraft appears to be running ({runningProcess}). Close the game completely before syncing.");
        }
        return settings.SelectedWorldPath;
    }

    private static string RequireCloudWorldName(AppSettings settings)
    {
        var name = settings.CloudWorldName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Enter a Cloud World Name before syncing.");
        }
        if (name.Contains("..", StringComparison.Ordinal) ||
            name.Contains('/') ||
            name.Contains('\\') ||
            name.StartsWith('.') ||
            name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException($"Invalid Cloud World Name '{name}'. Use a single folder name without path separators or invalid characters.");
        }
        return name;
    }

    private string CreateTimestampedBackup(string worldPath, AppSettings settings, string stamp, IProgress<string> log, CancellationToken cancellationToken = default)
    {
        var worldName = string.IsNullOrWhiteSpace(settings.CloudWorldName) ? "DefaultWorld" : settings.CloudWorldName.Trim();
        var backupsDir = Path.Combine(settings.BackupsRoot, worldName, "initial");
        Directory.CreateDirectory(backupsDir);

        var pending = Path.Combine(backupsDir, $".pending_{stamp}");
        var final = Path.Combine(backupsDir, stamp);
        log.Report($"[Backup] Creating verified local backup at '{final}'...");
        try
        {
            _pkg.CopyWorldVerified(worldPath, pending, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            WorldPackageService.MoveDirectoryWithRetry(pending, final);
            return final;
        }
        catch
        {
            try { WorldPackageService.DeleteDirectoryForce(pending); } catch { }
            throw;
        }
    }
}
