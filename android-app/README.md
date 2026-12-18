# WMSync Android (v1 Scaffold)

Native Kotlin + Jetpack Compose + Shizuku SDK project skeleton for **Windroid Minecraft Sync**.

## Architecture
- `cloud/CloudStorageProvider.kt`: Provider-agnostic cloud interface (OneDrive, Google Drive, WebDAV/Nextcloud, or `rclone`).
- `shizuku/ShizukuWorldAccess.kt`: Privileged access abstraction for reading `Android/data/com.mojang.minecraftpe/.../minecraftWorlds` via Shizuku without Termux.
- `sync/PackageContract.kt`: v0.3.2 `.manifest.json` + `.READY` data models.
- `MainActivity.kt`: Material 3 dark UI shell aligned with the Windows WPF client.

## Prerequisites to Build
- Android Studio / Android SDK (`compileSdk 35`, `minSdk 26`)
- JDK 17 or 21
- Shizuku app installed on target Android device for runtime `Android/data` access
