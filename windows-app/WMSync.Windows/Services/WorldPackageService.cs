using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using WMSync.Windows.Models;

namespace WMSync.Windows.Services;

/// <summary>
/// Handles Bedrock world validation, SHA-256 fingerprinting, .mcworld packaging,
/// strict v0.3.2 contract verification, ImportRecovery staged swap, and safe import.
/// </summary>
public sealed partial class WorldPackageService
{
    private static readonly Regex Sha256Regex = MySha256Regex();
    private static readonly Regex BackupFolderRegex = MyBackupFolderRegex();

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex MySha256Regex();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}(-\d+)?$")]
    private static partial Regex MyBackupFolderRegex();

    public void AssertWorldValid(string worldPath)
    {
        if (!Directory.Exists(worldPath))
        {
            throw new DirectoryNotFoundException($"World folder does not exist: {worldPath}");
        }

        var levelDat = Path.Combine(worldPath, "level.dat");
        var dbDir = Path.Combine(worldPath, "db");
        if (!File.Exists(levelDat) || !Directory.Exists(dbDir))
        {
            throw new InvalidOperationException($"Folder is not a valid Bedrock world (missing level.dat or db/): {worldPath}");
        }
    }

    public string? GetRunningMinecraftProcessInfo()
    {
        // Only check the actual Bedrock game process ("Minecraft.Windows"), not the launcher ("Minecraft.exe").
        var currentPid = Environment.ProcessId;
        var processes = Process.GetProcessesByName("Minecraft.Windows");
        try
        {
            foreach (var proc in processes)
            {
                if (proc.Id != currentPid)
                {
                    return $"{proc.ProcessName} (PID {proc.Id})";
                }
            }
            return null;
        }
        finally
        {
            foreach (var proc in processes)
            {
                proc.Dispose();
            }
        }
    }

    public bool IsMinecraftRunning() => GetRunningMinecraftProcessInfo() is not null;

    public void CopyWorldVerified(string source, string destination, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AssertWorldValid(source);
        if (Directory.Exists(destination) || File.Exists(destination))
        {
            throw new IOException($"Destination already exists and will not be overwritten: {destination}");
        }

        CopyDirectoryRecursive(source, destination, cancellationToken);
        AssertWorldValid(destination);
        AssertWorldsMatch(source, destination, cancellationToken);
    }

    public void AssertWorldsMatch(string source, string destination, CancellationToken cancellationToken = default)
    {
        var srcFiles = GetFingerprint(source, cancellationToken);
        var dstFiles = GetFingerprint(destination, cancellationToken);

        if (srcFiles.Count != dstFiles.Count)
        {
            throw new InvalidDataException($"World verification failed: file count mismatch ({srcFiles.Count} vs {dstFiles.Count}).");
        }

        for (var i = 0; i < srcFiles.Count; i++)
        {
            if (!string.Equals(srcFiles[i].RelativePath, dstFiles[i].RelativePath, StringComparison.Ordinal) ||
                srcFiles[i].Length != dstFiles[i].Length ||
                !string.Equals(srcFiles[i].Sha256, dstFiles[i].Sha256, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"World verification failed at file: {srcFiles[i].RelativePath}");
            }
        }
    }

    public void CreateVerifiedMcworld(string sourceWorld, string destinationFile, string workRoot, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AssertWorldValid(sourceWorld);
        if (File.Exists(destinationFile))
        {
            throw new IOException($"Target .mcworld already exists: {destinationFile}");
        }

        var zipPath = Path.ChangeExtension(destinationFile, ".zip");
        var verifyDir = Path.Combine(workRoot, $"verify_mcworld_{Guid.NewGuid():N}");
        try
        {
            ZipFile.CreateFromDirectory(sourceWorld, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
            cancellationToken.ThrowIfCancellationRequested();
            ZipFile.ExtractToDirectory(zipPath, verifyDir);
            var verifiedRoot = FindWorldRoot(verifyDir);
            AssertWorldsMatch(sourceWorld, verifiedRoot, cancellationToken);
            File.Move(zipPath, destinationFile);
        }
        finally
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);
            DeleteDirectoryForce(verifyDir);
        }
    }

    public bool VerifyZipReadable(string archivePath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(archivePath);
            var entries = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
            var hasLevelDat = entries.Any(e => e.Equals("level.dat", StringComparison.OrdinalIgnoreCase) || e.EndsWith("/level.dat", StringComparison.OrdinalIgnoreCase));
            var hasDb = entries.Any(e => e.StartsWith("db/", StringComparison.OrdinalIgnoreCase) || e.Contains("/db/", StringComparison.OrdinalIgnoreCase));
            return hasLevelDat && hasDb;
        }
        catch
        {
            return false;
        }
    }

    public void AssertZipReadable(string archivePath)
    {
        if (!VerifyZipReadable(archivePath))
        {
            throw new InvalidDataException($"The .mcworld archive is invalid or incomplete (missing level.dat or db/): {archivePath}");
        }
    }

    public void VerifyPackageContract(string archivePath, string? manifestPath, string? readyPath, bool requireContract)
    {
        var archiveLeaf = Path.GetFileName(archivePath);
        var hasReady = !string.IsNullOrEmpty(readyPath) && File.Exists(readyPath);
        var hasManifest = !string.IsNullOrEmpty(manifestPath) && File.Exists(manifestPath);

        if (requireContract)
        {
            if (!hasReady) throw new InvalidDataException($"Missing required .READY marker for '{archiveLeaf}'.");
            if (!hasManifest) throw new InvalidDataException($"Missing required .manifest.json for '{archiveLeaf}'.");
        }
        else if (!hasReady && !hasManifest)
        {
            return;
        }

        string? expectedSha = null;
        long? expectedSize = null;

        if (hasReady)
        {
            var ready = JsonSerializer.Deserialize<ReadyMarker>(File.ReadAllText(readyPath!))
                ?? throw new InvalidDataException("Empty or invalid .READY JSON.");

            if (!string.Equals(ready.Status, "READY", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Invalid .READY status: '{ready.Status}'.");
            }
            if (!string.IsNullOrWhiteSpace(ready.Filename) && !string.Equals(ready.Filename, archiveLeaf, StringComparison.Ordinal))
            {
                throw new InvalidDataException($".READY filename '{ready.Filename}' does not match '{archiveLeaf}'.");
            }
            if (requireContract && !IsValidSha256(ready.Sha256))
            {
                throw new InvalidDataException(".READY marker does not contain a valid 64-hex sha256.");
            }
            if (!string.IsNullOrWhiteSpace(ready.Sha256))
            {
                if (!IsValidSha256(ready.Sha256)) throw new InvalidDataException("Invalid sha256 format in .READY.");
                expectedSha = ready.Sha256;
            }
        }

        if (hasManifest)
        {
            var manifest = JsonSerializer.Deserialize<WorldManifest>(File.ReadAllText(manifestPath!))
                ?? throw new InvalidDataException("Empty or invalid .manifest.json.");

            if (manifest.Snapshot is null)
            {
                throw new InvalidDataException("Missing 'snapshot' section in .manifest.json.");
            }
            if (!string.IsNullOrWhiteSpace(manifest.Snapshot.Filename) && !string.Equals(manifest.Snapshot.Filename, archiveLeaf, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"manifest snapshot.filename '{manifest.Snapshot.Filename}' does not match '{archiveLeaf}'.");
            }
            if (requireContract)
            {
                if (!IsValidSha256(manifest.Snapshot.Sha256))
                {
                    throw new InvalidDataException(".manifest.json does not contain a valid snapshot.sha256.");
                }
                if (manifest.Snapshot.SizeBytes <= 0)
                {
                    throw new InvalidDataException(".manifest.json does not contain a valid snapshot.size_bytes (> 0).");
                }
            }
            if (!string.IsNullOrWhiteSpace(manifest.Snapshot.Sha256))
            {
                if (!IsValidSha256(manifest.Snapshot.Sha256)) throw new InvalidDataException("Invalid snapshot.sha256 format.");
                if (expectedSha is not null && !string.Equals(expectedSha, manifest.Snapshot.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("SHA-256 mismatch between .READY and .manifest.json.");
                }
                expectedSha = manifest.Snapshot.Sha256;
            }
            if (manifest.Snapshot.SizeBytes > 0)
            {
                expectedSize = manifest.Snapshot.SizeBytes;
            }
        }

        if (expectedSize.HasValue)
        {
            var actualSize = new FileInfo(archivePath).Length;
            if (actualSize != expectedSize.Value)
            {
                throw new InvalidDataException($"Archive size ({actualSize} bytes) does not match manifest ({expectedSize.Value} bytes).");
            }
        }

        if (!string.IsNullOrWhiteSpace(expectedSha))
        {
            var actualSha = ComputeSha256(archivePath);
            if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Archive SHA-256 mismatch. Expected {expectedSha}, got {actualSha}.");
            }
        }
    }

    public void UpdateImportRecovery(string sourceWorld, string recoveryPath, string stamp, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var parent = Path.GetDirectoryName(recoveryPath)
            ?? throw new InvalidOperationException("Invalid ImportRecovery path.");
        Directory.CreateDirectory(parent);

        var pendingPath = Path.Combine(parent, $".pending_ImportRecovery_{stamp}");
        var previousPath = Path.Combine(parent, $".previous_ImportRecovery_{stamp}");

        try
        {
            CopyWorldVerified(sourceWorld, pendingPath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(recoveryPath))
            {
                MoveDirectoryWithRetry(recoveryPath, previousPath);
            }

            try
            {
                MoveDirectoryWithRetry(pendingPath, recoveryPath);
            }
            catch
            {
                if (Directory.Exists(previousPath) && !Directory.Exists(recoveryPath))
                {
                    MoveDirectoryWithRetry(previousPath, recoveryPath);
                }
                throw;
            }

            DeleteDirectoryForce(previousPath);
        }
        finally
        {
            DeleteDirectoryForce(pendingPath);
        }
    }

    public void ImportMcworldSafely(string archivePath, string destinationWorld, string stamp)
    {
        var parent = Path.GetDirectoryName(destinationWorld)
            ?? throw new InvalidOperationException("Invalid destination world path.");
        var stageRoot = Path.Combine(parent, $".minecraft_import_{stamp}");
        var extractRoot = Path.Combine(stageRoot, "extracted");
        var stageWorld = Path.Combine(stageRoot, "validated_world");
        var previousWorld = Path.Combine(parent, $".minecraft_previous_{stamp}");
        var originalMoved = false;

        Directory.CreateDirectory(extractRoot);
        try
        {
            ZipFile.ExtractToDirectory(archivePath, extractRoot);
            var sourceRoot = FindWorldRoot(extractRoot);
            CopyWorldVerified(sourceRoot, stageWorld);

            MoveDirectoryWithRetry(destinationWorld, previousWorld);
            originalMoved = true;

            try
            {
                CopyWorldVerified(stageWorld, destinationWorld);
            }
            catch
            {
                if (originalMoved && Directory.Exists(destinationWorld))
                {
                    try { DeleteDirectoryForce(destinationWorld); } catch { }
                }
                if (originalMoved && Directory.Exists(previousWorld))
                {
                    MoveDirectoryWithRetry(previousWorld, destinationWorld);
                    originalMoved = false;
                }
                throw;
            }

            if (Directory.Exists(previousWorld))
            {
                DeleteDirectoryForce(previousWorld);
                originalMoved = false;
            }
        }
        catch
        {
            if (originalMoved && Directory.Exists(previousWorld) && !Directory.Exists(destinationWorld))
            {
                try { Directory.Move(previousWorld, destinationWorld); } catch { }
            }
            throw;
        }
        finally
        {
            try { DeleteDirectoryForce(stageRoot); } catch { }
        }
    }

    public void ExtractMcworldToNewFolder(string archivePath, string destinationWorld, string stamp)
    {
        var parent = Path.GetDirectoryName(destinationWorld)
            ?? throw new InvalidOperationException("Invalid destination world path.");
        if (Directory.Exists(destinationWorld))
        {
            throw new IOException($"Destination world folder already exists: {destinationWorld}");
        }

        Directory.CreateDirectory(parent);
        var stageRoot = Path.Combine(parent, $".minecraft_import_new_{stamp}");
        var extractRoot = Path.Combine(stageRoot, "extracted");
        var stageWorld = Path.Combine(stageRoot, "validated_world");
        Directory.CreateDirectory(extractRoot);

        try
        {
            ZipFile.ExtractToDirectory(archivePath, extractRoot);
            var sourceRoot = FindWorldRoot(extractRoot);
            CopyWorldVerified(sourceRoot, stageWorld);
            MoveDirectoryWithRetry(stageWorld, destinationWorld);
            AssertWorldValid(destinationWorld);
        }
        finally
        {
            try { DeleteDirectoryForce(stageRoot); } catch { }
        }
    }

    public void RestoreWorldFromFolderSafely(string backupFolderPath, string destinationWorld, string stamp, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AssertWorldValid(backupFolderPath);

        var parent = Path.GetDirectoryName(destinationWorld)
            ?? throw new InvalidOperationException("Invalid destination world path.");
        var stageRoot = Path.Combine(parent, $".minecraft_restore_{stamp}");
        var stageWorld = Path.Combine(stageRoot, "validated_world");
        var previousWorld = Path.Combine(parent, $".minecraft_previous_{stamp}");
        var originalMoved = false;

        Directory.CreateDirectory(stageRoot);
        try
        {
            CopyWorldVerified(backupFolderPath, stageWorld, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (Directory.Exists(destinationWorld))
            {
                MoveDirectoryWithRetry(destinationWorld, previousWorld);
                originalMoved = true;
            }

            try
            {
                CopyWorldVerified(stageWorld, destinationWorld, cancellationToken);
            }
            catch
            {
                if (originalMoved && Directory.Exists(destinationWorld))
                {
                    try { DeleteDirectoryForce(destinationWorld); } catch { }
                }
                if (originalMoved && Directory.Exists(previousWorld))
                {
                    MoveDirectoryWithRetry(previousWorld, destinationWorld);
                    originalMoved = false;
                }
                throw;
            }

            if (originalMoved && Directory.Exists(previousWorld))
            {
                DeleteDirectoryForce(previousWorld);
                originalMoved = false;
            }
        }
        catch
        {
            if (originalMoved && Directory.Exists(previousWorld) && !Directory.Exists(destinationWorld))
            {
                try { Directory.Move(previousWorld, destinationWorld); } catch { }
            }
            throw;
        }
        finally
        {
            try { DeleteDirectoryForce(stageRoot); } catch { }
        }
    }

    public int PruneOldBackups(string backupsDir, int keep)
    {
        if (!Directory.Exists(backupsDir))
        {
            return 0;
        }

        var validFolders = Directory.GetDirectories(backupsDir)
            .Select(d => new DirectoryInfo(d))
            .Where(di => BackupFolderRegex.IsMatch(di.Name) &&
                         File.Exists(Path.Combine(di.FullName, "level.dat")) &&
                         Directory.Exists(Path.Combine(di.FullName, "db")))
            .OrderByDescending(di => di.Name, StringComparer.Ordinal)
            .ToList();

        var toDelete = validFolders.Skip(keep).ToList();
        foreach (var old in toDelete)
        {
            DeleteDirectoryForce(old.FullName);
        }
        return toDelete.Count;
    }

    public static void MoveDirectoryWithRetry(string sourceDir, string destinationDir, int maxAttempts = 5)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(sourceDir, destinationDir);
                return;
            }
            catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < maxAttempts)
            {
                Thread.Sleep(200 * attempt);
            }
        }
    }

    public static void DeleteDirectoryForce(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }
        foreach (var dir in Directory.GetDirectories(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(dir, FileAttributes.Directory);
        }
        File.SetAttributes(path, FileAttributes.Directory);
        Directory.Delete(path, recursive: true);
    }

    public string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var hashBytes = SHA256.HashData(stream);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    private static bool IsValidSha256(string? value)
        => !string.IsNullOrWhiteSpace(value) && Sha256Regex.IsMatch(value);

    private static string FindWorldRoot(string rootPath)
    {
        if (File.Exists(Path.Combine(rootPath, "level.dat")) && Directory.Exists(Path.Combine(rootPath, "db")))
        {
            return rootPath;
        }

        var candidates = Directory.GetDirectories(rootPath, "*", SearchOption.AllDirectories)
            .Where(d => File.Exists(Path.Combine(d, "level.dat")) && Directory.Exists(Path.Combine(d, "db")))
            .ToList();

        if (candidates.Count == 0)
        {
            throw new InvalidDataException("Archive does not contain a valid Bedrock world (missing level.dat and db/).");
        }
        if (candidates.Count > 1)
        {
            throw new InvalidDataException("Archive contains multiple world folders; aborting to avoid ambiguity.");
        }
        return candidates[0];
    }

    private static List<(string RelativePath, long Length, string Sha256)> GetFingerprint(string rootPath, CancellationToken cancellationToken = default)
    {
        var files = Directory.GetFiles(rootPath, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        if (files.Count == 0)
        {
            throw new InvalidDataException($"No files found inside world folder: {rootPath}");
        }

        var list = new List<(string, long, string)>(files.Count);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(rootPath, file);
            var len = new FileInfo(file).Length;
            using var stream = File.OpenRead(file);
            var sha = Convert.ToHexString(SHA256.HashData(stream));
            list.Add((rel, len, sha));
        }
        return list;
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destinationDir, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destFile = Path.Combine(destinationDir, Path.GetFileName(file));
            File.Copy(file, destFile, overwrite: false);
        }
        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destSub = Path.Combine(destinationDir, Path.GetFileName(dir));
            CopyDirectoryRecursive(dir, destSub, cancellationToken);
        }
    }
}
