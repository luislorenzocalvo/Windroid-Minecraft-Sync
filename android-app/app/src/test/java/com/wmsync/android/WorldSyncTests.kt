package com.wmsync.android

import com.wmsync.android.cloud.CloudStorageProvider
import com.wmsync.android.cloud.RcloneAndroidCloudProvider
import com.wmsync.android.cloud.RemoteFileEntry
import com.wmsync.android.i18n.ErrorHelper
import com.wmsync.android.i18n.LocalizationService
import com.wmsync.android.shizuku.AndroidWorldEntry
import com.wmsync.android.shizuku.ShizukuStatus
import com.wmsync.android.shizuku.ShizukuWorldAccess
import com.wmsync.android.sync.AppSettings
import com.wmsync.android.sync.OperationPhaseUpdate
import com.wmsync.android.sync.ReadyMarker
import com.wmsync.android.sync.SnapshotInfo
import com.wmsync.android.sync.WorldManifest
import com.wmsync.android.sync.WorldMetadata
import com.wmsync.android.sync.WorldNameHelper
import com.wmsync.android.sync.WorldPackageService
import com.wmsync.android.sync.WorldSyncService
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.time.Instant

class WorldSyncTests {

    @get:Rule
    val tempFolder = TemporaryFolder()

    private class FakeCloudProvider : CloudStorageProvider {
        override val providerId = "fake"
        override val displayName = "Fake Cloud"
        var connected = true
        val files = linkedMapOf<String, ByteArray>()
        val modTimes = linkedMapOf<String, String>()

        override fun setRemoteName(remoteName: String) = Unit
        override suspend fun isConnected() = connected
        override suspend fun connect(onAuthUrl: (String) -> Unit) = connected
        override suspend fun disconnect() { connected = false }
        override suspend fun ensureDirectory(remoteFolder: String) = Unit

        override suspend fun listRemoteDirectories(remoteFolder: String): List<String> {
            val prefix = remoteFolder.trimEnd('/') + "/"
            return files.keys
                .filter { it.startsWith(prefix) }
                .map { it.removePrefix(prefix) }
                .filter { it.contains('/') }
                .map { it.substringBefore('/') }
                .distinct()
                .sortedWith(String.CASE_INSENSITIVE_ORDER)
        }

        override suspend fun listRemoteFiles(remoteFolder: String): List<RemoteFileEntry> {
            val prefix = remoteFolder.trimEnd('/') + "/"
            return files.entries
                .filter { it.key.startsWith(prefix) && !it.key.removePrefix(prefix).contains('/') }
                .map { (path, data) ->
                    RemoteFileEntry(
                        name = path.removePrefix(prefix),
                        sizeBytes = data.size.toLong(),
                        modifiedIso = modTimes[path] ?: Instant.now().toString()
                    )
                }
        }

        override suspend fun uploadFile(localPath: String, remotePath: String) {
            files[remotePath] = File(localPath).readBytes()
            modTimes[remotePath] = Instant.now().toString()
        }

        override suspend fun downloadFile(remotePath: String, localPath: String) {
            val data = files[remotePath] ?: error("Missing remote file: $remotePath")
            File(localPath).apply {
                parentFile?.mkdirs()
                writeBytes(data)
            }
        }

        override suspend fun moveRemoteFile(sourceRemotePath: String, targetRemotePath: String) {
            val data = files.remove(sourceRemotePath) ?: error("Missing remote file: $sourceRemotePath")
            val mod = modTimes.remove(sourceRemotePath) ?: Instant.now().toString()
            files[targetRemotePath] = data
            modTimes[targetRemotePath] = mod
        }

        override suspend fun deleteRemoteFile(remotePath: String) {
            files.remove(remotePath)
            modTimes.remove(remotePath)
        }

        override suspend fun verifyRemoteMatchesLocal(localPath: String, remotePath: String) {
            val local = File(localPath).readBytes()
            val remote = files[remotePath] ?: error("Remote file missing: $remotePath")
            if (!local.contentEquals(remote)) error("Remote content mismatch for $remotePath")
        }
    }

    private class FakeShizukuAccess(private val sourceWorldDir: File) : ShizukuWorldAccess {
        var minecraftRunning = false
        var folders = mutableSetOf("WorldA")

        override fun getStatus() = ShizukuStatus.READY
        override fun requestPermission(requestCode: Int) = Unit
        override suspend fun isMinecraftRunning() = minecraftRunning
        override suspend fun listWorlds() = listOf(
            AndroidWorldEntry("WorldA", "My Survival", true, true)
        )
        override suspend fun listWorldFolders(): Set<String> = folders.toSet()

        override suspend fun copyWorldToStaging(folderName: String, stagingDir: String) {
            val dst = File(stagingDir)
            if (dst.exists()) dst.deleteRecursively()
            sourceWorldDir.copyRecursively(dst, overwrite = true)
        }
    }

    private fun createSampleWorld(name: String = "WorldA"): File {
        val dir = tempFolder.newFolder(name)
        File(dir, "level.dat").writeText("fake-level-data")
        File(dir, "levelname.txt").writeText("My Survival")
        val db = File(dir, "db").apply { mkdirs() }
        File(db, "000001.ldb").writeText("chunk-data-123")
        return dir
    }

    @Test
    fun packageContract_rejectsTamperedHash() {
        val pkg = WorldPackageService()
        val worldDir = createSampleWorld("W1")
        val mcworld = File(tempFolder.root, "test.mcworld")
        pkg.createVerifiedMcworld(worldDir, mcworld)

        val validSha = pkg.computeSha256(mcworld)
        val badSha = "0".repeat(64)

        val manifest = WorldManifest(
            operation = "android_export",
            createdAt = "2026-12-22T00:00:00Z",
            platform = "android",
            world = WorldMetadata("TestWorld", "W1"),
            snapshot = SnapshotInfo("test.mcworld", mcworld.length(), validSha)
        )
        val badReady = ReadyMarker(
            filename = "test.mcworld",
            sha256 = badSha,
            manifest = "test.mcworld.manifest.json",
            createdAt = "2026-12-22T00:00:00Z"
        )

        var threw = false
        try {
            pkg.validateContractStrict(mcworld, manifest, badReady)
        } catch (_: IllegalStateException) {
            threw = true
        }
        assertTrue("Expected contract validation to reject mismatched SHA-256", threw)
    }

    @Test
    fun publish_replacesOnlyOwnDeviceSnapshot_preservesOtherDevice() = runTest {
        val worldDir = createSampleWorld("WPub")
        val shizuku = FakeShizukuAccess(worldDir)
        val cloud = FakeCloudProvider()
        val pkg = WorldPackageService()
        val sync = WorldSyncService(
            pkg,
            tempFolder.newFolder("work"),
            tempFolder.newFolder("backups"),
            tempFolder.newFolder("imports")
        )

        // Pre-seed another device's snapshot (Windows PC)
        val otherPrefix = "MinecraftSync/MyWorld/snapshots/MyWorld_windows_PC-bbbbbb_2026-12-20_00-00-00.mcworld"
        cloud.files[otherPrefix] = "other-zip".toByteArray()
        cloud.files["$otherPrefix.manifest.json"] = WorldManifest(
            operation = "windows_publish",
            createdAt = "2026-12-20T00:00:00Z",
            platform = "windows",
            world = WorldMetadata("MyWorld", "WinFolder"),
            snapshot = SnapshotInfo("other.mcworld", 9, "a".repeat(64)),
            deviceId = "bbbbbbbbbbbb",
            deviceName = "MyPC"
        ).toJsonString().toByteArray()
        cloud.files["$otherPrefix.READY"] = ReadyMarker(
            filename = "other.mcworld",
            sha256 = "a".repeat(64),
            manifest = "other.mcworld.manifest.json",
            createdAt = "2026-12-20T00:00:00Z"
        ).toJsonString().toByteArray()

        val settings = AppSettings(
            selectedWorldFolder = "WorldA",
            cloudWorldName = "MyWorld",
            deviceId = "aaaaaaaaaaaa",
            deviceName = "Pixel"
        )

        sync.publish(settings, shizuku, cloud, onLog = {})
        Thread.sleep(20)
        sync.publish(settings, shizuku, cloud, onLog = {})

        val snapshots = cloud.listRemoteFiles("MinecraftSync/MyWorld/snapshots")
        val ownReady = snapshots.filter { it.name.contains("_android_") && it.name.endsWith(".READY") }
        val otherReady = snapshots.filter { it.name.contains("_windows_") && it.name.endsWith(".READY") }
        assertEquals(1, ownReady.size)
        assertEquals(1, otherReady.size)
    }

    @Test
    fun androidImport_doesNotArchiveUntilNewWorldFolderAppears() = runTest {
        val worldDir = createSampleWorld("WImp")
        val shizuku = FakeShizukuAccess(worldDir)
        val cloud = FakeCloudProvider()
        val pkg = WorldPackageService()
        val sync = WorldSyncService(
            pkg,
            tempFolder.newFolder("work2"),
            tempFolder.newFolder("backups2"),
            tempFolder.newFolder("imports2")
        )

        // Upload a valid snapshot from Windows
        val mcworldFile = File(tempFolder.root, "MyWorld_windows_PC-bbbbbb_2026-12-22.mcworld")
        pkg.createVerifiedMcworld(worldDir, mcworldFile)
        val sha = pkg.computeSha256(mcworldFile)
        val remoteBase = "MinecraftSync/MyWorld/snapshots/${mcworldFile.name}"
        cloud.files[remoteBase] = mcworldFile.readBytes()
        cloud.files["$remoteBase.manifest.json"] = WorldManifest(
            operation = "windows_publish",
            createdAt = "2026-12-22T00:00:00Z",
            platform = "windows",
            world = WorldMetadata("MyWorld", "WinFolder"),
            snapshot = SnapshotInfo(mcworldFile.name, mcworldFile.length(), sha),
            deviceId = "bbbbbbbbbbbb",
            deviceName = "MyPC"
        ).toJsonString().toByteArray()
        cloud.files["$remoteBase.READY"] = ReadyMarker(
            filename = mcworldFile.name,
            sha256 = sha,
            manifest = "${mcworldFile.name}.manifest.json",
            createdAt = "2026-12-22T00:00:00Z"
        ).toJsonString().toByteArray()

        val settings = AppSettings(
            selectedWorldFolder = "WorldA",
            cloudWorldName = "MyWorld",
            deviceId = "aaaaaaaaaaaa",
            deviceName = "Pixel",
            archiveImportedSnapshots = true,
            keepArchivedSnapshots = 1
        )

        val pending = sync.prepareImport(settings, shizuku, cloud, {})
        assertTrue(File(pending.localMcworldPath).isFile)

        // No new folder yet -> must NOT archive
        val unconfirmed = sync.confirmImportAndArchive(pending, settings, shizuku, cloud, {})
        assertFalse(unconfirmed.confirmed)
        assertFalse(unconfirmed.archived)
        assertTrue(cloud.files.containsKey("$remoteBase.READY"))

        // Simulate Minecraft creating a duplicated world folder
        shizuku.folders.add("WorldA_NEW_DUP")
        val confirmed = sync.confirmImportAndArchive(pending, settings, shizuku, cloud, {})
        assertTrue(confirmed.confirmed)
        assertTrue(confirmed.archived)
        assertEquals(listOf("WorldA_NEW_DUP"), confirmed.newFolders)
        assertFalse(cloud.files.containsKey("$remoteBase.READY"))
        assertTrue(cloud.files.containsKey("MinecraftSync/MyWorld/archive/${mcworldFile.name}.READY"))
    }

    @Test
    fun cloudWorldName_rejectsPathTraversal() {
        val sync = WorldSyncService(
            WorldPackageService(),
            tempFolder.newFolder("w3"),
            tempFolder.newFolder("b3"),
            tempFolder.newFolder("i3")
        )
        var threw = false
        try {
            sync.requireCloudWorldName(AppSettings(cloudWorldName = "../escape"))
        } catch (_: IllegalArgumentException) {
            threw = true
        }
        assertTrue(threw)
    }

    @Test
    fun localization_supportsAllSevenLanguagesWithCompleteKeys() {
        val loc = LocalizationService()
        val expectedKeys = loc.keysFor("en")
        assertTrue(expectedKeys.isNotEmpty())
        assertEquals(7, LocalizationService.supportedLanguages.size)

        for (lang in LocalizationService.supportedLanguages) {
            val keys = loc.keysFor(lang.code)
            assertEquals("Key mismatch for language '${lang.code}'", expectedKeys, keys)
        }
    }

    @Test
    fun worldNameHelperResolvesDistinctNamesForDuplicateDisplayNames() {
        val allWorlds = listOf(
            "FolderAlpha1" to "My World",
            "FolderBravo2" to "My World"
        )
        val (nameA, mapA) = WorldNameHelper.resolveCloudWorldName(emptyMap(), "FolderAlpha1", "My World", allWorlds)
        val (nameB, mapB) = WorldNameHelper.resolveCloudWorldName(mapA, "FolderBravo2", "My World", allWorlds)

        assertTrue(nameA != nameB)
        assertTrue(nameA.startsWith("My World_"))
        assertTrue(nameB.startsWith("My World_"))

        val (kept, _) = WorldNameHelper.resolveCloudWorldName(mapB + ("FolderAlpha1" to "CustomA"), "FolderAlpha1", "My World", allWorlds)
        assertEquals("CustomA", kept)
    }

    @Test
    fun publishTwoDifferentWorldsFromSameAndroidDeviceDoNotOverwriteEachOther() = runTest {
        val worldDir = createSampleWorld("WMulti")
        val shizuku = FakeShizukuAccess(worldDir)
        val cloud = FakeCloudProvider()
        val pkg = WorldPackageService()
        val sync = WorldSyncService(
            pkg,
            tempFolder.newFolder("w_multi"),
            tempFolder.newFolder("b_multi"),
            tempFolder.newFolder("i_multi")
        )

        val settingsA = AppSettings(
            selectedWorldFolder = "WorldA",
            selectedWorldDisplayName = "Survival Alpha",
            cloudWorldName = "Survival Alpha",
            deviceId = "cccccccccccc",
            deviceName = "Pixel"
        )
        val settingsB = AppSettings(
            selectedWorldFolder = "WorldB",
            selectedWorldDisplayName = "Creative Beta",
            cloudWorldName = "Creative Beta",
            deviceId = "cccccccccccc",
            deviceName = "Pixel"
        )

        sync.publish(settingsA, shizuku, cloud, onLog = {})
        sync.publish(settingsB, shizuku, cloud, onLog = {})

        val cloudWorlds = sync.listCloudWorlds(cloud)
        assertEquals(listOf("Creative Beta", "Survival Alpha"), cloudWorlds)
        assertEquals(3, cloud.listRemoteFiles("MinecraftSync/Survival Alpha/snapshots").size)
        assertEquals(3, cloud.listRemoteFiles("MinecraftSync/Creative Beta/snapshots").size)
    }

    @Test
    fun listAllRemoteSnapshotsFindsWorldsAcrossCloudAndPreparesImport() = runTest {
        val worldDir = createSampleWorld("WAll")
        val shizuku = FakeShizukuAccess(worldDir)
        val cloud = FakeCloudProvider()
        val pkg = WorldPackageService()
        val sync = WorldSyncService(
            pkg,
            tempFolder.newFolder("w_all"),
            tempFolder.newFolder("b_all"),
            tempFolder.newFolder("i_all")
        )

        val mcworldFile = File(tempFolder.root, "RemoteOther_windows_PC-bbbbbb.mcworld")
        pkg.createVerifiedMcworld(worldDir, mcworldFile)
        val sha = pkg.computeSha256(mcworldFile)
        val remoteBase = "MinecraftSync/RemoteOther/snapshots/${mcworldFile.name}"
        cloud.files[remoteBase] = mcworldFile.readBytes()
        cloud.files["$remoteBase.manifest.json"] = WorldManifest(
            operation = "windows_publish",
            createdAt = "2026-12-22T12:00:00Z",
            platform = "windows",
            world = WorldMetadata("RemoteOther", "WinFolder", "Remote Other"),
            snapshot = SnapshotInfo(mcworldFile.name, mcworldFile.length(), sha),
            deviceId = "bbbbbbbbbbbb",
            deviceName = "MyPC"
        ).toJsonString().toByteArray()
        cloud.files["$remoteBase.READY"] = ReadyMarker(
            filename = mcworldFile.name,
            sha256 = sha,
            manifest = "${mcworldFile.name}.manifest.json",
            createdAt = "2026-12-22T12:00:00Z"
        ).toJsonString().toByteArray()

        val settings = AppSettings(
            selectedWorldFolder = "",
            cloudWorldName = "",
            deviceId = "aaaaaaaaaaaa",
            deviceName = "Pixel"
        )

        val all = sync.listAllRemoteSnapshots(settings, cloud)
        assertEquals(1, all.size)
        assertEquals("RemoteOther", all.first().cloudWorldName)
        assertEquals("Remote Other", all.first().worldDisplayName)

        val pending = sync.prepareImport(
            settings = settings,
            shizuku = shizuku,
            cloud = cloud,
            onLog = {},
            targetMcworldName = all.first().mcworldName,
            cloudWorldNameOverride = all.first().cloudWorldName
        )
        assertEquals("RemoteOther", pending.worldName)
        assertTrue(File(pending.localMcworldPath).isFile)
    }

    @Test
    fun localization_autoResolvesValidLanguage() {
        val loc = LocalizationService()
        loc.setLanguage("auto")
        assertTrue(LocalizationService.supportedLanguages.any { it.code == loc.currentLanguage })
    }

    @Test
    fun errorHelper_genericErrorDoesNotDuplicateSuggestedFixLabel() {
        val loc = LocalizationService().apply { setLanguage("es") }
        val err = ErrorHelper.classify(IllegalStateException("Unexpected boom"), loc)
        assertFalse(err.solution.equals(loc.get("SuggestedFixLabel"), ignoreCase = true))
        assertTrue(err.solution.isNotBlank())

        val stagingErr = ErrorHelper.classify(IllegalStateException("Could not create staging directory: /x"), loc)
        assertEquals(loc.get("ErrStagingSummary"), stagingErr.summary)
        assertEquals(loc.get("ErrStagingFix"), stagingErr.solution)
    }

    @Test
    fun listLocalBackups_and_prepareRestoreBackup_createsValidMcworld() = runTest {
        val worldDir = createSampleWorld("WRestore")
        val shizuku = FakeShizukuAccess(worldDir)
        val pkg = WorldPackageService()
        val importsDir = tempFolder.newFolder("imports_restore")
        val sync = WorldSyncService(
            pkg,
            tempFolder.newFolder("work_restore"),
            tempFolder.newFolder("backups_restore"),
            importsDir
        )
        val settings = AppSettings(
            selectedWorldFolder = "WorldA",
            cloudWorldName = "MyWorld"
        )

        sync.backup(settings, shizuku, onLog = {})
        val backups = sync.listLocalBackups(settings)
        assertEquals(1, backups.size)

        val mcworld = sync.prepareRestoreBackup(backups.first(), "MyWorld", onLog = {})
        assertTrue(mcworld.isFile)
        assertTrue(mcworld.name.endsWith(".mcworld"))
    }

    @Test
    fun publish_and_backup_emitMonotonicOperationPhases() = runTest {
        val worldDir = createSampleWorld("WPhases")
        val shizuku = FakeShizukuAccess(worldDir)
        val cloud = FakeCloudProvider()
        val sync = WorldSyncService(
            WorldPackageService(),
            tempFolder.newFolder("work_phases"),
            tempFolder.newFolder("backups_phases"),
            tempFolder.newFolder("imports_phases")
        )
        val settings = AppSettings(
            selectedWorldFolder = "WorldA",
            selectedWorldDisplayName = "My Survival",
            cloudWorldName = "MyWorld",
            createLocalBackup = true,
            deviceId = "dddddddddddd",
            deviceName = "Tablet"
        )

        val backupPhases = mutableListOf<OperationPhaseUpdate>()
        sync.backup(settings, shizuku, {}, onPhase = { backupPhases.add(it) })
        assertEquals(listOf(1, 2), backupPhases.map { it.step })
        assertTrue(backupPhases.all { it.totalSteps == 2 })

        val publishPhases = mutableListOf<OperationPhaseUpdate>()
        sync.publish(settings, shizuku, cloud, {}, onPhase = { publishPhases.add(it) })
        assertEquals(listOf(1, 2, 3, 4, 5), publishPhases.map { it.step })
        assertTrue(publishPhases.all { it.totalSteps == 5 })
    }

    @Test
    fun upsertOneDriveRemoteConfig_writesCompleteSectionAndPreservesOtherRemotes() {
        val conf = File(tempFolder.root, "rclone/rclone.conf")
        conf.parentFile?.mkdirs()
        conf.writeText("[gdrive]\ntype = drive\ntoken = {\"access_token\":\"keep\"}\n\n[onedrive]\ntype = onedrive\ntoken = old\n")

        RcloneAndroidCloudProvider.upsertOneDriveRemoteConfig(
            file = conf,
            remote = "onedrive",
            tokenJson = "{\n  \"access_token\": \"new_tok\"\n}",
            driveId = "DRIVE123",
            driveType = "personal"
        )

        val text = conf.readText(Charsets.UTF_8)
        assertTrue(text.contains("[gdrive]"))
        assertTrue(text.contains("keep"))
        assertTrue(text.contains("[onedrive]"))
        assertTrue(text.contains("drive_id = DRIVE123"))
        assertTrue(text.contains("drive_type = personal"))
        assertTrue(text.contains("new_tok"))
        assertFalse(text.contains("token = old"))
    }
}
