# Changelog

All notable changes to this project will be documented in this file.

## [1.0.0] - 2026-12-22

First stable cross-platform release uniting the **Windows Desktop App (.NET 8 WPF)** and **Android App (Kotlin + Jetpack Compose)** on the shared Option B cloud layout (`MinecraftSync/<WorldName>/snapshots/` & `archive/`).

### Added
- **Android v1.0.0 App (`android-app/`):** Merged `feature/android-app` into `main` with full real-device verified support:
  - **Shizuku AIDL `UserService`:** Privileged read/staging access to `Android/data/com.mojang.minecraftpe/...` using `externalCacheDir` staging (accessible to Shizuku's `shell` UID 2000).
  - **Embedded ARM64 `rclone` Provider:** In-app `WebView` OneDrive OAuth (preventing background process freezes on Android/HyperOS), `SSL_CERT_DIR` / `XDG_*` configuration, automatic Microsoft Graph `/v1.0/me/drive` `drive_id` resolution, direct `rclone.conf` writer, and diagnostic connection checks.
  - **Two-Phase Android Import:** Strict v0.3.2 verification (`.READY` + `.manifest.json` + SHA-256 + ZIP integrity), opens `.mcworld` directly in Minecraft, and archives the cloud snapshot only after confirming a new folder appeared in `minecraftWorlds`.
  - **Full Parity with Windows v0.5.x:** Auto-opening 3-step Setup Wizard (`hasCompletedInitialSetup`), local backup & **Restore Backup (N)** via verified `.mcworld` launch, real-time **`Step X / Y`** phase progress, background **`New`** cloud update badge, **Publish Conflict** dialog, multi-world cloud mapping (`worldCloudMappings` + `WorldNameHelper`), filterable/searchable **Activity Log**, **Copy Device ID**, **View Releases** / **Report an Issue** buttons, and 7-language parity with `auto` system language detection.
  - **Adaptive Icon & Rotation Safety:** Matching 4×4 pixel Minecraft Grass Block adaptive launcher icon and `android:configChanges` so screen rotation preserves logs and state.
  - **Unit Tests:** JUnit suite covering contract validation, multi-device publish, two-phase import, multi-world mapping, localization parity, `ErrorHelper`, local backup restore, monotonic phase reporting, and `rclone.conf` INI upsert.
- **Release Assets:** Published `WMSync-Windows-v1.0.0-win-x64.exe` (self-contained single-file Windows executable) and `WMSync-Android-v1.0.0-arm64.apk` (Android ARM64 APK with bundled `librclone.so`).

## [0.5.1] - 2026-12-22

### Added
- **One-Click `Install rclone` Button (`RcloneCloudStorageProvider`, `SetupWizardWindow`, `MainWindow`):** Automatically downloads, extracts, and verifies the official `rclone.exe` (`downloads.rclone.org/rclone-current-windows-amd64.zip`) into `%LOCALAPPDATA%\WMSync\tools\rclone.exe` when missing, available right inside the Setup Wizard (Step 1) and **Settings** with no terminal required.
- **7-Language Installer Strings & Updated Recovery Tip:** Added `BtnInstallRclone`, `StatusInstallingRclone`, and `PhaseInstallingRclone` across all 7 languages and updated `FixRcloneMissing` to point directly to the one-click button.
- **Windows SmartScreen Documentation (`README.md`):** Documented why Windows Defender SmartScreen appears on the unsigned open-source `.exe` and how to launch it (**More info** → **Run anyway**).
- **Unit Test:** Added `RcloneCloudStorageProvider_ManagedPath_PointsToLocalAppDataTools` (now **28/28 tests passing**).

## [0.5.0] - 2026-12-22

### Added
- **Multi-World Cloud Mapping & `Import as New World` (`WorldNameHelper`, `WorldSyncService`):** Persists per-world cloud folder mappings (`WorldCloudMappings`), resolves distinct cloud names for duplicate local display names, and scans all cloud worlds to offer importing a missing world as a new local Bedrock folder without modifying existing worlds.
- **Polished Minecraft-Themed WPF UI & Animations:** Added 5 per-tab atmospheric animated backdrops (`TabBackdropControl`: Ender Chest, Command Block, Explorer Map, Open Book illustration, and Iron Compass) with floating pixel particles and twinkling sparkles, dual-state animated pixel sidebar icons, smooth tab fade/slide transitions, custom dark emerald checkboxes, slim dark scrollbars, and Lucide-style vector icons across the entire app.
- **Dark Native Title Bar & Custom App Icon:** Added `DarkTitleBarHelper` (`dwmapi.dll`) for Windows 10/11 dark native title bars across `MainWindow` and all modals, plus a custom multi-resolution Grass Block `.ico` logo (`Assets/app.ico`) embedded in the executable and windows.
- **Restore Local Backup Dialog (`RestoreBackupWindow`):** Added safe local backup listing (`ListLocalBackups`) and rollback-protected folder restoration (`RestoreWorldFromFolderSafely`, `RestoreLocalBackupAsync`) separating `ImportRecovery` (*Instant Rollback*) from timestamped backups in `initial/`.
- **Guided 3-Step OneDrive Setup Wizard (`SetupWizardWindow`):** Scrollable, resizable wizard verifying `rclone.exe` and Bedrock worlds, handling OneDrive OAuth authorization, and configuring the active world/cloud folder with live snapshot target preview. Automatically opens once on first launch (`HasCompletedInitialSetup`).
- **Real-Time Operation Phase Indicator:** Added `OperationPhaseUpdate` progress reporting across Backup, Publish, Import, Import as New World, and Restore, displayed as a `Step X / Y` counter, localized brief description, proportional animated fill bar, and continuous shimmer highlight.
- **Cloud Update `New` Badge & Publish Conflict Dialog (`PublishConflictWindow`):** Checks OneDrive in the background on startup and world selection to show a pulsing `New` badge on **Import from Cloud**, and warns before publishing when another device already has a ready snapshot (`Cancel`, `Publish Anyway`, `Import First`).
- **Activity Log Filters & Search:** Upgraded the Activity Log to a 4-column console (`Timestamp | Level | [Source] | Message`) with level filter pills (`All`, `OK`, `Warn`, `Err`, `Info`), search box with clear button, filtered entry count, and Copy filtered log.
- **Copy Device ID Button:** Added a quick Copy button beside the 12-hex `Device ID` in **Settings**.
- **7 New xUnit Tests:** Expanded the test suite from 20 to **27 passing tests** covering multi-world mapping, `Import as New World`, local backup listing/restore, invalid backup rejection, and ordered operation phase reporting.

### Changed
- **Sync & Backups Summary Strip:** Streamlined the top summary strip to 2 balanced tiles (`CLOUD TARGET` and `ACTIVE WORLD`) matching the reference design.
- **Structured Help & Guide Cards:** Redesigned the Help & Guide tab with 3-column action cards, 2-column safety/recovery cards, and an Android note card populated directly from existing 7-language translations.
- **Prebuilt Release Asset:** Published standalone single-file `WMSync-Windows-v0.5.0-win-x64.exe` (no zip extraction or separate .NET install required) alongside `exportar_minecraft_v04.sh` on the `v0.5.0` pre-release.

## [0.4.0] - 2026-12-22

### Added
- **Windows Desktop App Prototype (`windows-app/WMSync.Windows`):** Added a native C# / .NET 8 WPF client featuring a Minecraft-inspired dark theme, 5-tab sidebar navigation (`Sync & Backups`, `Settings`, `Activity Log`, `Help & Guide`, `Contact & GitHub`), guided OneDrive OAuth setup via `rclone`, and operation cancellation (killing active `rclone.exe` processes on cancel).
- **Updated Android Exporter (`exportar_minecraft_v04.sh`):** Updated the Termux + Shizuku export script for the Option B cloud layout (`MinecraftSync/<WorldName>/snapshots/`), adding persistent 12-hex `device_id`, `device_name` metadata in `.manifest.json`, and safe same-device cleanup after `.READY` publication so it works directly with Windows `v0.4.0`.
- **Prebuilt Release Asset:** Attached standalone `WMSync-Windows-v0.4.0-win-x64.zip` alongside `exportar_minecraft_v04.sh` on the `v0.4.0` GitHub pre-release.
- **Visual World Discovery:** Automatically discovers GDK and UWP Bedrock worlds, displaying real world names (`levelname.txt`) and in-memory `world_icon.jpeg` thumbnails without locking files during import.
- **Platform-Agnostic Cloud Schema (Option B):** Switched the v1 sync service to `MinecraftSync/<WorldName>/snapshots/` (1 active snapshot per device) and `MinecraftSync/<WorldName>/archive/` (optional post-import archiving with configurable retention, default `1`).
- **Per-Device Identity & Multi-Device Snapshot Picker:** Added persistent 12-hex `device_id` and editable `device_name` fields in settings and manifests (nullable/backward-compatible). Publishing only replaces prior snapshots from the same `device_id`, and importing opens a modal `SnapshotPickerWindow` when multiple other devices have `.READY` snapshots.
- **7-Language Localization & Friendly Diagnostics:** Added complete key parity across English, Spanish, Portuguese, Italian, Russian, Chinese, and Japanese (`LocalizationService`), friendly error classification with actionable fixes (`ErrorHelper`), and a color-coded Activity Log with Copy/Clear controls.
- **Quick Folders:** Added one-click buttons to open Local Backups, the Minecraft Worlds folder, and OneDrive in the browser.
- **Automated Test Suite (`windows-app/WMSync.Windows.Tests`):** Added 20 xUnit tests covering packaging, strict v0.3.2 contract verification, recovery/rollback, multi-device publish/import, archive retention, and 7-language key parity.

### Changed
- **Dynamic Minecraft-Running Warning:** The "Close Minecraft before syncing" warning in the Windows app now only appears when the `Minecraft.Windows` Bedrock game process is actually detected running (polled every 3 seconds, with proper `Process` handle disposal).
- **Safer Default Backup Path:** Changed the default `BackupsRoot` to `%LOCALAPPDATA%\WMSync\Backups` (with automatic migration from legacy OneDrive-redirected `Documents\MinecraftBackups` paths) and added retry logic for directory moves to avoid OneDrive file locks.

### Notes
- Local backup, cloud publishing, and folder creation have been verified on Windows. Cross-device import is implemented and unit-tested, pending end-to-end validation with the upcoming Android v1 app.
- Legacy CLI scripts (`v0.3.2`) remain available in the repository root.

## [0.3.2] - 2026-12-18

### Changed
- **Strict Automatic Import Contract (`MinecraftSync_Bidireccional.ps1`, `MinecraftSync_Bidireccional_v031.ps1`):** Automatic `incoming` imports now strictly require both `.READY` (`status="READY"` + valid 64-hex `sha256`) and `.manifest.json` (`size_bytes > 0` + matching `sha256`), plus a read-only ZIP structure check (`Test-McworldArchiveReadable` verifying `level.dat` and `db/`) before modifying `ImportRecovery` or the active world.
- **Explicit Manual `-ImportFile` Semantics:** Sidecars remain optional for manual `-ImportFile` imports (strictly validated if present; explicit warning emitted if both are absent).
- **Safer `ImportRecovery` Swap (`Update-ImportRecovery`):** Replaced direct deletion prior to move with a staged swap via `.previous_ImportRecovery_<Stamp>` and rollback if moving the new copy fails.
- **Documentation Precision (`README.md`):** Clarified that the project currently provides per-platform publish/import (not automatic bidirectional sync or conflict resolution), documented that Android `.mcworld` imports duplicate worlds with a new folder name, and distinguished transient install rollback (`.minecraft_previous_<Stamp>`) from durable `ImportRecovery`.

## [0.3.1] - 2026-11-26

### Added
- **Optional `rclone` Windows Sync (`MinecraftSync_Bidireccional_v031.ps1`):** Added an alternative Windows PowerShell script that performs the same `Backup`, `Publish`, and `Import` workflow directly through `rclone` (`onedrive:`) instead of relying on the Windows OneDrive desktop client / File Explorer folder.
- **Server-Side Upload Verification:** `MinecraftSync_Bidireccional_v031.ps1` verifies remote file sizes and `quickxor` hashes before publishing `.READY` to `releases`, and archives `.mcworld`, `.manifest.json`, and `.READY` remotely into `incoming/processed` via `rclone moveto`.

### Notes
- `MinecraftSync_Bidireccional.ps1` (File Explorer / OneDrive desktop folder) remains available as the default zero-setup Windows option; `MinecraftSync_Bidireccional_v031.ps1` is optional and requires installing and configuring `rclone` on Windows (`onedrive:` remote).

## [0.3.0] - 2026-11-26

### Added
- **Android Exporter (`exportar_minecraft_v03.sh`):** Added clean staging before copy, Minecraft running process check via Shizuku (`rish`), `.manifest.json` generation with `SHA-256` and `size_bytes`, remote `SHA-256` verification via `rclone`, and final `.READY` marker publication.
- **Verified Windows Import (`MinecraftSync_Bidireccional.ps1`):** Automatic `incoming` imports now require `.READY` and validate `size_bytes` and `SHA-256` before touching the active world.
- **Dedicated `ImportRecovery`:** Atomically creates/replaces an `ImportRecovery` backup prior to overwriting the world on Windows.
- **Aligned `Publish` Contract:** Windows `Publish` now generates `.mcworld.manifest.json` and `.mcworld.READY` in `releases`.

### Changed
- **Clean Archiving:** Windows `Import` moves `.mcworld`, `.manifest.json`, and `.READY` together into `incoming/processed`.
- **Reliable ZIP Extraction:** Replaced `Expand-Archive` with `System.IO.Compression.ZipFile::ExtractToDirectory`.
- **Portability:** Replaced personal paths/identifiers with generic placeholders and translated all script comments to English.

## [0.2.0] - 2026-10-29

### Added
- **Android Export Automation:** Implemented automated world export and OneDrive upload from Android using Termux and Shizuku.

### Changed
- The Android export workflow no longer requires manually copying, zipping, and renaming folders to `.mcworld`.

### Notes
- Due to ongoing technical limitations on Android (Scoped Storage), downloading and importing `.mcworld` files into the game, as well as deleting old local backups on the device, still require manual execution.
