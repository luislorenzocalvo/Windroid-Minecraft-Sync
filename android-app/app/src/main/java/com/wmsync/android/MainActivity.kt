package com.wmsync.android

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.BitmapFactory
import android.net.Uri
import android.os.Bundle
import android.webkit.CookieManager
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Cloud
import androidx.compose.material.icons.filled.Description
import androidx.compose.material.icons.filled.HelpOutline
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Sync
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.core.content.FileProvider
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.wmsync.android.cloud.RcloneAndroidCloudProvider
import com.wmsync.android.i18n.ErrorHelper
import com.wmsync.android.i18n.LocalizationService
import com.wmsync.android.shizuku.AndroidWorldEntry
import com.wmsync.android.shizuku.RealShizukuWorldAccess
import com.wmsync.android.shizuku.ShizukuStatus
import com.wmsync.android.shizuku.ShizukuWorldAccess
import com.wmsync.android.sync.AppSettings
import com.wmsync.android.sync.LocalBackupInfo
import com.wmsync.android.sync.OperationPhaseUpdate
import com.wmsync.android.sync.PendingAndroidImport
import com.wmsync.android.sync.RemoteSnapshotInfo
import com.wmsync.android.sync.SettingsRepository
import com.wmsync.android.sync.WorldNameHelper
import com.wmsync.android.sync.WorldPackageService
import com.wmsync.android.sync.WorldSyncService
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import rikka.shizuku.Shizuku
import java.io.File
import java.time.LocalTime
import java.time.format.DateTimeFormatter

private val BgDark = Color(0xFF0E1116)
private val CardDark = Color(0xFF171C22)
private val InsetDark = Color(0xFF101419)
private val BorderDark = Color(0xFF28303B)
private val AccentEmerald = Color(0xFF22C55E)
private val AccentDiamond = Color(0xFF38BDF8)
private val AccentAmber = Color(0xFFF59E0B)
private val AccentRed = Color(0xFFEF4444)
private val TextPrimary = Color(0xFFF1F5F9)
private val TextMuted = Color(0xFF94A3B8)

private const val REPO_URL = "https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync"
private const val RELEASES_URL = "https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync/releases"
private const val ISSUES_URL = "https://github.com/luislorenzocalvo/Windroid-Minecraft-Sync/issues"

data class LogEntry(
    val timestamp: String,
    val level: String,
    val source: String,
    val message: String,
    val color: Color
)

class MainActivity : ComponentActivity() {

    private lateinit var settingsRepo: SettingsRepository
    private lateinit var shizukuAccess: RealShizukuWorldAccess
    private lateinit var cloudProvider: RcloneAndroidCloudProvider
    private lateinit var syncService: WorldSyncService
    private val shizukuEventTrigger = mutableIntStateOf(0)

    private val permissionListener = Shizuku.OnRequestPermissionResultListener { requestCode, grantResult ->
        if (requestCode == ShizukuWorldAccess.REQUEST_CODE_SHIZUKU) {
            shizukuEventTrigger.intValue++
            if (grantResult == PackageManager.PERMISSION_GRANTED) {
                // Triggered refresh in Compose via shizukuEventTrigger
            }
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        settingsRepo = SettingsRepository(this)
        val initialSettings = settingsRepo.load()
        shizukuAccess = RealShizukuWorldAccess(this)
        cloudProvider = RcloneAndroidCloudProvider(this, initialSettings.remoteName)
        val backupsRoot = File(getExternalFilesDir(null) ?: filesDir, "backups")
        // Use externalCacheDir (accessible to Shizuku's shell UID 2000), never private internal cacheDir.
        val workRoot = File(externalCacheDir ?: getExternalFilesDir("work") ?: cacheDir, "wmsync_work")
        val importsRoot = File(externalCacheDir ?: cacheDir, "imports")
        syncService = WorldSyncService(WorldPackageService(), workRoot, backupsRoot, importsRoot)

        runCatching { Shizuku.addRequestPermissionResultListener(permissionListener) }

        setContent {
            MaterialTheme(
                colorScheme = darkColorScheme(
                    background = BgDark,
                    surface = CardDark,
                    primary = AccentDiamond,
                    secondary = AccentEmerald,
                    onBackground = TextPrimary,
                    onSurface = TextPrimary
                )
            ) {
                WMSyncAndroidApp(
                    settingsRepo = settingsRepo,
                    shizukuAccess = shizukuAccess,
                    cloudProvider = cloudProvider,
                    syncService = syncService,
                    shizukuEventTrigger = shizukuEventTrigger.intValue,
                    onOpenUrl = { url -> openUrl(url) },
                    onLaunchMcworld = { path -> launchMcworldInMinecraft(path) }
                )
            }
        }
    }

    override fun onDestroy() {
        runCatching { Shizuku.removeRequestPermissionResultListener(permissionListener) }
        cloudProvider.cancelActiveProcess()
        shizukuAccess.close()
        super.onDestroy()
    }

    private fun openUrl(url: String) {
        runCatching {
            startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
        }
    }

    private fun launchMcworldInMinecraft(localPath: String) {
        val file = File(localPath)
        val uri = FileProvider.getUriForFile(this, "$packageName.fileprovider", file)
        val intent = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, "application/octet-stream")
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            setPackage("com.mojang.minecraftpe")
        }
        try {
            startActivity(intent)
        } catch (_: Throwable) {
            // Fallback without forcing package if Minecraft uses an alternate intent handler
            val fallback = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(uri, "application/octet-stream")
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            startActivity(Intent.createChooser(fallback, "Open .mcworld with Minecraft"))
        }
    }
}

@Composable
private fun WMSyncAndroidApp(
    settingsRepo: SettingsRepository,
    shizukuAccess: RealShizukuWorldAccess,
    cloudProvider: RcloneAndroidCloudProvider,
    syncService: WorldSyncService,
    shizukuEventTrigger: Int,
    onOpenUrl: (String) -> Unit,
    onLaunchMcworld: (String) -> Unit
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val lifecycleOwner = LocalLifecycleOwner.current

    var settings by remember { mutableStateOf(settingsRepo.load()) }
    val loc = remember {
        LocalizationService().apply { setLanguage(settings.language) }
    }
    var langVersion by remember { mutableIntStateOf(0) }
    LaunchedEffect(settings.language) {
        loc.setLanguage(settings.language)
        langVersion++
    }

    var selectedTab by remember { mutableIntStateOf(0) }
    var shizukuStatus by remember { mutableStateOf(shizukuAccess.getStatus()) }
    var isCloudConnected by remember { mutableStateOf(false) }
    var isMinecraftRunning by remember { mutableStateOf(false) }
    var worlds by remember { mutableStateOf<List<AndroidWorldEntry>>(emptyList()) }
    var activeJob by remember { mutableStateOf<Job?>(null) }
    val isBusy = activeJob != null

    var bannerTitle by remember { mutableStateOf("WMSync") }
    var bannerBody by remember { mutableStateOf(loc.get("StatusReady")) }
    var bannerFix by remember { mutableStateOf<String?>(null) }
    var bannerColor by remember { mutableStateOf(BorderDark) }

    var pendingImport by remember { mutableStateOf<PendingAndroidImport?>(null) }
    var pickerCandidates by remember { mutableStateOf<List<RemoteSnapshotInfo>?>(null) }
    var conflictSnapshot by remember { mutableStateOf<RemoteSnapshotInfo?>(null) }
    var restoreBackupsList by remember { mutableStateOf<List<LocalBackupInfo>?>(null) }
    var showSetupWizard by remember { mutableStateOf(!settings.hasCompletedInitialSetup) }
    var oauthUrl by remember { mutableStateOf<String?>(null) }
    var activePhase by remember { mutableStateOf<OperationPhaseUpdate?>(null) }
    var cloudNewSnapshot by remember { mutableStateOf<RemoteSnapshotInfo?>(null) }
    var localBackupsCount by remember { mutableIntStateOf(0) }
    val logs = remember { mutableStateListOf<LogEntry>() }

    fun refreshLocalBackupsCount() {
        localBackupsCount = runCatching { syncService.listLocalBackups(settings).size }.getOrDefault(0)
    }

    fun appendLog(message: String) {
        val (level, color) = when {
            message.contains("[ERROR]", ignoreCase = true) -> "Err" to AccentRed
            message.contains("Warning", ignoreCase = true) ||
                message.contains("[Cancel", ignoreCase = true) -> "Warn" to AccentAmber
            message.contains("Completed", ignoreCase = true) ||
                message.contains("verified", ignoreCase = true) ||
                message.contains("connected", ignoreCase = true) -> "OK" to AccentEmerald
            else -> "Info" to TextPrimary
        }
        val tagMatch = Regex("^\\[([^\\]]+)]\\s*(.*)$").find(message.trim())
        val source = tagMatch?.groupValues?.getOrNull(1) ?: "WMSync"
        val cleanMsg = tagMatch?.groupValues?.getOrNull(2)?.ifBlank { message } ?: message
        val ts = LocalTime.now().format(DateTimeFormatter.ofPattern("HH:mm:ss"))
        logs.add(LogEntry(ts, level, source, cleanMsg, color))
    }

    fun updateSettings(next: AppSettings) {
        settings = next
        cloudProvider.setRemoteName(next.remoteName)
        settingsRepo.save(next)
    }

    fun selectLocalWorld(entry: AndroidWorldEntry, allWorlds: List<AndroidWorldEntry> = worlds) {
        val pairs = allWorlds.map { it.folderName to it.displayName }
        val (resolvedCloud, updatedMappings) = WorldNameHelper.resolveCloudWorldName(
            mappings = settings.worldCloudMappings,
            folderName = entry.folderName,
            displayName = entry.displayName,
            allWorlds = pairs
        )
        updateSettings(
            settings.copy(
                selectedWorldFolder = entry.folderName,
                selectedWorldDisplayName = entry.displayName,
                cloudWorldName = resolvedCloud,
                worldCloudMappings = updatedMappings
            )
        )
    }

    fun refreshWorlds() {
        if (shizukuAccess.getStatus() != ShizukuStatus.READY) return
        scope.launch {
            runCatching { shizukuAccess.listWorlds() }
                .onSuccess { list ->
                    worlds = list
                    if (list.isNotEmpty()) {
                        val current = list.firstOrNull { it.folderName == settings.selectedWorldFolder }
                        if (current != null) {
                            selectLocalWorld(current, list)
                        } else if (settings.selectedWorldFolder.isBlank()) {
                            selectLocalWorld(list.first(), list)
                        }
                    }
                    appendLog("[Discovery] Found ${list.size} world(s).")
                }
                .onFailure { ex ->
                    appendLog("[ERROR] Discovery: ${ex.message}")
                }
        }
    }

    fun refreshCloudStatus() {
        scope.launch {
            cloudProvider.setRemoteName(settings.remoteName)
            val (ok, detail) = cloudProvider.checkConnectionDiagnostic()
            isCloudConnected = ok
            appendLog(
                if (ok) "[Cloud] Connected via ${cloudProvider.displayName}."
                else "[Cloud] Remote is not connected yet.${if (detail.isNotBlank()) " ($detail)" else ""}"
            )
        }
    }

    fun runOperation(name: String, block: suspend () -> Unit) {
        if (activeJob != null) return
        activeJob = scope.launch {
            try {
                block()
                bannerColor = AccentEmerald
                bannerTitle = loc.get("StatusSuccessTitle")
                bannerBody = "$name — OK"
                bannerFix = null
            } catch (_: CancellationException) {
                appendLog("[Cancelled] $name was cancelled.")
                bannerColor = AccentAmber
                bannerTitle = loc.get("StatusCancelledTitle")
                bannerBody = name
                bannerFix = null
            } catch (ex: Throwable) {
                val friendly = ErrorHelper.classify(ex, loc)
                appendLog("[ERROR] $name: ${friendly.summary}")
                appendLog("[ERROR] ${loc.get("SuggestedFixLabel")} ${friendly.solution}")
                appendLog("[ERROR] Detail: ${friendly.technicalDetails}")
                bannerColor = AccentRed
                bannerTitle = loc.get("StatusErrorTitle")
                bannerBody = friendly.summary
                bannerFix = "${loc.get("SuggestedFixLabel")} ${friendly.solution}"
            } finally {
                activeJob = null
                activePhase = null
                oauthUrl = null
                isMinecraftRunning = shizukuAccess.isMinecraftRunning()
                refreshLocalBackupsCount()
            }
        }
    }

    // Refresh local backups count whenever world changes
    LaunchedEffect(settings.cloudWorldName, settings.selectedWorldFolder) {
        refreshLocalBackupsCount()
    }

    // Silent background check for newer cloud snapshot from another device ("New" badge)
    LaunchedEffect(isCloudConnected, settings.cloudWorldName, settings.remoteName) {
        if (!isCloudConnected || settings.cloudWorldName.isBlank()) {
            cloudNewSnapshot = null
            return@LaunchedEffect
        }
        runCatching {
            syncService.listRemoteSnapshots(settings, cloudProvider)
                .firstOrNull { !it.isCurrentDevice }
        }.onSuccess { snap ->
            cloudNewSnapshot = snap
        }.onFailure {
            // Silent by design during background polling
        }
    }

    // Initial load & Shizuku permission callback reaction
    LaunchedEffect(shizukuEventTrigger) {
        shizukuStatus = shizukuAccess.getStatus()
        if (shizukuStatus == ShizukuStatus.READY) {
            refreshWorlds()
        }
        refreshCloudStatus()
    }

    // Dynamic Minecraft-running polling every 4 seconds
    LaunchedEffect(shizukuStatus) {
        while (true) {
            isMinecraftRunning = if (shizukuStatus == ShizukuStatus.READY) {
                shizukuAccess.isMinecraftRunning()
            } else {
                false
            }
            delay(4_000L)
        }
    }

    // Refresh Shizuku & Minecraft status whenever returning to the app
    DisposableEffect(lifecycleOwner) {
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_RESUME) {
                val nextStatus = shizukuAccess.getStatus()
                shizukuStatus = nextStatus
                if (nextStatus == ShizukuStatus.READY && worlds.isEmpty()) {
                    refreshWorlds()
                }
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose { lifecycleOwner.lifecycle.removeObserver(observer) }
    }

    // Suppress unused state read warning for language re-composition trigger
    @Suppress("UNUSED_EXPRESSION")
    langVersion

    // Multi-device snapshot picker modal
    pickerCandidates?.let { candidates ->
        AlertDialog(
            onDismissRequest = { pickerCandidates = null },
            containerColor = CardDark,
            title = { Text(loc.get("PickerTitle"), color = TextPrimary, fontWeight = FontWeight.Bold) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(loc.get("PickerSubtitle"), color = TextMuted, fontSize = 13.sp)
                    candidates.forEach { snap ->
                        Card(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable {
                                    pickerCandidates = null
                                    runOperation("Import") {
                                        val pending = syncService.prepareImport(
                                            settings = settings,
                                            shizuku = shizukuAccess,
                                            cloud = cloudProvider,
                                            onLog = ::appendLog,
                                            targetMcworldName = snap.mcworldName,
                                            cloudWorldNameOverride = snap.cloudWorldName
                                        )
                                        pendingImport = pending
                                        onLaunchMcworld(pending.localMcworldPath)
                                    }
                                },
                            colors = CardDefaults.cardColors(containerColor = InsetDark),
                            border = BorderStroke(1.dp, BorderDark)
                        ) {
                            Column(modifier = Modifier.padding(12.dp)) {
                                val worldPrefix = snap.cloudWorldName.takeIf { it.isNotBlank() }?.let { "[$it] " }.orEmpty()
                                Text(
                                    text = "$worldPrefix${snap.deviceName ?: snap.platform} (${snap.platform})",
                                    color = TextPrimary,
                                    fontWeight = FontWeight.SemiBold,
                                    fontSize = 14.sp
                                )
                                Text(
                                    text = "${snap.createdAt} • ${formatSize(snap.sizeBytes)}",
                                    color = TextMuted,
                                    fontSize = 12.sp
                                )
                            }
                        }
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = { pickerCandidates = null }) {
                    Text(loc.get("BtnCancel"), color = TextMuted)
                }
            }
        )
    }

    // In-app OneDrive OAuth WebView dialog so Android/HyperOS never freezes librclone.so
    oauthUrl?.let { url ->
        OneDriveAuthDialog(
            url = url,
            loc = loc,
            onOpenExternal = { onOpenUrl(url) },
            onCancel = {
                oauthUrl = null
                cloudProvider.cancelActiveProcess()
                activeJob?.cancel()
            }
        )
    }

    // Publish conflict guard modal
    conflictSnapshot?.let { remoteSnap ->
        AlertDialog(
            onDismissRequest = { conflictSnapshot = null },
            containerColor = CardDark,
            title = { Text(loc.get("ConflictTitle"), color = AccentAmber, fontWeight = FontWeight.Bold) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(
                        text = loc.format(
                            "ConflictSubtitle",
                            remoteSnap.deviceName ?: remoteSnap.platform,
                            remoteSnap.worldDisplayName ?: settings.cloudWorldName
                        ),
                        color = TextPrimary,
                        fontSize = 13.sp
                    )
                    Surface(
                        color = InsetDark,
                        shape = RoundedCornerShape(8.dp),
                        border = BorderStroke(1.dp, BorderDark)
                    ) {
                        Column(modifier = Modifier.padding(10.dp)) {
                            Text(
                                text = "${remoteSnap.deviceName ?: remoteSnap.platform} (${remoteSnap.platform.uppercase()})",
                                color = AccentDiamond,
                                fontSize = 12.sp,
                                fontWeight = FontWeight.SemiBold
                            )
                            Text(
                                text = "${remoteSnap.createdAt} • ${formatSize(remoteSnap.sizeBytes)}",
                                color = TextMuted,
                                fontSize = 11.sp
                            )
                        }
                    }
                }
            },
            confirmButton = {
                Button(
                    onClick = {
                        conflictSnapshot = null
                        runOperation("Import") {
                            val pending = syncService.prepareImport(
                                settings = settings,
                                shizuku = shizukuAccess,
                                cloud = cloudProvider,
                                onLog = ::appendLog,
                                targetMcworldName = remoteSnap.mcworldName,
                                cloudWorldNameOverride = remoteSnap.cloudWorldName
                            )
                            pendingImport = pending
                            onLaunchMcworld(pending.localMcworldPath)
                        }
                    },
                    colors = ButtonDefaults.buttonColors(containerColor = AccentDiamond)
                ) {
                    Text(loc.get("BtnImportFirst"), color = BgDark)
                }
            },
            dismissButton = {
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    TextButton(onClick = { conflictSnapshot = null }) {
                        Text(loc.get("BtnCancel"), color = TextMuted)
                    }
                    TextButton(
                        onClick = {
                            conflictSnapshot = null
                            runOperation("Publish") {
                                syncService.publish(settings, shizukuAccess, cloudProvider, ::appendLog)
                            }
                        }
                    ) {
                        Text(loc.get("BtnPublishAnyway"), color = AccentAmber)
                    }
                }
            }
        )
    }

    // Restore local backup modal
    restoreBackupsList?.let { backups ->
        AlertDialog(
            onDismissRequest = { restoreBackupsList = null },
            containerColor = CardDark,
            title = { Text(loc.get("RestoreTitle"), color = TextPrimary, fontWeight = FontWeight.Bold) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(
                        text = if (backups.isEmpty()) loc.get("RestoreEmpty")
                        else loc.format("RestoreSubtitle", settings.selectedWorldDisplayName.ifBlank { settings.cloudWorldName }),
                        color = TextMuted,
                        fontSize = 13.sp
                    )
                    backups.forEach { backup ->
                        Card(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable {
                                    restoreBackupsList = null
                                    runOperation("Restore Backup") {
                                        val mcworld = syncService.prepareRestoreBackup(
                                            backup = backup,
                                            worldName = settings.cloudWorldName.ifBlank { "World" },
                                            onLog = ::appendLog
                                        )
                                        onLaunchMcworld(mcworld.absolutePath)
                                    }
                                },
                            colors = CardDefaults.cardColors(containerColor = InsetDark),
                            border = BorderStroke(1.dp, BorderDark)
                        ) {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(12.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                Text(backup.name, color = TextPrimary, fontFamily = FontFamily.Monospace, fontSize = 12.sp)
                                Text(loc.get("BtnRestoreSelected"), color = AccentEmerald, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
                            }
                        }
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = { restoreBackupsList = null }) {
                    Text(loc.get("BtnCancel"), color = TextMuted)
                }
            }
        )
    }

    // 3-step initial setup guide wizard
    if (showSetupWizard) {
        SetupWizardDialog(
            loc = loc,
            shizukuStatus = shizukuStatus,
            isCloudConnected = isCloudConnected,
            worlds = worlds,
            settings = settings,
            isBusy = isBusy,
            onDismiss = {
                showSetupWizard = false
                if (!settings.hasCompletedInitialSetup) {
                    updateSettings(settings.copy(hasCompletedInitialSetup = true))
                }
            },
            onOpenShizuku = {
                val launch = context.packageManager.getLaunchIntentForPackage("moe.shizuku.privileged.api")
                if (launch != null) {
                    context.startActivity(launch)
                } else {
                    onOpenUrl("https://shizuku.rikka.app/")
                }
            },
            onCheckShizuku = {
                val current = shizukuAccess.getStatus()
                shizukuStatus = current
                when (current) {
                    ShizukuStatus.PERMISSION_REQUIRED -> shizukuAccess.requestPermission()
                    ShizukuStatus.READY -> refreshWorlds()
                    ShizukuStatus.NOT_INSTALLED -> onOpenUrl("https://shizuku.rikka.app/")
                    ShizukuStatus.SERVICE_NOT_RUNNING -> appendLog("[Shizuku] Service not running. Start Shizuku via Wireless Debugging.")
                }
            },
            onConnectOneDrive = {
                runOperation("Connect OneDrive") {
                    cloudProvider.setRemoteName(settings.remoteName)
                    appendLog("[Cloud] Starting OneDrive OAuth...")
                    val ok = cloudProvider.connect(
                        onAuthUrl = { authUrl ->
                            oauthUrl = authUrl
                        },
                        onLog = ::appendLog
                    )
                    isCloudConnected = ok
                    appendLog(if (ok) "[Cloud] OneDrive connected and verified." else "[Cloud] Connection check failed.")
                }
            },
            onCheckCloud = {
                runOperation("Check OneDrive") {
                    cloudProvider.setRemoteName(settings.remoteName)
                    val (ok, detail) = cloudProvider.checkConnectionDiagnostic()
                    isCloudConnected = ok
                    appendLog(
                        if (ok) "[Cloud] Connected via ${cloudProvider.displayName}."
                        else "[Cloud] Remote is not connected yet.${if (detail.isNotBlank()) " ($detail)" else ""}"
                    )
                    if (!ok) {
                        throw IllegalStateException("Cloud storage is not connected.${if (detail.isNotBlank()) " Detail: $detail" else ""}")
                    }
                }
            },
            onSelectWorld = { entry -> selectLocalWorld(entry) },
            onUpdateSettings = ::updateSettings
        )
    }

    Scaffold(
        containerColor = BgDark,
        bottomBar = {
            NavigationBar(containerColor = CardDark) {
                NavigationBarItem(
                    selected = selectedTab == 0,
                    onClick = { selectedTab = 0 },
                    icon = { Icon(Icons.Filled.Sync, contentDescription = null) },
                    label = { Text(loc.get("NavSync")) }
                )
                NavigationBarItem(
                    selected = selectedTab == 1,
                    onClick = { selectedTab = 1 },
                    icon = { Icon(Icons.Filled.Settings, contentDescription = null) },
                    label = { Text(loc.get("NavSettings")) }
                )
                NavigationBarItem(
                    selected = selectedTab == 2,
                    onClick = { selectedTab = 2 },
                    icon = { Icon(Icons.Filled.Description, contentDescription = null) },
                    label = {
                        Text(if (logs.isEmpty()) loc.get("NavLog") else "${loc.get("NavLog")} (${logs.size})")
                    }
                )
                NavigationBarItem(
                    selected = selectedTab == 3,
                    onClick = { selectedTab = 3 },
                    icon = { Icon(Icons.Filled.HelpOutline, contentDescription = null) },
                    label = { Text(loc.get("NavHelp")) }
                )
            }
        }
    ) { innerPadding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(innerPadding)
                .verticalScroll(rememberScrollState())
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            // Header
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    GrassBlockEmblem(modifier = Modifier.size(34.dp))
                    Column {
                        Text("WMSync", fontSize = 22.sp, fontWeight = FontWeight.Bold, color = TextPrimary)
                        Text(loc.get("AppSubtitle"), fontSize = 12.sp, color = TextMuted)
                    }
                }
                Surface(
                    modifier = Modifier.clickable(enabled = !isCloudConnected) { showSetupWizard = true },
                    shape = RoundedCornerShape(999.dp),
                    color = InsetDark,
                    border = BorderStroke(1.dp, BorderDark)
                ) {
                    Row(
                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Box(
                            modifier = Modifier
                                .size(8.dp)
                                .clip(CircleShape)
                                .background(if (isCloudConnected) AccentEmerald else AccentAmber)
                        )
                        Spacer(modifier = Modifier.width(6.dp))
                        Text(
                            text = if (isCloudConnected) loc.get("CloudConnected") else loc.get("CloudNotConnected"),
                            color = if (isCloudConnected) AccentEmerald else TextMuted,
                            fontSize = 12.sp,
                            fontWeight = FontWeight.SemiBold
                        )
                    }
                }
            }

            when (selectedTab) {
                0 -> SyncTab(
                    loc = loc,
                    shizukuStatus = shizukuStatus,
                    isMinecraftRunning = isMinecraftRunning,
                    worlds = worlds,
                    settings = settings,
                    isBusy = isBusy,
                    activePhase = activePhase,
                    cloudNewSnapshot = cloudNewSnapshot,
                    localBackupsCount = localBackupsCount,
                    bannerTitle = bannerTitle,
                    bannerBody = bannerBody,
                    bannerFix = bannerFix,
                    bannerColor = bannerColor,
                    pendingImport = pendingImport,
                    onCheckShizuku = {
                        val current = shizukuAccess.getStatus()
                        shizukuStatus = current
                        when (current) {
                            ShizukuStatus.PERMISSION_REQUIRED -> shizukuAccess.requestPermission()
                            ShizukuStatus.READY -> refreshWorlds()
                            ShizukuStatus.NOT_INSTALLED -> onOpenUrl("https://shizuku.rikka.app/")
                            ShizukuStatus.SERVICE_NOT_RUNNING -> {
                                appendLog("[Shizuku] Service not running. Start Shizuku via Wireless Debugging.")
                            }
                        }
                    },
                    onSelectWorld = { entry ->
                        selectLocalWorld(entry)
                    },
                    onRefreshWorlds = ::refreshWorlds,
                    onBackup = {
                        runOperation("Backup") {
                            syncService.backup(settings, shizukuAccess, ::appendLog) { activePhase = it }
                        }
                    },
                    onOpenRestore = {
                        restoreBackupsList = syncService.listLocalBackups(settings)
                    },
                    onOpenSetupWizard = { showSetupWizard = true },
                    onPublish = {
                        runOperation("Publish") {
                            val remoteOthers = runCatching {
                                if (settings.cloudWorldName.isNotBlank() && isCloudConnected) {
                                    syncService.listRemoteSnapshots(settings, cloudProvider)
                                        .filter { !it.isCurrentDevice }
                                } else {
                                    emptyList()
                                }
                            }.getOrDefault(emptyList())

                            if (remoteOthers.isNotEmpty()) {
                                conflictSnapshot = remoteOthers.first()
                            } else {
                                syncService.publish(settings, shizukuAccess, cloudProvider, ::appendLog) { activePhase = it }
                                cloudNewSnapshot = null
                            }
                        }
                    },
                    onImport = {
                        runOperation("Import") {
                            val currentOthers = if (settings.cloudWorldName.isNotBlank()) {
                                syncService.listRemoteSnapshots(settings, cloudProvider)
                                    .filter { !it.isCurrentDevice }
                            } else {
                                emptyList()
                            }

                            if (currentOthers.size == 1) {
                                val chosen = currentOthers.first()
                                val pending = syncService.prepareImport(
                                    settings = settings,
                                    shizuku = shizukuAccess,
                                    cloud = cloudProvider,
                                    onLog = ::appendLog,
                                    targetMcworldName = chosen.mcworldName,
                                    cloudWorldNameOverride = chosen.cloudWorldName
                                )
                                pendingImport = pending
                                onLaunchMcworld(pending.localMcworldPath)
                            } else if (currentOthers.size > 1) {
                                pickerCandidates = currentOthers
                            } else {
                                // No ready snapshot in the selected world folder: scan all cloud worlds.
                                val allOthers = syncService.listAllRemoteSnapshots(settings, cloudProvider)
                                    .filter { !it.isCurrentDevice }
                                if (allOthers.isEmpty()) {
                                    throw IllegalStateException("No READY snapshot from another device was found in MinecraftSync/.")
                                }
                                pickerCandidates = allOthers
                            }
                        }
                    },
                    onCancel = {
                        cloudProvider.cancelActiveProcess()
                        activeJob?.cancel()
                    },
                    onReopenMinecraft = {
                        pendingImport?.let { onLaunchMcworld(it.localMcworldPath) }
                    },
                    onConfirmImport = {
                        val pending = pendingImport ?: return@SyncTab
                        runOperation("Confirm Import") {
                            val result = syncService.confirmImportAndArchive(
                                pending = pending,
                                settings = settings,
                                shizuku = shizukuAccess,
                                cloud = cloudProvider,
                                onLog = ::appendLog
                            )
                            if (result.confirmed) {
                                val newest = result.newFolders.first()
                                val linkedMappings = if (pending.worldName.isNotBlank()) {
                                    settings.worldCloudMappings + (newest to pending.worldName)
                                } else {
                                    settings.worldCloudMappings
                                }
                                updateSettings(
                                    settings.copy(
                                        selectedWorldFolder = newest,
                                        cloudWorldName = pending.worldName.ifBlank { settings.cloudWorldName },
                                        worldCloudMappings = linkedMappings
                                    )
                                )
                                pendingImport = null
                                refreshWorlds()
                            } else {
                                throw IllegalStateException("No new world folder detected yet in minecraftWorlds.")
                            }
                        }
                    }
                )

                1 -> SettingsTab(
                    loc = loc,
                    settings = settings,
                    isCloudConnected = isCloudConnected,
                    isBusy = isBusy,
                    onUpdateSettings = ::updateSettings,
                    onOpenSetupWizard = { showSetupWizard = true },
                    onConnectOneDrive = {
                        runOperation("Connect OneDrive") {
                            cloudProvider.setRemoteName(settings.remoteName)
                            appendLog("[Cloud] Starting OneDrive OAuth...")
                            val ok = cloudProvider.connect(
                                onAuthUrl = { authUrl ->
                                    oauthUrl = authUrl
                                },
                                onLog = ::appendLog
                            )
                            isCloudConnected = ok
                            appendLog(if (ok) "[Cloud] OneDrive connected and verified." else "[Cloud] Connection check failed.")
                        }
                    },
                    onCheckCloud = {
                        runOperation("Check OneDrive") {
                            cloudProvider.setRemoteName(settings.remoteName)
                            val (ok, detail) = cloudProvider.checkConnectionDiagnostic()
                            isCloudConnected = ok
                            appendLog(
                                if (ok) "[Cloud] Connected via ${cloudProvider.displayName}."
                                else "[Cloud] Remote is not connected yet.${if (detail.isNotBlank()) " ($detail)" else ""}"
                            )
                            if (!ok) {
                                throw IllegalStateException("Cloud storage is not connected.${if (detail.isNotBlank()) " Detail: $detail" else ""}")
                            }
                        }
                    }
                )

                2 -> LogTab(
                    loc = loc,
                    logs = logs,
                    onCopyText = { text ->
                        val cm = context.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                        cm.setPrimaryClip(ClipData.newPlainText("WMSync Log", text))
                    },
                    onClear = { logs.clear() }
                )

                3 -> HelpTab(
                    loc = loc,
                    onOpenSetupWizard = { showSetupWizard = true },
                    onOpenRepo = { onOpenUrl(REPO_URL) },
                    onOpenReleases = { onOpenUrl(RELEASES_URL) },
                    onReportIssue = { onOpenUrl(ISSUES_URL) }
                )
            }
        }
    }
}

@Composable
private fun SyncTab(
    loc: LocalizationService,
    shizukuStatus: ShizukuStatus,
    isMinecraftRunning: Boolean,
    worlds: List<AndroidWorldEntry>,
    settings: AppSettings,
    isBusy: Boolean,
    activePhase: OperationPhaseUpdate?,
    cloudNewSnapshot: RemoteSnapshotInfo?,
    localBackupsCount: Int,
    bannerTitle: String,
    bannerBody: String,
    bannerFix: String?,
    bannerColor: Color,
    pendingImport: PendingAndroidImport?,
    onCheckShizuku: () -> Unit,
    onSelectWorld: (AndroidWorldEntry) -> Unit,
    onRefreshWorlds: () -> Unit,
    onBackup: () -> Unit,
    onOpenRestore: () -> Unit,
    onOpenSetupWizard: () -> Unit,
    onPublish: () -> Unit,
    onImport: () -> Unit,
    onCancel: () -> Unit,
    onReopenMinecraft: () -> Unit,
    onConfirmImport: () -> Unit
) {
    var worldMenuExpanded by remember { mutableStateOf(false) }

    // Dynamic warning — only shown when Minecraft is actually running
    if (isMinecraftRunning) {
        Card(
            modifier = Modifier.fillMaxWidth(),
            colors = CardDefaults.cardColors(containerColor = Color(0xFF2B200B)),
            border = BorderStroke(1.dp, AccentAmber)
        ) {
            Text(
                text = "⚠ ${loc.get("CloseMinecraftWarn")}",
                modifier = Modifier.padding(12.dp),
                color = AccentAmber,
                fontSize = 13.sp,
                fontWeight = FontWeight.SemiBold
            )
        }
    }

    // Pending import confirmation banner
    if (pendingImport != null) {
        Card(
            modifier = Modifier.fillMaxWidth(),
            colors = CardDefaults.cardColors(containerColor = Color(0xFF0E2536)),
            border = BorderStroke(1.dp, AccentDiamond)
        ) {
            Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(loc.get("PendingImportTitle"), color = AccentDiamond, fontWeight = FontWeight.Bold, fontSize = 14.sp)
                Text(loc.get("PendingImportBody"), color = TextPrimary, fontSize = 12.sp)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Button(
                        onClick = onConfirmImport,
                        enabled = !isBusy,
                        modifier = Modifier.weight(1f),
                        colors = ButtonDefaults.buttonColors(containerColor = AccentEmerald)
                    ) {
                        Text(loc.get("BtnConfirmImport"), fontSize = 12.sp)
                    }
                    OutlinedButton(
                        onClick = onReopenMinecraft,
                        enabled = !isBusy,
                        border = BorderStroke(1.dp, AccentDiamond)
                    ) {
                        Text(loc.get("BtnOpenMinecraft"), color = TextPrimary, fontSize = 12.sp)
                    }
                }
            }
        }
    }

    // Shizuku status card
    val shizukuText = when (shizukuStatus) {
        ShizukuStatus.READY -> loc.get("ShizukuReady")
        ShizukuStatus.PERMISSION_REQUIRED -> loc.get("ShizukuPermission")
        ShizukuStatus.SERVICE_NOT_RUNNING -> loc.get("ShizukuNotRunning")
        ShizukuStatus.NOT_INSTALLED -> loc.get("ShizukuNotInstalled")
    }
    SectionCard(title = loc.get("ShizukuTitle")) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Box(
                modifier = Modifier
                    .size(10.dp)
                    .clip(CircleShape)
                    .background(if (shizukuStatus == ShizukuStatus.READY) AccentEmerald else AccentAmber)
            )
            Text(shizukuText, color = TextPrimary, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
        }
        Spacer(modifier = Modifier.height(8.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(onClick = onCheckShizuku, border = BorderStroke(1.dp, BorderDark)) {
                Text(loc.get("BtnCheckShizuku"), color = TextPrimary)
            }
            OutlinedButton(onClick = onOpenSetupWizard, border = BorderStroke(1.dp, AccentDiamond)) {
                Text(loc.get("BtnSetupGuide"), color = AccentDiamond)
            }
        }
    }

    // World selector card with thumbnail
    val activeWorld = worlds.firstOrNull { it.folderName == settings.selectedWorldFolder }
    SectionCard(title = loc.get("SelectWorldTitle")) {
        Box {
            Surface(
                modifier = Modifier
                    .fillMaxWidth()
                    .clickable { worldMenuExpanded = true },
                shape = RoundedCornerShape(10.dp),
                color = InsetDark,
                border = BorderStroke(1.dp, BorderDark)
            ) {
                Row(
                    modifier = Modifier.padding(10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(12.dp)
                ) {
                    WorldThumbnail(activeWorld?.iconBytes)
                    Column(modifier = Modifier.weight(1f)) {
                        Text(
                            text = activeWorld?.displayName
                                ?: settings.selectedWorldDisplayName.ifBlank { loc.get("NoWorldSelected") },
                            color = TextPrimary,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 14.sp,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                    }
                }
            }
            DropdownMenu(
                expanded = worldMenuExpanded,
                onDismissRequest = { worldMenuExpanded = false },
                modifier = Modifier.background(CardDark)
            ) {
                worlds.forEach { entry ->
                    DropdownMenuItem(
                        text = {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(10.dp)
                            ) {
                                WorldThumbnail(entry.iconBytes)
                                Text(entry.displayName, color = TextPrimary, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            }
                        },
                        onClick = {
                            worldMenuExpanded = false
                            onSelectWorld(entry)
                        }
                    )
                }
            }
        }
        Spacer(modifier = Modifier.height(8.dp))
        OutlinedButton(
            onClick = onRefreshWorlds,
            enabled = !isBusy && shizukuStatus == ShizukuStatus.READY,
            border = BorderStroke(1.dp, BorderDark)
        ) {
            Text(loc.get("RefreshWorlds"), color = TextPrimary, fontSize = 12.sp)
        }
    }

    // Actions card
    SectionCard(title = loc.get("NavSync")) {
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
            OutlinedButton(
                onClick = onBackup,
                enabled = !isBusy,
                modifier = Modifier.weight(1f),
                border = BorderStroke(1.dp, BorderDark)
            ) {
                Text(loc.get("BtnLocalBackup"), color = TextPrimary, fontSize = 12.sp, maxLines = 1)
            }
            Button(
                onClick = onPublish,
                enabled = !isBusy,
                modifier = Modifier.weight(1f),
                colors = ButtonDefaults.buttonColors(containerColor = AccentEmerald)
            ) {
                Text(loc.get("BtnPublish"), fontSize = 12.sp, maxLines = 1)
            }
            Button(
                onClick = onImport,
                enabled = !isBusy,
                modifier = Modifier.weight(1f),
                colors = ButtonDefaults.buttonColors(containerColor = AccentDiamond)
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(4.dp)
                ) {
                    Text(loc.get("BtnImport"), color = BgDark, fontSize = 12.sp, maxLines = 1)
                    if (cloudNewSnapshot != null) {
                        Surface(
                            color = AccentEmerald,
                            shape = RoundedCornerShape(999.dp)
                        ) {
                            Text(
                                text = loc.get("BadgeNew"),
                                color = BgDark,
                                fontSize = 9.sp,
                                fontWeight = FontWeight.Bold,
                                modifier = Modifier.padding(horizontal = 5.dp, vertical = 1.dp)
                            )
                        }
                    }
                }
            }
        }
        Spacer(modifier = Modifier.height(8.dp))
        OutlinedButton(
            onClick = onOpenRestore,
            enabled = !isBusy,
            modifier = Modifier.fillMaxWidth(),
            border = BorderStroke(1.dp, BorderDark)
        ) {
            val restoreLabel = if (localBackupsCount > 0) {
                "${loc.get("BtnRestoreBackup")} ($localBackupsCount)"
            } else {
                loc.get("BtnRestoreBackup")
            }
            Text(restoreLabel, color = TextPrimary, fontSize = 12.sp)
        }
        if (isBusy) {
            Spacer(modifier = Modifier.height(10.dp))
            if (activePhase != null) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text(activePhase.label, color = TextPrimary, fontSize = 11.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                    Text("${activePhase.step} / ${activePhase.totalSteps}", color = AccentDiamond, fontFamily = FontFamily.Monospace, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
                }
                Spacer(modifier = Modifier.height(4.dp))
                LinearProgressIndicator(
                    progress = { (activePhase.step.toFloat() / activePhase.totalSteps.coerceAtLeast(1)).coerceIn(0f, 1f) },
                    modifier = Modifier.fillMaxWidth(),
                    color = AccentEmerald,
                    trackColor = InsetDark
                )
            } else {
                LinearProgressIndicator(modifier = Modifier.fillMaxWidth(), color = AccentEmerald, trackColor = InsetDark)
            }
            Spacer(modifier = Modifier.height(6.dp))
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
                OutlinedButton(
                    onClick = onCancel,
                    border = BorderStroke(1.dp, AccentRed)
                ) {
                    Text(loc.get("BtnCancel"), color = AccentRed, fontSize = 12.sp)
                }
            }
        }
    }

    // Friendly Status Banner
    Card(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(12.dp),
        colors = CardDefaults.cardColors(containerColor = CardDark),
        border = BorderStroke(1.dp, bannerColor)
    ) {
        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(bannerTitle, color = if (bannerColor == BorderDark) TextPrimary else bannerColor, fontWeight = FontWeight.Bold, fontSize = 14.sp)
            Text(bannerBody, color = TextMuted, fontSize = 13.sp)
            if (!bannerFix.isNullOrBlank()) {
                Text(bannerFix, color = TextPrimary, fontSize = 12.sp)
            }
        }
    }
}

@Composable
private fun SettingsTab(
    loc: LocalizationService,
    settings: AppSettings,
    isCloudConnected: Boolean,
    isBusy: Boolean,
    onUpdateSettings: (AppSettings) -> Unit,
    onOpenSetupWizard: () -> Unit,
    onConnectOneDrive: () -> Unit,
    onCheckCloud: () -> Unit
) {
    var langExpanded by remember { mutableStateOf(false) }

    Text(loc.get("SettingsTitle"), fontSize = 20.sp, fontWeight = FontWeight.Bold, color = TextPrimary)

    // Language card
    SectionCard(title = loc.get("LangLabel")) {
        Box {
            OutlinedButton(onClick = { langExpanded = true }, border = BorderStroke(1.dp, BorderDark)) {
                val activeName = if (settings.language.isBlank() || settings.language.equals("auto", ignoreCase = true)) {
                    val resolved = LocalizationService.supportedLanguages
                        .firstOrNull { it.code == loc.currentLanguage }?.nativeName ?: "English"
                    "${loc.get("LangAuto")} — $resolved"
                } else {
                    LocalizationService.supportedLanguages
                        .firstOrNull { it.code == settings.language }?.nativeName ?: "English"
                }
                Text(activeName, color = TextPrimary)
            }
            DropdownMenu(
                expanded = langExpanded,
                onDismissRequest = { langExpanded = false },
                modifier = Modifier.background(CardDark)
            ) {
                DropdownMenuItem(
                    text = { Text(loc.get("LangAuto"), color = TextPrimary) },
                    onClick = {
                        langExpanded = false
                        onUpdateSettings(settings.copy(language = "auto"))
                    }
                )
                LocalizationService.supportedLanguages.forEach { option ->
                    DropdownMenuItem(
                        text = { Text(option.nativeName, color = TextPrimary) },
                        onClick = {
                            langExpanded = false
                            onUpdateSettings(settings.copy(language = option.code))
                        }
                    )
                }
            }
        }
    }

    // Cloud card
    SectionCard(title = loc.get("CloudCardTitle")) {
        // Inline connection status badge right next to OneDrive settings
        Row(
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            modifier = Modifier.padding(bottom = 8.dp)
        ) {
            Box(
                modifier = Modifier
                    .size(10.dp)
                    .clip(CircleShape)
                    .background(if (isCloudConnected) AccentEmerald else AccentAmber)
            )
            Text(
                text = if (isCloudConnected) loc.get("CloudConnected") else loc.get("CloudNotConnected"),
                color = if (isCloudConnected) AccentEmerald else AccentAmber,
                fontSize = 13.sp,
                fontWeight = FontWeight.SemiBold
            )
        }
        OutlinedTextField(
            value = settings.remoteName,
            onValueChange = { onUpdateSettings(settings.copy(remoteName = it)) },
            label = { Text(loc.get("RemoteLabel")) },
            singleLine = true,
            modifier = Modifier.fillMaxWidth()
        )
        Spacer(modifier = Modifier.height(8.dp))
        OutlinedTextField(
            value = settings.cloudWorldName,
            onValueChange = { value ->
                val updatedMappings = if (settings.selectedWorldFolder.isNotBlank() && value.isNotBlank()) {
                    settings.worldCloudMappings + (settings.selectedWorldFolder to value.trim())
                } else {
                    settings.worldCloudMappings
                }
                onUpdateSettings(settings.copy(cloudWorldName = value, worldCloudMappings = updatedMappings))
            },
            label = { Text(loc.get("CloudWorldNameLabel")) },
            singleLine = true,
            modifier = Modifier.fillMaxWidth()
        )
        Spacer(modifier = Modifier.height(8.dp))
        OutlinedTextField(
            value = settings.deviceName,
            onValueChange = { onUpdateSettings(settings.copy(deviceName = it)) },
            label = { Text(loc.get("DeviceNameLabel")) },
            singleLine = true,
            modifier = Modifier.fillMaxWidth()
        )
        Spacer(modifier = Modifier.height(4.dp))
        val context = LocalContext.current
        var deviceIdCopied by remember { mutableStateOf(false) }
        LaunchedEffect(deviceIdCopied) {
            if (deviceIdCopied) {
                delay(2_000L)
                deviceIdCopied = false
            }
        }
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text("ID: ${settings.deviceId}", fontFamily = FontFamily.Monospace, fontSize = 11.sp, color = TextMuted)
            TextButton(
                onClick = {
                    val cm = context.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                    cm.setPrimaryClip(ClipData.newPlainText("WMSync Device ID", settings.deviceId))
                    deviceIdCopied = true
                }
            ) {
                Text(
                    text = if (deviceIdCopied) loc.get("StatusCopied") else loc.get("BtnCopy"),
                    color = if (deviceIdCopied) AccentEmerald else AccentDiamond,
                    fontSize = 11.sp
                )
            }
        }
        Spacer(modifier = Modifier.height(8.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(
                checked = settings.createLocalBackup,
                onCheckedChange = { onUpdateSettings(settings.copy(createLocalBackup = it)) }
            )
            Text(loc.get("CheckCreateBackup"), color = TextPrimary, fontSize = 12.sp)
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(
                checked = settings.archiveImportedSnapshots,
                onCheckedChange = { onUpdateSettings(settings.copy(archiveImportedSnapshots = it)) }
            )
            Text(loc.get("CheckArchiveImported"), color = TextPrimary, fontSize = 12.sp)
        }
        Spacer(modifier = Modifier.height(8.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(
                onClick = onConnectOneDrive,
                enabled = !isBusy,
                colors = ButtonDefaults.buttonColors(containerColor = AccentDiamond)
            ) {
                Icon(Icons.Filled.Cloud, contentDescription = null, tint = BgDark, modifier = Modifier.size(16.dp))
                Spacer(modifier = Modifier.width(6.dp))
                Text(loc.get("BtnConnectOneDrive"), color = BgDark)
            }
            OutlinedButton(
                onClick = onCheckCloud,
                enabled = !isBusy,
                border = BorderStroke(1.dp, BorderDark)
            ) {
                Text(loc.get("BtnCheckConn"), color = TextPrimary)
            }
        }
        if (isBusy) {
            Spacer(modifier = Modifier.height(8.dp))
            LinearProgressIndicator(modifier = Modifier.fillMaxWidth(), color = AccentDiamond, trackColor = InsetDark)
        }
        Spacer(modifier = Modifier.height(8.dp))
        OutlinedButton(onClick = onOpenSetupWizard, border = BorderStroke(1.dp, BorderDark)) {
            Text(loc.get("BtnSetupGuide"), color = TextPrimary, fontSize = 12.sp)
        }
    }
}

@Composable
private fun LogTab(
    loc: LocalizationService,
    logs: List<LogEntry>,
    onCopyText: (String) -> Unit,
    onClear: () -> Unit
) {
    var selectedLevel by remember { mutableStateOf("All") }
    var searchQuery by remember { mutableStateOf("") }

    val filtered = logs.filter { entry ->
        val matchesLevel = selectedLevel == "All" || entry.level == selectedLevel
        val q = searchQuery.trim()
        val matchesSearch = q.isEmpty() ||
            entry.message.contains(q, ignoreCase = true) ||
            entry.source.contains(q, ignoreCase = true) ||
            entry.level.contains(q, ignoreCase = true)
        matchesLevel && matchesSearch
    }

    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text(loc.get("LogTitle"), fontSize = 20.sp, fontWeight = FontWeight.Bold, color = TextPrimary)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(
                onClick = {
                    val text = filtered.joinToString("\n") { "${it.timestamp} [${it.level}] [${it.source}] ${it.message}" }
                    onCopyText(text)
                },
                border = BorderStroke(1.dp, BorderDark)
            ) {
                Text(loc.get("BtnCopyLog"), color = TextPrimary, fontSize = 12.sp)
            }
            OutlinedButton(onClick = onClear, border = BorderStroke(1.dp, BorderDark)) {
                Text(loc.get("BtnClearLog"), color = TextPrimary, fontSize = 12.sp)
            }
        }
    }
    OutlinedTextField(
        value = searchQuery,
        onValueChange = { searchQuery = it },
        placeholder = { Text(loc.get("LogSearchHint"), fontSize = 12.sp) },
        singleLine = true,
        trailingIcon = {
            if (searchQuery.isNotEmpty()) {
                IconButton(onClick = { searchQuery = "" }) {
                    Icon(Icons.Filled.Close, contentDescription = null, tint = TextMuted)
                }
            }
        },
        modifier = Modifier.fillMaxWidth()
    )
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically
    ) {
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            listOf("All" to loc.get("LogFilterAll"), "OK" to "OK", "Warn" to "Warn", "Err" to "Err", "Info" to "Info")
                .forEach { (key, label) ->
                    FilterChip(
                        selected = selectedLevel == key,
                        onClick = { selectedLevel = key },
                        label = { Text(label, fontSize = 11.sp) }
                    )
                }
        }
    }
    Text("${filtered.size} / ${logs.size}", color = TextMuted, fontFamily = FontFamily.Monospace, fontSize = 11.sp)
    Card(
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = InsetDark),
        border = BorderStroke(1.dp, BorderDark)
    ) {
        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            if (filtered.isEmpty()) {
                Text("—", color = TextMuted, fontFamily = FontFamily.Monospace, fontSize = 12.sp)
            } else {
                filtered.forEach { entry ->
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.fillMaxWidth()) {
                        Text(entry.timestamp, color = TextMuted, fontFamily = FontFamily.Monospace, fontSize = 10.sp)
                        Text(entry.level, color = entry.color, fontFamily = FontFamily.Monospace, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                        Text("[${entry.source}]", color = AccentDiamond, fontFamily = FontFamily.Monospace, fontSize = 10.sp)
                        Text(entry.message, color = entry.color, fontFamily = FontFamily.Monospace, fontSize = 10.sp, modifier = Modifier.weight(1f))
                    }
                }
            }
        }
    }
}

@Composable
private fun HelpTab(
    loc: LocalizationService,
    onOpenSetupWizard: () -> Unit,
    onOpenRepo: () -> Unit,
    onOpenReleases: () -> Unit,
    onReportIssue: () -> Unit
) {
    Text(loc.get("HelpTitle"), fontSize = 20.sp, fontWeight = FontWeight.Bold, color = TextPrimary)
    Button(
        onClick = onOpenSetupWizard,
        modifier = Modifier.fillMaxWidth(),
        colors = ButtonDefaults.buttonColors(containerColor = AccentDiamond)
    ) {
        Text(loc.get("BtnSetupGuide"), color = BgDark, fontWeight = FontWeight.SemiBold)
    }
    SectionCard(title = loc.get("HelpShizukuTitle")) {
        Text(loc.get("HelpShizukuBody"), color = TextMuted, fontSize = 13.sp)
    }
    SectionCard(title = loc.get("HelpDuplicateTitle")) {
        Text(loc.get("HelpDuplicateBody"), color = TextMuted, fontSize = 13.sp)
    }
    SectionCard(title = loc.get("HelpFoldersTitle")) {
        Text(loc.get("HelpFoldersBody"), color = TextMuted, fontSize = 13.sp)
    }
    OutlinedButton(
        onClick = onOpenRepo,
        modifier = Modifier.fillMaxWidth(),
        border = BorderStroke(1.dp, BorderDark)
    ) {
        Text("GitHub — Windroid-Minecraft-Sync", color = TextPrimary)
    }
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
        OutlinedButton(
            onClick = onOpenReleases,
            modifier = Modifier.weight(1f),
            border = BorderStroke(1.dp, BorderDark)
        ) {
            Text(loc.get("BtnOpenReleases"), color = TextPrimary, fontSize = 12.sp)
        }
        Button(
            onClick = onReportIssue,
            modifier = Modifier.weight(1f),
            colors = ButtonDefaults.buttonColors(containerColor = AccentAmber)
        ) {
            Text(loc.get("BtnReportIssue"), color = BgDark, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
        }
    }
}

@Composable
private fun SetupWizardDialog(
    loc: LocalizationService,
    shizukuStatus: ShizukuStatus,
    isCloudConnected: Boolean,
    worlds: List<AndroidWorldEntry>,
    settings: AppSettings,
    isBusy: Boolean,
    onDismiss: () -> Unit,
    onOpenShizuku: () -> Unit,
    onCheckShizuku: () -> Unit,
    onConnectOneDrive: () -> Unit,
    onCheckCloud: () -> Unit,
    onSelectWorld: (AndroidWorldEntry) -> Unit,
    onUpdateSettings: (AppSettings) -> Unit
) {
    var step by remember { mutableIntStateOf(1) }
    var worldExpanded by remember { mutableStateOf(false) }

    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = CardDark,
        title = { Text(loc.get("WizardTitle"), color = TextPrimary, fontWeight = FontWeight.Bold) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Text(
                    text = "Step $step / 3",
                    color = AccentDiamond,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.SemiBold
                )
                when (step) {
                    1 -> {
                        Text(loc.get("WizardStep1Title"), color = TextPrimary, fontWeight = FontWeight.SemiBold)
                        Text(loc.get("WizardStep1Body"), color = TextMuted, fontSize = 13.sp)
                        val shizukuLabel = when (shizukuStatus) {
                            ShizukuStatus.READY -> loc.get("ShizukuReady")
                            ShizukuStatus.PERMISSION_REQUIRED -> loc.get("ShizukuPermission")
                            ShizukuStatus.SERVICE_NOT_RUNNING -> loc.get("ShizukuNotRunning")
                            ShizukuStatus.NOT_INSTALLED -> loc.get("ShizukuNotInstalled")
                        }
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            Box(
                                modifier = Modifier
                                    .size(10.dp)
                                    .clip(CircleShape)
                                    .background(if (shizukuStatus == ShizukuStatus.READY) AccentEmerald else AccentAmber)
                            )
                            Text(shizukuLabel, color = TextPrimary, fontSize = 13.sp)
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            OutlinedButton(onClick = onOpenShizuku, border = BorderStroke(1.dp, BorderDark)) {
                                Text(loc.get("BtnOpenShizuku"), color = TextPrimary, fontSize = 12.sp)
                            }
                            Button(
                                onClick = onCheckShizuku,
                                colors = ButtonDefaults.buttonColors(containerColor = AccentEmerald)
                            ) {
                                Text(loc.get("BtnRecheck"), color = BgDark, fontSize = 12.sp)
                            }
                        }
                    }
                    2 -> {
                        Text(loc.get("WizardStep2Title"), color = TextPrimary, fontWeight = FontWeight.SemiBold)
                        Text(loc.get("WizardStep2Body"), color = TextMuted, fontSize = 13.sp)
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            Box(
                                modifier = Modifier
                                    .size(10.dp)
                                    .clip(CircleShape)
                                    .background(if (isCloudConnected) AccentEmerald else AccentAmber)
                            )
                            Text(
                                if (isCloudConnected) loc.get("CloudConnected") else loc.get("CloudNotConnected"),
                                color = if (isCloudConnected) AccentEmerald else AccentAmber,
                                fontSize = 13.sp,
                                fontWeight = FontWeight.SemiBold
                            )
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            Button(
                                onClick = onConnectOneDrive,
                                enabled = !isBusy,
                                colors = ButtonDefaults.buttonColors(containerColor = AccentDiamond)
                            ) {
                                Text(loc.get("BtnConnectOneDrive"), color = BgDark, fontSize = 12.sp)
                            }
                            OutlinedButton(onClick = onCheckCloud, enabled = !isBusy, border = BorderStroke(1.dp, BorderDark)) {
                                Text(loc.get("BtnCheckConn"), color = TextPrimary, fontSize = 12.sp)
                            }
                        }
                    }
                    else -> {
                        Text(loc.get("WizardStep3Title"), color = TextPrimary, fontWeight = FontWeight.SemiBold)
                        Text(loc.get("WizardStep3Body"), color = TextMuted, fontSize = 13.sp)
                        Box {
                            OutlinedButton(onClick = { worldExpanded = true }, border = BorderStroke(1.dp, BorderDark)) {
                                Text(
                                    settings.selectedWorldDisplayName.ifBlank { loc.get("NoWorldSelected") },
                                    color = TextPrimary,
                                    fontSize = 12.sp
                                )
                            }
                            DropdownMenu(
                                expanded = worldExpanded,
                                onDismissRequest = { worldExpanded = false },
                                modifier = Modifier.background(CardDark)
                            ) {
                                worlds.forEach { entry ->
                                    DropdownMenuItem(
                                        text = { Text(entry.displayName, color = TextPrimary) },
                                        onClick = {
                                            worldExpanded = false
                                            onSelectWorld(entry)
                                        }
                                    )
                                }
                            }
                        }
                        OutlinedTextField(
                            value = settings.cloudWorldName,
                            onValueChange = { value ->
                                val updatedMappings = if (settings.selectedWorldFolder.isNotBlank() && value.isNotBlank()) {
                                    settings.worldCloudMappings + (settings.selectedWorldFolder to value.trim())
                                } else {
                                    settings.worldCloudMappings
                                }
                                onUpdateSettings(settings.copy(cloudWorldName = value, worldCloudMappings = updatedMappings))
                            },
                            label = { Text(loc.get("CloudWorldNameLabel")) },
                            singleLine = true,
                            modifier = Modifier.fillMaxWidth()
                        )
                        Text(
                            text = "${settings.remoteName.ifBlank { "onedrive" }}:MinecraftSync/${settings.cloudWorldName.ifBlank { "MyWorld" }}/snapshots/",
                            color = TextMuted,
                            fontFamily = FontFamily.Monospace,
                            fontSize = 11.sp
                        )
                    }
                }
            }
        },
        confirmButton = {
            if (step < 3) {
                Button(
                    onClick = { step++ },
                    colors = ButtonDefaults.buttonColors(containerColor = AccentDiamond)
                ) {
                    Text(loc.get("BtnNext"), color = BgDark)
                }
            } else {
                Button(
                    onClick = onDismiss,
                    colors = ButtonDefaults.buttonColors(containerColor = AccentEmerald)
                ) {
                    Text(loc.get("BtnFinish"), color = BgDark)
                }
            }
        },
        dismissButton = {
            if (step > 1) {
                TextButton(onClick = { step-- }) {
                    Text(loc.get("BtnBack"), color = TextMuted)
                }
            } else {
                TextButton(onClick = onDismiss) {
                    Text(loc.get("BtnCancel"), color = TextMuted)
                }
            }
        }
    )
}

@Composable
private fun WorldThumbnail(iconBytes: ByteArray?) {
    val bmp = remember(iconBytes) {
        iconBytes?.let { bytes ->
            runCatching { BitmapFactory.decodeByteArray(bytes, 0, bytes.size)?.asImageBitmap() }.getOrNull()
        }
    }
    Box(
        modifier = Modifier
            .size(width = 60.dp, height = 36.dp)
            .clip(RoundedCornerShape(6.dp))
            .background(Color(0xFF78350F))
    ) {
        if (bmp != null) {
            Image(
                bitmap = bmp,
                contentDescription = null,
                contentScale = ContentScale.Crop,
                modifier = Modifier.fillMaxSize()
            )
        } else {
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .height(12.dp)
                    .background(AccentEmerald)
            )
        }
    }
}

@Composable
private fun SectionCard(title: String, content: @Composable () -> Unit) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(12.dp),
        colors = CardDefaults.cardColors(containerColor = CardDark),
        border = BorderStroke(1.dp, BorderDark)
    ) {
        Column(modifier = Modifier.padding(14.dp)) {
            Text(
                text = title,
                fontSize = 14.sp,
                fontWeight = FontWeight.SemiBold,
                color = TextPrimary
            )
            Spacer(modifier = Modifier.height(6.dp))
            content()
        }
    }
}

@Composable
private fun GrassBlockEmblem(modifier: Modifier = Modifier) {
    val rows = listOf(
        listOf(Color(0xFF34D399), Color(0xFF10B981), Color(0xFF22C55E), Color(0xFF10B981)),
        listOf(Color(0xFF059669), Color(0xFF6B442A), Color(0xFF10B981), Color(0xFF059669)),
        listOf(Color(0xFF7C5236), Color(0xFF593924), Color(0xFF6E472D), Color(0xFF4D311E)),
        listOf(Color(0xFF593924), Color(0xFF6B442A), Color(0xFF4D311E), Color(0xFF634028))
    )
    Surface(
        modifier = modifier,
        shape = RoundedCornerShape(7.dp),
        border = BorderStroke(1.dp, Color(0x28FFFFFF))
    ) {
        Column(modifier = Modifier.fillMaxSize()) {
            rows.forEach { row ->
                Row(modifier = Modifier.weight(1f).fillMaxWidth()) {
                    row.forEach { cell ->
                        Box(modifier = Modifier.weight(1f).fillMaxSize().background(cell))
                    }
                }
            }
        }
    }
}

@Composable
private fun OneDriveAuthDialog(
    url: String,
    loc: LocalizationService,
    onOpenExternal: () -> Unit,
    onCancel: () -> Unit
) {
    Dialog(
        onDismissRequest = onCancel,
        properties = DialogProperties(usePlatformDefaultWidth = false)
    ) {
        Surface(
            modifier = Modifier
                .fillMaxSize()
                .padding(16.dp),
            shape = RoundedCornerShape(14.dp),
            color = CardDark,
            border = BorderStroke(1.dp, BorderDark)
        ) {
            Column(modifier = Modifier.fillMaxSize()) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 10.dp),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text(
                        text = loc.get("OAuthDialogTitle"),
                        color = TextPrimary,
                        fontWeight = FontWeight.Bold,
                        fontSize = 15.sp
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                        TextButton(onClick = onOpenExternal) {
                            Text(loc.get("BtnOpenInBrowser"), color = AccentDiamond, fontSize = 12.sp)
                        }
                        TextButton(onClick = onCancel) {
                            Text(loc.get("BtnCancel"), color = AccentRed, fontSize = 12.sp)
                        }
                    }
                }
                AndroidView(
                    modifier = Modifier
                        .fillMaxWidth()
                        .weight(1f),
                    factory = { ctx ->
                        WebView(ctx).apply {
                            settings.javaScriptEnabled = true
                            settings.domStorageEnabled = true
                            settings.setSupportMultipleWindows(false)
                            settings.userAgentString = settings.userAgentString.replace("; wv", "")
                            val cm = CookieManager.getInstance()
                            cm.setAcceptCookie(true)
                            cm.setAcceptThirdPartyCookies(this, true)
                            webViewClient = object : WebViewClient() {
                                override fun shouldOverrideUrlLoading(
                                    view: WebView?,
                                    request: WebResourceRequest?
                                ): Boolean {
                                    // Keep all redirects (including 127.0.0.1 callback) inside the foreground WebView.
                                    return false
                                }
                            }
                            loadUrl(url)
                        }
                    }
                )
            }
        }
    }
}

private fun formatSize(bytes: Long): String {
    if (bytes < 1024L) return "$bytes B"
    val kb = bytes / 1024.0
    if (kb < 1024.0) return "%.1f KB".format(kb)
    val mb = kb / 1024.0
    return "%.1f MB".format(mb)
}
