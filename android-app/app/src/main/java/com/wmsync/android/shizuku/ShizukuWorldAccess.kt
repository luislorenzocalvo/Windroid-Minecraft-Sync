package com.wmsync.android.shizuku

import android.content.ComponentName
import android.content.Context
import android.content.ServiceConnection
import android.content.pm.PackageManager
import android.os.IBinder
import android.util.Base64
import com.wmsync.android.BuildConfig
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import org.json.JSONArray
import rikka.shizuku.Shizuku
import java.io.Closeable
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/**
 * Abstracts privileged access to Minecraft Bedrock's private Android/data directory
 * via Shizuku (avoiding Termux and manual scripts in v1).
 */
interface ShizukuWorldAccess {
    fun getStatus(): ShizukuStatus
    fun requestPermission(requestCode: Int = REQUEST_CODE_SHIZUKU)
    suspend fun isMinecraftRunning(): Boolean
    suspend fun listWorlds(): List<AndroidWorldEntry>
    suspend fun listWorldFolders(): Set<String>
    suspend fun copyWorldToStaging(folderName: String, stagingDir: String)

    companion object {
        const val REQUEST_CODE_SHIZUKU = 4100
    }
}

enum class ShizukuStatus {
    NOT_INSTALLED,
    SERVICE_NOT_RUNNING,
    PERMISSION_REQUIRED,
    READY
}

data class AndroidWorldEntry(
    val folderName: String,
    val displayName: String,
    val hasLevelDat: Boolean,
    val hasDbFolder: Boolean,
    val iconBytes: ByteArray? = null
)

/**
 * Production Shizuku implementation backed by ShizukuWorldService (AIDL UserService).
 */
class RealShizukuWorldAccess(private val context: Context) : ShizukuWorldAccess, Closeable {

    private var remoteService: IWorldAccessService? = null
    private var boundConnection: ServiceConnection? = null

    private val userServiceArgs: Shizuku.UserServiceArgs by lazy {
        Shizuku.UserServiceArgs(
            ComponentName(context.packageName, ShizukuWorldService::class.java.name)
        )
            .daemon(false)
            .processNameSuffix("shizuku_world")
            .debuggable(BuildConfig.DEBUG)
            .version(1)
    }

    override fun getStatus(): ShizukuStatus {
        val installed = runCatching {
            context.packageManager.getPackageInfo(SHIZUKU_PACKAGE, 0)
            true
        }.getOrDefault(false)

        if (!installed) return ShizukuStatus.NOT_INSTALLED

        val alive = runCatching { Shizuku.pingBinder() }.getOrDefault(false)
        if (!alive) return ShizukuStatus.SERVICE_NOT_RUNNING

        if (Shizuku.isPreV11()) return ShizukuStatus.SERVICE_NOT_RUNNING

        val granted = runCatching {
            Shizuku.checkSelfPermission() == PackageManager.PERMISSION_GRANTED
        }.getOrDefault(false)

        return if (granted) ShizukuStatus.READY else ShizukuStatus.PERMISSION_REQUIRED
    }

    override fun requestPermission(requestCode: Int) {
        if (runCatching { Shizuku.pingBinder() }.getOrDefault(false) && !Shizuku.isPreV11()) {
            Shizuku.requestPermission(requestCode)
        }
    }

    private suspend fun ensureService(): IWorldAccessService {
        val existing = remoteService
        if (existing != null && existing.asBinder().isBinderAlive) {
            return existing
        }

        when (getStatus()) {
            ShizukuStatus.NOT_INSTALLED -> error("Shizuku is not installed.")
            ShizukuStatus.SERVICE_NOT_RUNNING -> error("Shizuku service is not running.")
            ShizukuStatus.PERMISSION_REQUIRED -> error("Shizuku permission has not been granted.")
            ShizukuStatus.READY -> Unit
        }

        return withContext(Dispatchers.Main) {
            withTimeout(10_000L) {
                suspendCancellableCoroutine { cont ->
                    val conn = object : ServiceConnection {
                        override fun onServiceConnected(name: ComponentName?, service: IBinder?) {
                            val stub = IWorldAccessService.Stub.asInterface(service)
                            if (stub == null) {
                                if (cont.isActive) {
                                    cont.resumeWithException(IllegalStateException("Shizuku returned a null binder."))
                                }
                                return
                            }
                            remoteService = stub
                            boundConnection = this
                            if (cont.isActive) {
                                cont.resume(stub)
                            }
                        }

                        override fun onServiceDisconnected(name: ComponentName?) {
                            remoteService = null
                            boundConnection = null
                        }
                    }

                    cont.invokeOnCancellation {
                        runCatching { Shizuku.unbindUserService(userServiceArgs, conn, true) }
                    }

                    try {
                        Shizuku.bindUserService(userServiceArgs, conn)
                    } catch (t: Throwable) {
                        if (cont.isActive) {
                            cont.resumeWithException(t)
                        }
                    }
                }
            }
        }
    }

    override suspend fun isMinecraftRunning(): Boolean {
        if (getStatus() != ShizukuStatus.READY) return false
        return withContext(Dispatchers.IO) {
            runCatching { ensureService().isMinecraftRunning }.getOrDefault(false)
        }
    }

    override suspend fun listWorlds(): List<AndroidWorldEntry> = withContext(Dispatchers.IO) {
        val raw = ensureService().listWorldsJson()
        val array = JSONArray(raw)
        buildList {
            for (i in 0 until array.length()) {
                val obj = array.getJSONObject(i)
                val iconBase64 = if (obj.has("iconBase64") && !obj.isNull("iconBase64")) {
                    obj.getString("iconBase64")
                } else {
                    null
                }
                val iconBytes = iconBase64?.let {
                    runCatching { Base64.decode(it, Base64.DEFAULT) }.getOrNull()
                }
                add(
                    AndroidWorldEntry(
                        folderName = obj.getString("folderName"),
                        displayName = obj.getString("displayName"),
                        hasLevelDat = obj.optBoolean("hasLevelDat", true),
                        hasDbFolder = obj.optBoolean("hasDbFolder", true),
                        iconBytes = iconBytes
                    )
                )
            }
        }
    }

    override suspend fun listWorldFolders(): Set<String> = withContext(Dispatchers.IO) {
        val raw = ensureService().listWorldFoldersJson()
        val array = JSONArray(raw)
        buildSet {
            for (i in 0 until array.length()) {
                add(array.getString(i))
            }
        }
    }

    override suspend fun copyWorldToStaging(folderName: String, stagingDir: String) =
        withContext(Dispatchers.IO) {
            val err = ensureService().copyWorldToStaging(folderName, stagingDir)
            if (err.isNotEmpty()) {
                throw IllegalStateException(err)
            }
        }

    override fun close() {
        val conn = boundConnection
        boundConnection = null
        val svc = remoteService
        remoteService = null
        runCatching { svc?.destroy() }
        if (conn != null) {
            runCatching { Shizuku.unbindUserService(userServiceArgs, conn, true) }
        }
    }

    companion object {
        const val SHIZUKU_PACKAGE = "moe.shizuku.privileged.api"
    }
}
