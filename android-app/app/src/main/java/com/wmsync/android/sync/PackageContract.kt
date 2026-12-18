package com.wmsync.android.sync

/**
 * Cross-platform package contract aligned with v0.3.2 (.manifest.json + .READY).
 */
data class WorldManifest(
    val schemaVersion: Int = 1,
    val operation: String,
    val createdAt: String,
    val platform: String,
    val world: WorldMetadata,
    val snapshot: SnapshotInfo
)

data class WorldMetadata(
    val name: String,
    val folderName: String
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
)
