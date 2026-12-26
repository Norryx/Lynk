package com.lynk.tv.diagnostics

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import androidx.core.content.FileProvider
import com.lynk.tv.API_VERSION
import com.lynk.tv.AppInfo
import com.lynk.tv.host.HostSnapshot
import com.lynk.tv.logging.AppLog
import com.lynk.tv.logging.FileLogSink
import com.lynk.tv.settings.AppSettings
import java.io.File
import java.time.Instant

/** Creates the diagnostics zip under files/diagnostics and exposes it through FileProvider. */
class DiagnosticExporter(
    private val context: Context,
    private val app: AppInfo,
    private val logSink: FileLogSink,
    private val streamSink: FileLogSink,
) {
    fun export(settings: AppSettings, host: HostSnapshot): Uri {
        val dir = File(context.filesDir, "diagnostics").apply { mkdirs() }
        // Keep only the two most recent earlier bundles.
        dir.listFiles { f -> f.extension == "zip" }?.sortedByDescending { it.lastModified() }
            ?.drop(2)?.forEach { it.delete() }

        val now = Instant.now()
        val file = File(dir, "lynk-${app.deviceType}-diagnostics-${now.epochSecond}.zip")
        val info = BundleInfo(
            versionName = app.versionName,
            versionCode = app.versionCode,
            gitSha = app.gitSha,
            apiVersion = API_VERSION,
            androidRelease = Build.VERSION.RELEASE.orEmpty(),
            sdkInt = Build.VERSION.SDK_INT,
            device = "${Build.MANUFACTURER} ${Build.MODEL}",
            exportedAt = now,
            hostState = host.state.name,
            settingsSummary = mapOf("deviceId" to settings.deviceId),
        )
        file.outputStream().use { DiagnosticBundle.write(it, info, logSink.files() + streamSink.files()) }
        AppLog.i("diagnostics", "Diagnostics exported", mapOf("file" to file.name, "bytes" to file.length()))
        return FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
    }

    fun shareIntent(uri: Uri, title: String): Intent {
        val send = Intent(Intent.ACTION_SEND).apply {
            type = "application/zip"
            putExtra(Intent.EXTRA_STREAM, uri)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        return Intent.createChooser(send, title).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    }
}
