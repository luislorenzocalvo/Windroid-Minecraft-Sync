# Windroid-Minecraft-Sync

# 🌍 Windroid Minecraft Sync (WMSync)

![License](https://img.shields.io/badge/License-GPL_v3-blue.svg)
![Status](https://img.shields.io/badge/Status-Early_Development-orange.svg)
![PowerShell](https://img.shields.io/badge/PowerShell-%235391FE.svg?style=flat&logo=powershell&logoColor=white)

**Windroid Minecraft Sync** is a per-platform publish and import automation tool for moving Minecraft Bedrock worlds between Windows and Android devices using OneDrive as a shared transfer medium.

> **⚠️ Current Status:** This project is in early development (`v0.3.2`). It provides **manual per-platform publish and import** workflows, **not** automatic bidirectional synchronization: there is currently no automatic change detection, no shared logical world identity across platforms (especially on Android), and no automatic conflict resolution (`Concurrent/` is reserved for future use).

## ⚠️ Two Windows Sync Options (Choose One)

You can run the Windows side in **two equivalent ways** — both perform the exact same `Backup`, `Publish`, and `Import` workflow with `.manifest.json`, `.READY`, `SHA-256` checks, and `ImportRecovery`:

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

**☁️ OneDrive Structure (`MinecraftSync/YourWorldName/`):**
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
