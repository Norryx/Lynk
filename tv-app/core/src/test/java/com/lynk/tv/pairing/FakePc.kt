package com.lynk.tv.pairing

import com.sun.net.httpserver.HttpExchange
import com.sun.net.httpserver.HttpsConfigurator
import com.sun.net.httpserver.HttpsServer
import java.io.Closeable
import java.net.InetAddress
import java.net.InetSocketAddress
import java.util.concurrent.Executors
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import okhttp3.tls.HandshakeCertificates
import okhttp3.tls.HeldCertificate

enum class Decision { Pending, Approve, Reject, Expire }

/** A PC companion over real HTTPS with a self-signed certificate, implementing the pairing protocol. */
class FakePc(
    val cert: HeldCertificate = HeldCertificate.Builder().commonName("Lynk Host").ecdsa256().build(),
    var decision: Decision = Decision.Approve,
    var rateLimited: Boolean = false,
) : Closeable {
    /** Games the PC lists: id to title. `launchable` false marks entries whose program is gone. */
    var games: MutableList<Triple<String, String, Boolean>> = mutableListOf()

    /** Set to make launch answer 409 with this code (for example host_busy). */
    var launchRejection: String? = null

    /** States returned by successive polls of the launch; the last one repeats. Pairs of state and errorCode. */
    var launchStates: List<Pair<String, String?>> = listOf("running" to null)
    var lastLaunchBody: String? = null
    private var launchPolls = 0

    /** What successive reads of one game's status return, the last repeating: "idle", "pending", "updating:30" or "paused:30". */
    @Volatile var updateSteps: List<String> = listOf("idle")
    private var statusPolls = 0

    /** What one game's status says about it running, or null when the PC cannot tell. */
    @Volatile var gameRunning: Boolean? = null

    /** How many reads report the game as still closing (running, without a window). */
    @Volatile var closingReads = 0

    /** Ids of the games the TV asked to close, and what the PC answers: "stopped", "not_running", or "fail". */
    val stopped = java.util.concurrent.CopyOnWriteArrayList<String>()
    @Volatile var stopAnswer: String = "stopped"

    /** The picture served for any game, or null for none (404). */
    @Volatile var artwork: ByteArray? = null

    /** The PIN the TV sent to the streaming pairing call, and the error code to answer with instead of success (with its status). */
    @Volatile var lastStreamingPin: String? = null
    @Volatile var streamingRejection: Pair<Int, String>? = null
    @Volatile var streamingDelayMs: Long = 0

    /** Whether another device has the stream; null is a PC from before contract 0.6.0. */
    @Volatile var streamingElsewhere: Boolean? = null
    @Volatile var sessionQuery: String? = null
    var lastDeviceType: String? = null

    val fingerprint: String = PairingCrypto.sha256Hex(cert.certificate.encoded)
    val credential = "ab".repeat(32)
    var lastCode: String? = null
    val requests = mutableListOf<String>()

    private var tvNonce: ByteArray? = null
    private var commit: String? = null
    private var claimHash: String? = null
    private val pcNonce = ByteArray(16) { it.toByte() }
    private val json = Json { ignoreUnknownKeys = true }
    private val server: HttpsServer = HttpsServer.create(InetSocketAddress(InetAddress.getLoopbackAddress(), 0), 0).apply {
        httpsConfigurator = HttpsConfigurator(HandshakeCertificates.Builder().heldCertificate(cert).build().sslContext())
        executor = Executors.newCachedThreadPool()
        createContext("/") { ex -> handle(ex) }
        start()
    }

    val port: Int get() = server.address.port

    private fun reply(ex: HttpExchange, status: Int, body: String) {
        val bytes = body.toByteArray()
        ex.responseHeaders.add("Content-Type", "application/json")
        ex.sendResponseHeaders(status, if (bytes.isEmpty()) -1 else bytes.size.toLong())
        if (bytes.isNotEmpty()) ex.responseBody.use { it.write(bytes) }
        ex.close()
    }

    private fun error(ex: HttpExchange, status: Int, code: String, retryable: Boolean = false) =
        reply(ex, status, """{"code":"$code","message":"x","retryable":$retryable}""")

    private fun handle(ex: HttpExchange) {
        val path = ex.requestURI.rawPath
        requests += "${ex.requestMethod} $path"
        val body = ex.requestBody.readBytes().toString(Charsets.UTF_8)
        val obj = if (body.isBlank()) null else json.parseToJsonElement(body) as? JsonObject
        fun field(name: String) = (obj?.get(name) as? JsonPrimitive)?.content
        val auth = ex.requestHeaders.getFirst("Authorization")

        when {
            path == "/api/v1/health" ->
                reply(ex, 200, """{"hostId":"host-1","displayName":"Test PC","state":"ready","apiVersion":"0.4.3","activeSessionId":null}""")

            path == "/api/v1/host/status" ->
                if (auth == "Bearer $credential") {
                    reply(ex, 200, """{"hostId":"host-1","displayName":"Test PC","state":"streaming","apiVersion":"0.4.3","activeSessionId":"s1"}""")
                } else {
                    error(ex, 401, "unauthorized")
                }

            path == "/api/v1/pairing/challenges" -> {
                if (rateLimited) return error(ex, 429, "rate_limited", retryable = true)
                commit = field("commit")
                claimHash = field("claimSecretHash")
                lastDeviceType = field("deviceType")
                reply(ex, 201, """{"challengeId":"c1","pcNonce":"${pcNonce.toHex()}","expiresAt":"2026-12-15T12:02:00+00:00"}""")
            }

            path == "/api/v1/games" ->
                if (auth != "Bearer $credential") error(ex, 401, "unauthorized") else
                    reply(ex, 200, """{"items":[${games.joinToString(",") { (id, title, ok) ->
                        """{"id":"$id","title":"$title","launchable":$ok,"lastPlayedAt":null}"""
                    }}]}""")

            path.startsWith("/api/v1/games/") && path.endsWith("/stop") ->
                if (auth != "Bearer $credential") error(ex, 401, "unauthorized") else {
                    val id = path.removePrefix("/api/v1/games/").removeSuffix("/stop")
                    if (games.none { it.first == id }) error(ex, 404, "game_not_found") else {
                        stopped += id
                        if (stopAnswer == "fail") error(ex, 502, "stop_failed") else reply(ex, 200, """{"status":"$stopAnswer"}""")
                    }
                }

            path.startsWith("/api/v1/games/") && path.endsWith("/artwork") ->
                if (auth != "Bearer $credential") error(ex, 401, "unauthorized") else {
                    val bytes = artwork
                    if (bytes == null) error(ex, 404, "artwork_not_found") else {
                        ex.responseHeaders.add("Content-Type", "image/jpeg")
                        ex.sendResponseHeaders(200, bytes.size.toLong())
                        ex.responseBody.use { it.write(bytes) }
                        ex.close()
                    }
                }

            path.startsWith("/api/v1/games/") && !path.removePrefix("/api/v1/games/").contains('/') ->
                if (auth != "Bearer $credential") error(ex, 401, "unauthorized") else {
                    val id = path.removePrefix("/api/v1/games/")
                    val title = games.firstOrNull { it.first == id }?.second
                    if (title == null) error(ex, 404, "game_not_found") else {
                        val step = updateSteps[minOf(statusPolls++, updateSteps.size - 1)]
                        val kind = step.substringBefore(':')
                        val progress = step.substringAfter(':', "").toIntOrNull()
                        val closing = closingReads-- > 0
                        reply(
                            ex, 200,
                            """{"id":"$id","title":"$title","launchable":true,"updating":${kind == "updating" || kind == "paused"},""" +
                                """"updatePending":${kind == "pending"},"updatePaused":${kind == "paused"},""" +
                                """"updateProgress":${progress ?: "null"},"artworkUrl":null,"running":${if (closing) true else gameRunning},"closing":$closing}""",
                        )
                    }
                }

            path.startsWith("/api/v1/games/") && path.endsWith("/launch") -> {
                lastLaunchBody = body
                val id = path.removePrefix("/api/v1/games/").removeSuffix("/launch")
                when {
                    auth != "Bearer $credential" -> error(ex, 401, "unauthorized")
                    games.none { it.first == id } -> error(ex, 404, "game_not_found")
                    launchRejection != null -> error(ex, 409, launchRejection!!, retryable = true)
                    else -> {
                        launchPolls = 0
                        reply(ex, 202, """{"launchId":"l1","gameId":"$id","state":"launching","errorCode":null}""")
                    }
                }
            }

            path == "/api/v1/streaming/session" -> when (streamingElsewhere.also { sessionQuery = ex.requestURI.query }) {
                null -> error(ex, 404, "not_found")
                true -> error(ex, 409, "host_streaming_elsewhere", retryable = true)
                false -> reply(ex, 200, """{"status":"granted"}""")
            }

            path == "/api/v1/streaming/pairing" ->
                if (auth != "Bearer $credential") error(ex, 401, "unauthorized") else {
                    lastStreamingPin = field("pin")
                    if (streamingDelayMs > 0) Thread.sleep(streamingDelayMs)
                    val rejection = streamingRejection
                    if (rejection != null) error(ex, rejection.first, rejection.second, retryable = rejection.first >= 500)
                    else reply(ex, 200, """{"status":"paired"}""")
                }

            path.startsWith("/api/v1/launches/") ->
                if (auth != "Bearer $credential") error(ex, 401, "unauthorized") else {
                    val (state, code) = launchStates[minOf(launchPolls++, launchStates.size - 1)]
                    reply(ex, 200, """{"launchId":"l1","gameId":"x","state":"$state","errorCode":${code?.let { "\"$it\"" } ?: "null"}}""")
                }

            path.endsWith("/reveal") -> {
                val nonce = field("tvNonce")!!.hexToBytes()
                if (PairingCrypto.sha256Hex(nonce) != commit) return error(ex, 400, "commit_mismatch")
                tvNonce = nonce
                lastCode = PairingCrypto.computeCode(fingerprint.hexToBytes(), pcNonce, nonce)
                reply(ex, 204, "")
            }

            path.endsWith("/claim") -> {
                if (PairingCrypto.sha256Hex(field("claimSecret")!!.hexToBytes()) != claimHash) return error(ex, 401, "unauthorized")
                when (decision) {
                    Decision.Pending -> reply(ex, 202, """{"status":"pending"}""")
                    Decision.Approve -> reply(ex, 200, """{"status":"approved","credential":"$credential","hostId":"host-1"}""")
                    Decision.Reject -> error(ex, 410, "pairing_rejected")
                    Decision.Expire -> error(ex, 410, "pairing_expired")
                }
            }

            else -> error(ex, 404, "not_found")
        }
    }

    override fun close() = server.stop(0)
}
