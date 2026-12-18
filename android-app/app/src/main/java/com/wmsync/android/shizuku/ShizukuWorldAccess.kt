package com.wmsync.android.shizuku

/**
 * Abstracts privileged access to Minecraft Bedrock's private Android/data directory
 * via Shizuku (avoiding Termux and manual scripts in v1).
 */
interface ShizukuWorldAccess {
    fun getStatus(): ShizukuStatus
    suspend fun isMinecraftRunning(): Boolean
    suspend fun listWorlds(): List<AndroidWorldEntry>
    suspend fun copyWorldToStaging(folderName: String, stagingDir: String)
}

enum class ShizukuStatus {
    NOT_INSTALLED,
    SERVICE_NOT_RUNNING,
    PERMISSION_REQUIRED,
    READY
}

data class AndroidWorldEntry(
    val folderName: String,
    val displayName: String,
    val hasLevelDat: Boolean,
    val hasDbFolder: Boolean
)

/**
 * Initial stub implementation to be wired to Shizuku UserService AIDL in v1.
 */
class StubShizukuWorldAccess : ShizukuWorldAccess {
    override fun getStatus(): ShizukuStatus = ShizukuStatus.SERVICE_NOT_RUNNING

    override suspend fun isMinecraftRunning(): Boolean = false

    override suspend fun listWorlds(): List<AndroidWorldEntry> = emptyList()

    override suspend fun copyWorldToStaging(folderName: String, stagingDir: String) {
        error("Shizuku UserService copy is not implemented yet.")
    }
}
