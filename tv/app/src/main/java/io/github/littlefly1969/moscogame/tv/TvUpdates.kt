package io.github.littlefly1969.moscogame.tv

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.Settings
import android.widget.Toast
import androidx.core.content.FileProvider
import java.io.File
import java.io.InputStream
import java.net.URL
import java.util.concurrent.Executors
import java.util.concurrent.Future
import javax.net.ssl.HttpsURLConnection

/** Native remote control only. The WebView cannot start a download or name an APK. */
internal class TvUpdates(private val activity: Activity, private val reload: () -> Unit) {
    private val worker = Executors.newSingleThreadExecutor()
    private var task: Future<*>? = null
    private var generation = 0
    private var dialog: AlertDialog? = null
    private var permissionReturn = false
    private var checked = false

    fun start() {
        if (permissionReturn) {
            permissionReturn = false
            if (canInstall()) download() else permissionHelp()
        } else if (!checked) {
            checked = true
            runTask(quiet = true, work = ::release) {
                if (it.code > BuildConfig.VERSION_CODE) {
                    Toast.makeText(activity, R.string.tv_update_available, Toast.LENGTH_LONG).show()
                }
            }
        }
    }

    private fun cancelTask() {
        generation++
        task?.cancel(true)
        task = null
    }

    fun stop() {
        cancelTask()
        dialog?.dismiss()
        dialog = null
    }

    fun close() {
        stop()
        worker.shutdownNow()
    }

    private fun panel() = AlertDialog.Builder(activity)
        .setTitle(activity.getString(R.string.tv_menu, BuildConfig.VERSION_NAME))
        .setNegativeButton(android.R.string.cancel, null)

    private fun show(builder: AlertDialog.Builder) {
        dialog?.dismiss()
        dialog = builder.show()
    }

    fun showMenu() {
        cancelTask()
        val options = arrayOf(activity.getString(R.string.tv_reload), activity.getString(R.string.tv_check))
        show(panel().setItems(options) { _, choice ->
            if (choice == 0) reload() else checkUpdate()
        })
    }

    private fun checkUpdate() {
        runTask(work = ::release) { latest ->
            when {
                latest.code < BuildConfig.VERSION_CODE -> show(panel().setMessage(R.string.tv_older))
                else -> {
                    val newer = latest.code > BuildConfig.VERSION_CODE
                    show(panel()
                        .setMessage(if (newer) R.string.tv_newer else R.string.tv_same)
                        .setPositiveButton(if (newer) R.string.tv_install else R.string.tv_reinstall) { _, _ ->
                            if (canInstall()) download() else requestPermission()
                        })
                }
            }
        }
    }

    private fun canInstall() =
        runCatching { activity.packageManager.canRequestPackageInstalls() }.getOrDefault(false)

    private fun requestPermission() {
        show(panel().setMessage(R.string.tv_permission).setPositiveButton(R.string.tv_settings) { _, _ ->
            val intent = Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${activity.packageName}"))
            permissionReturn = true
            try {
                activity.startActivity(intent)
            } catch (_: RuntimeException) {
                permissionReturn = false
                permissionHelp()
            }
        })
    }

    private fun permissionHelp() = show(panel().setMessage(R.string.tv_permission_help))

    private fun download() {
        runTask(work = ::verifiedFile) { file ->
            try {
                val uri = FileProvider.getUriForFile(activity, "${activity.packageName}.updates", file)
                activity.startActivity(Intent(Intent.ACTION_VIEW)
                    .setDataAndType(uri, "application/vnd.android.package-archive")
                    .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION))
            } catch (_: RuntimeException) {
                show(panel().setMessage(R.string.tv_installer_error))
            }
        }
    }

    private fun <T> runTask(quiet: Boolean = false, work: () -> T, done: (T) -> Unit) {
        cancelTask()
        val current = generation
        if (!quiet) {
            show(panel().setMessage(R.string.tv_checking)
                .setNegativeButton(android.R.string.cancel) { _, _ -> cancelTask() }
                .setOnCancelListener { cancelTask() })
        }
        task = worker.submit {
            val result = runCatching(work)
            activity.runOnUiThread {
                if (current != generation || activity.isFinishing || activity.isDestroyed) return@runOnUiThread
                if (!quiet) dialog?.dismiss()
                result.onSuccess(done).onFailure {
                    if (!quiet) show(panel().setMessage(R.string.tv_update_error)
                        .setPositiveButton(R.string.web_retry) { _, _ -> checkUpdate() })
                }
            }
        }
    }

    private fun <T> get(path: String, limit: Int, read: (InputStream) -> T): T {
        val connection = URL(BuildConfig.TV_ORIGIN + path).openConnection() as HttpsURLConnection
        try {
            connection.instanceFollowRedirects = false
            connection.useCaches = false
            connection.connectTimeout = 6000
            connection.readTimeout = 12000
            connection.setRequestProperty("Accept-Encoding", "identity")
            connection.setRequestProperty("Cache-Control", "no-cache")
            require(connection.responseCode == 200 && connection.contentLengthLong <= limit)
            return connection.inputStream.use(read)
        } finally {
            connection.disconnect()
        }
    }

    private fun release() = get("/tv.txt", 80) { TvRelease.parse(it) }

    @Suppress("DEPRECATION")
    private fun verifiedFile(): File {
        val expected = release()
        require(expected.code >= BuildConfig.VERSION_CODE)
        val directory = File(activity.cacheDir, "updates").apply { mkdirs() }
        val file = File(directory, "MoscoGame-TV.apk")
        val temp = File.createTempFile("update", ".apk", activity.cacheDir)
        try {
            get("/tv.apk", TvRelease.MAX_BYTES) { input ->
                temp.outputStream().use { expected.copyVerified(input, it) }
            }
            val pm = activity.packageManager
            val flags = if (Build.VERSION.SDK_INT >= 28) PackageManager.GET_SIGNING_CERTIFICATES
                else PackageManager.GET_SIGNATURES
            val installed = pm.getPackageInfo(activity.packageName, flags)
            val apk = requireNotNull(pm.getPackageArchiveInfo(temp.path, flags))
            val code = if (Build.VERSION.SDK_INT >= 28) apk.longVersionCode else apk.versionCode.toLong()
            require(expected.accepts(activity.packageName, BuildConfig.VERSION_CODE.toLong(), installed.signer(),
                apk.packageName, code, apk.signer()))
            check(!Thread.currentThread().isInterrupted && temp.renameTo(file))
            return file
        } finally {
            temp.delete()
        }
    }

    @Suppress("DEPRECATION")
    private fun PackageInfo.signer(): ByteArray {
        val signers = if (Build.VERSION.SDK_INT >= 28) signingInfo?.apkContentsSigners else signatures
        return requireNotNull(signers?.singleOrNull()).toByteArray()
    }
}
