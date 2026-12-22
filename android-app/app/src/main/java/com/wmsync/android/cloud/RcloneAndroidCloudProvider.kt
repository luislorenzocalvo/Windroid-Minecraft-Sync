package com.wmsync.android.cloud

import android.content.Context
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONArray
import java.io.BufferedReader
import java.io.File
import java.io.InputStreamReader
import java.security.MessageDigest
import java.util.concurrent.atomic.AtomicReference
import kotlin.coroutines.coroutineContext
import kotlinx.coroutines.job

/**
 * Executes the embedded Android ARM64 rclone binary (bundled as librclone.so
 * in nativeLibraryDir) to talk directly to OneDrive without Termux.
 */
class RcloneAndroidCloudProvider(
    private val context: Context,
    initialRemoteName: String = "onedrive"
) : CloudStorageProvider {

    private var remoteName: String = initialRemoteName.ifBlank { "onedrive" }
    private val activeProcess = AtomicReference<Process?>(null)

    override val providerId: String = "rclone"
    override val displayName: String
        get() = "rclone ($remoteName:)"

    private val configFile: File
        get() {
            val dir = File(context.filesDir, "rclone")
            if (!dir.exists()) dir.mkdirs()
            return File(dir, "rclone.conf")
        }

    private fun resolveRcloneExecutable(): File {
        val candidate = File(context.applicationInfo.nativeLibraryDir, "librclone.so")
        if (candidate.exists()) {
            return candidate
        }
        error("Embedded librclone.so binary is missing from nativeLibraryDir (${candidate.absolutePath}).")
    }

    override fun setRemoteName(remoteName: String) {
        this.remoteName = remoteName.trim().ifBlank { "onedrive" }.trimEnd(':')
    }

    private fun remotePath(relative: String): String =
        "$remoteName:${relative.trimStart('/')}"

    fun cancelActiveProcess() {
        runCatching { activeProcess.getAndSet(null)?.destroyForcibly() }
    }

    private fun configureEnvironment(pb: ProcessBuilder) {
        val env = pb.environment()
        val rcloneDir = File(context.filesDir, "rclone").apply { mkdirs() }
        env["HOME"] = context.filesDir.absolutePath
        env["TMPDIR"] = context.cacheDir.absolutePath
        env["XDG_CONFIG_HOME"] = rcloneDir.absolutePath
        env["XDG_CACHE_HOME"] = context.cacheDir.absolutePath

        val apexCerts = File("/apex/com.android.conscrypt/cacerts")
        val legacyCerts = File("/system/etc/security/cacerts")
        val certDir = when {
            apexCerts.isDirectory && !apexCerts.list().isNullOrEmpty() -> apexCerts.absolutePath
            legacyCerts.isDirectory && !legacyCerts.list().isNullOrEmpty() -> legacyCerts.absolutePath
            else -> null
        }
        if (certDir != null) {
            env["SSL_CERT_DIR"] = certDir
        }
    }

    private fun extractFallbackTokenJson(output: String): String? {
        val marker = "\"access_token\""
        val idx = output.indexOf(marker)
        if (idx < 0) return null
        val start = output.lastIndexOf('{', idx)
        if (start < 0) return null
        var depth = 0
        for (i in start until output.length) {
            when (output[i]) {
                '{' -> depth++
                '}' -> {
                    depth--
                    if (depth == 0) {
                        return output.substring(start, i + 1).trim()
                    }
                }
            }
        }
        return null
    }

    override suspend fun isConnected(): Boolean = withContext(Dispatchers.IO) {
        runCatching {
            val exe = resolveRcloneExecutable()
            if (!exe.exists() || !configFile.exists()) return@runCatching false
            val res = runRclone(listOf("lsd", "$remoteName:", "--contimeout", "10s", "--timeout", "15s"))
            res.exitCode == 0
        }.getOrDefault(false)
    }

    override suspend fun connect(onAuthUrl: (String) -> Unit): Boolean = connect(onAuthUrl) {}

    suspend fun connect(onAuthUrl: (String) -> Unit, onLog: (String) -> Unit): Boolean = withContext(Dispatchers.IO) {
        val exe = resolveRcloneExecutable()
        val cmd = listOf(
            exe.absolutePath,
            "--config", configFile.absolutePath,
            "authorize", "onedrive", "--auth-no-open-browser"
        )

        val pb = ProcessBuilder(cmd).redirectErrorStream(true)
        configureEnvironment(pb)

        onLog("[Cloud] Launching local OneDrive authorization server...")
        val process = pb.start()
        // Close stdin immediately so rclone never hangs waiting for terminal input.
        runCatching { process.outputStream.close() }
        activeProcess.set(process)
        val job = coroutineContext.job
        val handle = job.invokeOnCompletion { cause ->
            if (cause != null) {
                runCatching { process.destroyForcibly() }
            }
        }

        val tokenBuilder = StringBuilder()
        var capturingToken = false
        var openedAuthUrl = false
        val allOutput = StringBuilder()

        try {
            BufferedReader(InputStreamReader(process.inputStream)).use { reader ->
                var line: String?
                while (reader.readLine().also { line = it } != null) {
                    val current = line!!
                    allOutput.appendLine(current)

                    if (!openedAuthUrl && current.contains("http://127.0.0.1:")) {
                        val match = AUTH_URL_REGEX.find(current)
                        if (match != null) {
                            val cleanUrl = match.value.trimEnd('"', '\'', ')', ']', '.', ',')
                            openedAuthUrl = true
                            withContext(Dispatchers.Main) {
                                onLog("[Cloud] Waiting for Microsoft sign-in...")
                                onAuthUrl(cleanUrl)
                            }
                        }
                    }

                    if (current.contains("Got code", ignoreCase = true)) {
                        withContext(Dispatchers.Main) {
                            onLog("[Cloud] Authorization code received, exchanging token...")
                        }
                    }

                    if (current.contains("Paste the following into your remote machine --->")) {
                        capturingToken = true
                        continue
                    }
                    if (capturingToken && current.contains("<---End paste")) {
                        capturingToken = false
                        continue
                    }
                    if (capturingToken) {
                        tokenBuilder.append(current.trim())
                    }
                }
            }

            val exitCode = process.waitFor()
            val tokenJson = tokenBuilder.toString().trim()
                .ifEmpty { extractFallbackTokenJson(allOutput.toString()).orEmpty() }
            if (exitCode != 0 || tokenJson.isEmpty()) {
                throw IllegalStateException("OneDrive authorization failed (exit $exitCode). $allOutput")
            }

            withContext(Dispatchers.Main) {
                onLog("[Cloud] Token received, creating remote '$remoteName:'...")
            }
            val createRes = runRclone(
                listOf(
                    "config", "create", remoteName, "onedrive",
                    "token=$tokenJson",
                    "drive_type=personal",
                    "--non-interactive"
                )
            )
            if (createRes.exitCode != 0) {
                throw IllegalStateException("Failed to create rclone remote '$remoteName:': ${createRes.output}")
            }

            withContext(Dispatchers.Main) {
                onLog("[Cloud] Verifying OneDrive connection...")
            }
            val verifyRes = runRclone(listOf("lsd", "$remoteName:", "--contimeout", "10s", "--timeout", "15s"))
            if (verifyRes.exitCode != 0) {
                throw IllegalStateException("OneDrive remote created, but verification failed: ${verifyRes.output.trim()}")
            }
            true
        } finally {
            handle.dispose()
            activeProcess.compareAndSet(process, null)
            runCatching { process.destroyForcibly() }
        }
    }

    override suspend fun disconnect() = withContext(Dispatchers.IO) {
        if (configFile.exists()) {
            runRclone(listOf("config", "delete", remoteName))
        }
    }

    override suspend fun ensureDirectory(remoteFolder: String) {
        requireSuccess(listOf("mkdir", remotePath(remoteFolder)), "mkdir $remoteFolder")
    }

    override suspend fun listRemoteDirectories(remoteFolder: String): List<String> =
        withContext(Dispatchers.IO) {
            val res = runRclone(listOf("lsjson", "--dirs-only", remotePath(remoteFolder)))
            if (res.exitCode != 0) {
                if (res.output.contains("directory not found", ignoreCase = true) ||
                    res.output.contains("not found", ignoreCase = true)
                ) {
                    return@withContext emptyList()
                }
                throw IllegalStateException("rclone lsjson --dirs-only failed: ${res.output}")
            }

            val trimmed = res.output.trim()
            if (trimmed.isEmpty() || trimmed == "[]") return@withContext emptyList()
            val jsonStart = trimmed.indexOf('[')
            if (jsonStart < 0) return@withContext emptyList()

            val array = JSONArray(trimmed.substring(jsonStart))
            buildList {
                for (i in 0 until array.length()) {
                    val name = array.getJSONObject(i).optString("Name", "")
                    if (name.isNotBlank()) add(name)
                }
            }.sortedWith(String.CASE_INSENSITIVE_ORDER)
        }

    override suspend fun listRemoteFiles(remoteFolder: String): List<RemoteFileEntry> =
        withContext(Dispatchers.IO) {
            val res = runRclone(listOf("lsjson", "--files-only", "--hash", remotePath(remoteFolder)))
            if (res.exitCode != 0) {
                if (res.output.contains("directory not found", ignoreCase = true) ||
                    res.output.contains("not found", ignoreCase = true)
                ) {
                    return@withContext emptyList()
                }
                throw IllegalStateException("rclone lsjson failed: ${res.output}")
            }

            val trimmed = res.output.trim()
            if (trimmed.isEmpty() || trimmed == "[]") return@withContext emptyList()

            val jsonStart = trimmed.indexOf('[')
            if (jsonStart < 0) return@withContext emptyList()

            val array = JSONArray(trimmed.substring(jsonStart))
            buildList {
                for (i in 0 until array.length()) {
                    val obj = array.getJSONObject(i)
                    val hashes = obj.optJSONObject("Hashes")
                    val quickXor = hashes?.optString("quickxor")?.takeIf { it.isNotBlank() }
                    add(
                        RemoteFileEntry(
                            name = obj.getString("Name"),
                            sizeBytes = obj.optLong("Size", 0L),
                            modifiedIso = obj.optString("ModTime", ""),
                            quickXorHash = quickXor
                        )
                    )
                }
            }
        }

    override suspend fun uploadFile(localPath: String, remotePath: String) {
        requireSuccess(listOf("copyto", localPath, remotePath(remotePath)), "upload $remotePath")
    }

    override suspend fun downloadFile(remotePath: String, localPath: String) {
        val dst = File(localPath)
        dst.parentFile?.let { if (!it.exists()) it.mkdirs() }
        requireSuccess(listOf("copyto", remotePath(remotePath), localPath), "download $remotePath")
    }

    override suspend fun moveRemoteFile(sourceRemotePath: String, targetRemotePath: String) {
        requireSuccess(
            listOf("moveto", remotePath(sourceRemotePath), remotePath(targetRemotePath)),
            "move $sourceRemotePath -> $targetRemotePath"
        )
    }

    override suspend fun deleteRemoteFile(remotePath: String) {
        requireSuccess(listOf("deletefile", remotePath(remotePath)), "delete $remotePath")
    }

    override suspend fun verifyRemoteMatchesLocal(localPath: String, remotePath: String) {
        val localFile = File(localPath)
        if (!localFile.isFile) {
            throw IllegalStateException("Local file missing for verification: $localPath")
        }
        val expectedSize = localFile.length()

        val lsRes = runRclone(listOf("lsjson", "--files-only", remotePath(remotePath)))
        if (lsRes.exitCode != 0) {
            throw IllegalStateException("Could not verify remote file '$remotePath': ${lsRes.output}")
        }
        val trimmed = lsRes.output.trim()
        val jsonStart = trimmed.indexOf('[')
        if (jsonStart < 0) {
            throw IllegalStateException("Remote file not found after upload: $remotePath")
        }
        val array = JSONArray(trimmed.substring(jsonStart))
        if (array.length() == 0) {
            throw IllegalStateException("Remote file missing after upload: $remotePath")
        }
        val remoteSize = array.getJSONObject(0).optLong("Size", -1L)
        if (remoteSize != expectedSize) {
            throw IllegalStateException("Remote size mismatch for '$remotePath' (local=$expectedSize, remote=$remoteSize).")
        }

        // Prefer server-side quickxor hashsum comparison (matches Windows v0.4.0); fallback to SHA-256 stream.
        val localQuickXor = runRclone(listOf("hashsum", "quickxor", localPath))
        val remoteQuickXor = runRclone(listOf("hashsum", "quickxor", remotePath(remotePath)))
        if (localQuickXor.exitCode == 0 && remoteQuickXor.exitCode == 0) {
            val lHash = localQuickXor.output.trim().lineSequence().lastOrNull()?.substringBefore(' ')?.trim()
            val rHash = remoteQuickXor.output.trim().lineSequence().lastOrNull()?.substringBefore(' ')?.trim()
            if (!lHash.isNullOrEmpty() && !rHash.isNullOrEmpty()) {
                if (!lHash.equals(rHash, ignoreCase = true)) {
                    throw IllegalStateException("Remote quickxor mismatch for '$remotePath'.")
                }
                return
            }
        }

        // Fallback: SHA-256 compare via streaming cat.
        val localSha = computeSha256(localFile)
        val remoteSha = computeRemoteSha256(remotePath(remotePath))
        if (!localSha.equals(remoteSha, ignoreCase = true)) {
            throw IllegalStateException("Remote SHA-256 mismatch for '$remotePath'.")
        }
    }

    private suspend fun computeRemoteSha256(fullRemotePath: String): String = withContext(Dispatchers.IO) {
        val exe = resolveRcloneExecutable()
        val pb = ProcessBuilder(exe.absolutePath, "--config", configFile.absolutePath, "cat", fullRemotePath)
        configureEnvironment(pb)

        val process = pb.start()
        runCatching { process.outputStream.close() }
        activeProcess.set(process)
        val job = coroutineContext.job
        val handle = job.invokeOnCompletion { cause ->
            if (cause != null) runCatching { process.destroyForcibly() }
        }
        try {
            val digest = MessageDigest.getInstance("SHA-256")
            process.inputStream.use { input ->
                val buffer = ByteArray(64 * 1024)
                while (true) {
                    val read = input.read(buffer)
                    if (read <= 0) break
                    digest.update(buffer, 0, read)
                }
            }
            val err = process.errorStream.bufferedReader().use { it.readText() }
            val code = process.waitFor()
            if (code != 0) {
                throw IllegalStateException("rclone cat failed (exit $code): $err")
            }
            digest.digest().joinToString("") { "%02x".format(it) }
        } finally {
            handle.dispose()
            activeProcess.compareAndSet(process, null)
        }
    }

    private suspend fun requireSuccess(args: List<String>, label: String) {
        val res = runRclone(args)
        if (res.exitCode != 0) {
            throw IllegalStateException("rclone $label failed (exit ${res.exitCode}): ${res.output.trim()}")
        }
    }

    private suspend fun runRclone(args: List<String>): CommandResult = withContext(Dispatchers.IO) {
        val exe = resolveRcloneExecutable()
        val cmd = buildList {
            add(exe.absolutePath)
            add("--config")
            add(configFile.absolutePath)
            addAll(args)
        }

        val pb = ProcessBuilder(cmd).redirectErrorStream(true)
        configureEnvironment(pb)

        val process = pb.start()
        runCatching { process.outputStream.close() }
        activeProcess.set(process)
        val job = coroutineContext.job
        val handle = job.invokeOnCompletion { cause ->
            if (cause != null) {
                runCatching { process.destroyForcibly() }
            }
        }

        try {
            val output = process.inputStream.bufferedReader().use { it.readText() }
            val exitCode = process.waitFor()
            CommandResult(exitCode, output)
        } finally {
            handle.dispose()
            activeProcess.compareAndSet(process, null)
        }
    }

    private fun computeSha256(file: File): String {
        val digest = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buf = ByteArray(64 * 1024)
            while (true) {
                val read = input.read(buf)
                if (read <= 0) break
                digest.update(buf, 0, read)
            }
        }
        return digest.digest().joinToString("") { "%02x".format(it) }
    }

    private data class CommandResult(val exitCode: Int, val output: String)

    companion object {
        private val AUTH_URL_REGEX = Regex("""http://127\.0\.0\.1:\d+/\S+""")
    }
}
