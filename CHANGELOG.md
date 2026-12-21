# Changelog

All notable changes to this project will be documented in this file.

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
