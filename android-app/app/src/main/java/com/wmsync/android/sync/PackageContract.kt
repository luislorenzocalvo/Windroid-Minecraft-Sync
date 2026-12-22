package com.wmsync.android.sync

import org.json.JSONObject

/**
 * Cross-platform package contract aligned 100% with Windows v0.4.0 (.manifest.json + .READY).
 */
data class WorldManifest(
    val schemaVersion: Int = 1,
    val operation: String,
    val createdAt: String,
    val platform: String,
    val world: WorldMetadata,
    val snapshot: SnapshotInfo,
    val deviceId: String? = null,
    val deviceName: String? = null
) {
    fun toJsonString(): String {
        val obj = JSONObject().apply {
            put("schema_version", schemaVersion)
            put("operation", operation)
            put("created_at", createdAt)
            put("platform", platform)
            put("world", JSONObject().apply {
                put("name", world.name)
                put("folder_name", world.folderName)
                if (!world.displayName.isNullOrBlank()) {
                    put("display_name", world.displayName)
                }
            })
            put("snapshot", JSONObject().apply {
                put("filename", snapshot.filename)
                put("size_bytes", snapshot.sizeBytes)
                put("sha256", snapshot.sha256)
                put("format", snapshot.format)
            })
            if (!deviceId.isNullOrBlank()) put("device_id", deviceId)
            if (!deviceName.isNullOrBlank()) put("device_name", deviceName)
        }
        return obj.toString(2)
    }

    companion object {
        fun fromJsonString(json: String): WorldManifest {
            val obj = JSONObject(json)
            val worldObj = obj.getJSONObject("world")
            val snapObj = obj.getJSONObject("snapshot")
            val devId = if (obj.has("device_id") && !obj.isNull("device_id")) {
                obj.getString("device_id").takeIf { it.isNotBlank() }
            } else {
                null
            }
            val devName = if (obj.has("device_name") && !obj.isNull("device_name")) {
                obj.getString("device_name").takeIf { it.isNotBlank() }
            } else {
                null
            }
            return WorldManifest(
                schemaVersion = obj.optInt("schema_version", 1),
                operation = obj.optString("operation", ""),
                createdAt = obj.optString("created_at", ""),
                platform = obj.optString("platform", "unknown"),
                world = WorldMetadata(
                    name = worldObj.optString("name", ""),
                    folderName = worldObj.optString("folder_name", ""),
                    displayName = worldObj.optString("display_name", "").takeIf { it.isNotBlank() }
                ),
                snapshot = SnapshotInfo(
                    filename = snapObj.getString("filename"),
                    sizeBytes = snapObj.getLong("size_bytes"),
                    sha256 = snapObj.getString("sha256"),
                    format = snapObj.optString("format", "mcworld")
                ),
                deviceId = devId,
                deviceName = devName
            )
        }
    }
}

data class WorldMetadata(
    val name: String,
    val folderName: String,
    val displayName: String? = null
)

data class SnapshotInfo(
    val filename: String,
    val sizeBytes: Long,
    val sha256: String,
    val format: String = "mcworld"
)

data class ReadyMarker(
    val status: String = "READY",
    val schemaVersion: Int = 1,
    val filename: String,
    val sha256: String,
    val manifest: String,
    val createdAt: String
) {
    fun toJsonString(): String {
        val obj = JSONObject().apply {
            put("status", status)
            put("schema_version", schemaVersion)
            put("filename", filename)
            put("sha256", sha256)
            put("manifest", manifest)
            put("created_at", createdAt)
        }
        return obj.toString(2)
    }

    companion object {
        fun fromJsonString(json: String): ReadyMarker {
            val obj = JSONObject(json)
            return ReadyMarker(
                status = obj.optString("status", ""),
                schemaVersion = obj.optInt("schema_version", 1),
                filename = obj.optString("filename", ""),
                sha256 = obj.optString("sha256", ""),
                manifest = obj.optString("manifest", ""),
                createdAt = obj.optString("created_at", "")
            )
        }
    }
}

data class RemoteSnapshotInfo(
    val mcworldName: String,
    val manifestName: String,
    val readyName: String,
    val platform: String,
    val deviceId: String?,
    val deviceName: String?,
    val createdAt: String,
    val modifiedIso: String,
    val sizeBytes: Long,
    val isCurrentDevice: Boolean,
    val cloudWorldName: String = "",
    val worldDisplayName: String? = null
)

/**
 * Tracks an in-progress Android import after the verified .mcworld is downloaded
 * and opened in Minecraft. Archiving only happens after a new folder appears in
 * minecraftWorlds.
 */
data class PendingAndroidImport(
    val worldName: String,
    val snapshot: RemoteSnapshotInfo,
    val localMcworldPath: String,
    val beforeFolders: Set<String>
)

data class ConfirmImportResult(
    val confirmed: Boolean,
    val newFolders: List<String>,
    val archived: Boolean
)

data class LocalBackupInfo(
    val name: String,
    val folderPath: String,
    val modifiedEpochMs: Long
)

data class OperationPhaseUpdate(
    val step: Int,
    val totalSteps: Int,
    val label: String
)
