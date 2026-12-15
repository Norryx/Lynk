package com.lynk.tv.debug

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.util.Log
import android.widget.TextView
import com.limelight.Game
import com.limelight.binding.PlatformBinding
import com.limelight.computers.IdentityManager
import com.limelight.nvstream.http.ComputerDetails
import com.limelight.nvstream.http.NvHTTP
import com.limelight.nvstream.http.PairingManager
import kotlin.concurrent.thread

/**
 * Debug-only probe for the first Phase 4 milestone: can the Moonlight layer pair with the host and decode a stream on
 * this TV? Started with adb:
 *   am start -n com.lynk.tv/.debug.StreamProbeActivity --es host 192.168.100.89 --es pin 1234 --es app Desktop
 * The PIN must then be submitted to the host (the PC side does it through the host's local API). Not shipped in release.
 */
class StreamProbeActivity : Activity() {
    private lateinit var status: TextView

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        status = TextView(this).apply { textSize = 28f; setPadding(64, 64, 64, 64) }
        setContentView(status)

        val host = intent.getStringExtra("host") ?: return finishWith("missing --es host")
        val pin = intent.getStringExtra("pin")
        val appName = intent.getStringExtra("app") ?: "Desktop"
        // Optional stream size for the test, written to Moonlight's own settings (for example --es res 1920x1080 --es fps 60).
        val settings = android.preference.PreferenceManager.getDefaultSharedPreferences(this).edit()
        intent.getStringExtra("res")?.let { settings.putString("list_resolution", it) }
        intent.getStringExtra("fps")?.let { settings.putString("list_fps", it) }
        settings.apply()

        thread(name = "stream-probe") {
            try {
                val crypto = PlatformBinding.getCryptoProvider(this)
                val uniqueId = IdentityManager(this).uniqueId
                var http = NvHTTP(ComputerDetails.AddressTuple(host, NvHTTP.DEFAULT_HTTP_PORT), 0, uniqueId, null, crypto)

                // Moonlight needs the host certificate it learned while pairing; without it the host looks unpaired.
                val prefs = getSharedPreferences("probe", MODE_PRIVATE)
                var serverCert: java.security.cert.X509Certificate? = prefs.getString("cert", null)?.let {
                    java.security.cert.CertificateFactory.getInstance("X.509")
                        .generateCertificate(java.io.ByteArrayInputStream(android.util.Base64.decode(it, android.util.Base64.NO_WRAP))) as java.security.cert.X509Certificate
                }
                if (serverCert != null) {
                    http = NvHTTP(ComputerDetails.AddressTuple(host, NvHTTP.DEFAULT_HTTP_PORT), 0, uniqueId, serverCert, crypto)
                }
                if (serverCert == null && http.pairState != PairingManager.PairState.PAIRED) {
                    if (pin == null) return@thread finishWith("not paired and no --es pin given")
                    show("Pairing with PIN $pin. Submit it on the host now.")
                    val pm = http.pairingManager
                    val result = pm.pair(http.getServerInfo(true), pin)
                    Log.i(TAG, "pair result: $result")
                    if (result != PairingManager.PairState.PAIRED) return@thread finishWith("pairing failed: $result")
                    serverCert = pm.pairedCert
                    prefs.edit().putString("cert", android.util.Base64.encodeToString(serverCert!!.encoded, android.util.Base64.NO_WRAP)).apply()
                }

                val details = http.getComputerDetails(true)
                // After pairing the host certificate is pinned for HTTPS; reuse the stored one if already paired.
                val cert = serverCert ?: details.serverCert
                http = NvHTTP(ComputerDetails.AddressTuple(host, NvHTTP.DEFAULT_HTTP_PORT), details.httpsPort, uniqueId, cert, crypto)
                Log.i(TAG, "raw app list: " + http.appListRaw.replace("\n", " "))
                val apps = http.appList
                Log.i(TAG, "host apps: " + apps.joinToString { "${it.appName}=${it.appId}" })
                val app = apps.firstOrNull { it.appName.equals(appName, ignoreCase = true) }
                    ?: return@thread finishWith("app '$appName' not in host list: " + apps.joinToString { it.appName })

                if (intent.getBooleanExtra("listOnly", false)) return@thread finishWith("apps: " + apps.joinToString { "${it.appName}=${it.appId}" })
                show("Starting stream of ${app.appName}")
                val start = Intent(this, Game::class.java).apply {
                    putExtra(Game.EXTRA_HOST, host)
                    putExtra(Game.EXTRA_PORT, NvHTTP.DEFAULT_HTTP_PORT)
                    putExtra(Game.EXTRA_HTTPS_PORT, details.httpsPort)
                    putExtra(Game.EXTRA_APP_NAME, app.appName)
                    putExtra(Game.EXTRA_APP_ID, app.appId)
                    putExtra(Game.EXTRA_APP_HDR, app.isHdrSupported)
                    putExtra(Game.EXTRA_UNIQUEID, uniqueId)
                    putExtra(Game.EXTRA_PC_UUID, details.uuid)
                    putExtra(Game.EXTRA_PC_NAME, details.name)
                    cert?.let { putExtra(Game.EXTRA_SERVER_CERT, it.encoded) }
                }
                startActivity(start)
            } catch (e: Exception) {
                Log.e(TAG, "probe failed", e)
                finishWith("failed: ${e.javaClass.simpleName}: ${e.message}")
            }
        }
    }

    private fun show(text: String) {
        Log.i(TAG, text)
        runOnUiThread { status.text = text }
    }

    private fun finishWith(text: String) {
        show(text)
    }

    private companion object {
        const val TAG = "LynkStreamProbe"
    }
}
