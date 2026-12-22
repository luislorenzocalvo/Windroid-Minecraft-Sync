package com.wmsync.android.cloud

/**
 * Provider-agnostic cloud storage contract so WMSync can support OneDrive,
 * Google Drive, WebDAV/Nextcloud, or rclone backends without changing UI/sync logic.
 */
interface CloudStorageProvider {
    val providerId: String
    val displayName: String

    fun setRemoteName(remoteName: String)
    suspend fun isConnected(): Boolean
    suspend fun connect(onAuthUrl: (String) -> Unit): Boolean
    suspend fun disconnect()

    suspend fun ensureDirectory(remoteFolder: String)
    suspend fun listRemoteDirectories(remoteFolder: String): List<String>
    suspend fun listRemoteFiles(remoteFolder: String): List<RemoteFileEntry>
    suspend fun uploadFile(localPath: String, remotePath: String)
    suspend fun downloadFile(remotePath: String, localPath: String)
    suspend fun moveRemoteFile(sourceRemotePath: String, targetRemotePath: String)
    suspend fun deleteRemoteFile(remotePath: String)
    suspend fun verifyRemoteMatchesLocal(localPath: String, remotePath: String)
}

data class RemoteFileEntry(
    val name: String,
    val sizeBytes: Long,
    val modifiedIso: String,
    val quickXorHash: String? = null
)
