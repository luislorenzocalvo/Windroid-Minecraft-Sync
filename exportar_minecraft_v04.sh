#!/data/data/com.termux/files/usr/bin/bash
set -Eeuo pipefail

# ============================================================
# Windroid Minecraft Sync (WMSync) - Android Exporter v0.4.0
# Platform-agnostic cloud layout (Option B):
#   onedrive:MinecraftSync/<WORLD_NAME>/snapshots/
# Requirements: Termux, zip, unzip, sha256sum, rclone, and Shizuku
# ============================================================

# ---------- CONFIGURATION ----------
# Replace YOUR_WORLD_FOLDER with the actual world folder name
# inside minecraftWorlds.
SOURCE="/storage/emulated/0/Android/data/com.mojang.minecraftpe/files/games/com.mojang/minecraftWorlds/YOUR_WORLD_FOLDER"

# Display name used by Windroid Minecraft Sync (must match Cloud World Name on Windows).
WORLD_NAME="YOUR_WORLD_NAME"

# Optional friendly device name. Leave empty to use the Android device model.
DEVICE_NAME=""

# Remote OneDrive folder (Option B snapshots layout). The "onedrive:" remote must exist in rclone.
DEST="onedrive:MinecraftSync/${WORLD_NAME}/snapshots"

BASE="$HOME/storage/downloads/MinecraftSync"
WORK="$HOME/MinecraftSync/work"
DEVICE_ID_FILE="$HOME/MinecraftSync/device_id"

# Shared Android staging folder so Shizuku can copy files to Termux-accessible storage.
STAGE="/storage/emulated/0/Download/MinecraftSync/tmp/world"

# ---------- FUNCTIONS ----------
log() {
    printf '[WMSync] %s\n' "$*"
}

die() {
    printf '[ERROR] %s\n' "$*" >&2
    exit 1
}

cleanup() {
    # Remove only private temporary files created by this script.
    rm -rf -- "$WORK/world"
}
trap cleanup EXIT

on_error() {
    local code=$?
    printf '[ERROR] Export failed (line %s, exit code %s).\n' \
        "${BASH_LINENO[0]:-unknown}" "$code" >&2
    exit "$code"
}
trap on_error ERR

# Escape strings for safe JSON output.
json_escape() {
    local value=$1
    value=${value//\\/\\\\}
    value=${value//\"/\\\"}
    value=${value//$'\n'/\\n}
    value=${value//$'\r'/\\r}
    value=${value//$'\t'/\\t}
    printf '%s' "$value"
}

# Quote arguments safely for the shell invoked through rish.
shell_quote() {
    printf '%q' "$1"
}

# Sanitize a string for use in snapshot filenames (letters, digits, hyphens).
sanitize_tag() {
    printf '%s' "$1" | tr -c 'A-Za-z0-9-' '-' | sed 's/--*/-/g; s/^-//; s/-$//' | cut -c1-24
}

# Persist a stable 12-hex device_id so publishing replaces only this device's snapshot.
resolve_device_id() {
    mkdir -p "$(dirname "$DEVICE_ID_FILE")"
    if [[ -f "$DEVICE_ID_FILE" ]]; then
        local existing
        existing=$(tr -cd '0-9a-fA-F' < "$DEVICE_ID_FILE" | cut -c1-12 | tr 'A-F' 'a-f')
        if [[ ${#existing} -eq 12 ]]; then
            printf '%s' "$existing"
            return
        fi
    fi

    local seed
    if [[ -r /proc/sys/kernel/random/uuid ]]; then
        seed=$(cat /proc/sys/kernel/random/uuid)
    else
        seed="$(date +%s%N)-$$-$(hostname 2>/dev/null || echo android)"
    fi

    local generated
    generated=$(printf '%s' "$seed" | sha256sum | awk '{print substr($1, 1, 12)}')
    printf '%s\n' "$generated" > "$DEVICE_ID_FILE"
    printf '%s' "$generated"
}

# Resolve a human-readable device name.
resolve_device_name() {
    if [[ -n "$DEVICE_NAME" ]]; then
        printf '%s' "$DEVICE_NAME"
        return
    fi

    local model=""
    if command -v getprop >/dev/null 2>&1; then
        model=$(getprop ro.product.model 2>/dev/null | tr -d '\r' || true)
    fi

    if [[ -n "$model" ]]; then
        printf '%s' "$model"
    else
        printf 'Android'
    fi
}

# ---------- VALIDATION ----------
[[ "$SOURCE" != *"YOUR_WORLD_FOLDER"* ]] ||
    die "Please configure SOURCE with the actual world folder name."

[[ "$WORLD_NAME" != "YOUR_WORLD_NAME" ]] ||
    die "Please configure WORLD_NAME with your shared cloud world name."

RISH="$HOME/bin/rish"

[[ -x "$RISH" ]] || die "Executable rish not found at $RISH."
command -v zip >/dev/null 2>&1 || die "Missing zip. Install it with: pkg install zip"
command -v unzip >/dev/null 2>&1 || die "Missing unzip. Install it with: pkg install unzip"
command -v sha256sum >/dev/null 2>&1 || die "Missing sha256sum."
command -v rclone >/dev/null 2>&1 || die "rclone not found. Install it with: pkg install rclone"

mkdir -p "$BASE" "$WORK"

DEVICE_ID=$(resolve_device_id)
RESOLVED_DEVICE_NAME=$(resolve_device_name)
SAFE_WORLD=$(sanitize_tag "$WORLD_NAME")
[[ -n "$SAFE_WORLD" ]] || SAFE_WORLD="World"
SAFE_DEVICE=$(sanitize_tag "$RESOLVED_DEVICE_NAME")
[[ -n "$SAFE_DEVICE" ]] || SAFE_DEVICE="Android"
DEVICE_TAG="${SAFE_DEVICE}-$(printf '%s' "$DEVICE_ID" | cut -c1-6)"

log "Device: $RESOLVED_DEVICE_NAME (ID: $DEVICE_ID)"
log "Target: $DEST"

log "Checking OneDrive connection..."
rclone lsd onedrive: >/dev/null ||
    die "Cannot access the 'onedrive:' remote. Check your rclone configuration."

log "Checking that Minecraft is closed..."
PROCESS_LIST=$(sh "$RISH" -c "ps -A" 2>/dev/null) ||
    die "Could not query running processes through Shizuku."

if printf '%s\n' "$PROCESS_LIST" | grep -q 'com\.mojang\.minecraftpe'; then
    die "Minecraft appears to be running. Close it completely and try again."
fi

log "Checking that the world exists..."
SOURCE_Q=$(shell_quote "$SOURCE")
sh "$RISH" -c \
    "test -f ${SOURCE_Q}/level.dat && test -d ${SOURCE_Q}/db" ||
    die "World not found or missing level.dat/db."

# Unique snapshot identifier matching the Windows v0.4.0 Option B naming convention.
STAMP=$(date '+%Y-%m-%d_%H-%M-%S')
FILENAME="${SAFE_WORLD}_android_${DEVICE_TAG}_${STAMP}.mcworld"
OUT="$BASE/$FILENAME"
MANIFEST="$BASE/${FILENAME}.manifest.json"
READY="$BASE/${FILENAME}.READY"

REMOTE_FILE="${DEST%/}/$FILENAME"
REMOTE_MANIFEST="${DEST%/}/$(basename "$MANIFEST")"
REMOTE_READY="${DEST%/}/$(basename "$READY")"

# ---------- WORLD COPY ----------
log "Preparing temporary directories..."
rm -rf -- "$WORK/world"
mkdir -p "$WORK/world"

# Always clean STAGE before copying to avoid mixing leftover files from previous exports.
log "Cleaning Android staging folder..."
STAGE_Q=$(shell_quote "$STAGE")
sh "$RISH" -c "rm -rf -- ${STAGE_Q} && mkdir -p -- ${STAGE_Q}" ||
    die "Could not clean/create staging folder through Shizuku."

log "Copying world from Android storage..."
sh "$RISH" -c \
    "cp -a -- ${SOURCE_Q}/. ${STAGE_Q}/" ||
    die "Shizuku could not copy the world to Downloads."

log "Copying world into Termux private workspace..."
STAGE_TERMUX="$HOME/storage/downloads/MinecraftSync/tmp/world"
[[ -d "$STAGE_TERMUX" ]] ||
    die "Shared staging folder not visible in Termux: $STAGE_TERMUX"

cp -a "$STAGE_TERMUX/." "$WORK/world/"

[[ -f "$WORK/world/level.dat" ]] ||
    die "Copied world is missing level.dat."
[[ -d "$WORK/world/db" ]] ||
    die "Copied world is missing the db folder."

# ---------- .MCWORLD PACKAGING ----------
log "Creating .mcworld archive..."
rm -f -- "$OUT"
(
    cd "$WORK/world"
    zip -qr "$OUT" .
)

log "Verifying .mcworld ZIP integrity..."
unzip -t "$OUT" >/dev/null ||
    die "The .mcworld archive failed ZIP integrity verification."

FILE_SIZE=$(wc -c < "$OUT" | tr -d '[:space:]')
FILE_SHA256=$(sha256sum "$OUT" | awk '{print $1}')
CREATED_AT=$(date -u '+%Y-%m-%dT%H:%M:%SZ')

# ---------- MANIFEST ----------
log "Generating manifest..."
WORLD_NAME_JSON=$(json_escape "$WORLD_NAME")
FILENAME_JSON=$(json_escape "$FILENAME")
SOURCE_FOLDER_JSON=$(json_escape "$(basename "$SOURCE")")
DEVICE_NAME_JSON=$(json_escape "$RESOLVED_DEVICE_NAME")

cat > "$MANIFEST" <<EOF
{
  "schema_version": 1,
  "operation": "android_export",
  "created_at": "$CREATED_AT",
  "platform": "android",
  "device_id": "$DEVICE_ID",
  "device_name": "$DEVICE_NAME_JSON",
  "world": {
    "name": "$WORLD_NAME_JSON",
    "folder_name": "$SOURCE_FOLDER_JSON"
  },
  "snapshot": {
    "filename": "$FILENAME_JSON",
    "size_bytes": $FILE_SIZE,
    "sha256": "$FILE_SHA256",
    "format": "mcworld"
  }
}
EOF

# ---------- UPLOAD AND VERIFICATION ----------
log "Ensuring remote snapshots directory..."
rclone mkdir "$DEST"

log "Uploading .mcworld..."
rclone copyto "$OUT" "$REMOTE_FILE"

log "Verifying remote .mcworld SHA-256..."
REMOTE_SHA256=$(rclone cat "$REMOTE_FILE" | sha256sum | awk '{print $1}')
[[ "$REMOTE_SHA256" == "$FILE_SHA256" ]] ||
    die "Remote SHA-256 mismatch. READY marker will not be published."

log "Uploading manifest..."
rclone copyto "$MANIFEST" "$REMOTE_MANIFEST"

# Verify the uploaded manifest content as well.
LOCAL_MANIFEST_SHA256=$(sha256sum "$MANIFEST" | awk '{print $1}')
REMOTE_MANIFEST_SHA256=$(rclone cat "$REMOTE_MANIFEST" | sha256sum | awk '{print $1}')
[[ "$REMOTE_MANIFEST_SHA256" == "$LOCAL_MANIFEST_SHA256" ]] ||
    die "Remote manifest SHA-256 mismatch. READY marker will not be published."

# READY is always published last. Its presence confirms the package and manifest
# were uploaded and the remote .mcworld passed SHA-256 verification.
cat > "$READY" <<EOF
{
  "status": "READY",
  "schema_version": 1,
  "filename": "$FILENAME_JSON",
  "sha256": "$FILE_SHA256",
  "manifest": "$(json_escape "$(basename "$MANIFEST")")",
  "created_at": "$CREATED_AT"
}
EOF

log "Publishing READY marker..."
rclone copyto "$READY" "$REMOTE_READY"

# ---------- SAFE SAME-DEVICE CLEANUP ----------
# Only after the new snapshot and .READY are published, delete older files
# belonging exclusively to this same device tag (never Windows or other devices).
log "Cleaning older snapshots from this device ($DEVICE_TAG)..."
CURRENT_BASE="$FILENAME"
CURRENT_MANIFEST="${FILENAME}.manifest.json"
CURRENT_READY="${FILENAME}.READY"
OWN_PATTERN="_android_${DEVICE_TAG}_"

while IFS= read -r entry; do
    [[ -n "$entry" ]] || continue
    case "$entry" in
        *"$OWN_PATTERN"*)
            if [[ "$entry" != "$CURRENT_BASE" && "$entry" != "$CURRENT_MANIFEST" && "$entry" != "$CURRENT_READY" ]]; then
                log "Removing previous own snapshot file: $entry"
                rclone deletefile "${DEST%/}/$entry" || \
                    log "Warning: could not remove old file '$entry'."
            fi
            ;;
    esac
done < <(rclone lsf --files-only "$DEST" 2>/dev/null || true)

log "Export completed successfully."
printf '\n'
printf 'World:       %s\n' "$WORLD_NAME"
printf 'Device:      %s (%s)\n' "$RESOLVED_DEVICE_NAME" "$DEVICE_ID"
printf 'File:        %s\n' "$OUT"
printf 'Size:        %s bytes\n' "$FILE_SIZE"
printf 'SHA-256:     %s\n' "$FILE_SHA256"
printf 'Destination: %s\n' "$DEST"
printf 'Manifest:    %s\n' "$REMOTE_MANIFEST"
printf 'READY:       %s\n' "$REMOTE_READY"
