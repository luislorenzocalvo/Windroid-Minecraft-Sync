# WMSync Windows (v1 Scaffold)

Native **C# / .NET 8 (WPF)** project skeleton for **Windroid Minecraft Sync**.

## Architecture
- `Models/PackageManifest.cs`: v0.3.2 `.manifest.json` + `.READY` data models.
- `Services/ICloudStorageProvider.cs`: Provider-agnostic cloud interface (OneDrive, Google Drive, WebDAV/Nextcloud, or `rclone`).
- `Services/WorldDiscoveryService.cs`: Auto-detects Bedrock worlds in standard Windows GDK and UWP paths.
- `Services/WorldPackageService.cs`: ZIP readability (`level.dat` + `db/`) and SHA-256 verification helpers.
- `MainWindow.xaml` / `MainWindow.xaml.cs`: Dark UI shell aligned with the Android Material 3 client.

## Build & Run
```powershell
dotnet build .\WMSync.Windows\WMSync.Windows.csproj
dotnet run --project .\WMSync.Windows\WMSync.Windows.csproj
```
