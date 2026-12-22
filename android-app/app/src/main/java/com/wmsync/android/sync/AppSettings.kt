package com.wmsync.android.sync

import java.security.SecureRandom

data class AppSettings(
    val selectedWorldFolder: String = "",
    val selectedWorldDisplayName: String = "",
    val cloudWorldName: String = "",
    val worldCloudMappings: Map<String, String> = emptyMap(),
    val remoteName: String = "onedrive",
    val keepLocalBackups: Int = 3,
    val createLocalBackup: Boolean = true,
    val archiveImportedSnapshots: Boolean = true,
    val keepArchivedSnapshots: Int = 1,
    val deviceId: String = "",
    val deviceName: String = "",
    val language: String = "auto",
    val hasCompletedInitialSetup: Boolean = false
) {
    companion object {
        fun generateDeviceId(): String {
            val bytes = ByteArray(6)
            SecureRandom().nextBytes(bytes)
            return bytes.joinToString("") { "%02x".format(it) }
        }
    }
}
