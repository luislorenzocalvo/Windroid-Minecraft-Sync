using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using WMSync.Windows.Models;

namespace WMSync.Windows.Services;

/// <summary>
/// Orchestrates Backup, Publish, and Import workflows using ICloudStorageProvider and WorldPackageService.
/// Uses the platform-agnostic Option B cloud layout:
///   MinecraftSync/&lt;WorldName&gt;/snapshots/  (one active snapshot per device)
///   MinecraftSync/&lt;WorldName&gt;/archive/    (optional retention of recently imported snapshots)
/// </summary>
public sealed class WorldSyncService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly Regex UnsafeTagChars = new("[^A-Za-z0-9-]", RegexOptions.Compiled);

    private readonly WorldPackageService _pkg;

    public WorldSyncService(WorldPackageService packageService)
    {
        _pkg = packageService;
    }

    public async Task BackupAsync(
        AppSettings settings,
        IProgress<string> log,
        CancellationToken cancellationToken = default,
        IProgress<OperationPhaseUpdate>? phaseProgress = null)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worldPath = RequireValidWorldAndClosedGame(settings);
            phaseProgress?.Report(new OperationPhaseUpdate(1, 2, "PhaseCreatingBackup"));
            var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
            var backupDir = CreateTimestampedBackup(worldPath, settings, stamp, log, cancellationToken);
            phaseProgress?.Report(new OperationPhaseUpdate(2, 2, "PhasePruningBackups"));
            var pruned = _pkg.PruneOldBackups(Path.GetDirectoryName(backupDir)!, settings.KeepLocalBackups);
            if (pruned > 0)
            {
                log.Report($"[Backup] Pruned {pruned} old backup(s), keeping {settings.KeepLocalBackups}.");
            }
            log.Report("[Backup] Completed successfully.");
        }, cancellationToken);
    }

    public IReadOnlyList<LocalBackupInfo> ListLocalBackups(AppSettings settings)
    {
        var rawName = settings.CloudWorldName?.Trim();
        if (string.IsNullOrWhiteSpace(rawName) || string.IsNullOrWhiteSpace(settings.BackupsRoot))
        {
            return [];
        }

        string worldName;
        try
        {
            worldName = ValidateCloudWorldName(rawName);
        }
        catch
        {
            return [];
        }

        var results = new List<LocalBackupInfo>();
        var worldBackupsDir = Path.Combine(settings.BackupsRoot, worldName);

        var recoveryDir = Path.Combine(worldBackupsDir, "ImportRecovery");
        if (Directory.Exists(recoveryDir) &&
            File.Exists(Path.Combine(recoveryDir, "level.dat")) &&
            Directory.Exists(Path.Combine(recoveryDir, "db")))
        {
            results.Add(new LocalBackupInfo(
                Name: "ImportRecovery",
                FolderPath: recoveryDir,
                ModifiedAt: Directory.GetLastWriteTime(recoveryDir),
                IsImportRecovery: true));
        }

        var initialDir = Path.Combine(worldBackupsDir, "initial");
        if (Directory.Exists(initialDir))
        {
            var folders = Directory.GetDirectories(initialDir)
                .Select(d => new DirectoryInfo(d))
                .Where(di => !di.Name.StartsWith('.') &&
                             File.Exists(Path.Combine(di.FullName, "level.dat")) &&
                             Directory.Exists(Path.Combine(di.FullName, "db")))
                .OrderByDescending(di => di.Name, StringComparer.Ordinal);

            foreach (var di in folders)
            {
                results.Add(new LocalBackupInfo(
                    Name: di.Name,
                    FolderPath: di.FullName,
                    ModifiedAt: di.LastWriteTime,
                    IsImportRecovery: false));
            }
        }

        return results;
    }

    public async Task RestoreLocalBackupAsync(
        AppSettings settings,
        string backupFolderPath,
        IProgress<string> log,
        CancellationToken cancellationToken = default,
        IProgress<OperationPhaseUpdate>? phaseProgress = null)
    {
        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            phaseProgress?.Report(new OperationPhaseUpdate(1, 2, "PhaseValidatingBackup"));
            var worldPath = RequireValidWorldAndClosedGame(settings);
            _pkg.AssertWorldValid(backupFolderPath);

            phaseProgress?.Report(new OperationPhaseUpdate(2, 2, "PhaseRestoringWorld"));
            var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
            var backupName = Path.GetFileName(backupFolderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            log.Report($"[Restore] Restoring '{backupName}' with rollback protection...");
            _pkg.RestoreWorldFromFolderSafely(backupFolderPath, worldPath, stamp, cancellationToken);
            log.Report($"[Restore] Completed and verified successfully from '{backupName}'.");
        }, cancellationToken);
    }

    public async Task PublishAsync(
        AppSettings settings,
        ICloudStorageProvider cloud,
        IProgress<string> log,
        CancellationToken cancellationToken = default,
        IProgress<OperationPhaseUpdate>? phaseProgress = null)
    {
        var worldPath = RequireValidWorldAndClosedGame(settings);
        var worldName = RequireCloudWorldName(settings);

        if (!await cloud.IsConnectedAsync(cancellationToken))
        {
            throw new InvalidOperationException($"Cloud provider '{cloud.DisplayName}' is not connected.");
        }

        var deviceId = EnsureDeviceId(settings);
        var deviceName = string.IsNullOrWhiteSpace(settings.DeviceName) ? Environment.MachineName : settings.DeviceName.Trim();
        var deviceTag = BuildDeviceTag(deviceName, deviceId);

        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
        var stageDir = Path.Combine(Path.GetTempPath(), $"WMSync_Publish_{stamp}");
        Directory.CreateDirectory(stageDir);

        var totalSteps = settings.CreateLocalBackup ? 5 : 4;
        var step = 0;

        try
        {
            var sourceForPack = worldPath;
            if (settings.CreateLocalBackup)
            {
                phaseProgress?.Report(new OperationPhaseUpdate(++step, totalSteps, "PhaseCreatingBackup"));
                sourceForPack = await Task.Run(() => CreateTimestampedBackup(worldPath, settings, stamp, log, cancellationToken), cancellationToken);
            }

            var versionName = $"{worldName}_windows_{deviceTag}_{stamp}";
            var mcworldLeaf = $"{versionName}.mcworld";
            var manifestLeaf = $"{mcworldLeaf}.manifest.json";
            var readyLeaf = $"{mcworldLeaf}.READY";

            var localMcworld = Path.Combine(stageDir, mcworldLeaf);
            var localManifest = Path.Combine(stageDir, manifestLeaf);
            var localReady = Path.Combine(stageDir, readyLeaf);

            phaseProgress?.Report(new OperationPhaseUpdate(++step, totalSteps, "PhasePackaging"));
            log.Report("[Publish] Packaging and verifying .mcworld locally...");
            await Task.Run(() => _pkg.CreateVerifiedMcworld(sourceForPack, localMcworld, stageDir, cancellationToken), cancellationToken);

            var sizeBytes = new FileInfo(localMcworld).Length;
            var sha256 = _pkg.ComputeSha256(localMcworld);
            var createdAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");

            var displayName = WorldDiscoveryService.GetWorldDisplayName(worldPath);
            var manifest = new WorldManifest(
                SchemaVersion: 1,
                Operation: "windows_publish",
                CreatedAt: createdAt,
                Platform: "windows",
                World: new WorldMetadata(worldName, Path.GetFileName(worldPath), displayName),
                Snapshot: new SnapshotInfo(mcworldLeaf, sizeBytes, sha256, "mcworld"),
                DeviceId: deviceId,
                DeviceName: deviceName);
            File.WriteAllText(localManifest, JsonSerializer.Serialize(manifest, JsonOptions));

            var ready = new ReadyMarker("READY", 1, mcworldLeaf, sha256, manifestLeaf, createdAt);
            File.WriteAllText(localReady, JsonSerializer.Serialize(ready, JsonOptions));

            var remoteSnapshots = $"MinecraftSync/{worldName}/snapshots";
            phaseProgress?.Report(new OperationPhaseUpdate(++step, totalSteps, "PhaseUploading"));
            log.Report($"[Publish] Ensuring remote directory '{remoteSnapshots}'...");
            await cloud.EnsureDirectoryAsync(remoteSnapshots, cancellationToken);

            log.Report($"[Publish] Uploading {mcworldLeaf}...");
            await cloud.UploadFileAsync(localMcworld, $"{remoteSnapshots}/{mcworldLeaf}", cancellationToken);
            phaseProgress?.Report(new OperationPhaseUpdate(++step, totalSteps, "PhaseVerifyingCloud"));
            await cloud.VerifyRemoteMatchesLocalAsync(localMcworld, $"{remoteSnapshots}/{mcworldLeaf}", cancellationToken);

            log.Report($"[Publish] Uploading {manifestLeaf}...");
            await cloud.UploadFileAsync(localManifest, $"{remoteSnapshots}/{manifestLeaf}", cancellationToken);
            await cloud.VerifyRemoteMatchesLocalAsync(localManifest, $"{remoteSnapshots}/{manifestLeaf}", cancellationToken);

            log.Report($"[Publish] Publishing {readyLeaf}...");
            await cloud.UploadFileAsync(localReady, $"{remoteSnapshots}/{readyLeaf}", cancellationToken);
            await cloud.VerifyRemoteMatchesLocalAsync(localReady, $"{remoteSnapshots}/{readyLeaf}", cancellationToken);

            // Safe swap: only after the new snapshot and .READY are verified in cloud,
            // remove previous snapshot(s) belonging exclusively to this same device_id.
            phaseProgress?.Report(new OperationPhaseUpdate(++step, totalSteps, "PhaseCleaningCloud"));
            try
            {
                await PrunePreviousOwnDeviceSnapshotsAsync(remoteSnapshots, mcworldLeaf, deviceId, stageDir, cloud, log, cancellationToken);
            }
            catch (Exception ex)
            {
                log.Report($"[Publish] Warning: new snapshot verified, but could not clean older snapshot(s) from this device: {ex.Message}");
            }

            if (settings.CreateLocalBackup)
            {
                var backupsDir = Path.Combine(settings.BackupsRoot, worldName, "initial");
                var pruned = _pkg.PruneOldBackups(backupsDir, settings.KeepLocalBackups);
                if (pruned > 0) log.Report($"[Backup] Pruned {pruned} old backup(s).");
            }

            log.Report($"[Publish] Completed and verified in cloud: {remoteSnapshots}/{mcworldLeaf}");
        }
        finally
        {
            if (Directory.Exists(stageDir))
            {
                try { Directory.Delete(stageDir, recursive: true); } catch { }
            }
        }
    }

    public async Task<IReadOnlyList<string>> ListCloudWorldsAsync(
        ICloudStorageProvider cloud,
        CancellationToken cancellationToken = default)
    {
        if (!await cloud.IsConnectedAsync(cancellationToken))
        {
            throw new InvalidOperationException($"Cloud provider '{cloud.DisplayName}' is not connected.");
        }

        return await cloud.ListRemoteDirectoriesAsync("MinecraftSync", cancellationToken);
    }

    public async Task<IReadOnlyList<RemoteSnapshotInfo>> ListAllRemoteSnapshotsAsync(
        AppSettings settings,
        ICloudStorageProvider cloud,
        CancellationToken cancellationToken = default)
    {
        var cloudWorlds = await ListCloudWorldsAsync(cloud, cancellationToken);
        var all = new List<RemoteSnapshotInfo>();
        foreach (var cloudWorld in cloudWorlds)
        {
            var snapshots = await ListRemoteSnapshotsAsync(settings, cloud, cancellationToken, cloudWorld);
            all.AddRange(snapshots);
        }

        return all
            .OrderByDescending(s => DateTimeOffset.TryParse(s.CreatedAt, out var dt) ? dt : s.ModifiedAt)
            .ThenByDescending(s => s.ModifiedAt)
            .ToList();
    }

    public async Task<IReadOnlyList<RemoteSnapshotInfo>> ListRemoteSnapshotsAsync(
        AppSettings settings,
        ICloudStorageProvider cloud,
        CancellationToken cancellationToken = default,
        string? cloudWorldNameOverride = null)
    {
        var worldName = string.IsNullOrWhiteSpace(cloudWorldNameOverride)
            ? RequireCloudWorldName(settings)
            : cloudWorldNameOverride.Trim();
        if (!await cloud.IsConnectedAsync(cancellationToken))
        {
            throw new InvalidOperationException($"Cloud provider '{cloud.DisplayName}' is not connected.");
        }

        var remoteSnapshots = $"MinecraftSync/{worldName}/snapshots";
        var entries = await cloud.ListRemoteFilesAsync(remoteSnapshots, cancellationToken);
        var byName = entries.ToDictionary(e => e.Name, StringComparer.Ordinal);
        var mcworlds = entries
            .Where(e => e.Name.EndsWith(".mcworld", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.ModifiedAt)
            .ToList();

        if (mcworlds.Count == 0)
        {
            return [];
        }

        var deviceId = settings.DeviceId?.Trim() ?? string.Empty;
        var stageDir = Path.Combine(Path.GetTempPath(), $"WMSync_List_{Guid.NewGuid():N}");
        Directory.CreateDirectory(stageDir);

        try
        {
            var results = new List<RemoteSnapshotInfo>();
            foreach (var item in mcworlds)
            {
                var manifestName = $"{item.Name}.manifest.json";
                var readyName = $"{item.Name}.READY";
                if (!byName.ContainsKey(readyName) || !byName.ContainsKey(manifestName))
                {
                    continue;
                }

                var localManifest = Path.Combine(stageDir, manifestName);
                try
                {
                    await cloud.DownloadFileAsync($"{remoteSnapshots}/{manifestName}", localManifest, cancellationToken);
                    var manifest = JsonSerializer.Deserialize<WorldManifest>(File.ReadAllText(localManifest), JsonOptions);
                    if (manifest is null)
                    {
                        continue;
                    }

                    var isCurrentDevice = !string.IsNullOrWhiteSpace(deviceId) &&
                                          !string.IsNullOrWhiteSpace(manifest.DeviceId) &&
                                          string.Equals(manifest.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase);

                    results.Add(new RemoteSnapshotInfo(
                        McworldName: item.Name,
                        ManifestName: manifestName,
                        ReadyName: readyName,
                        Platform: string.IsNullOrWhiteSpace(manifest.Platform) ? "unknown" : manifest.Platform,
                        DeviceId: manifest.DeviceId,
                        DeviceName: manifest.DeviceName,
                        CreatedAt: manifest.CreatedAt,
                        ModifiedAt: item.ModifiedAt,
                        SizeBytes: manifest.Snapshot.SizeBytes > 0 ? manifest.Snapshot.SizeBytes : item.SizeBytes,
                        IsCurrentDevice: isCurrentDevice,
                        CloudWorldName: worldName,
                        WorldDisplayName: !string.IsNullOrWhiteSpace(manifest.World.DisplayName)
                            ? manifest.World.DisplayName
                            : manifest.World.Name));
                }
                catch
                {
                    // Skip unreadable/malformed manifests when listing; strict validation occurs during ImportAsync.
                }
            }

            return results
                .OrderByDescending(s => DateTimeOffset.TryParse(s.CreatedAt, out var dt) ? dt : s.ModifiedAt)
                .ThenByDescending(s => s.ModifiedAt)
                .ToList();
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
        CancellationToken cancellationToken = default,
        string? targetMcworldName = null,
        IProgress<OperationPhaseUpdate>? phaseProgress = null)
    {
        var worldPath = RequireValidWorldAndClosedGame(settings);
        var worldName = RequireCloudWorldName(settings);

        if (!await cloud.IsConnectedAsync(cancellationToken))
        {
            throw new InvalidOperationException($"Cloud provider '{cloud.DisplayName}' is not connected.");
        }

        var totalSteps = settings.CreateLocalBackup ? 5 : 4;
        var step = 0;

        var remoteSnapshots = $"MinecraftSync/{worldName}/snapshots";
        var remoteArchive = $"MinecraftSync/{worldName}/archive";
        log.Report($"[Import] Listing remote snapshots in '{remoteSnapshots}'...");
        var entries = await cloud.ListRemoteFilesAsync(remoteSnapshots, cancellationToken);

        var byName = entries.ToDictionary(e => e.Name, StringComparer.Ordinal);
        var mcworlds = entries
            .Where(e => e.Name.EndsWith(".mcworld", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.ModifiedAt)
            .ToList();

        if (mcworlds.Count == 0)
        {
            throw new InvalidOperationException($"No .mcworld files found in '{remoteSnapshots}'.");
        }

        var readyCandidates = new List<RemoteFileEntry>();
        var skippedIncomplete = new List<string>();
        foreach (var item in mcworlds)
        {
            if (byName.ContainsKey($"{item.Name}.READY"))
            {
                readyCandidates.Add(item);
            }
            else
            {
                skippedIncomplete.Add(item.Name);
            }
        }

        if (readyCandidates.Count == 0)
        {
            throw new InvalidOperationException($"Found .mcworld files ({string.Join(", ", skippedIncomplete)}), but none have a .READY marker.");
        }
        if (skippedIncomplete.Count > 0)
        {
            log.Report($"[Import] Warning: skipped incomplete packages without .READY: {string.Join(", ", skippedIncomplete)}");
        }

        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
        var stageDir = Path.Combine(Path.GetTempPath(), $"WMSync_Import_{stamp}");
        Directory.CreateDirectory(stageDir);

        try
        {
            var currentDeviceId = settings.DeviceId?.Trim() ?? string.Empty;
            RemoteFileEntry? selected = null;
            WorldManifest? selectedManifest = null;
            string? selectedLocalManifest = null;

            if (!string.IsNullOrWhiteSpace(targetMcworldName))
            {
                selected = readyCandidates.FirstOrDefault(c =>
                    string.Equals(c.Name, targetMcworldName, StringComparison.OrdinalIgnoreCase));
                if (selected is null)
                {
                    throw new InvalidOperationException($"Selected snapshot '{targetMcworldName}' is no longer ready in '{remoteSnapshots}'.");
                }

                var targetManifestName = $"{selected.Name}.manifest.json";
                if (!byName.ContainsKey(targetManifestName))
                {
                    throw new InvalidDataException($"Missing required '{targetManifestName}' alongside '{selected.Name}.READY'.");
                }

                selectedLocalManifest = Path.Combine(stageDir, targetManifestName);
                await cloud.DownloadFileAsync($"{remoteSnapshots}/{targetManifestName}", selectedLocalManifest, cancellationToken);
                selectedManifest = JsonSerializer.Deserialize<WorldManifest>(File.ReadAllText(selectedLocalManifest), JsonOptions)
                    ?? throw new InvalidDataException($"Malformed manifest '{targetManifestName}'.");
            }
            else
            {
                var ownDeviceSkipped = 0;
                foreach (var candidate in readyCandidates)
                {
                    var candidateManifestName = $"{candidate.Name}.manifest.json";
                    if (!byName.ContainsKey(candidateManifestName))
                    {
                        throw new InvalidDataException($"Missing required '{candidateManifestName}' alongside '{candidate.Name}.READY'.");
                    }

                    var candidateLocalManifest = Path.Combine(stageDir, candidateManifestName);
                    await cloud.DownloadFileAsync($"{remoteSnapshots}/{candidateManifestName}", candidateLocalManifest, cancellationToken);
                    var manifest = JsonSerializer.Deserialize<WorldManifest>(File.ReadAllText(candidateLocalManifest), JsonOptions)
                        ?? throw new InvalidDataException($"Malformed manifest '{candidateManifestName}'.");

                    var isOwnDevice = !string.IsNullOrWhiteSpace(currentDeviceId) &&
                                      !string.IsNullOrWhiteSpace(manifest.DeviceId) &&
                                      string.Equals(manifest.DeviceId, currentDeviceId, StringComparison.OrdinalIgnoreCase);

                    if (isOwnDevice)
                    {
                        ownDeviceSkipped++;
                        continue;
                    }

                    selected = candidate;
                    selectedManifest = manifest;
                    selectedLocalManifest = candidateLocalManifest;
                    break;
                }

                if (selected is null || selectedManifest is null || selectedLocalManifest is null)
                {
                    throw new InvalidOperationException(
                        $"Only snapshots from this device ({ownDeviceSkipped}) were found in '{remoteSnapshots}'. Nothing new from other devices to import.");
                }
            }

            var mcworldName = selected.Name;
            var manifestName = $"{mcworldName}.manifest.json";
            var readyName = $"{mcworldName}.READY";

            var originLabel = !string.IsNullOrWhiteSpace(selectedManifest.DeviceName)
                ? selectedManifest.DeviceName
                : selectedManifest.Platform;
            log.Report($"[Import] Selected snapshot from '{originLabel}' ({selectedManifest.Platform}, id: {selectedManifest.DeviceId ?? "legacy"}, created: {selectedManifest.CreatedAt}).");

            var localMcworld = Path.Combine(stageDir, mcworldName);
            var localManifest = selectedLocalManifest;
            var localReady = Path.Combine(stageDir, readyName);

            phaseProgress?.Report(new OperationPhaseUpdate(++step, totalSteps, "PhaseDownloading"));
            log.Report($"[Import] Downloading {mcworldName} and READY...");
            await cloud.DownloadFileAsync($"{remoteSnapshots}/{mcworldName}", localMcworld, cancellationToken);
            await cloud.DownloadFileAsync($"{remoteSnapshots}/{readyName}", localReady, cancellationToken);

            phaseProgress?.Report(new OperationPhaseUpdate(++step, totalSteps, "PhaseVerifyingPackage"));
            log.Report("[Import] Verifying v0.3.2 contract (SHA-256, size, and ZIP structure)...");
            await Task.Run(() =>
            {
                _pkg.VerifyPackageContract(localMcworld, localManifest, localReady, requireContract: true);
                _pkg.AssertZipReadable(localMcworld);
            }, cancellationToken);

            if (settings.CreateLocalBackup)
            {
                phaseProgress?.Report(new OperationPhaseUpdate(++step, totalSteps, "PhaseCreatingBackup"));
                await Task.Run(() => CreateTimestampedBackup(worldPath, settings, stamp, log, cancellationToken), cancellationToken);
            }

            phaseProgress?.Report(new OperationPhaseUpdate(++step, totalSteps, "PhaseInstallingWorld"));
            var recoveryPath = Path.Combine(settings.BackupsRoot, worldName, "ImportRecovery");
            log.Report($"[Import] Updating durable ImportRecovery at '{recoveryPath}'...");
            await Task.Run(() => _pkg.UpdateImportRecovery(worldPath, recoveryPath, stamp, cancellationToken), cancellationToken);

            log.Report("[Import] Installing world with rollback protection...");
            await Task.Run(() => _pkg.ImportMcworldSafely(localMcworld, worldPath, stamp), cancellationToken);

            phaseProgress?.Report(new OperationPhaseUpdate(++step, totalSteps, "PhaseArchivingCloud"));
            try
            {
                if (settings.ArchiveImportedSnapshots)
                {
                    log.Report($"[Import] Archiving remote snapshot to '{remoteArchive}'...");
                    await cloud.EnsureDirectoryAsync(remoteArchive, cancellationToken);
                    var baseArchived = $"{Path.GetFileNameWithoutExtension(mcworldName)}_{stamp}.mcworld";
                    await cloud.MoveRemoteFileAsync($"{remoteSnapshots}/{mcworldName}", $"{remoteArchive}/{baseArchived}", cancellationToken);
                    await cloud.MoveRemoteFileAsync($"{remoteSnapshots}/{manifestName}", $"{remoteArchive}/{baseArchived}.manifest.json", cancellationToken);
                    await cloud.MoveRemoteFileAsync($"{remoteSnapshots}/{readyName}", $"{remoteArchive}/{baseArchived}.READY", cancellationToken);

                    await PruneArchiveAsync(remoteArchive, Math.Max(1, settings.KeepArchivedSnapshots), cloud, log, cancellationToken);
                }
                else
                {
                    log.Report("[Import] Cloud archiving is disabled; removing imported snapshot from 'snapshots'...");
                    await cloud.DeleteRemoteFileAsync($"{remoteSnapshots}/{mcworldName}", cancellationToken);
                    await cloud.DeleteRemoteFileAsync($"{remoteSnapshots}/{manifestName}", cancellationToken);
                    await cloud.DeleteRemoteFileAsync($"{remoteSnapshots}/{readyName}", cancellationToken);
                }
            }
            catch (Exception ex)
            {
                log.Report($"[Import] Warning: world imported, but remote cleanup failed: {ex.Message}");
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

    public async Task<string> ImportAsNewWorldAsync(
        AppSettings settings,
        ICloudStorageProvider cloud,
        string cloudWorldName,
        string worldsRootDirectory,
        IProgress<string> log,
        CancellationToken cancellationToken = default,
        string? targetMcworldName = null,
        IProgress<OperationPhaseUpdate>? phaseProgress = null)
    {
        var runningProcess = _pkg.GetRunningMinecraftProcessInfo();
        if (runningProcess is not null)
        {
            throw new InvalidOperationException($"Minecraft appears to be running ({runningProcess}). Close the game completely before syncing.");
        }

        if (string.IsNullOrWhiteSpace(worldsRootDirectory) || !Directory.Exists(worldsRootDirectory))
        {
            throw new DirectoryNotFoundException($"Minecraft worlds directory does not exist: {worldsRootDirectory}");
        }

        var worldName = ValidateCloudWorldName(cloudWorldName);
        if (!await cloud.IsConnectedAsync(cancellationToken))
        {
            throw new InvalidOperationException($"Cloud provider '{cloud.DisplayName}' is not connected.");
        }

        var remoteSnapshots = $"MinecraftSync/{worldName}/snapshots";
        var remoteArchive = $"MinecraftSync/{worldName}/archive";
        log.Report($"[Import] Listing remote snapshots in '{remoteSnapshots}'...");
        var entries = await cloud.ListRemoteFilesAsync(remoteSnapshots, cancellationToken);

        var byName = entries.ToDictionary(e => e.Name, StringComparer.Ordinal);
        var readyCandidates = entries
            .Where(e => e.Name.EndsWith(".mcworld", StringComparison.OrdinalIgnoreCase) &&
                        byName.ContainsKey($"{e.Name}.READY"))
            .OrderByDescending(e => e.ModifiedAt)
            .ToList();

        if (readyCandidates.Count == 0)
        {
            throw new InvalidOperationException($"No .READY snapshots found in '{remoteSnapshots}'.");
        }

        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
        var stageDir = Path.Combine(Path.GetTempPath(), $"WMSync_ImportNew_{stamp}");
        Directory.CreateDirectory(stageDir);

        try
        {
            RemoteFileEntry? selected = null;
            WorldManifest? selectedManifest = null;
            string? selectedLocalManifest = null;
            var currentDeviceId = settings.DeviceId?.Trim() ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(targetMcworldName))
            {
                selected = readyCandidates.FirstOrDefault(c =>
                    string.Equals(c.Name, targetMcworldName, StringComparison.OrdinalIgnoreCase));
                if (selected is null)
                {
                    throw new InvalidOperationException($"Selected snapshot '{targetMcworldName}' is no longer ready in '{remoteSnapshots}'.");
                }

                var targetManifestName = $"{selected.Name}.manifest.json";
                if (!byName.ContainsKey(targetManifestName))
                {
                    throw new InvalidDataException($"Missing required '{targetManifestName}' alongside '{selected.Name}.READY'.");
                }

                selectedLocalManifest = Path.Combine(stageDir, targetManifestName);
                await cloud.DownloadFileAsync($"{remoteSnapshots}/{targetManifestName}", selectedLocalManifest, cancellationToken);
                selectedManifest = JsonSerializer.Deserialize<WorldManifest>(File.ReadAllText(selectedLocalManifest), JsonOptions)
                    ?? throw new InvalidDataException($"Malformed manifest '{targetManifestName}'.");
            }
            else
            {
                foreach (var candidate in readyCandidates)
                {
                    var candidateManifestName = $"{candidate.Name}.manifest.json";
                    if (!byName.ContainsKey(candidateManifestName))
                    {
                        throw new InvalidDataException($"Missing required '{candidateManifestName}' alongside '{candidate.Name}.READY'.");
                    }

                    var candidateLocalManifest = Path.Combine(stageDir, candidateManifestName);
                    await cloud.DownloadFileAsync($"{remoteSnapshots}/{candidateManifestName}", candidateLocalManifest, cancellationToken);
                    var manifest = JsonSerializer.Deserialize<WorldManifest>(File.ReadAllText(candidateLocalManifest), JsonOptions)
                        ?? throw new InvalidDataException($"Malformed manifest '{candidateManifestName}'.");

                    var isOwnDevice = !string.IsNullOrWhiteSpace(currentDeviceId) &&
                                      !string.IsNullOrWhiteSpace(manifest.DeviceId) &&
                                      string.Equals(manifest.DeviceId, currentDeviceId, StringComparison.OrdinalIgnoreCase);
                    if (isOwnDevice)
                    {
                        continue;
                    }

                    selected = candidate;
                    selectedManifest = manifest;
                    selectedLocalManifest = candidateLocalManifest;
                    break;
                }

                if (selected is null || selectedManifest is null || selectedLocalManifest is null)
                {
                    throw new InvalidOperationException($"No snapshot from another device was found in '{remoteSnapshots}'.");
                }
            }

            var mcworldName = selected.Name;
            var manifestName = $"{mcworldName}.manifest.json";
            var readyName = $"{mcworldName}.READY";

            var localMcworld = Path.Combine(stageDir, mcworldName);
            var localManifest = selectedLocalManifest;
            var localReady = Path.Combine(stageDir, readyName);

            phaseProgress?.Report(new OperationPhaseUpdate(1, 4, "PhaseDownloading"));
            log.Report($"[Import] Downloading {mcworldName} and READY...");
            await cloud.DownloadFileAsync($"{remoteSnapshots}/{mcworldName}", localMcworld, cancellationToken);
            await cloud.DownloadFileAsync($"{remoteSnapshots}/{readyName}", localReady, cancellationToken);

            phaseProgress?.Report(new OperationPhaseUpdate(2, 4, "PhaseVerifyingPackage"));
            log.Report("[Import] Verifying v0.3.2 contract (SHA-256, size, and ZIP structure)...");
            await Task.Run(() =>
            {
                _pkg.VerifyPackageContract(localMcworld, localManifest, localReady, requireContract: true);
                _pkg.AssertZipReadable(localMcworld);
            }, cancellationToken);

            var safeTag = UnsafeTagChars.Replace(worldName, string.Empty);
            if (string.IsNullOrWhiteSpace(safeTag)) safeTag = "World";
            if (safeTag.Length > 16) safeTag = safeTag[..16];

            var newFolderName = $"WMSync_{safeTag}_{Guid.NewGuid().ToString("N")[..6]}";
            var newWorldPath = Path.Combine(worldsRootDirectory, newFolderName);

            phaseProgress?.Report(new OperationPhaseUpdate(3, 4, "PhaseInstallingWorld"));
            log.Report($"[Import] Creating new local world folder '{newFolderName}'...");
            await Task.Run(() => _pkg.ExtractMcworldToNewFolder(localMcworld, newWorldPath, stamp), cancellationToken);

            phaseProgress?.Report(new OperationPhaseUpdate(4, 4, "PhaseArchivingCloud"));
            try
            {
                if (settings.ArchiveImportedSnapshots)
                {
                    log.Report($"[Import] Archiving remote snapshot to '{remoteArchive}'...");
                    await cloud.EnsureDirectoryAsync(remoteArchive, cancellationToken);
                    var baseArchived = $"{Path.GetFileNameWithoutExtension(mcworldName)}_{stamp}.mcworld";
                    await cloud.MoveRemoteFileAsync($"{remoteSnapshots}/{mcworldName}", $"{remoteArchive}/{baseArchived}", cancellationToken);
                    await cloud.MoveRemoteFileAsync($"{remoteSnapshots}/{manifestName}", $"{remoteArchive}/{baseArchived}.manifest.json", cancellationToken);
                    await cloud.MoveRemoteFileAsync($"{remoteSnapshots}/{readyName}", $"{remoteArchive}/{baseArchived}.READY", cancellationToken);
                    await PruneArchiveAsync(remoteArchive, Math.Max(1, settings.KeepArchivedSnapshots), cloud, log, cancellationToken);
                }
                else
                {
                    log.Report("[Import] Cloud archiving is disabled; removing imported snapshot from 'snapshots'...");
                    await cloud.DeleteRemoteFileAsync($"{remoteSnapshots}/{mcworldName}", cancellationToken);
                    await cloud.DeleteRemoteFileAsync($"{remoteSnapshots}/{manifestName}", cancellationToken);
                    await cloud.DeleteRemoteFileAsync($"{remoteSnapshots}/{readyName}", cancellationToken);
                }
            }
            catch (Exception ex)
            {
                log.Report($"[Import] Warning: new world imported, but remote cleanup failed: {ex.Message}");
            }

            settings.WorldCloudMappings ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            settings.WorldCloudMappings[WorldNameHelper.NormalizeWorldPath(newWorldPath)] = worldName;
            settings.SelectedWorldPath = newWorldPath;
            settings.CloudWorldName = worldName;

            log.Report($"[Import] Imported '{worldName}' as new local world: {newWorldPath}");
            return newWorldPath;
        }
        finally
        {
            if (Directory.Exists(stageDir))
            {
                try { Directory.Delete(stageDir, recursive: true); } catch { }
            }
        }
    }

    private static async Task PrunePreviousOwnDeviceSnapshotsAsync(
        string remoteSnapshots,
        string keepMcworldLeaf,
        string deviceId,
        string stageDir,
        ICloudStorageProvider cloud,
        IProgress<string> log,
        CancellationToken cancellationToken)
    {
        var entries = await cloud.ListRemoteFilesAsync(remoteSnapshots, cancellationToken);
        var byName = entries.ToDictionary(e => e.Name, StringComparer.Ordinal);
        var others = entries
            .Where(e => e.Name.EndsWith(".mcworld", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(e.Name, keepMcworldLeaf, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var oldMcworld in others)
        {
            var manifestName = $"{oldMcworld.Name}.manifest.json";
            if (!byName.ContainsKey(manifestName))
            {
                continue;
            }

            var localManifest = Path.Combine(stageDir, $"prune_{manifestName}");
            try
            {
                await cloud.DownloadFileAsync($"{remoteSnapshots}/{manifestName}", localManifest, cancellationToken);
                var manifest = JsonSerializer.Deserialize<WorldManifest>(File.ReadAllText(localManifest), JsonOptions);
                if (manifest is null ||
                    string.IsNullOrWhiteSpace(manifest.DeviceId) ||
                    !string.Equals(manifest.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                await cloud.DeleteRemoteFileAsync($"{remoteSnapshots}/{oldMcworld.Name}", cancellationToken);
                await cloud.DeleteRemoteFileAsync($"{remoteSnapshots}/{manifestName}", cancellationToken);
                var readyName = $"{oldMcworld.Name}.READY";
                if (byName.ContainsKey(readyName))
                {
                    await cloud.DeleteRemoteFileAsync($"{remoteSnapshots}/{readyName}", cancellationToken);
                }
                log.Report($"[Publish] Replaced previous snapshot from this device: {oldMcworld.Name}");
            }
            catch (Exception ex)
            {
                log.Report($"[Publish] Warning: skipped cleanup of '{oldMcworld.Name}': {ex.Message}");
            }
        }
    }

    private static async Task PruneArchiveAsync(
        string remoteArchive,
        int keepCount,
        ICloudStorageProvider cloud,
        IProgress<string> log,
        CancellationToken cancellationToken)
    {
        var existing = await cloud.ListRemoteFilesAsync(remoteArchive, cancellationToken);
        var mcworlds = existing
            .Where(e => e.Name.EndsWith(".mcworld", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.ModifiedAt)
            .ThenByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (mcworlds.Count <= keepCount)
        {
            return;
        }

        var keepSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var keepItem in mcworlds.Take(keepCount))
        {
            keepSet.Add(keepItem.Name);
            keepSet.Add($"{keepItem.Name}.manifest.json");
            keepSet.Add($"{keepItem.Name}.READY");
        }

        var prunedFiles = 0;
        foreach (var entry in existing)
        {
            if (!keepSet.Contains(entry.Name))
            {
                await cloud.DeleteRemoteFileAsync($"{remoteArchive}/{entry.Name}", cancellationToken);
                prunedFiles++;
            }
        }

        if (prunedFiles > 0)
        {
            log.Report($"[Import] Pruned {prunedFiles} old file(s) from archive, keeping latest {keepCount} snapshot(s).");
        }
    }

    private static string EnsureDeviceId(AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.DeviceId))
        {
            settings.DeviceId = Guid.NewGuid().ToString("N")[..12];
        }
        return settings.DeviceId.Trim();
    }

    private static string BuildDeviceTag(string deviceName, string deviceId)
    {
        var cleanedName = UnsafeTagChars.Replace(deviceName, string.Empty);
        if (string.IsNullOrWhiteSpace(cleanedName))
        {
            cleanedName = "pc";
        }
        if (cleanedName.Length > 16)
        {
            cleanedName = cleanedName[..16];
        }

        var shortId = deviceId.Length >= 6 ? deviceId[..6] : deviceId;
        if (string.IsNullOrWhiteSpace(shortId))
        {
            shortId = "local";
        }

        return $"{cleanedName}_{shortId}";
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
        => ValidateCloudWorldName(settings.CloudWorldName);

    private static string ValidateCloudWorldName(string? rawName)
    {
        var name = (rawName ?? string.Empty).Trim();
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
