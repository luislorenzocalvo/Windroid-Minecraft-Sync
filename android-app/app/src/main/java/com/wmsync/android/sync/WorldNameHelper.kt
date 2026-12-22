package com.wmsync.android.sync

import java.security.MessageDigest

/**
 * Resolves unique, cloud-safe folder names per local Minecraft world folder.
 * Mirrors Windows WorldNameHelper so both platforms stay consistent.
 */
object WorldNameHelper {
    private const val MAX_CLOUD_NAME_LENGTH = 64
    private val INVALID_CLOUD_CHARS = Regex("[<>:\"/\\\\|?*\\u0000-\\u001F]")
    private val MULTI_WHITESPACE = Regex("\\s+")
    private val ALPHANUMERIC_ONLY = Regex("[^A-Za-z0-9]")

    fun sanitizeCloudWorldName(rawName: String?, fallback: String = "MyWorld"): String {
        var candidate = rawName.orEmpty().trim()
            .replace("..", " ")
            .replace(INVALID_CLOUD_CHARS, " ")
            .replace(MULTI_WHITESPACE, " ")
            .trim(' ', '.')

        if (candidate.isBlank()) {
            candidate = fallback.trim()
                .replace("..", " ")
                .replace(INVALID_CLOUD_CHARS, " ")
                .replace(MULTI_WHITESPACE, " ")
                .trim(' ', '.')
        }

        if (candidate.isBlank()) return "MyWorld"
        if (candidate.length > MAX_CLOUD_NAME_LENGTH) {
            candidate = candidate.substring(0, MAX_CLOUD_NAME_LENGTH).trim(' ', '.')
        }
        return candidate.ifBlank { "MyWorld" }
    }

    /**
     * Returns (resolvedCloudWorldName, updatedMappings).
     * [allWorlds] is a list of (folderName, displayName) pairs.
     */
    fun resolveCloudWorldName(
        mappings: Map<String, String>,
        folderName: String,
        displayName: String,
        allWorlds: List<Pair<String, String>> = emptyList()
    ): Pair<String, Map<String, String>> {
        val cleanFolder = folderName.trim()
        val existing = mappings[cleanFolder]?.trim()
        if (!existing.isNullOrEmpty()) {
            return existing to mappings
        }

        val fallback = sanitizeCloudWorldName(cleanFolder, "MyWorld")
        val baseName = sanitizeCloudWorldName(displayName, fallback)

        val usedByOtherFolders = mappings.entries
            .filter { !it.key.equals(cleanFolder, ignoreCase = true) && it.value.isNotBlank() }
            .map { it.value.trim().lowercase() }
            .toSet()

        val hasDuplicateDisplay = allWorlds.any { (otherFolder, otherDisplay) ->
            if (otherFolder.equals(cleanFolder, ignoreCase = true)) return@any false
            val otherFallback = sanitizeCloudWorldName(otherFolder, "MyWorld")
            val otherBase = sanitizeCloudWorldName(otherDisplay, otherFallback)
            otherBase.equals(baseName, ignoreCase = true)
        }

        var resolved = baseName
        if (usedByOtherFolders.contains(resolved.lowercase()) || hasDuplicateDisplay) {
            val suffix = buildShortSuffix(cleanFolder)
            resolved = appendSuffix(baseName, suffix)
            var counter = 2
            while (usedByOtherFolders.contains(resolved.lowercase())) {
                resolved = appendSuffix(baseName, "$suffix$counter")
                counter++
            }
        }

        return resolved to (mappings + (cleanFolder to resolved))
    }

    private fun buildShortSuffix(folderName: String): String {
        val cleaned = ALPHANUMERIC_ONLY.replace(folderName, "")
        if (cleaned.length >= 6) {
            return cleaned.substring(0, 6)
        }
        val digest = MessageDigest.getInstance("SHA-256").digest(folderName.toByteArray(Charsets.UTF_8))
        return digest.take(3).joinToString("") { "%02x".format(it) }
    }

    private fun appendSuffix(baseName: String, suffix: String): String {
        val maxBase = (MAX_CLOUD_NAME_LENGTH - suffix.length - 1).coerceAtLeast(1)
        val trimmed = if (baseName.length > maxBase) {
            baseName.substring(0, maxBase).trim(' ', '.')
        } else {
            baseName
        }
        return "${trimmed.ifBlank { "World" }}_$suffix"
    }
}
