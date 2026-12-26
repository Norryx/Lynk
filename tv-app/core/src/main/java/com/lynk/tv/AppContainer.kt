package com.lynk.tv

import android.content.Context
import androidx.datastore.preferences.preferencesDataStore
import com.lynk.tv.diagnostics.DiagnosticExporter
import com.lynk.tv.discovery.HostDiscovery
import com.lynk.tv.logging.AppLog
import com.lynk.tv.logging.FileLogSink
import com.lynk.tv.pairing.KeystoreSecretBox
import com.lynk.tv.pairing.PairedHostCertificates
import com.lynk.tv.pairing.PairedHostStore
import com.lynk.tv.readiness.DecoderCandidate
import com.lynk.tv.readiness.deviceDecoders
import com.lynk.tv.ui.connectedGamepad
import com.lynk.tv.stream.ScreenSize
import com.lynk.tv.stream.deviceScreenSize
import com.lynk.tv.stream.screenRefreshHz
import com.lynk.tv.settings.SettingsRepository
import com.lynk.tv.stream.LinkType
import com.lynk.tv.stream.StreamRecorder
import com.lynk.tv.stream.currentLink
import com.lynk.tv.stream.MoonlightEngine
import com.lynk.tv.stream.StreamCoordinator
import com.lynk.tv.stream.StreamSetup
import java.io.File

private val Context.settingsDataStore by preferencesDataStore(name = "settings")
private val Context.pairingDataStore by preferencesDataStore(name = "pairing")

/** Manual dependency container; replace with Hilt only if the graph outgrows this. */
class AppContainer(context: Context, val app: AppInfo) {
    val logSink = FileLogSink(File(context.filesDir, "logs"))
    val settings = SettingsRepository(context.settingsDataStore)
    // About two hours of one-second samples, plus the previous file.
    private val streamSink = FileLogSink(File(context.filesDir, "logs"), maxBytes = 1024 * 1024, name = "stream")
    val diagnostics = DiagnosticExporter(context, app, logSink, streamSink)
    val pairedHost = PairedHostStore(context.pairingDataStore, KeystoreSecretBox())
    val discovery = HostDiscovery(context)
    val streamEngine = MoonlightEngine(context, StreamRecorder(streamSink))
    val networkLink: () -> LinkType = { currentLink(context.applicationContext) }
    val decoders: () -> List<DecoderCandidate> = ::deviceDecoders
    val gamepad: () -> String? = ::connectedGamepad
    val screenHz: () -> Int? = { screenRefreshHz(context.applicationContext) }

    /** Null on a TV: its screen is one of the sizes offered anyway. */
    val screenSize: () -> ScreenSize? = { if (app.deviceType == "tv") null else deviceScreenSize(context.applicationContext) }
    val streams = StreamCoordinator(streamEngine, PairedHostCertificates(pairedHost)) { api -> StreamSetup(api, streamEngine) }

    init {
        AppLog.install(logSink)
        AppLog.i("app", "Started", mapOf("version" to app.versionName, "sha" to app.gitSha))
    }
}
