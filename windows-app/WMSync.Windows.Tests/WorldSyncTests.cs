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

    private AppSettings CreateSettings(string worldName = "MyWorld", bool createBackup = false) => new()
    {
        SelectedWorldPath = _worldDir,
        CloudWorldName = worldName,
        BackupsRoot = _backupsRoot,
        KeepLocalBackups = 2,
        CreateLocalBackup = createBackup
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

    private void SeedIncoming(string fileName, string localMcworld, string? manifestJson, string? readyJson)
    {
        var incoming = _cloud.Resolve("MinecraftSync/MyWorld/incoming");
        Directory.CreateDirectory(incoming);
        File.Copy(localMcworld, Path.Combine(incoming, fileName), overwrite: true);
        if (manifestJson is not null)
        {
            File.WriteAllText(Path.Combine(incoming, $"{fileName}.manifest.json"), manifestJson);
        }
        if (readyJson is not null)
        {
            File.WriteAllText(Path.Combine(incoming, $"{fileName}.READY"), readyJson);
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
        SeedIncoming("caseA.mcworld", pkg, null, null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Import_Fails_WhenManifestMissing()
    {
        var pkg = CreateMcworldArchive("caseB.mcworld", "NEW_WORLD");
        var sha = _pkg.ComputeSha256(pkg);
        var ready = JsonSerializer.Serialize(new ReadyMarker("READY", 1, "caseB.mcworld", sha, "caseB.mcworld.manifest.json", "2026-12-19T00:00:00Z"));
        SeedIncoming("caseB.mcworld", pkg, null, ready);

        await Assert.ThrowsAsync<InvalidDataException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Import_Fails_WhenSizeBytesMismatch()
    {
        var pkg = CreateMcworldArchive("caseC.mcworld", "NEW_WORLD");
        var sha = _pkg.ComputeSha256(pkg);
        var ready = JsonSerializer.Serialize(new ReadyMarker("READY", 1, "caseC.mcworld", sha, "caseC.mcworld.manifest.json", "2026-12-19T00:00:00Z"));
        var manifest = JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("caseC.mcworld", 999999, sha)));
        SeedIncoming("caseC.mcworld", pkg, manifest, ready);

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
        var manifest = JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("caseD.mcworld", size, badSha)));
        SeedIncoming("caseD.mcworld", pkg, manifest, ready);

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
        var manifest = JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("caseMismatch.mcworld", size, sha)));
        SeedIncoming("caseMismatch.mcworld", pkg, manifest, ready);

        await Assert.ThrowsAsync<InvalidDataException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Import_Fails_WhenManifestMalformedJson()
    {
        var pkg = CreateMcworldArchive("caseE.mcworld", "NEW_WORLD");
        var sha = _pkg.ComputeSha256(pkg);
        var ready = JsonSerializer.Serialize(new ReadyMarker("READY", 1, "caseE.mcworld", sha, "caseE.mcworld.manifest.json", "2026-12-19T00:00:00Z"));
        SeedIncoming("caseE.mcworld", pkg, "{ invalid json", ready);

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
        var manifest = JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("caseName.mcworld", size, sha)));
        SeedIncoming("caseName.mcworld", pkg, manifest, ready);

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
        var manifest = JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("caseF.mcworld", size, sha)));
        SeedIncoming("caseF.mcworld", pkg, manifest, ready);

        await Assert.ThrowsAsync<InvalidDataException>(() => _sync.ImportAsync(CreateSettings(), _cloud, _nullLog));
        AssertActiveAndRecoveryUntouched();
    }

    [Fact]
    public async Task Publish_And_RepeatedImports_WorkEndToEnd()
    {
        // 1. Publish active world (with local backup enabled)
        await _sync.PublishAsync(CreateSettings(createBackup: true), _cloud, _nullLog);
        var releasesDir = _cloud.Resolve("MinecraftSync/MyWorld/releases");
        Assert.Equal(3, Directory.GetFiles(releasesDir).Length);

        // 2. Import first package (nested world folder inside ZIP)
        var pkg1 = CreateMcworldArchive("import1.mcworld", "WORLD_V2", validZip: true, nestedFolder: true);
        var sha1 = _pkg.ComputeSha256(pkg1);
        var size1 = new FileInfo(pkg1).Length;
        SeedIncoming(
            "import1.mcworld",
            pkg1,
            JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("import1.mcworld", size1, sha1))),
            JsonSerializer.Serialize(new ReadyMarker("READY", 1, "import1.mcworld", sha1, "import1.mcworld.manifest.json", "2026-12-19T00:00:00Z")));

        await _sync.ImportAsync(CreateSettings(), _cloud, _nullLog);
        Assert.Equal("WORLD_V2", File.ReadAllText(Path.Combine(_worldDir, "level.dat")));
        Assert.Equal("WORLD_ACTIVE", File.ReadAllText(Path.Combine(_recoveryDir, "level.dat")));
        Assert.Empty(Directory.GetFiles(_cloud.Resolve("MinecraftSync/MyWorld/incoming")));
        Assert.Equal(3, Directory.GetFiles(_cloud.Resolve("MinecraftSync/MyWorld/incoming/processed")).Length);

        // 3. Second import in a row
        var pkg2 = CreateMcworldArchive("import2.mcworld", "WORLD_V3");
        var sha2 = _pkg.ComputeSha256(pkg2);
        var size2 = new FileInfo(pkg2).Length;
        SeedIncoming(
            "import2.mcworld",
            pkg2,
            JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:01:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("import2.mcworld", size2, sha2))),
            JsonSerializer.Serialize(new ReadyMarker("READY", 1, "import2.mcworld", sha2, "import2.mcworld.manifest.json", "2026-12-19T00:01:00Z")));

        await _sync.ImportAsync(CreateSettings(), _cloud, _nullLog);
        Assert.Equal("WORLD_V3", File.ReadAllText(Path.Combine(_worldDir, "level.dat")));
        Assert.Equal("WORLD_V2", File.ReadAllText(Path.Combine(_recoveryDir, "level.dat")));
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(_recoveryDir)!, ".previous_ImportRecovery_*"));
        var processedFiles = Directory.GetFiles(_cloud.Resolve("MinecraftSync/MyWorld/incoming/processed"));
        Assert.Equal(3, processedFiles.Length);
        Assert.All(processedFiles, f => Assert.StartsWith("import2_", Path.GetFileName(f)));
    }

    [Fact]
    public async Task Import_Succeeds_EvenWithReadOnlyFilesInWorldAndRecovery()
    {
        File.SetAttributes(Path.Combine(_worldDir, "level.dat"), FileAttributes.ReadOnly);
        File.SetAttributes(Path.Combine(_recoveryDir, "level.dat"), FileAttributes.ReadOnly);

        var pkg = CreateMcworldArchive("ro.mcworld", "WORLD_RO_OK");
        var sha = _pkg.ComputeSha256(pkg);
        var size = new FileInfo(pkg).Length;
        SeedIncoming(
            "ro.mcworld",
            pkg,
            JsonSerializer.Serialize(new WorldManifest(1, "android_export", "2026-12-19T00:00:00Z", "android", new WorldMetadata("MyWorld", "f"), new SnapshotInfo("ro.mcworld", size, sha))),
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
            CreateLocalBackup = true
        };
        await _sync.PublishAsync(okSettings, _cloud, _nullLog);
        Assert.Equal(3, Directory.GetFiles(_cloud.Resolve("MinecraftSync/My World (Test) #1/releases")).Length);

        var badSettings = CreateSettings(worldName: "../escape");
        await Assert.ThrowsAsync<ArgumentException>(() => _sync.PublishAsync(badSettings, _cloud, _nullLog));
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
