# Windroid-Minecraft-Sync

# 🌍 Windroid Minecraft Sync (WMSync)

![License](https://img.shields.io/badge/License-GPL_v3-blue.svg)
![Status](https://img.shields.io/badge/Status-Pre--release_v0.5.1-orange.svg)
![.NET](https://img.shields.io/badge/.NET_8_WPF-512BD4?style=flat&logo=dotnet&logoColor=white)
![PowerShell](https://img.shields.io/badge/PowerShell-%235391FE.svg?style=flat&logo=powershell&logoColor=white)

**Windroid Minecraft Sync** is a per-platform publish, backup, and import tool for moving Minecraft Bedrock worlds between Windows and Android devices using OneDrive as a shared transfer medium.

> **⚠️ Current Status (`v0.5.1` Pre-release):** The native **Windows Desktop App** (`windows-app/WMSync.Windows`, .NET 8 WPF) now features a fully polished Minecraft-themed dark UI with animations, a custom app icon, a guided first-launch Setup Wizard with one-click `rclone` installation, real-time operation phase progress (`Step X / Y`), safe local backup restoration, background cloud update detection (`New` badge), publish conflict warnings, multi-world cloud mapping, and Activity Log filters. Cross-device import is implemented and unit-tested, awaiting end-to-end validation with the upcoming Android v1 app. Legacy CLI scripts (`v0.3.2`) remain available below. This project provides **manual per-platform publish and import** workflows, **not** automatic background bidirectional synchronization or automatic conflict merging.

## 🖥️ Windows Desktop App (`windows-app/`) — v0.5.1 Pre-release

A native **C# / .NET 8 WPF** client (`windows-app/WMSync.Windows`) that wraps the verified publish/import/backup pipeline in a user-friendly desktop interface.

### Download & Run (Just Double-Click!)
1. Download **`WMSync-Windows-v0.5.1-win-x64.exe`** directly from this repository or from the [Releases](https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync/releases/tag/v0.5.1) page.
2. **Double-click** `WMSync-Windows-v0.5.1-win-x64.exe` to open it.
   - **No .NET installation required** (self-contained single-file executable).
   - **Local Backups & Restore** work immediately with no extra setup.
   - **OneDrive Sync (`Publish` / `Import`):** if `rclone.exe` is not installed yet, just click **Install rclone** inside the **Setup Wizard** (or **Settings**) to download and configure it automatically into `%LOCALAPPDATA%\WMSync\tools\rclone.exe` — no terminal required! (You can also install it via `winget install Rclone.Rclone` or place `rclone.exe` next to the app.)

> [!NOTE]
> **Windows SmartScreen warning:** Because this open-source executable is not signed with a paid commercial code-signing certificate, Windows Defender SmartScreen may display *"Windows protected your PC"* the first time you run it. Click **More info** → **Run anyway** to launch the app. All source code is public in this repository, so you can inspect or build it yourself at any time.

- **Android Companion Script (`v0.4.0`):** Download **`exportar_minecraft_v04.sh`** from the same release to export Android worlds directly into the `MinecraftSync/<WorldName>/snapshots/` layout with `device_id` and `device_name` support so Windows `v0.5.1` can import them immediately.

### Build from Source (Developers Only)
Requires **Windows 10/11** with the **.NET 8 SDK**:
```powershell
dotnet run --project .\windows-app\WMSync.Windows\WMSync.Windows.csproj
```
To run the automated unit test suite (28 tests):
```powershell
dotnet test .\windows-app\WMSync.Windows.Tests\WMSync.Windows.Tests.csproj
```

### Key Features
- **Polished Minecraft-Themed Dark UI:** 5 per-tab atmospheric animated backdrops (*Ender Chest*, *Command Block*, *Explorer Map*, *Open Book*, *Iron Compass*), dual-state animated pixel sidebar icons, dark native Windows title bar, custom rounded dark controls, slim scrollbars, and a custom multi-resolution Grass Block `.ico` app icon.
- **Guided 3-Step OneDrive Setup Wizard:** Automatically opens on first launch (and remains accessible from **Settings**), checks `rclone.exe` and Bedrock worlds, runs browser OAuth, and configures the active world and cloud folder in a scrollable, resizable dialog.
- **Real-Time Operation Phase Progress:** Shows a clean `Step X / Y` counter, brief localized phase description, proportional animated fill bar with continuous shimmer highlight, and mid-flight cancellation (terminates child `rclone.exe` processes).
- **Visual World Discovery & Multi-World Mapping:** Auto-detects GDK and UWP Minecraft Bedrock worlds with real `levelname.txt` names and in-memory `world_icon.jpeg` thumbnails, maintains per-world cloud folder mappings (`WorldCloudMappings`), and supports **Import as New World** when a cloud world isn't present locally yet.
- **Restore Local Backup Dialog:** One-click **Restore Backup (N)** modal separating the instant `ImportRecovery` rollback slot from timestamped local backups inside `initial/`, restoring safely with rollback protection.
- **Cloud Update Badge & Publish Conflict Warning:** Checks the cloud in the background on startup and world change to show a pulsing **`New`** badge on **Import from Cloud**, and displays a side-by-side **Publish Conflict** dialog (`Cancel`, `Publish Anyway`, `Import First`) when another device already has a ready snapshot.
- **Per-Device Identity & Multi-Device Snapshot Picker:** Each installation persists a unique `device_id` (12-hex) and editable `device_name` (defaulting to machine name). Publishing only replaces snapshots created by the same `device_id`, and importing presents a modal **Snapshot Picker** whenever multiple other devices have `.READY` snapshots available.
- **Platform-Agnostic Cloud Layout (Option B):** Uses `MinecraftSync/<WorldName>/snapshots/` (1 active snapshot per device) and `MinecraftSync/<WorldName>/archive/` (optional post-import archiving with configurable retention, default `1`).
- **Two-Layer Recovery & Safer Defaults:** Local backups default to `%LOCALAPPDATA%\WMSync\Backups` (avoiding OneDrive KFM file locks) with staged `ImportRecovery` swap and transient `.minecraft_previous_*` rollback. The "Close Minecraft before syncing" warning appears dynamically only when `Minecraft.Windows` is actually running.
- **Quick Folders:** One-click buttons to open **Local Backups**, the **Minecraft Worlds** folder, and **OneDrive** in the browser.
- **7 UI Languages:** Full localization parity across English (`en`), Spanish (`es`), Portuguese (`pt`), Italian (`it`), Russian (`ru`), Chinese (`zh`), and Japanese (`ja`).
- **Diagnostics & Filterable Activity Log:** Friendly status banner with suggested fixes on the main screen, plus a 4-column color-coded **Activity Log** (`Timestamp | Level | [Source] | Message`) with level filters (`All`, `OK`, `Warn`, `Err`, `Info`), search box, and Copy / Clear.

---

## 🛠️ Legacy / CLI Scripts (`v0.3.2`)

You can also run the Windows side with PowerShell scripts — both perform the `Backup`, `Publish`, and `Import` workflow with `.manifest.json`, `.READY`, `SHA-256` checks, and `ImportRecovery`:

1. **Standard (File Explorer / OneDrive Desktop Client) — `MinecraftSync_Bidireccional.ps1`**
   - Uses your local Windows OneDrive folder (`C:\Users\YourUser\OneDrive\MinecraftSync\...`).
   - **No extra tools required** beyond the built-in OneDrive desktop client.
2. **Optional (`rclone` CLI) — `MinecraftSync_Bidireccional_v031.ps1`**
   - Talks directly to OneDrive via `rclone` (`onedrive:` remote), without depending on the Windows OneDrive desktop client or File Explorer sync state.
   - Verifies remote file sizes and `quickxor` hashes directly against OneDrive before publishing `.READY`.
   - **Requires installing `rclone` on Windows** (available in `PATH`) and configuring the `onedrive:` remote via `rclone config`.

## How to Use

### 💻 Windows

1. Download either **`MinecraftSync_Bidireccional.ps1`** (OneDrive folder) or **`MinecraftSync_Bidireccional_v031.ps1`** (optional `rclone` version).
2. Edit the configuration block at the top of the script with your local paths and world name (`YourUser`, `YOUR_USER_ID`, `YOUR_WORLD_FOLDER`, `YOUR_WORLD_NAME`).
3. Open PowerShell in the folder where you saved the script.
4. If this is your first time running PowerShell scripts, allow local execution:
   ```powershell
   Set-ExecutionPolicy -Scope CurrentUser -ExecutionPolicy RemoteSigned
   ```
   And if Windows blocks the downloaded file:
   ```powershell
   Unblock-File -Path ".\MinecraftSync_Bidireccional.ps1"
   ```
5. Run one of the available actions (substitute `MinecraftSync_Bidireccional_v031.ps1` if using the `rclone` variant):
   * `.\MinecraftSync_Bidireccional.ps1 -Action Backup`
   * `.\MinecraftSync_Bidireccional.ps1 -Action Publish`
   * `.\MinecraftSync_Bidireccional.ps1 -Action Import`

#### Optional Flags
* `-KeepLocalBackups X`: change how many timestamped local backups to keep (default `3`).
* `-CreateLocalBackup $false` / `$true`: skip or enable timestamped local backups (`Import` always creates/updates `ImportRecovery` regardless).
* `-ConfirmCleanup $true` / `$false`: prompt before deleting backups beyond `KeepLocalBackups`.
* `-ImportFile "C:\path\to\world.mcworld"`: manually import a specific `.mcworld` file directly. Unlike automatic `incoming/` imports, sidecar `.manifest.json` and `.READY` files are optional in `-ImportFile` mode (if present, they are strictly validated; if both are absent, a warning is shown and external contract verification is skipped).

*(If using `MinecraftSync_Bidireccional_v031.ps1`, ensure `rclone` is installed, in your `PATH`, and `rclone lsd onedrive:` succeeds before running `Publish` or `Import`.)*

### 📱 Android (Automated Export & Manual Import)

Thanks to **Shizuku** and **Termux**, exporting your Minecraft worlds on Android is automated and verified!

#### 📤 Automated Export Setup (`exportar_minecraft_v03.sh`)

1. **Install Shizuku:**
   Download and install Shizuku from the [official Shizuku website](https://shizuku.rikka.app/). Start the service (Wireless Debugging, ADB, or Root) and link `rish` into Termux (`~/bin/rish`).

2. **Install Termux & Dependencies:**
   Download [Termux](https://github.com/termux/termux-app), grant storage access (`termux-setup-storage`), and install required packages:
   ```bash
   pkg update
   pkg install zip unzip rclone
   ```

3. **Configure the OneDrive Remote in Rclone:**
   Run `rclone config`, create a new remote named `onedrive` using **Microsoft OneDrive** (`onedrive`), leave `client_id`/`client_secret` blank, sign in with your Microsoft account, and select your personal OneDrive (`OneDrive (personal)`). Test with:
   ```bash
   rclone lsd onedrive:
   ```

4. **Configure and Run `exportar_minecraft_v03.sh`:**
   Edit `SOURCE`, `WORLD_NAME`, and `DEST` at the top of `exportar_minecraft_v03.sh`, make it executable (`chmod +x ~/exportar_minecraft_v03.sh`), and run:
   ```bash
   ~/exportar_minecraft_v03.sh
   ```
   The script checks that Minecraft is closed, cleans staging, packages and tests `.mcworld`, generates `.manifest.json` (`SHA-256` + `size_bytes`), verifies remote `SHA-256` after upload, and publishes `.READY` last.

---

#### 📥 Manual Import (Android)
Automated Android import is planned for `v1`. Currently:
1. Download the `.mcworld` file from `releases/` in your OneDrive app.
2. Tap to open the downloaded `.mcworld` file in your file manager.
3. Minecraft will launch automatically and import the world.

> **⚠️ Important Android Behavior:** When opening a `.mcworld` in Minecraft Bedrock Android, **Minecraft creates a new duplicated world with a new folder name** inside `minecraftWorlds` (and updates the visible last-modified date), even if an identical world already exists. It does **not** overwrite the existing world in place; deleting the previous duplicate must be done manually.

## 📂 Folder Structure & Paths

**💻 Local Windows Structure:**
* `[Your_Choice_Path]/YourWorldName/initial/`: Timestamped local backups.
* `[Your_Choice_Path]/YourWorldName/ImportRecovery/`: Durable recovery copy updated before every Windows `Import` via a staged swap (`.pending_ImportRecovery_*` + `.previous_ImportRecovery_*` with rollback on move failure). Note: this is distinct from the transient `.minecraft_previous_<Stamp>` folder used inside `minecraftWorlds` to roll back an immediate installation failure.

**☁️ OneDrive Structure — Desktop App v0.4.0+ (Option B, Platform-Agnostic):**
* `MinecraftSync/YourWorldName/snapshots/`: Active verified snapshots (`.mcworld`, `.mcworld.manifest.json`, `.mcworld.READY`), up to **1 active snapshot per `device_id`**. Filenames include platform, device tag, and timestamp (e.g., `MyWorld_windows_MyPC-a1b2c3_2026-12-22_00-00-00.mcworld`).
* `MinecraftSync/YourWorldName/archive/`: Previously imported snapshots moved here after a successful import (toggleable in Settings, configurable retention defaulting to `1`).

**☁️ OneDrive Structure — Legacy CLI Scripts v0.3.2 (`MinecraftSync/YourWorldName/`):**
* `backups/`: Optional manual backup space.
* `Concurrent/`: Reserved for future multi-device state tracking.
* `releases/`: Windows exports (`.mcworld`, `.mcworld.manifest.json`, `.mcworld.READY`).
* `incoming/`: Android exports (`.mcworld`, `.mcworld.manifest.json`, `.mcworld.READY`).
* `incoming/processed/`: Packages archived after a successful Windows `Import` (`.mcworld`, `.manifest.json`, and `.READY` moved together).

## ✨ Features (Current Phase)

### 💻 Windows
* **Two Sync Backends:** Choose between OneDrive desktop folder (`MinecraftSync_Bidireccional.ps1`) or direct `rclone` CLI (`MinecraftSync_Bidireccional_v031.ps1`).
* **Strict Contract Verification (Automatic `incoming/`):** Requires `.READY` (`status="READY"`), `.manifest.json` (`size_bytes > 0` and 64-hex `sha256` matching `.READY`), and a readable `.mcworld` ZIP (`level.dat` + `db/`) before touching `ImportRecovery` or the active world.
* **Two-Layer Recovery:** Staged `ImportRecovery` swap with rollback for durable pre-import recovery, plus transient `.minecraft_previous_<Stamp>` rollback during active-world replacement.
* **Timestamped Local Backups & Retention:** Configurable backup retention with optional confirmation prompt.

### 📱 Android
* **Automated Verified Export (`exportar_minecraft_v03.sh`):** Checks that Minecraft is closed via Shizuku (`rish`), cleans staging, validates `level.dat`/`db/` and ZIP integrity, verifies remote `SHA-256`, and publishes `.manifest.json` + `.READY`.
* **Scoped Storage Access:** Reads `Android/data/com.mojang.minecraftpe/...` via Shizuku without root.
