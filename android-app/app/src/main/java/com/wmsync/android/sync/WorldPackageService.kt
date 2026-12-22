package com.wmsync.android.sync

import java.io.BufferedOutputStream
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.security.MessageDigest
import java.util.zip.ZipEntry
import java.util.zip.ZipFile
import java.util.zip.ZipOutputStream

/**
 * Handles Bedrock world validation, SHA-256 verification, .mcworld packaging,
 * strict v0.3.2 contract validation, and backup retention.
 */
class WorldPackageService {

    fun assertWorldValid(worldDir: File) {
        if (!worldDir.exists() || !worldDir.isDirectory) {
            throw IllegalStateException("World folder does not exist: ${worldDir.absolutePath}")
        }
        val levelDat = File(worldDir, "level.dat")
        val dbDir = File(worldDir, "db")
        if (!levelDat.isFile || !dbDir.isDirectory) {
            throw IllegalStateException("Folder is not a valid Bedrock world (missing level.dat or db/): ${worldDir.absolutePath}")
        }
    }

    fun computeSha256(file: File): String {
        val digest = MessageDigest.getInstance("SHA-256")
        FileInputStream(file).use { input ->
            val buf = ByteArray(64 * 1024)
            while (true) {
                val read = input.read(buf)
                if (read <= 0) break
                digest.update(buf, 0, read)
            }
        }
        return digest.digest().joinToString("") { "%02x".format(it) }
    }

    fun copyWorldVerified(sourceDir: File, destDir: File) {
        assertWorldValid(sourceDir)
        if (destDir.exists()) {
            destDir.deleteRecursively()
        }
        if (!destDir.mkdirs()) {
            throw IllegalStateException("Could not create destination directory: ${destDir.absolutePath}")
        }

        val srcFiles = sourceDir.walkTopDown().filter { it.isFile }.toList()
        for (srcFile in srcFiles) {
            val rel = srcFile.relativeTo(sourceDir).path
            val dstFile = File(destDir, rel)
            dstFile.parentFile?.let { if (!it.exists()) it.mkdirs() }
            srcFile.inputStream().use { input ->
                dstFile.outputStream().use { output ->
                    input.copyTo(output, bufferSize = 64 * 1024)
                }
            }
            val srcHash = computeSha256(srcFile)
            val dstHash = computeSha256(dstFile)
            if (!srcHash.equals(dstHash, ignoreCase = true)) {
                throw IllegalStateException("Verification hash mismatch after copying '$rel'.")
            }
        }
        assertWorldValid(destDir)
    }

    fun createVerifiedMcworld(sourceDir: File, outMcworld: File) {
        assertWorldValid(sourceDir)
        outMcworld.parentFile?.let { if (!it.exists()) it.mkdirs() }
        if (outMcworld.exists()) {
            outMcworld.delete()
        }

        ZipOutputStream(BufferedOutputStream(FileOutputStream(outMcworld))).use { zos ->
            sourceDir.walkTopDown().filter { it.isFile }.forEach { file ->
                val entryName = file.relativeTo(sourceDir).invariantSeparatorsPath
                val entry = ZipEntry(entryName)
                zos.putNextEntry(entry)
                FileInputStream(file).use { input ->
                    input.copyTo(zos, bufferSize = 64 * 1024)
                }
                zos.closeEntry()
            }
        }

        assertZipReadable(outMcworld)
    }

    fun assertZipReadable(mcworldFile: File) {
        if (!mcworldFile.isFile || mcworldFile.length() == 0L) {
            throw IllegalStateException(".mcworld archive is missing or empty: ${mcworldFile.absolutePath}")
        }

        var hasLevelDat = false
        var hasDbEntry = false
        val buffer = ByteArray(16 * 1024)

        ZipFile(mcworldFile).use { zip ->
            val entries = zip.entries()
            while (entries.hasMoreElements()) {
                val entry = entries.nextElement()
                val normalized = entry.name.replace('\\', '/').trimStart('/')
                if (normalized.equals("level.dat", ignoreCase = true)) {
                    hasLevelDat = true
                }
                if (normalized.startsWith("db/", ignoreCase = true)) {
                    hasDbEntry = true
                }
                if (!entry.isDirectory) {
                    zip.getInputStream(entry).use { input ->
                        while (input.read(buffer) > 0) {
                            // Stream entry to verify CRC integrity
                        }
                    }
                }
            }
        }

        if (!hasLevelDat || !hasDbEntry) {
            throw IllegalStateException(".mcworld archive is invalid (missing level.dat or db/ entries).")
        }
    }

    fun validateContractStrict(mcworldFile: File, manifest: WorldManifest, ready: ReadyMarker) {
        if (!ready.status.equals("READY", ignoreCase = true)) {
            throw IllegalStateException("READY marker status is invalid: '${ready.status}'.")
        }
        if (!SHA256_REGEX.matches(ready.sha256)) {
            throw IllegalStateException("READY marker contains an invalid SHA-256 hash.")
        }
        if (manifest.snapshot.sizeBytes <= 0L) {
            throw IllegalStateException("Manifest size_bytes must be greater than zero.")
        }
        if (!SHA256_REGEX.matches(manifest.snapshot.sha256)) {
            throw IllegalStateException("Manifest contains an invalid SHA-256 hash.")
        }
        if (!ready.sha256.equals(manifest.snapshot.sha256, ignoreCase = true)) {
            throw IllegalStateException("READY marker SHA-256 does not match manifest SHA-256.")
        }

        val actualSize = mcworldFile.length()
        if (actualSize != manifest.snapshot.sizeBytes) {
            throw IllegalStateException(
                "Downloaded .mcworld size mismatch (expected=${manifest.snapshot.sizeBytes}, actual=$actualSize)."
            )
        }

        val actualSha = computeSha256(mcworldFile)
        if (!actualSha.equals(manifest.snapshot.sha256, ignoreCase = true)) {
            throw IllegalStateException("Downloaded .mcworld SHA-256 does not match manifest.")
        }

        assertZipReadable(mcworldFile)
    }

    fun pruneOldBackups(backupsDir: File, keepCount: Int): Int {
        if (!backupsDir.exists() || !backupsDir.isDirectory) return 0
        val keep = keepCount.coerceAtLeast(1)
        val folders = backupsDir.listFiles()
            ?.filter { it.isDirectory && BACKUP_FOLDER_REGEX.matches(it.name) }
            ?.sortedByDescending { it.name }
            ?: return 0

        if (folders.size <= keep) return 0
        var removed = 0
        for (old in folders.drop(keep)) {
            if (old.deleteRecursively()) {
                removed++
            }
        }
        return removed
    }

    companion object {
        private val SHA256_REGEX = Regex("^[0-9a-fA-F]{64}$")
        private val BACKUP_FOLDER_REGEX = Regex("^\\d{4}-\\d{2}-\\d{2}_\\d{2}-\\d{2}-\\d{2}(-\\d+)?$")
    }
}
