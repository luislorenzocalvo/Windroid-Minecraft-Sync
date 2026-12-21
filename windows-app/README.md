# WMSync Windows (v1 Alpha)

Native **C# / .NET 8 (WPF)** desktop client for **Windroid Minecraft Sync**, backed by `rclone` (`ICloudStorageProvider`) and the hardened **v0.3.2** package contract.

## Implemented Features
- **Guided OneDrive Connection (`RcloneCloudStorageProvider`):** Detects `rclone.exe` automatically (app folder, `PATH`, or WinGet packages), checks connection status, and runs browser OAuth (`rclone authorize "onedrive"` + `rclone config create ... drive_type=personal`) without manual terminal steps.
- **World Auto-Discovery (`WorldDiscoveryService`):** Finds Minecraft Bedrock worlds in standard Windows GDK (`%APPDATA%\Minecraft Bedrock\...`) and UWP (`%LOCALAPPDATA%\Packages\...`) paths, or lets you browse manually.
- **Verified `Backup`, `Publish`, and `Import` (`WorldSyncService` + `WorldPackageService`):**
  - Verifies Minecraft is closed before touching files.
  - Creates SHA-256 verified `.mcworld` archives, `.manifest.json`, and `.READY` markers (`Publish`), verifying remote sizes and server-side `quickxor` hashes.
  - Enforces strict `.READY` + `.manifest.json` (`size_bytes > 0`, 64-hex `sha256`) + readable ZIP checks before touching `ImportRecovery` or the active world (`Import`).
  - Uses staged `ImportRecovery` swap (`.previous_ImportRecovery_*` rollback) and `.minecraft_previous_*` install rollback, then archives imported remote files into `incoming/processed`.

## Build & Run
```powershell
dotnet build .\WMSync.Windows\WMSync.Windows.csproj
dotnet run --project .\WMSync.Windows\WMSync.Windows.csproj
```
