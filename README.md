<div align="center">

# 🌍 Windroid Minecraft Sync (WMSync)

**Back up and move your Minecraft Bedrock worlds between Windows and Android using your own OneDrive — free, open-source, and no Realms subscription required.**

![License](https://img.shields.io/badge/License-GPL_v3-blue.svg)
![Release](https://img.shields.io/badge/Release-v1.0.0-brightgreen.svg)
![Windows](https://img.shields.io/badge/Windows-.NET_8_WPF-512BD4?style=flat&logo=dotnet&logoColor=white)
![Android](https://img.shields.io/badge/Android-Kotlin_Compose-3DDC84?style=flat&logo=android&logoColor=white)
![Languages](https://img.shields.io/badge/Languages-7_(EN_ES_PT_IT_RU_ZH_JA)-informational)

### ⬇️ Quick Download — [Release v1.0.0](https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync/releases/tag/v1.0.0)

| Platform | Download | Setup |
| :--- | :--- | :--- |
| **💻 Windows 10/11** | [`WMSync-Windows-v1.0.0-win-x64.exe`](https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync/releases/tag/v1.0.0) | Double-click & run (no .NET needed; 1-click `rclone` install inside) |
| **📱 Android (ARM64)** | [`WMSync-Android-v1.0.0-arm64.apk`](https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync/releases/tag/v1.0.0) | Install APK + [Shizuku](https://shizuku.rikka.app/) (`rclone` is already built in — no Termux needed) |

</div>

---

## ⚡ How It Works

```mermaid
flowchart LR
    A["🎮 Your World<br/>(PC or Android)"] -->|"Publish<br/>(SHA-256 + .mcworld)"| B["☁️ Your OneDrive<br/>MinecraftSync/&lt;World&gt;/snapshots/"]
    B -->|"Import<br/>(Verified + Local Backup)"| C["📱 / 💻 Other Device<br/>(Ready to play)"]
```

| | What WMSync gives you |
| :--- | :--- |
| **🎯 Goal** | Play the same single-player Bedrock world on PC and Android without paying for Realms or zipping folders by hand. |
| **🔒 Safety** | Every transfer is verified by **size, SHA-256 hash, and ZIP structure** (`level.dat` + `db/`) using `.manifest.json` + `.READY` before touching your world. |
| **💾 Backups** | Automatic local backups before syncing, durable `ImportRecovery` rollback on Windows, and 1-click **Restore Backup (N)** on both platforms. |
| **🌍 Multi-World** | Auto-detects worlds with real names and thumbnails, keeps separate cloud folders per world, and tracks each device by ID to warn before overwriting newer snapshots. |
| **🗣️ Languages** | English, Español, Português, Italiano, Русский, 中文, 日本語 (auto-detects system language). |

> [!IMPORTANT]
> **Good to know before using:**
> - **Manual Publish / Import:** WMSync does **not** run automatic background sync or merge conflicting edits — you click **Publish** when done playing and **Import** on the other device.
> - **Android 11+ needs [Shizuku](https://shizuku.rikka.app/):** Android blocks normal apps from reading `Android/data/com.mojang.minecraftpe`. Start Shizuku via Wireless Debugging and **keep it running in the background** whenever you use WMSync on Android (if Android stops the Shizuku service, just reopen Shizuku and restart it).
> - **Android duplicates on import:** Opening a `.mcworld` in Minecraft Bedrock Android always creates a new world folder instead of overwriting the old one. WMSync waits to confirm the new folder exists before archiving the cloud snapshot.
> - **Windows SmartScreen:** Because the open-source `.exe` isn't commercially code-signed, Windows may show *"Windows protected your PC"* on first launch → click **More info** → **Run anyway** (or build from source below).

---

## 💻 Windows Desktop App (`windows-app/`)

Native **C# / .NET 8 WPF** app with a Minecraft-themed dark UI:

- **Guided 3-Step Setup Wizard:** Opens automatically on first launch, includes 1-click **`rclone.exe` installer**, checks Bedrock worlds, and connects OneDrive via browser OAuth.
- **Real-Time Progress & Safety:** Shows **`Step X / Y`** phase progress with a **Cancel** button, dynamic *"Close Minecraft"* warning (only when `Minecraft.Windows` is actually running), and a pulsing **`New`** badge on **Import** when another device uploads a newer snapshot.
- **Multi-World & Restore:** Per-world cloud mapping (`WorldCloudMappings`), **Import as New World** for missing cloud worlds, **Publish Conflict** dialog, and **Restore Backup (N)** modal.
- **Quick Folders & Diagnostics:** Direct buttons for Local Backups, `minecraftWorlds`, and OneDrive web, plus a 4-column filterable **Activity Log** (`All`, `OK`, `Warn`, `Err`, `Info` + search).

<details>
<summary><b>Build Windows app from source</b></summary>

Requires **Windows 10/11** and **.NET 8 SDK**:
```powershell
dotnet run --project .\windows-app\WMSync.Windows\WMSync.Windows.csproj
```
Run the 28 xUnit unit tests:
```powershell
dotnet test .\windows-app\WMSync.Windows.Tests\WMSync.Windows.Tests.csproj
```

</details>

---

## 📱 Android App (`android-app/`)

Native **Kotlin + Jetpack Compose** app with **embedded ARM64 `rclone`** and **Shizuku AIDL `UserService`**:

- **In-App OneDrive Login (`WebView`):** Keeps WMSync in the foreground during Microsoft sign-in (preventing Android/HyperOS from freezing `librclone.so`) and resolves `drive_id` automatically via Microsoft Graph.
- **Two-Phase Verified Import:** Strictly validates `.mcworld` + `.manifest.json` + `.READY`, launches Minecraft, and only moves the cloud snapshot to `archive/` after detecting the new folder in `minecraftWorlds`.
- **Full Feature Parity with Windows:** Auto-opening 3-step Setup Wizard, visual world selector with thumbnails, multi-world cloud mapping, **Restore Backup (N)**, **`Step X / Y`** phase progress, **`New`** badge, **Publish Conflict** dialog, filterable **Activity Log**, Copy Device ID, rotation-safe state, and matching 4×4 Grass Block adaptive icon.

<details>
<summary><b>Build Android app from source</b></summary>

Requires **JDK 21** and **Android SDK (`platforms/android-35`, `build-tools/35.0.0`)**:
```powershell
# 1. Fetch embedded ARM64 librclone.so
.\android-app\scripts\fetch-rclone-android.ps1
# 2. Run unit tests and build debug APK
Set-Location .\android-app
.\gradlew.bat testDebugUnitTest assembleDebug --no-daemon
```

</details>

---

## ☁️ Cloud Folder Layout (Option B)

```text
OneDrive/MinecraftSync/<WorldName>/
├── snapshots/   # 1 active verified snapshot per device (.mcworld + .manifest.json + .READY)
└── archive/     # Optional recently imported snapshots (default retention: 1)
```

Local Windows backups default to `%LOCALAPPDATA%\WMSync\Backups\<WorldName>\` (`initial\` timestamped backups + `ImportRecovery\`), safely outside OneDrive Known Folder Move.

---

<details>
<summary><b>🛠️ Legacy CLI Scripts (v0.3.2 PowerShell & Termux/Shizuku Bash)</b></summary>

The original script-based workflow remains available in the repo root:
- **Windows (File Explorer / OneDrive folder):** `MinecraftSync_Bidireccional.ps1`
- **Windows (optional `rclone` CLI):** `MinecraftSync_Bidireccional_v031.ps1`
- **Android (Termux + Shizuku):** `exportar_minecraft_v04.sh` (Option B `snapshots/` layout) and `exportar_minecraft_v03.sh` (legacy `incoming/` layout)

Windows CLI actions:
```powershell
.\MinecraftSync_Bidireccional.ps1 -Action Backup
.\MinecraftSync_Bidireccional.ps1 -Action Publish
.\MinecraftSync_Bidireccional.ps1 -Action Import
```
Optional flags: `-KeepLocalBackups X`, `-CreateLocalBackup $false|$true`, `-ConfirmCleanup $true|$false`, `-ImportFile "C:\path\to\world.mcworld"`.

Legacy v0.3.2 cloud paths under `MinecraftSync/<WorldName>/`: `releases/` (Windows exports), `incoming/` (Android exports), `incoming/processed/` (archived imports), `backups/`, and `Concurrent/` (reserved).

</details>

---

## 📄 License

Distributed under the **GPL v3** license. See [LICENSE](LICENSE) for details.
