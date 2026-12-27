package com.lynk.tv.stream

import android.content.Context
import android.content.Intent
import android.os.Build
import com.lynk.core.R
import com.lynk.tv.ui.connectedGamepad
import com.lynk.tv.ui.gamepadIsPlayStation
import com.lynk.tv.AppLanguage
import android.preference.PreferenceManager
import com.limelight.Game
import com.limelight.LynkDesktopLegend
import com.limelight.binding.PlatformBinding
import com.limelight.computers.IdentityManager
import com.limelight.nvstream.http.ComputerDetails
import com.limelight.nvstream.http.HostHttpResponseException
import com.limelight.nvstream.http.NvHTTP
import com.limelight.nvstream.http.PairingManager
import java.io.ByteArrayInputStream
import java.io.File
import java.io.IOException
import java.security.cert.CertificateFactory
import java.security.cert.X509Certificate
import kotlin.concurrent.thread
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.xmlpull.v1.XmlPullParserException

/**
 * [StreamEngine] on top of the Moonlight module (pairing, host info, quit) plus the one place that builds the
 * Intent for its stream activity. Everything blocking runs off the main thread.
 */
class MoonlightEngine(private val context: Context, private val recorder: StreamRecorder) : StreamEngine {
    private fun crypto() = PlatformBinding.getCryptoProvider(context)
    private fun uniqueId() = IdentityManager(context).uniqueId

    private fun http(address: String, httpsPort: Int, certificate: ByteArray?): NvHTTP =
        NvHTTP(ComputerDetails.AddressTuple(address, NvHTTP.DEFAULT_HTTP_PORT), httpsPort, uniqueId(), certificate?.let(::parse), crypto())

    override suspend fun pair(address: String, pin: String): EnginePairResult {
        // Moonlight's pairing call blocks without a way to interrupt it, so it gets its own thread. Cancelling abandons
        // the thread (interrupted; it ends when the host answers or gives up) instead of holding the caller back.
        val result = CompletableDeferred<EnginePairResult>()
        val worker = thread(name = "lynk-stream-pair", isDaemon = true) {
            result.complete(
                try {
                    val http = http(address, 0, null)
                    val manager = http.pairingManager
                    when (manager.pair(http.getServerInfo(true), pin)) {
                        PairingManager.PairState.PAIRED -> EnginePairResult.Paired(manager.pairedCert.encoded)
                        PairingManager.PairState.PIN_WRONG -> EnginePairResult.WrongPin
                        PairingManager.PairState.ALREADY_IN_PROGRESS -> EnginePairResult.InProgress
                        else -> EnginePairResult.Failed
                    }
                } catch (e: Exception) {
                    com.lynk.tv.logging.AppLog.w("stream", "Streaming pairing call failed", mapOf("type" to e.javaClass.simpleName))
                    EnginePairResult.Failed
                },
            )
        }
        try {
            return result.await()
        } finally {
            if (!result.isCompleted) worker.interrupt()
        }
    }

    override suspend fun host(address: String, certificate: ByteArray): EngineHostResult = withContext(Dispatchers.IO) {
        try {
            val plain = http(address, 0, certificate)
            val details = plain.getComputerDetails(true)
            if (details.pairState != PairingManager.PairState.PAIRED) return@withContext EngineHostResult.NotPaired
            val secure = http(address, details.httpsPort, certificate)
            val apps = secure.appList.map { StreamApp(it.appId, it.appName, it.isHdrSupported) }
            EngineHostResult.Ok(StreamHost(details.uuid.orEmpty(), details.name.orEmpty(), details.httpsPort, details.runningGameId, apps))
        } catch (e: IOException) {
            com.lynk.tv.logging.AppLog.w("stream", "Streaming host did not answer", mapOf("type" to e.javaClass.simpleName))
            if (e is HostHttpResponseException) EngineHostResult.Failed else EngineHostResult.Unreachable
        } catch (e: XmlPullParserException) {
            EngineHostResult.Failed
        }
    }

    override suspend fun quit(address: String, certificate: ByteArray): EngineQuitResult = withContext(Dispatchers.IO) {
        try {
            val details = http(address, 0, certificate).getComputerDetails(true)
            if (http(address, details.httpsPort, certificate).quitApp()) EngineQuitResult.Quit else EngineQuitResult.Failed
        } catch (e: HostHttpResponseException) {
            // 599 is Moonlight's own code for "the running game was started by someone else".
            if (e.errorCode == 599) EngineQuitResult.NotAllowed else EngineQuitResult.Failed
        } catch (e: IOException) {
            EngineQuitResult.Unreachable
        } catch (e: XmlPullParserException) {
            EngineQuitResult.Failed
        }
    }

    override fun resetIdentity() {
        // Moonlight keeps its key pair and id as plain files in the app's data folder.
        listOf("client.crt", "client.key", "uniqueid").forEach { File(context.filesDir, it).delete() }
    }

    private fun languageForStream(): String =
        AppLanguage.current(context).tag.takeIf { it.isNotEmpty() && Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU }
            ?: "default"

    /** Streams with the chosen size, frame rate, codec and bitrate, then returns the Intent that starts the stream screen. */
    fun streamIntent(target: StreamTarget, bitrateMbps: Int, record: Boolean, video: QualitySettings, statsOverlay: Boolean = false, touchControls: Boolean = false): Intent {
        recorder.start(record, bitrateMbps, currentLink(context), video)
        PreferenceManager.getDefaultSharedPreferences(context).edit()
            // The stream screen follows the app. From Android 13 the system does that itself.
            .putString("list_languages", languageForStream())
            .putString("list_resolution", video.size)
            .putString("video_format", video.codec.moonlightValue)
            .putString("list_fps", video.fps.value.toString())
            // A trial of "balanced" did not help and may still be stored; go back to the default.
            .remove("frame_pacing")
            // On the desktop the gamepad is a mouse from the start, with its touchpad if it has one; holding Start switches
            // between mouse and gamepad. Games use Start and the touchpad themselves.
            .putBoolean("checkbox_mouse_emulation", target.desktop)
            .putBoolean("lynk_mouse_from_start", target.desktop)
            .putBoolean("checkbox_gamepad_touchpad_as_mouse", target.desktop)
            .putBoolean("checkbox_enable_perf_overlay", statsOverlay)
            .putBoolean("checkbox_show_onscreen_controls", touchControls && !target.desktop)
            // The phone itself never vibrates for the game, it only costs battery. A gamepad still rumbles with its own motors.
            .putBoolean("checkbox_vibrate_osc", false)
            .putBoolean("checkbox_vibrate_fallback", false)
            .putInt("seekbar_bitrate_kbps", bitrateMbps * 1000)
            .apply()
        return Intent(context, Game::class.java).apply {
            putExtra(Game.EXTRA_HOST, target.address)
            putExtra(Game.EXTRA_PORT, NvHTTP.DEFAULT_HTTP_PORT)
            putExtra(Game.EXTRA_HTTPS_PORT, target.httpsPort)
            putExtra(Game.EXTRA_APP_NAME, target.app.title)
            putExtra(Game.EXTRA_APP_ID, target.app.id)
            putExtra(Game.EXTRA_APP_HDR, target.app.hdr)
            putExtra(Game.EXTRA_UNIQUEID, uniqueId())
            putExtra(Game.EXTRA_PC_UUID, target.pcUuid)
            putExtra(Game.EXTRA_PC_NAME, target.pcName)
            putExtra(Game.EXTRA_SERVER_CERT, target.certificate)
            if (target.desktop && connectedGamepad() != null) {
                val texts = AppLanguage.wrap(context)
                val playStation = gamepadIsPlayStation()
                putExtra(LynkDesktopLegend.EXTRA_MOUSE, texts.getString(if (playStation) R.string.legend_playstation else R.string.legend_other))
                putExtra(LynkDesktopLegend.EXTRA_GAMEPAD, texts.getString(if (playStation) R.string.legend_gamepad_playstation else R.string.legend_gamepad_other))
            }
        }
    }

    private fun parse(der: ByteArray): X509Certificate =
        CertificateFactory.getInstance("X.509").generateCertificate(ByteArrayInputStream(der)) as X509Certificate
}
