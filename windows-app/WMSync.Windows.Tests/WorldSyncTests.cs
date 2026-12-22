using System.IO;
using System.IO.Compression;
using System.Text.Json;
using WMSync.Windows.Models;
using WMSync.Windows.Services;
using WMSync.Windows.Tests.Fakes;
using Xunit;

namespace WMSync.Windows.Tests;

public sealed class WorldSyncTests : IDisposable
{
    private readonly string _root;
    private readonly string _worldDir;
    private readonly string _backupsRoot;
    private readonly string _recoveryDir;
    private readonly string _remoteRoot;
    private readonly FakeCloudStorageProvider _cloud;
    private readonly WorldPackageService _pkg = new();
    private readonly WorldSyncService _sync;
    private readonly IProgress<string> _nullLog = new Progress<string>(_ => { });

    public WorldSyncTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"WMSync_Tests_{Guid.NewGuid():N}");
        _worldDir = Path.Combine(_root, "worlds", "TestWorldFolder");
        _backupsRoot = Path.Combine(_root, "backups");
        _recoveryDir = Path.Combine(_backupsRoot, "MyWorld", "ImportRecovery");
        _remoteRoot = Path.Combine(_root, "remote");

        CreateWorldFiles(_worldDir, "WORLD_ACTIVE");
        CreateWorldFiles(_recoveryDir, "RECOVERY_PREVIOUS");

        _cloud = new FakeCloudStorageProvider(_remoteRoot);
        _sync = new WorldSyncService(_pkg);
    }

    public void Dispose()
    {
        ForceDeleteDirectory(_root);
    }

    private AppSettings CreateSettings(
        string worldName = "MyWorld",
        bool createBackup = false,
        string deviceId = "win-pc-1",
        string deviceName = "PC-Main",
        bool archiveImported = true,
        int keepArchived = 1) => new()
    {
        SelectedWorldPath = _worldDir,
        CloudWorldName = worldName,
        BackupsRoot = _backupsRoot,
        KeepLocalBackups = 2,
        CreateLocalBackup = createBackup,
        DeviceId = deviceId,
        DeviceName = deviceName,
        ArchiveImportedSnapshots = archiveImported,
        KeepArchivedSnapshots = keepArchived
    };

    private static void CreateWorldFiles(string dir, string tag, bool includeEmptySubdir = false)
    {
        Directory.CreateDirectory(Path.Combine(dir, "db"));
        File.WriteAllText(Path.Combine(dir, "level.dat"), tag);
        File.WriteAllText(Path.Combine(dir, "levelname.txt"), tag);
        File.WriteAllText(Path.Combine(dir, "db", "000001.ldb"), $"DB_{tag}");
        if (includeEmptySubdir)
        {
            Directory.CreateDirectory(Path.Combine(dir, "resource_packs"));
        }
    }

    private string CreateMcworldArchive(string fileName, string tag, bool validZip = true, bool nestedFolder = false, bool missingDb = false)
    {
        var outPath = Path.Combine(_root, "staging", fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);

        if (!validZip)
        {
            File.WriteAllText(outPath, "CORRUPT_NOT_A_ZIP");
            return outPath;
        }

        var src = Path.Combine(_root, "pack_" + Guid.NewGuid().ToString("N"));
        var worldRoot = nestedFolder ? Path.Combine(src, "NestedWorld") : src;
        if (missingDb)
        {
            Directory.CreateDirectory(worldRoot);
            File.WriteAllText(Path.Combine(worldRoot, "level.dat"), tag);
        }
        else
        {
            CreateWorldFiles(worldRoot, tag);
        }

        ZipFile.CreateFromDirectory(src, outPath);
        ForceDeleteDirectory(src);
        return outPath;
    }

    private void SeedSnapshot(string fileName, string localMcworld, string? manifestJson, string? readyJson)
    {
        var snapshots = _cloud.Resolve("MinecraftSync/MyWorld/snapshots");
        Directory.CreateDirectory(snapshots);
        File.Copy(localMcworld, Path.Combine(snapshots, fileName), overwrite: true);
        if (manifestJson is not null)
        {
            File.WriteAllText(Path.Combine(snapshots, $"{fileName}.manifest.json"), manifestJson);
        }
        if (readyJson is not null)
        {
            File.WriteAllText(Path.Combine(snapshots, $"{fileName}.READY"), readyJson);
        }
    }

    private void AssertActiveAndRecoveryUntouched()
    {
        Assert.Equal("WORLD_ACTIVE", File.ReadAllText(Path.Combine(_worldDir, "level.dat")));
        Assert.Equal("RECOVERY_PREVIOUS", File.ReadAllText(Path.Combine(_recoveryDir, "level.dat")));
    }

    [Fact]
    public async Task Import_Fails_WhenReadyMissing()
    {
        var pkg = CreateMcworldArchive("caseA.mcworld", "NEW_WORLD");
        SeedSnapshot("caseA.mcworld", pkg, null, null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Import_Fails_WhenManifestMissing()
    {
        var pkg = CreateMcworldArchive("caseB.mcworld", "NEW_WORLD");
        var sha = _pkg.ComputeSha256(pkg);
        var ready = JsonSerializer.Serialize(new ReadyMarker("READY", 1, "caseB.mcworld", sha, "caseB.mcworld.manifest.json", "2026-12-19T00:00:00Z"));
        SeedSnapshot("caseB.mcworld", pkg, null, ready);

        await Assert.ThrowsAsync<InvalidDataException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Import_Fails_WhenSizeBytesMismatch()
    {
        var pkg = CreateMcworldArchive("caseC.mcworld", "NEW_WORLD");
        var sha = _pkg.ComputeSha256(pkg);
        var ready = JsonSerializer.Serialize(new ReadyMarker("READY", 1, "caseC.mcworld", sha, "caseC.mcworld.manifest.json", "2026-12-19T00:00:00Z"));
        var manifest = JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("caseC.mcworld", 999999, sha), "android-dev-1", "Tablet"));
        SeedSnapshot("caseC.mcworld", pkg, manifest, ready);

        await Assert.ThrowsAsync<InvalidDataException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Import_Fails_WhenSha256Wrong()
    {
        var pkg = CreateMcworldArchive("caseD.mcworld", "NEW_WORLD");
        var size = new FileInfo(pkg).Length;
        var badSha = new string('0', 64);
        var ready = JsonSerializer.Serialize(new ReadyMarker("READY", 1, "caseD.mcworld", badSha, "caseD.mcworld.manifest.json", "2026-12-19T00:00:00Z"));
        var manifest = JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("caseD.mcworld", size, badSha), "android-dev-1", "Tablet"));
        SeedSnapshot("caseD.mcworld", pkg, manifest, ready);

        await Assert.ThrowsAsync<InvalidDataException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Import_Fails_WhenReadyAndManifestShaMismatch()
    {
        var pkg = CreateMcworldArchive("caseMismatch.mcworld", "NEW_WORLD");
        var sha = _pkg.ComputeSha256(pkg);
        var size = new FileInfo(pkg).Length;
        var ready = JsonSerializer.Serialize(new ReadyMarker("READY", 1, "caseMismatch.mcworld", new string('a', 64), "caseMismatch.mcworld.manifest.json", "2026-12-19T00:00:00Z"));
        var manifest = JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("caseMismatch.mcworld", size, sha), "android-dev-1", "Tablet"));
        SeedSnapshot("caseMismatch.mcworld", pkg, manifest, ready);

        await Assert.ThrowsAsync<InvalidDataException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Import_Fails_WhenManifestMalformedJson()
    {
        var pkg = CreateMcworldArchive("caseE.mcworld", "NEW_WORLD");
        var sha = _pkg.ComputeSha256(pkg);
        var ready = JsonSerializer.Serialize(new ReadyMarker("READY", 1, "caseE.mcworld", sha, "caseE.mcworld.manifest.json", "2026-12-19T00:00:00Z"));
        SeedSnapshot("caseE.mcworld", pkg, "{ invalid json", ready);

        await Assert.ThrowsAnyAsync<JsonException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Import_Fails_WhenReadyFilenameMismatch()
    {
        var pkg = CreateMcworldArchive("caseName.mcworld", "NEW_WORLD");
        var sha = _pkg.ComputeSha256(pkg);
        var size = new FileInfo(pkg).Length;
        var ready = JsonSerializer.Serialize(new ReadyMarker("READY", 1, "other.mcworld", sha, "caseName.mcworld.manifest.json", "2026-12-19T00:00:00Z"));
        var manifest = JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("caseName.mcworld", size, sha), "android-dev-1", "Tablet"));
        SeedSnapshot("caseName.mcworld", pkg, manifest, ready);

        await Assert.ThrowsAsync<InvalidDataException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Import_Fails_WhenArchiveCorruptOrIncomplete_EvenWithMatchingHash(bool validZip, bool missingDb)
    {
        var pkg = CreateMcworldArchive("caseF.mcworld", "NEW_WORLD", validZip: validZip, missingDb: missingDb);
        var sha = _pkg.ComputeSha256(pkg);
        var size = new FileInfo(pkg).Length;
        var ready = JsonSerializer.Serialize(new ReadyMarker("READY", 1, "caseF.mcworld", sha, "caseF.mcworld.manifest.json", "2026-12-19T00:00:00Z"));
        var manifest = JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("caseF.mcworld", size, sha), "android-dev-1", "Tablet"));
        SeedSnapshot("caseF.mcworld", pkg, manifest, ready);

        await Assert.ThrowsAsync<InvalidDataException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Publish_And_RepeatedImports_WorkEndToEnd()
    {
        // 1. Publish active world (with local backup enabled)
        await _sync.PublishAsync(CreateSettings(createBackup: true), _cloud, _nullLog);
        var snapshotsDir = _cloud.Resolve("MinecraftSync/MyWorld/snapshots");
        Assert.Equal(3, Directory.GetFiles(snapshotsDir).Length);

        // 2. Import first package from another device (nested world folder inside ZIP)
        var pkg1 = CreateMcworldArchive("import1.mcworld", "WORLD_V2", validZip: true, nestedFolder: true);
        var sha1 = _pkg.ComputeSha256(pkg1);
        var size1 = new FileInfo(pkg1).Length;
        SeedSnapshot(
            "import1.mcworld",
            pkg1,
            JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("import1.mcworld", size1, sha1), "android-dev-1", "Tablet")),
            JsonSerializer.Serialize(new ReadyMarker("READY", 1, "import1.mcworld", sha1, "import1.mcworld.manifest.json", "2026-12-19T00:00:00Z")));

        await _sync.ImportAsync(CreateSettings(), _cloud, _nullLog);
        Assert.Equal("WORLD_V2", File.ReadAllText(Path.Combine(_worldDir, "level.dat")));
        Assert.Equal("WORLD_ACTIVE", File.ReadAllText(Path.Combine(_recoveryDir, "level.dat")));
        // Own Windows snapshot remains intact in snapshots/; imported Android snapshot moved to archive/
        Assert.Equal(3, Directory.GetFiles(snapshotsDir).Length);
        Assert.Equal(3, Directory.GetFiles(_cloud.Resolve("MinecraftSync/MyWorld/archive")).Length);

        // 3. Second import in a row (keeps latest 1 archived snapshot = 3 files)
        var pkg2 = CreateMcworldArchive("import2.mcworld", "WORLD_V3");
        var sha2 = _pkg.ComputeSha256(pkg2);
        var size2 = new FileInfo(pkg2).Length;
        SeedSnapshot(
            "import2.mcworld",
            pkg2,
            JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:01:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("import2.mcworld", size2, sha2), "android-dev-1", "Tablet")),
            JsonSerializer.Serialize(new ReadyMarker("READY", 1, "import2.mcworld", sha2, "import2.mcworld.manifest.json", "2026-12-19T00:01:00Z")));

        await _sync.ImportAsync(CreateSettings(), _cloud, _nullLog);
        Assert.Equal("WORLD_V3", File.ReadAllText(Path.Combine(_worldDir, "level.dat")));
        Assert.Equal("WORLD_V2", File.ReadAllText(Path.Combine(_recoveryDir, "level.dat")));
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(_recoveryDir)!, ".previous_ImportRecovery_*"));
        var archiveFiles = Directory.GetFiles(_cloud.Resolve("MinecraftSync/MyWorld/archive"));
        Assert.Equal(3, archiveFiles.Length);
        Assert.All(archiveFiles, f => Assert.StartsWith("import2_", Path.GetFileName(f)));
    }

    [Fact]
    public async Task Import_Succeeds_EvenWithReadOnlyFilesInWorldAndRecovery()
    {
        File.SetAttributes(Path.Combine(_worldDir, "level.dat"), FileAttributes.ReadOnly);
        File.SetAttributes(Path.Combine(_recoveryDir, "level.dat"), FileAttributes.ReadOnly);

        var pkg = CreateMcworldArchive("ro.mcworld", "WORLD_RO_OK");
        var sha = _pkg.ComputeSha256(pkg);
        var size = new FileInfo(pkg).Length;
        SeedSnapshot(
            "ro.mcworld",
            pkg,
            JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("ro.mcworld", size, sha), "android-dev-1", "Tablet")),
            JsonSerializer.Serialize(new ReadyMarker("READY", 1, "ro.mcworld", sha, "ro.mcworld.manifest.json", "2026-12-19T00:00:00Z")));

        await _sync.ImportAsync(CreateSettings(), _cloud, _nullLog);
        Assert.Equal("WORLD_RO_OK", File.ReadAllText(Path.Combine(_worldDir, "level.dat")));
        Assert.Equal("WORLD_ACTIVE", File.ReadAllText(Path.Combine(_recoveryDir, "level.dat")));
    }

    [Fact]
    public async Task Publish_SupportsSpacesAndEmptySubdirs_AndRejectsPathTraversalWorldName()
    {
        var spacedWorld = Path.Combine(_root, "worlds", "My World (Test) #1");
        CreateWorldFiles(spacedWorld, "SPACED", includeEmptySubdir: true);

        var okSettings = new AppSettings
        {
            SelectedWorldPath = spacedWorld,
            CloudWorldName = "My World (Test) #1",
            BackupsRoot = _backupsRoot,
            CreateLocalBackup = true,
            DeviceId = "win-pc-1",
            DeviceName = "PC-Main"
        };
        await _sync.PublishAsync(okSettings, _cloud, _nullLog);
        Assert.Equal(3, Directory.GetFiles(_cloud.Resolve("MinecraftSync/My World (Test) #1/snapshots")).Length);

        var badSettings = CreateSettings(worldName: "../escape");
        await Assert.ThrowsAsync<ArgumentException>(() => _sync.PublishAsync(badSettings, _cloud, _nullLog));
    }

    [Fact]
    public async Task Publish_ReplacesOnlyOwnDeviceSnapshot_AndPreservesOtherDevices()
    {
        var pc1 = CreateSettings(deviceId: "win-pc-1", deviceName: "PC-Desk");
        var pc2 = CreateSettings(deviceId: "win-pc-2", deviceName: "PC-Laptop");

        await _sync.PublishAsync(pc1, _cloud, _nullLog);
        await Task.Delay(25);
        await _sync.PublishAsync(pc2, _cloud, _nullLog);
        await Task.Delay(25);
        await _sync.PublishAsync(pc1, _cloud, _nullLog);

        var snapshots = await _sync.ListRemoteSnapshotsAsync(pc1, _cloud);
        Assert.Equal(2, snapshots.Count);
        Assert.Contains(snapshots, s => s.DeviceId == "win-pc-1" && s.IsCurrentDevice);
        Assert.Contains(snapshots, s => s.DeviceId == "win-pc-2" && !s.IsCurrentDevice);
    }

    [Fact]
    public async Task Import_IgnoresOwnDeviceSnapshot_AndAllowsTargetingSpecificOtherDevice()
    {
        var pc1 = CreateSettings(deviceId: "win-pc-1", deviceName: "PC-Desk");
        await _sync.PublishAsync(pc1, _cloud, _nullLog);

        // Only own snapshot exists -> Import should refuse to re-import itself
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sync.ImportAsync(pc1, _cloud, _nullLog));

        // Seed two distinct other devices (second PC + Android tablet)
        var pkgPc2 = CreateMcworldArchive("from_pc2.mcworld", "WORLD_PC2");
        var shaPc2 = _pkg.ComputeSha256(pkgPc2);
        var sizePc2 = new FileInfo(pkgPc2).Length;
        SeedSnapshot(
            "from_pc2.mcworld",
            pkgPc2,
            JsonSerializer.Serialize(new WorldManifest(1, "windows_publish", "2026-12-20T10:00:00Z", "windows", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("from_pc2.mcworld", sizePc2, shaPc2), "win-pc-2", "PC-Laptop")),
            JsonSerializer.Serialize(new ReadyMarker("READY", 1, "from_pc2.mcworld", shaPc2, "from_pc2.mcworld.manifest.json", "2026-12-20T10:00:00Z")));

        var pkgAnd = CreateMcworldArchive("from_android.mcworld", "WORLD_ANDROID");
        var shaAnd = _pkg.ComputeSha256(pkgAnd);
        var sizeAnd = new FileInfo(pkgAnd).Length;
        SeedSnapshot(
            "from_android.mcworld",
            pkgAnd,
            JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-20T11:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("from_android.mcworld", sizeAnd, shaAnd), "android-1", "Pixel")),
            JsonSerializer.Serialize(new ReadyMarker("READY", 1, "from_android.mcworld", shaAnd, "from_android.mcworld.manifest.json", "2026-12-20T11:00:00Z")));

        await _sync.ImportAsync(pc1, _cloud, _nullLog, targetMcworldName: "from_pc2.mcworld");
        Assert.Equal("WORLD_PC2", File.ReadAllText(Path.Combine(_worldDir, "level.dat")));

        var remaining = await _sync.ListRemoteSnapshotsAsync(pc1, _cloud);
        Assert.Equal(2, remaining.Count);
        Assert.Contains(remaining, s => s.McworldName == "from_android.mcworld");
    }

    [Fact]
    public async Task Import_RespectsArchiveRetentionLimit_AndDisabledArchiveOption()
    {
        var keep2 = CreateSettings(archiveImported: true, keepArchived: 2);
        for (var i = 1; i <= 3; i++)
        {
            var file = $"a{i}.mcworld";
            var pkg = CreateMcworldArchive(file, $"V{i}");
            var sha = _pkg.ComputeSha256(pkg);
            var size = new FileInfo(pkg).Length;
            SeedSnapshot(
                file,
                pkg,
                JsonSerializer.Serialize(new WorldManifest(1, "android_export", $"2026-12-20T1{i}:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo(file, size, sha), "android-1", "Tablet")),
                JsonSerializer.Serialize(new ReadyMarker("READY", 1, file, sha, $"{file}.manifest.json", $"2026-12-20T1{i}:00:00Z")));
            await _sync.ImportAsync(keep2, _cloud, _nullLog);
            await Task.Delay(15);
        }

        var archiveDir = _cloud.Resolve("MinecraftSync/MyWorld/archive");
        Assert.Equal(6, Directory.GetFiles(archiveDir).Length); // 2 snapshots * 3 files

        // With archive disabled, imported snapshot is removed from snapshots/ and archive/ is untouched
        var noArchive = CreateSettings(archiveImported: false);
        var noArchFile = "no_arch.mcworld";
        var pkgNoArch = CreateMcworldArchive(noArchFile, "V4");
        var shaNoArch = _pkg.ComputeSha256(pkgNoArch);
        var sizeNoArch = new FileInfo(pkgNoArch).Length;
        SeedSnapshot(
            noArchFile,
            pkgNoArch,
            JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-20T19:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo(noArchFile, sizeNoArch, shaNoArch), "android-1", "Tablet")),
            JsonSerializer.Serialize(new ReadyMarker("READY", 1, noArchFile, shaNoArch, $"{noArchFile}.manifest.json", "2026-12-20T19:00:00Z")));

        await _sync.ImportAsync(noArchive, _cloud, _nullLog);
        Assert.Equal("V4", File.ReadAllText(Path.Combine(_worldDir, "level.dat")));
        Assert.Empty(Directory.GetFiles(_cloud.Resolve("MinecraftSync/MyWorld/snapshots")));
        Assert.Equal(6, Directory.GetFiles(archiveDir).Length);
    }

    [Fact]
    public void PruneOldBackups_KeepsExactCount_AndIgnoresNonBackupFolders()
    {
        var initialDir = Path.Combine(_backupsRoot, "MyWorld", "initial");
        CreateWorldFiles(Path.Combine(initialDir, "2026-12-01_10-00-00-000"), "B1");
        CreateWorldFiles(Path.Combine(initialDir, "2026-12-02_10-00-00-000"), "B2");
        CreateWorldFiles(Path.Combine(initialDir, "2026-12-03_10-00-00-000"), "B3");
        CreateWorldFiles(Path.Combine(initialDir, "CustomManualFolder"), "MANUAL");

        var deleted = _pkg.PruneOldBackups(initialDir, keep: 2);
        Assert.Equal(1, deleted);
        Assert.False(Directory.Exists(Path.Combine(initialDir, "2026-12-01_10-00-00-000")));
        Assert.True(Directory.Exists(Path.Combine(initialDir, "2026-12-02_10-00-00-000")));
        Assert.True(Directory.Exists(Path.Combine(initialDir, "2026-12-03_10-00-00-000")));
        Assert.True(Directory.Exists(Path.Combine(initialDir, "CustomManualFolder")));
    }

    [Fact]
    public void GetWorldDisplayName_ReadsLevelNameTxt_AndFallsBackToFolderName()
    {
        var namedDir = Path.Combine(_root, "worlds", "AbCdEfGh123=");
        CreateWorldFiles(namedDir, "RAW_TAG");
        File.WriteAllText(Path.Combine(namedDir, "levelname.txt"), "  Survival Realm  ");
        Assert.Equal("Survival Realm", WorldDiscoveryService.GetWorldDisplayName(namedDir));

        var noTxtDir = Path.Combine(_root, "worlds", "PlainFolderId");
        Directory.CreateDirectory(noTxtDir);
        Assert.Equal("PlainFolderId", WorldDiscoveryService.GetWorldDisplayName(noTxtDir));
    }

    [Fact]
    public void LocalizationService_SupportsAllSevenLanguagesWithCompleteKeys()
    {
        var expectedLangs = new[] { "en", "es", "pt", "it", "ru", "zh", "ja" };
        Assert.Equal(expectedLangs.Length, LocalizationService.SupportedLanguages.Count);

        var allKeys = LocalizationService.GetAllKeysForValidation();
        foreach (var lang in expectedLangs)
        {
            foreach (var key in allKeys)
            {
                Assert.True(LocalizationService.HasKey(lang, key), $"Missing key '{key}' in language '{lang}'");
            }
        }
    }

    [Fact]
    public async Task Backup_ThrowsOperationCanceled_AndLeavesNoPendingFolders()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _sync.BackupAsync(CreateSettings(createBackup: true), _nullLog, cts.Token));

        var initialDir = Path.Combine(_backupsRoot, "MyWorld", "initial");
        if (Directory.Exists(initialDir))
        {
            Assert.Empty(Directory.GetDirectories(initialDir, ".pending_*"));
        }
    }

    [Fact]
    public void ErrorHelper_ClassifiesCommonErrorsWithActionableSolutions()
    {
        var loc = new LocalizationService();
        loc.SetLanguage("es");

        var mc = ErrorHelper.Classify(new InvalidOperationException("Minecraft appears to be running (Minecraft.Windows (PID 123))."), loc);
        Assert.Contains("abierto", mc.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(mc.Solution);

        var access = ErrorHelper.Classify(new UnauthorizedAccessException("Access to the path 'C:\\OneDrive\\x' is denied."), loc);
        Assert.Contains("bloqueado", access.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OneDrive", access.Solution, StringComparison.OrdinalIgnoreCase);

        var rclone = ErrorHelper.Classify(new FileNotFoundException("rclone.exe was not found."), loc);
        Assert.Contains("rclone.exe", rclone.Summary, StringComparison.OrdinalIgnoreCase);

        var pkg = ErrorHelper.Classify(new InvalidDataException("Archive SHA-256 mismatch."), loc);
        Assert.Contains("integridad", pkg.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WorldNameHelper_ResolvesDistinctCloudNamesForDuplicateDisplayNames()
    {
        var worldA = Path.Combine(_root, "worlds", "AlphaFolder1");
        var worldB = Path.Combine(_root, "worlds", "BravoFolder2");
        var discovered = new List<DiscoveredWorld>
        {
            new("My World", "AlphaFolder1", worldA, null),
            new("My World", "BravoFolder2", worldB, null)
        };

        var settings = new AppSettings();
        var nameA = WorldNameHelper.ResolveCloudWorldName(settings, worldA, "My World", discovered);
        var nameB = WorldNameHelper.ResolveCloudWorldName(settings, worldB, "My World", discovered);

        Assert.NotEqual(nameA, nameB);
        Assert.StartsWith("My World_", nameA);
        Assert.StartsWith("My World_", nameB);

        // Existing mapping must be preserved on subsequent calls.
        settings.WorldCloudMappings[worldA] = "CustomLinkedA";
        Assert.Equal("CustomLinkedA", WorldNameHelper.ResolveCloudWorldName(settings, worldA, "My World", discovered));
    }

    [Fact]
    public async Task Publish_TwoDifferentWorldsFromSameDevice_DoNotOverwriteEachOther()
    {
        var worldADir = Path.Combine(_root, "worlds", "WorldAFolder");
        var worldBDir = Path.Combine(_root, "worlds", "WorldBFolder");
        CreateWorldFiles(worldADir, "Survival Alpha");
        CreateWorldFiles(worldBDir, "Creative Beta");

        var settingsA = new AppSettings
        {
            SelectedWorldPath = worldADir,
            CloudWorldName = "Survival Alpha",
            BackupsRoot = _backupsRoot,
            CreateLocalBackup = true,
            DeviceId = "win-same-pc",
            DeviceName = "PC-Main"
        };
        var settingsB = new AppSettings
        {
            SelectedWorldPath = worldBDir,
            CloudWorldName = "Creative Beta",
            BackupsRoot = _backupsRoot,
            CreateLocalBackup = true,
            DeviceId = "win-same-pc",
            DeviceName = "PC-Main"
        };

        await _sync.PublishAsync(settingsA, _cloud, _nullLog);
        await _sync.PublishAsync(settingsB, _cloud, _nullLog);

        Assert.Equal(3, Directory.GetFiles(_cloud.Resolve("MinecraftSync/Survival Alpha/snapshots")).Length);
        Assert.Equal(3, Directory.GetFiles(_cloud.Resolve("MinecraftSync/Creative Beta/snapshots")).Length);
        Assert.Single(Directory.GetDirectories(Path.Combine(_backupsRoot, "Survival Alpha", "initial")));
        Assert.Single(Directory.GetDirectories(Path.Combine(_backupsRoot, "Creative Beta", "initial")));
    }

    [Fact]
    public async Task ListCloudWorlds_And_ImportAsNewWorld_CreatesAndLinksNewWorldWithoutTouchingExisting()
    {
        var worldsRoot = Path.Combine(_root, "worlds");
        var pkgA = CreateMcworldArchive("remote_other.mcworld", "REMOTE_OTHER_WORLD");
        var shaA = _pkg.ComputeSha256(pkgA);
        var sizeA = new FileInfo(pkgA).Length;

        var cloudDir = _cloud.Resolve("MinecraftSync/RemoteAdventure/snapshots");
        Directory.CreateDirectory(cloudDir);
        File.Copy(pkgA, Path.Combine(cloudDir, "remote_other.mcworld"), overwrite: true);
        File.WriteAllText(
            Path.Combine(cloudDir, "remote_other.mcworld.manifest.json"),
            JsonSerializer.Serialize(new WorldManifest(
                1,
                "android_export",
                "2026-12-22T12:00:00Z",
                "android",
                new WorldMetadata("RemoteAdventure", "androidFolder", "Remote Adventure"),
                new SnapshotInfo("remote_other.mcworld", sizeA, shaA),
                "android-dev-9",
                "Phone")));
        File.WriteAllText(
            Path.Combine(cloudDir, "remote_other.mcworld.READY"),
            JsonSerializer.Serialize(new ReadyMarker(
                "READY",
                1,
                "remote_other.mcworld",
                shaA,
                "remote_other.mcworld.manifest.json",
                "2026-12-22T12:00:00Z")));

        var settings = CreateSettings(worldName: "MyWorld", deviceId: "win-pc-1");
        var cloudWorlds = await _sync.ListCloudWorldsAsync(_cloud);
        Assert.Contains("RemoteAdventure", cloudWorlds);

        var allSnaps = await _sync.ListAllRemoteSnapshotsAsync(settings, _cloud);
        var target = Assert.Single(allSnaps, s => s.CloudWorldName == "RemoteAdventure");
        Assert.Equal("Remote Adventure", target.WorldDisplayName);

        var newPath = await _sync.ImportAsNewWorldAsync(settings, _cloud, target.CloudWorldName, worldsRoot, _nullLog, targetMcworldName: target.McworldName);
        Assert.True(Directory.Exists(newPath));
        Assert.Equal("REMOTE_OTHER_WORLD", File.ReadAllText(Path.Combine(newPath, "level.dat")));
        Assert.Equal("WORLD_ACTIVE", File.ReadAllText(Path.Combine(_worldDir, "level.dat")));
        Assert.Equal("RemoteAdventure", settings.WorldCloudMappings[WorldNameHelper.NormalizeWorldPath(newPath)]);
    }

    [Fact]
    public void ListLocalBackups_ReturnsImportRecoveryFirst_AndTimestampedBackupsDescending()
    {
        var initialDir = Path.Combine(_backupsRoot, "MyWorld", "initial");
        CreateWorldFiles(Path.Combine(initialDir, "2026-12-10_08-00-00-000"), "B_OLD");
        CreateWorldFiles(Path.Combine(initialDir, "2026-12-12_18-30-00-000"), "B_NEW");
        CreateWorldFiles(Path.Combine(initialDir, ".pending_ignored"), "PENDING");

        var backups = _sync.ListLocalBackups(CreateSettings());
        Assert.Equal(3, backups.Count);
        Assert.True(backups[0].IsImportRecovery);
        Assert.Equal("ImportRecovery", backups[0].Name);
        Assert.False(backups[1].IsImportRecovery);
        Assert.Equal("2026-12-12_18-30-00-000", backups[1].Name);
        Assert.Equal("2026-12-10_08-00-00-000", backups[2].Name);
    }

    [Fact]
    public async Task RestoreLocalBackup_ReplacesActiveWorldSafely_AndVerifiesFiles()
    {
        await _sync.RestoreLocalBackupAsync(CreateSettings(), _recoveryDir, _nullLog);
        Assert.Equal("RECOVERY_PREVIOUS", File.ReadAllText(Path.Combine(_worldDir, "level.dat")));
        Assert.Equal("DB_RECOVERY_PREVIOUS", File.ReadAllText(Path.Combine(_worldDir, "db", "000001.ldb")));
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(_worldDir)!, ".minecraft_restore_*"));
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(_worldDir)!, ".minecraft_previous_*"));
    }

    [Fact]
    public async Task RestoreLocalBackup_FailsWithoutTouchingWorld_WhenBackupInvalid()
    {
        var invalidBackup = Path.Combine(_backupsRoot, "MyWorld", "initial", "bad_folder");
        Directory.CreateDirectory(invalidBackup);
        File.WriteAllText(Path.Combine(invalidBackup, "readme.txt"), "not a world");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _sync.RestoreLocalBackupAsync(CreateSettings(), invalidBackup, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Publish_ReportsOrderedOperationPhases()
    {
        var phases = new List<OperationPhaseUpdate>();
        var progress = new Progress<OperationPhaseUpdate>(p => phases.Add(p));

        await _sync.PublishAsync(CreateSettings(createBackup: true), _cloud, _nullLog, phaseProgress: progress);
        await Task.Delay(50);

        Assert.Equal(5, phases.Count);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, phases.Select(p => p.CurrentStep).ToArray());
        Assert.All(phases, p => Assert.Equal(5, p.TotalSteps));
        Assert.Equal("PhaseCreatingBackup", phases[0].PhaseKey);
        Assert.Equal("PhasePackaging", phases[1].PhaseKey);
        Assert.Equal("PhaseUploading", phases[2].PhaseKey);
        Assert.Equal("PhaseVerifyingCloud", phases[3].PhaseKey);
        Assert.Equal("PhaseCleaningCloud", phases[4].PhaseKey);
    }

    [Fact]
    public void RcloneCloudStorageProvider_ManagedPath_PointsToLocalAppDataTools()
    {
        var path = RcloneCloudStorageProvider.GetManagedRclonePath();
        Assert.EndsWith(Path.Combine("WMSync", "tools", "rclone.exe"), path, StringComparison.OrdinalIgnoreCase);
    }

    private static void ForceDeleteDirectory(string path)
    {
        if (!Directory.Exists(path)) return;
        foreach (var file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }
        Directory.Delete(path, recursive: true);
    }
}
