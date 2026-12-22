package com.wmsync.android.shizuku

import android.app.Application
import android.util.Base64
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import kotlin.system.exitProcess

/**
 * Runs inside the privileged Shizuku UserService process (shell/root UID)
 * to read and copy Minecraft Bedrock worlds under Android 11+ Scoped Storage.
 */
class ShizukuWorldService : IWorldAccessService.Stub {

    @Suppress("unused")
    constructor(application: Application) : super()

    @Suppress("unused")
    constructor() : super()

    override fun destroy() {
        exitProcess(0)
    }

    override fun isMinecraftRunning(): Boolean {
        return try {
            val process = ProcessBuilder("ps", "-A")
                .redirectErrorStream(true)
                .start()
            val output = process.inputStream.bufferedReader().use { it.readText() }
            process.waitFor()
            output.lineSequence().any { it.contains("com.mojang.minecraftpe") }
        } catch (_: Throwable) {
            false
        }
    }

    override fun listWorldFoldersJson(): String {
        val array = JSONArray()
        val root = File(MINECRAFT_WORLDS_PATH)
        if (root.exists() && root.isDirectory) {
            root.listFiles()?.forEach { child ->
                if (child.isDirectory && !child.name.startsWith(".")) {
                    array.put(child.name)
                }
            }
        }
        return array.toString()
    }

    override fun listWorldsJson(): String {
        val array = JSONArray()
        val root = File(MINECRAFT_WORLDS_PATH)
        if (!root.exists() || !root.isDirectory) {
            return array.toString()
        }

        val dirs = root.listFiles()
            ?.filter { it.isDirectory && !it.name.startsWith(".") }
            ?.sortedByDescending { it.lastModified() }
            ?: emptyList()

        for (dir in dirs) {
            val levelDat = File(dir, "level.dat")
            val dbDir = File(dir, "db")
            val hasLevelDat = levelDat.exists() && levelDat.isFile
            val hasDb = dbDir.exists() && dbDir.isDirectory
            if (!hasLevelDat && !hasDb) continue

            val levelNameFile = File(dir, "levelname.txt")
            val displayName = if (levelNameFile.exists() && levelNameFile.isFile) {
                runCatching { levelNameFile.readText(Charsets.UTF_8).trim() }
                    .getOrNull()
                    ?.takeIf { it.isNotBlank() }
                    ?: dir.name
            } else {
                dir.name
            }

            val iconFile = File(dir, "world_icon.jpeg")
            val iconBase64 = if (iconFile.exists() && iconFile.isFile && iconFile.length() in 1..MAX_ICON_BYTES) {
                runCatching {
                    Base64.encodeToString(iconFile.readBytes(), Base64.NO_WRAP)
                }.getOrNull()
            } else {
                null
            }

            val obj = JSONObject().apply {
                put("folderName", dir.name)
                put("displayName", displayName)
                put("hasLevelDat", hasLevelDat)
                put("hasDbFolder", hasDb)
                if (iconBase64 != null) {
                    put("iconBase64", iconBase64)
                }
            }
            array.put(obj)
        }
        return array.toString()
    }

    override fun copyWorldToStaging(folderName: String, stagingDir: String): String {
        if (folderName.isBlank() ||
            folderName.contains("/") ||
            folderName.contains("\\") ||
            folderName == "." ||
            folderName == ".."
        ) {
            return "Invalid world folder name: $folderName"
        }

        val source = File(MINECRAFT_WORLDS_PATH, folderName)
        if (!source.exists() || !source.isDirectory) {
            return "World folder not found: ${source.absolutePath}"
        }
        if (!File(source, "level.dat").isFile || !File(source, "db").isDirectory) {
            return "World is missing level.dat or db/ folder."
        }

        val target = File(stagingDir)
        return try {
            if (target.exists()) {
                target.listFiles()?.forEach { it.deleteRecursively() }
            }
            if (!target.exists() && !target.mkdirs()) {
                return "Could not create staging directory: ${target.absolutePath}"
            }

            copyRecursivelyStrict(source, target)

            if (!File(target, "level.dat").isFile || !File(target, "db").isDirectory) {
                return "Copied world failed validation (missing level.dat or db/)."
            }
            ""
        } catch (t: Throwable) {
            "Copy failed: ${t.message ?: t.javaClass.simpleName}"
        }
    }

    private fun copyRecursivelyStrict(src: File, dst: File) {
        if (src.isDirectory) {
            if (!dst.exists() && !dst.mkdirs()) {
                throw IllegalStateException("Failed to create directory: ${dst.absolutePath}")
            }
            val children = src.listFiles() ?: emptyArray()
            for (child in children) {
                copyRecursivelyStrict(child, File(dst, child.name))
            }
        } else {
            dst.parentFile?.let { parent ->
                if (!parent.exists()) parent.mkdirs()
            }
            src.inputStream().use { input ->
                dst.outputStream().use { output ->
                    input.copyTo(output, bufferSize = 64 * 1024)
                }
            }
        }
    }

    companion object {
        const val MINECRAFT_WORLDS_PATH =
            "/storage/emulated/0/Android/data/com.mojang.minecraftpe/files/games/com.mojang/minecraftWorlds"
        private const val MAX_ICON_BYTES = 256 * 1024L
    }
}
