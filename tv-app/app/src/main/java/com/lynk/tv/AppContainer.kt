package com.lynk.tv

import android.content.Context
import androidx.datastore.preferences.preferencesDataStore
import com.lynk.tv.diagnostics.DiagnosticExporter
import com.lynk.tv.logging.AppLog
import com.lynk.tv.logging.FileLogSink
import com.lynk.tv.settings.SettingsRepository
import java.io.File

private val Context.settingsDataStore by preferencesDataStore(name = "settings")

/** Manual dependency container; replace with Hilt only if the graph outgrows this. */
class AppContainer(context: Context) {
    val logSink = FileLogSink(File(context.filesDir, "logs"))
    val settings = SettingsRepository(context.settingsDataStore)
    val diagnostics = DiagnosticExporter(context, logSink)

    init {
        AppLog.install(logSink)
        AppLog.i("app", "Started", mapOf("version" to BuildConfig.VERSION_NAME, "sha" to BuildConfig.GIT_SHA))
    }
}
