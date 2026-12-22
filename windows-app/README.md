# WMSync Windows (`v0.5.0` Pre-release)

Native **C# / .NET 8 (WPF)** desktop client for **Windroid Minecraft Sync**, backed by `rclone` (`ICloudStorageProvider`), the platform-agnostic Option B cloud layout (`snapshots/` + `archive/`), and the hardened **v0.3.2** package contract.

## Implemented Features
- **Guided 3-Step Setup Wizard (`SetupWizardWindow`):** Automatically opens on first launch, verifies `rclone.exe` and Bedrock worlds, runs browser OAuth (`rclone authorize "onedrive"` + `rclone config create ... drive_type=personal`), and configures the active world and cloud folder target.
- **World Auto-Discovery & Multi-World Mapping (`WorldDiscoveryService`, `WorldNameHelper`):** Detects GDK (`%APPDATA%\Minecraft Bedrock\...`) and UWP (`%LOCALAPPDATA%\Packages\...`) worlds with real names (`levelname.txt`) and in-memory thumbnails (`world_icon.jpeg`), persists per-world cloud mappings (`WorldCloudMappings`), and supports **Import as New World**.
- **Verified `Backup`, `Publish`, `Import`, and `Restore` (`WorldSyncService` + `WorldPackageService`):**
  - Verifies `Minecraft.Windows` is closed before touching files and supports mid-flight cancellation.
  - Reports real-time operation phases (`Step X / Y` + localized description + animated progress bar).
  - Creates SHA-256 verified `.mcworld` archives, `.manifest.json` (with `device_id` & `device_name`), and `.READY` markers in `MinecraftSync/<WorldName>/snapshots/`.
  - Enforces strict `.READY` + `.manifest.json` + readable ZIP checks, updates `ImportRecovery` with staged swap, installs with rollback protection, and optionally archives to `archive/`.
  - Lists and restores local backups (`ImportRecovery` and timestamped `initial/` folders) safely via `RestoreBackupWindow`.
- **Cloud Update `New` Badge & Conflict Warning (`PublishConflictWindow`):** Checks OneDrive in the background on startup and world switch to highlight ready updates from other devices, and prompts before publishing if another device already has a ready snapshot.
- **Polished Minecraft-Themed Dark UI:** 5 per-tab atmospheric animated backdrops (`TabBackdropControl`), dual-state animated pixel sidebar icons, dark native title bar (`DarkTitleBarHelper`), custom Grass Block icon (`Assets/app.ico`), filterable 4-column Activity Log, and 7-language parity (`en`, `es`, `pt`, `it`, `ru`, `zh`, `ja`).

## Build, Run & Test
```powershell
dotnet build .\WMSync.Windows\WMSync.Windows.csproj
dotnet run --project .\WMSync.Windows\WMSync.Windows.csproj
dotnet test .\WMSync.Windows.Tests\WMSync.Windows.Tests.csproj
```

## Publish Standalone Single-File Executable
```powershell
dotnet publish .\WMSync.Windows\WMSync.Windows.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```
