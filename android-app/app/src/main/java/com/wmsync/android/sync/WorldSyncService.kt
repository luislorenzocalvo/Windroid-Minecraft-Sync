package com.wmsync.android.sync

import com.wmsync.android.cloud.CloudStorageProvider
import com.wmsync.android.shizuku.ShizukuWorldAccess
import java.io.File
import java.time.Instant
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter

/**
 * Orchestrates Backup, Publish, and two-phase Android Import workflows using
 * the platform-agnostic Option B cloud layout (100% compatible with Windows v0.4.0):
 *   MinecraftSync/<WorldName>/snapshots/  (one active snapshot per device_id)
 *   MinecraftSync/<WorldName>/archive/    (optional retention of imported snapshots)
 */
class WorldSyncService(
    private val pkg: WorldPackageService,
    private val workRoot: File,
    private val backupsRoot: File,
    private val importsRoot: File
) {

    suspend fun backup(
        settings: AppSettings,
        shizuku: ShizukuWorldAccess,
        onLog: (String) -> Unit,
        onPhase: (OperationPhaseUpdate) -> Unit = {}
    ) {
        val worldFolder = requireSelectedWorldAndClosedGame(settings, shizuku)
        val cloudName = sanitizeWorldOrFallback(settings.cloudWorldName, worldFolder)
        val stamp = timestamp()
        val staging = File(workRoot, "stage_backup_$stamp")

        try {
            staging.parentFile?.mkdirs()
            onPhase(OperationPhaseUpdate(1, 2, "Copying world via Shizuku..."))
            onLog("[Backup] Copying world via Shizuku...")
            shizuku.copyWorldToStaging(worldFolder, staging.absolutePath)

            val backupDir = File(backupsRoot, "$cloudName/initial/$stamp")
            onPhase(OperationPhaseUpdate(2, 2, "Creating verified local backup..."))
            onLog("[Backup] Creating verified local backup...")
            pkg.copyWorldVerified(staging, backupDir)

            val pruned = pkg.pruneOldBackups(File(backupsRoot, "$cloudName/initial"), settings.keepLocalBackups)
            if (pruned > 0) {
                onLog("[Backup] Pruned $pruned old backup(s), keeping ${settings.keepLocalBackups}.")
            }
            onLog("[Backup] Completed successfully.")
        } finally {
            staging.deleteRecursively()
        }
    }

    fun listLocalBackups(settings: AppSettings): List<LocalBackupInfo> {
        val rawWorld = settings.cloudWorldName.trim()
        val folderKey = if (rawWorld.isNotEmpty() && !rawWorld.contains("..") && !rawWorld.contains('/') && !rawWorld.contains('\\')) {
            rawWorld
        } else {
            sanitizeTag(settings.selectedWorldFolder).ifEmpty { return emptyList() }
        }

        val initialDir = File(backupsRoot, "$folderKey/initial")
        if (!initialDir.exists() || !initialDir.isDirectory) return emptyList()

        return initialDir.listFiles()
            ?.filter { dir ->
                dir.isDirectory &&
                    !dir.name.startsWith('.') &&
                    File(dir, "level.dat").isFile &&
                    File(dir, "db").isDirectory
            }
            ?.sortedByDescending { it.name }
            ?.map { dir ->
                LocalBackupInfo(
                    name = dir.name,
                    folderPath = dir.absolutePath,
                    modifiedEpochMs = dir.lastModified()
                )
            }
            ?: emptyList()
    }

    suspend fun prepareRestoreBackup(
        backup: LocalBackupInfo,
        worldName: String,
        onLog: (String) -> Unit,
        onPhase: (OperationPhaseUpdate) -> Unit = {}
    ): File {
        val source = File(backup.folderPath)
        onPhase(OperationPhaseUpdate(1, 2, "Validating local backup..."))
        if (!source.isDirectory || !File(source, "level.dat").isFile || !File(source, "db").isDirectory) {
            throw IllegalStateException("Backup folder is invalid or missing level.dat/db/: ${backup.folderPath}")
        }

        importsRoot.mkdirs()
        val safeWorld = sanitizeTag(worldName).ifEmpty { "World" }
        val outFile = File(importsRoot, "${safeWorld}_restore_${backup.name}.mcworld")
        if (outFile.exists()) outFile.delete()

        onPhase(OperationPhaseUpdate(2, 2, "Packaging verified .mcworld..."))
        onLog("[Restore] Packaging backup '${backup.name}' into a verified .mcworld...")
        pkg.createVerifiedMcworld(source, outFile)
        onLog("[Restore] Ready to open in Minecraft: ${outFile.name}")
        return outFile
    }

    suspend fun publish(
        settings: AppSettings,
        shizuku: ShizukuWorldAccess,
        cloud: CloudStorageProvider,
        onLog: (String) -> Unit,
        onPhase: (OperationPhaseUpdate) -> Unit = {}
    ) {
        val worldFolder = requireSelectedWorldAndClosedGame(settings, shizuku)
        val worldName = requireCloudWorldName(settings)

        if (!cloud.isConnected()) {
            throw IllegalStateException("Cloud provider '${cloud.displayName}' is not connected.")
        }

        val deviceId = settings.deviceId.takeIf { it.isNotBlank() } ?: AppSettings.generateDeviceId()
        val deviceName = settings.deviceName.takeIf { it.isNotBlank() } ?: "Android"
        val deviceTag = buildDeviceTag(deviceName, deviceId)
        val stamp = timestamp()

        val staging = File(workRoot, "stage_pub_$stamp")
        val packDir = File(workRoot, "pack_pub_$stamp")
        packDir.mkdirs()

        try {
            staging.parentFile?.mkdirs()
            onPhase(OperationPhaseUpdate(1, 5, "Copying world via Shizuku..."))
            onLog("[Publish] Copying world via Shizuku...")
            shizuku.copyWorldToStaging(worldFolder, staging.absolutePath)

            if (settings.createLocalBackup) {
                val backupDir = File(backupsRoot, "$worldName/initial/$stamp")
                onPhase(OperationPhaseUpdate(2, 5, "Creating local backup..."))
                onLog("[Publish] Creating verified local backup...")
                pkg.copyWorldVerified(staging, backupDir)
            }

            val safeWorld = sanitizeTag(worldName).ifEmpty { "World" }
            val mcworldLeaf = "${safeWorld}_android_${deviceTag}_${stamp}.mcworld"
            val manifestLeaf = "$mcworldLeaf.manifest.json"
            val readyLeaf = "$mcworldLeaf.READY"

            val localMcworld = File(packDir, mcworldLeaf)
            val localManifest = File(packDir, manifestLeaf)
            val localReady = File(packDir, readyLeaf)

            onPhase(OperationPhaseUpdate(3, 5, "Packaging & verifying .mcworld..."))
            onLog("[Publish] Packaging and verifying .mcworld locally...")
            pkg.createVerifiedMcworld(staging, localMcworld)

            val sizeBytes = localMcworld.length()
            val sha256 = pkg.computeSha256(localMcworld)
            val createdAt = Instant.now().toString()

            val displayName = settings.selectedWorldDisplayName.ifBlank { worldFolder }
            val manifest = WorldManifest(
                schemaVersion = 1,
                operation = "android_export",
                createdAt = createdAt,
                platform = "android",
                world = WorldMetadata(name = worldName, folderName = worldFolder, displayName = displayName),
                snapshot = SnapshotInfo(filename = mcworldLeaf, sizeBytes = sizeBytes, sha256 = sha256),
                deviceId = deviceId,
                deviceName = deviceName
            )
            localManifest.writeText(manifest.toJsonString(), Charsets.UTF_8)

            val ready = ReadyMarker(
                status = "READY",
                schemaVersion = 1,
                filename = mcworldLeaf,
                sha256 = sha256,
                manifest = manifestLeaf,
                createdAt = createdAt
            )
            localReady.writeText(ready.toJsonString(), Charsets.UTF_8)

            val remoteSnapshots = "MinecraftSync/$worldName/snapshots"
            onPhase(OperationPhaseUpdate(4, 5, "Uploading snapshot to cloud..."))
            onLog("[Publish] Ensuring remote directory '$remoteSnapshots'...")
            cloud.ensureDirectory(remoteSnapshots)

            onLog("[Publish] Uploading $mcworldLeaf...")
            cloud.uploadFile(localMcworld.absolutePath, "$remoteSnapshots/$mcworldLeaf")
            cloud.verifyRemoteMatchesLocal(localMcworld.absolutePath, "$remoteSnapshots/$mcworldLeaf")

            onLog("[Publish] Uploading $manifestLeaf...")
            cloud.uploadFile(localManifest.absolutePath, "$remoteSnapshots/$manifestLeaf")
            cloud.verifyRemoteMatchesLocal(localManifest.absolutePath, "$remoteSnapshots/$manifestLeaf")

            onPhase(OperationPhaseUpdate(5, 5, "Publishing .READY marker..."))
            onLog("[Publish] Publishing $readyLeaf...")
            cloud.uploadFile(localReady.absolutePath, "$remoteSnapshots/$readyLeaf")
            cloud.verifyRemoteMatchesLocal(localReady.absolutePath, "$remoteSnapshots/$readyLeaf")

            // Safe swap: only after the new snapshot and .READY are verified in cloud,
            // remove older snapshots belonging strictly to this same device_id.
            runCatching {
                prunePreviousOwnDeviceSnapshots(remoteSnapshots, mcworldLeaf, deviceId, packDir, cloud, onLog)
            }.onFailure { ex ->
                onLog("[Publish] Warning: new snapshot verified, but could not clean older snapshot(s): ${ex.message}")
            }

            if (settings.createLocalBackup) {
                val pruned = pkg.pruneOldBackups(File(backupsRoot, "$worldName/initial"), settings.keepLocalBackups)
                if (pruned > 0) {
                    onLog("[Publish] Pruned $pruned old local backup(s).")
                }
            }

            onLog("[Publish] Completed successfully.")
        } finally {
            staging.deleteRecursively()
            packDir.deleteRecursively()
        }
    }

    suspend fun listCloudWorlds(cloud: CloudStorageProvider): List<String> {
        if (!cloud.isConnected()) {
            throw IllegalStateException("Cloud provider '${cloud.displayName}' is not connected.")
        }
        return cloud.listRemoteDirectories("MinecraftSync")
    }

    suspend fun listAllRemoteSnapshots(
        settings: AppSettings,
        cloud: CloudStorageProvider
    ): List<RemoteSnapshotInfo> {
        val cloudWorlds = listCloudWorlds(cloud)
        return cloudWorlds.flatMap { world ->
            listRemoteSnapshots(settings, cloud, cloudWorldNameOverride = world)
        }.sortedByDescending { it.createdAt }
    }

    suspend fun listRemoteSnapshots(
        settings: AppSettings,
        cloud: CloudStorageProvider,
        cloudWorldNameOverride: String? = null
    ): List<RemoteSnapshotInfo> {
        val worldName = cloudWorldNameOverride?.trim()?.takeIf { it.isNotEmpty() }
            ?: requireCloudWorldName(settings)
        if (!cloud.isConnected()) {
            throw IllegalStateException("Cloud provider '${cloud.displayName}' is not connected.")
        }

        val remoteSnapshots = "MinecraftSync/$worldName/snapshots"
        val entries = cloud.listRemoteFiles(remoteSnapshots)
        val byName = entries.associateBy { it.name }
        val readyFiles = entries
            .filter { it.name.endsWith(".mcworld.READY", ignoreCase = true) }
            .sortedByDescending { it.modifiedIso }

        val tempDir = File(workRoot, "list_meta_${timestamp()}")
        tempDir.mkdirs()

        return try {
            buildList {
                for (readyEntry in readyFiles) {
                    val mcworldName = readyEntry.name.removeSuffix(".READY")
                    val manifestName = "$mcworldName.manifest.json"
                    val mcworldEntry = byName[mcworldName] ?: continue
                    val manifestEntry = byName[manifestName] ?: continue

                    val localManifest = File(tempDir, manifestName)
                    val manifest = runCatching {
                        cloud.downloadFile("$remoteSnapshots/$manifestName", localManifest.absolutePath)
                        WorldManifest.fromJsonString(localManifest.readText(Charsets.UTF_8))
                    }.getOrNull()

                    val isOwn = !manifest?.deviceId.isNullOrBlank() &&
                        manifest?.deviceId.equals(settings.deviceId, ignoreCase = true)

                    add(
                        RemoteSnapshotInfo(
                            mcworldName = mcworldName,
                            manifestName = manifestName,
                            readyName = readyEntry.name,
                            platform = manifest?.platform ?: "unknown",
                            deviceId = manifest?.deviceId,
                            deviceName = manifest?.deviceName,
                            createdAt = manifest?.createdAt ?: readyEntry.modifiedIso,
                            modifiedIso = mcworldEntry.modifiedIso,
                            sizeBytes = mcworldEntry.sizeBytes,
                            isCurrentDevice = isOwn,
                            cloudWorldName = worldName,
                            worldDisplayName = manifest?.world?.displayName?.takeIf { it.isNotBlank() }
                                ?: manifest?.world?.name?.takeIf { it.isNotBlank() }
                                ?: worldName
                        )
                    )
                }
            }
        } finally {
            tempDir.deleteRecursively()
        }
    }

    /**
     * Phase 1 of Android import: downloads and strictly validates the chosen snapshot,
     * records the current minecraftWorlds folders, and returns a PendingAndroidImport
     * so the UI can open the .mcworld inside Minecraft.
     */
    suspend fun prepareImport(
        settings: AppSettings,
        shizuku: ShizukuWorldAccess,
        cloud: CloudStorageProvider,
        onLog: (String) -> Unit,
        targetMcworldName: String? = null,
        cloudWorldNameOverride: String? = null,
        onPhase: (OperationPhaseUpdate) -> Unit = {}
    ): PendingAndroidImport {
        val worldName = cloudWorldNameOverride?.trim()?.takeIf { it.isNotEmpty() }
            ?: requireCloudWorldName(settings)
        if (!cloud.isConnected()) {
            throw IllegalStateException("Cloud provider '${cloud.displayName}' is not connected.")
        }

        onPhase(OperationPhaseUpdate(1, 4, "Listing remote snapshots..."))
        val allSnapshots = listRemoteSnapshots(settings, cloud, cloudWorldNameOverride = worldName)
        val candidates = allSnapshots.filter { !it.isCurrentDevice }
        if (candidates.isEmpty()) {
            throw IllegalStateException("No READY snapshot from another device was found in MinecraftSync/$worldName/snapshots/.")
        }

        val chosen = if (!targetMcworldName.isNullOrBlank()) {
            candidates.firstOrNull { it.mcworldName.equals(targetMcworldName, ignoreCase = true) }
                ?: throw IllegalStateException("Selected snapshot '$targetMcworldName' is no longer available.")
        } else {
            candidates.first()
        }

        val remoteSnapshots = "MinecraftSync/$worldName/snapshots"
        importsRoot.mkdirs()
        val localMcworld = File(importsRoot, chosen.mcworldName)
        val metaDir = File(workRoot, "import_meta_${timestamp()}")
        metaDir.mkdirs()

        return try {
            val localManifest = File(metaDir, chosen.manifestName)
            val localReady = File(metaDir, chosen.readyName)

            onPhase(OperationPhaseUpdate(2, 4, "Downloading snapshot..."))
            onLog("[Import] Downloading ${chosen.mcworldName}...")
            cloud.downloadFile("$remoteSnapshots/${chosen.mcworldName}", localMcworld.absolutePath)
            cloud.downloadFile("$remoteSnapshots/${chosen.manifestName}", localManifest.absolutePath)
            cloud.downloadFile("$remoteSnapshots/${chosen.readyName}", localReady.absolutePath)

            val manifest = WorldManifest.fromJsonString(localManifest.readText(Charsets.UTF_8))
            val ready = ReadyMarker.fromJsonString(localReady.readText(Charsets.UTF_8))

            onPhase(OperationPhaseUpdate(3, 4, "Verifying SHA-256 & ZIP integrity..."))
            onLog("[Import] Verifying package contract (SHA-256, size, ZIP integrity)...")
            pkg.validateContractStrict(localMcworld, manifest, ready)

            onPhase(OperationPhaseUpdate(4, 4, "Preparing Minecraft launch..."))
            val beforeFolders = shizuku.listWorldFolders()
            onLog("[Import] Snapshot verified. Recorded ${beforeFolders.size} existing world folder(s).")

            PendingAndroidImport(
                worldName = worldName,
                snapshot = chosen,
                localMcworldPath = localMcworld.absolutePath,
                beforeFolders = beforeFolders
            )
        } finally {
            metaDir.deleteRecursively()
        }
    }

    /**
     * Phase 2 of Android import: checks whether Minecraft created a new world folder
     * inside minecraftWorlds. Only if a new folder appeared does it move the cloud
     * snapshot triplet to archive/ (if enabled) and prune old archives.
     */
    suspend fun confirmImportAndArchive(
        pending: PendingAndroidImport,
        settings: AppSettings,
        shizuku: ShizukuWorldAccess,
        cloud: CloudStorageProvider,
        onLog: (String) -> Unit,
        onPhase: (OperationPhaseUpdate) -> Unit = {}
    ): ConfirmImportResult {
        onPhase(OperationPhaseUpdate(1, 2, "Checking for new world folder..."))
        val afterFolders = shizuku.listWorldFolders()
        val newFolders = (afterFolders - pending.beforeFolders).sorted()
        if (newFolders.isEmpty()) {
            onLog("[Import] No new world folder detected yet; keeping snapshot in snapshots/.")
            return ConfirmImportResult(confirmed = false, newFolders = emptyList(), archived = false)
        }

        onPhase(OperationPhaseUpdate(2, 2, "Archiving cloud snapshot..."))
        onLog("[Import] Detected new world folder(s): ${newFolders.joinToString(", ")}")
        var archived = false
        val remoteSnapshots = "MinecraftSync/${pending.worldName}/snapshots"
        val remoteArchive = "MinecraftSync/${pending.worldName}/archive"

        if (settings.archiveImportedSnapshots) {
            onLog("[Import] Moving imported snapshot to archive/...")
            cloud.ensureDirectory(remoteArchive)
            val snap = pending.snapshot
            cloud.moveRemoteFile("$remoteSnapshots/${snap.mcworldName}", "$remoteArchive/${snap.mcworldName}")
            cloud.moveRemoteFile("$remoteSnapshots/${snap.manifestName}", "$remoteArchive/${snap.manifestName}")
            cloud.moveRemoteFile("$remoteSnapshots/${snap.readyName}", "$remoteArchive/${snap.readyName}")
            archived = true

            val pruned = pruneArchive(remoteArchive, settings.keepArchivedSnapshots, cloud)
            if (pruned > 0) {
                onLog("[Import] Pruned $pruned old archived snapshot(s).")
            }
        }

        // Remove temporary downloaded .mcworld after confirmation
        runCatching { File(pending.localMcworldPath).delete() }

        return ConfirmImportResult(confirmed = true, newFolders = newFolders, archived = archived)
    }

    private suspend fun prunePreviousOwnDeviceSnapshots(
        remoteSnapshots: String,
        keepMcworldLeaf: String,
        deviceId: String,
        tempDir: File,
        cloud: CloudStorageProvider,
        onLog: (String) -> Unit
    ) {
        val entries = cloud.listRemoteFiles(remoteSnapshots)
        val byName = entries.associateBy { it.name }
        val manifestFiles = entries.filter { it.name.endsWith(".mcworld.manifest.json", ignoreCase = true) }

        for (manifestEntry in manifestFiles) {
            val mcworldName = manifestEntry.name.removeSuffix(".manifest.json")
            if (mcworldName.equals(keepMcworldLeaf, ignoreCase = true)) continue

            val localManifest = File(tempDir, "check_${manifestEntry.name}")
            val manifest = runCatching {
                cloud.downloadFile("$remoteSnapshots/${manifestEntry.name}", localManifest.absolutePath)
                WorldManifest.fromJsonString(localManifest.readText(Charsets.UTF_8))
            }.getOrNull() ?: continue

            if (!manifest.deviceId.equals(deviceId, ignoreCase = true)) continue

            onLog("[Publish] Removing previous snapshot from this device: $mcworldName")
            val readyName = "$mcworldName.READY"
            if (byName.containsKey(readyName)) {
                cloud.deleteRemoteFile("$remoteSnapshots/$readyName")
            }
            cloud.deleteRemoteFile("$remoteSnapshots/${manifestEntry.name}")
            if (byName.containsKey(mcworldName)) {
                cloud.deleteRemoteFile("$remoteSnapshots/$mcworldName")
            }
        }
    }

    private suspend fun pruneArchive(
        remoteArchive: String,
        keepCount: Int,
        cloud: CloudStorageProvider
    ): Int {
        val keep = keepCount.coerceAtLeast(1)
        val entries = cloud.listRemoteFiles(remoteArchive)
        val byName = entries.associateBy { it.name }
        val readyFiles = entries
            .filter { it.name.endsWith(".mcworld.READY", ignoreCase = true) }
            .sortedByDescending { it.modifiedIso }

        if (readyFiles.size <= keep) return 0
        var removed = 0
        for (oldReady in readyFiles.drop(keep)) {
            val mcworldName = oldReady.name.removeSuffix(".READY")
            val manifestName = "$mcworldName.manifest.json"
            cloud.deleteRemoteFile("$remoteArchive/${oldReady.name}")
            if (byName.containsKey(manifestName)) {
                cloud.deleteRemoteFile("$remoteArchive/$manifestName")
            }
            if (byName.containsKey(mcworldName)) {
                cloud.deleteRemoteFile("$remoteArchive/$mcworldName")
            }
            removed++
        }
        return removed
    }

    private suspend fun requireSelectedWorldAndClosedGame(
        settings: AppSettings,
        shizuku: ShizukuWorldAccess
    ): String {
        if (settings.selectedWorldFolder.isBlank()) {
            throw IllegalStateException("No Minecraft world selected. Choose a world first.")
        }
        if (shizuku.isMinecraftRunning()) {
            throw IllegalStateException("Minecraft is currently running. Close Minecraft completely before syncing.")
        }
        return settings.selectedWorldFolder
    }

    fun requireCloudWorldName(settings: AppSettings): String {
        val name = settings.cloudWorldName.trim()
        if (name.isEmpty()) {
            throw IllegalArgumentException("Cloud World Name is empty. Set it in Settings.")
        }
        if (name.contains("..") || name.contains('/') || name.contains('\\') || name.contains(':')) {
            throw IllegalArgumentException("Cloud World Name contains invalid path characters: '$name'.")
        }
        return name
    }

    private fun sanitizeWorldOrFallback(cloudWorldName: String, fallback: String): String {
        val trimmed = cloudWorldName.trim()
        return if (trimmed.isNotEmpty() && !trimmed.contains("..") && !trimmed.contains('/') && !trimmed.contains('\\')) {
            trimmed
        } else {
            sanitizeTag(fallback).ifEmpty { "World" }
        }
    }

    private fun buildDeviceTag(deviceName: String, deviceId: String): String {
        val cleanName = sanitizeTag(deviceName).ifEmpty { "Android" }.take(20)
        val shortId = deviceId.take(6).lowercase()
        return "$cleanName-$shortId"
    }

    private fun sanitizeTag(value: String): String =
        UNSAFE_TAG_CHARS.replace(value, "-").replace(Regex("-+"), "-").trim('-')

    private fun timestamp(): String =
        LocalDateTime.now().format(DateTimeFormatter.ofPattern("yyyy-MM-dd_HH-mm-ss-SSS"))

    companion object {
        private val UNSAFE_TAG_CHARS = Regex("[^A-Za-z0-9-]")
    }
}
