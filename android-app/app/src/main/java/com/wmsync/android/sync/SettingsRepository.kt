package com.wmsync.android.sync

import android.content.Context
import android.os.Build

class SettingsRepository(context: Context) {
    private val prefs = context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)

    fun load(): AppSettings {
        var deviceId = prefs.getString(KEY_DEVICE_ID, "")?.trim().orEmpty()
        if (deviceId.length != 12) {
            deviceId = AppSettings.generateDeviceId()
            prefs.edit().putString(KEY_DEVICE_ID, deviceId).apply()
        }

        var deviceName = prefs.getString(KEY_DEVICE_NAME, "")?.trim().orEmpty()
        if (deviceName.isEmpty()) {
            deviceName = Build.MODEL?.takeIf { it.isNotBlank() } ?: "Android"
            prefs.edit().putString(KEY_DEVICE_NAME, deviceName).apply()
        }

        return AppSettings(
            selectedWorldFolder = prefs.getString(KEY_SELECTED_WORLD_FOLDER, "").orEmpty(),
            selectedWorldDisplayName = prefs.getString(KEY_SELECTED_WORLD_DISPLAY, "").orEmpty(),
            cloudWorldName = prefs.getString(KEY_CLOUD_WORLD_NAME, "").orEmpty(),
            remoteName = prefs.getString(KEY_REMOTE_NAME, "onedrive")?.ifBlank { "onedrive" } ?: "onedrive",
            keepLocalBackups = prefs.getInt(KEY_KEEP_LOCAL_BACKUPS, 3).coerceIn(1, 20),
            createLocalBackup = prefs.getBoolean(KEY_CREATE_LOCAL_BACKUP, true),
            archiveImportedSnapshots = prefs.getBoolean(KEY_ARCHIVE_IMPORTED, true),
            keepArchivedSnapshots = prefs.getInt(KEY_KEEP_ARCHIVED, 1).coerceIn(1, 10),
            deviceId = deviceId,
            deviceName = deviceName,
            language = prefs.getString(KEY_LANGUAGE, "en")?.ifBlank { "en" } ?: "en"
        )
    }

    fun save(settings: AppSettings) {
        prefs.edit()
            .putString(KEY_SELECTED_WORLD_FOLDER, settings.selectedWorldFolder)
            .putString(KEY_SELECTED_WORLD_DISPLAY, settings.selectedWorldDisplayName)
            .putString(KEY_CLOUD_WORLD_NAME, settings.cloudWorldName)
            .putString(KEY_REMOTE_NAME, settings.remoteName.ifBlank { "onedrive" })
            .putInt(KEY_KEEP_LOCAL_BACKUPS, settings.keepLocalBackups)
            .putBoolean(KEY_CREATE_LOCAL_BACKUP, settings.createLocalBackup)
            .putBoolean(KEY_ARCHIVE_IMPORTED, settings.archiveImportedSnapshots)
            .putInt(KEY_KEEP_ARCHIVED, settings.keepArchivedSnapshots)
            .putString(KEY_DEVICE_ID, settings.deviceId)
            .putString(KEY_DEVICE_NAME, settings.deviceName)
            .putString(KEY_LANGUAGE, settings.language.ifBlank { "en" })
            .apply()
    }

    companion object {
        private const val PREFS_NAME = "wmsync_settings"
        private const val KEY_SELECTED_WORLD_FOLDER = "selected_world_folder"
        private const val KEY_SELECTED_WORLD_DISPLAY = "selected_world_display"
        private const val KEY_CLOUD_WORLD_NAME = "cloud_world_name"
        private const val KEY_REMOTE_NAME = "remote_name"
        private const val KEY_KEEP_LOCAL_BACKUPS = "keep_local_backups"
        private const val KEY_CREATE_LOCAL_BACKUP = "create_local_backup"
        private const val KEY_ARCHIVE_IMPORTED = "archive_imported"
        private const val KEY_KEEP_ARCHIVED = "keep_archived"
        private const val KEY_DEVICE_ID = "device_id"
        private const val KEY_DEVICE_NAME = "device_name"
        private const val KEY_LANGUAGE = "language"
    }
}
