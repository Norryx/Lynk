package com.lynk.tv.pairing

import java.io.IOException
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody

@Serializable
data class HostStatusDto(
    val hostId: String,
    val displayName: String,
    val state: String,
    val apiVersion: String,
    val sunshineReady: Boolean? = null,
    val activeSessionId: String? = null,
    /** Largest picture height the PC screen can switch to, null when unknown (contract 0.4.8). */
    val maxVideoHeight: Int? = null,
    /** The PC's owner lets a paired TV put it to sleep (contract 0.4.9). */
    val sleepAllowed: Boolean? = null,
    /** Whether the PC can stream the size sent with the question, null when none was sent (contract 0.7.0). */
    val screenReady: Boolean? = null,
)

@Serializable
data class WakeDto(val mac: String, val broadcast: String)

@Serializable
data class GameDto(
    val id: String,
    val title: String,
    val launchable: Boolean = true,
    val lastPlayedAt: String? = null,
    /** The game's launcher is downloading an update for it (contract 0.4.1). */
    val updating: Boolean = false,
    val updatePending: Boolean = false,
    val updatePaused: Boolean = false,
    val updateProgress: Int? = null,
    /** Present when the PC has a preview picture; the picture itself is fetched by game id. */
    val artworkUrl: String? = null,
    /** "full" or "partial" controller support, null when the PC cannot tell (contract 0.4.7). */
    val controllerSupport: String? = null,
    /** Whether the game's programs run on the PC now; sent for one game only, null when the PC cannot tell (contract 0.4.6). */
    val running: Boolean? = null,
    /** Its programs run without a window: closing, or still starting (contract 0.4.6). */
    val closing: Boolean = false,
    /** The PC's desktop instead of a game: nothing to start, controlled with a mouse (contract 0.7.1). */
    val desktop: Boolean = false,
    /** Steam Big Picture instead of a game (contract 0.7.2). */
    val bigPicture: Boolean = false,
) {
    /** False for what is offered apart from the games and is simply left, never closed: the desktop and Big Picture. */
    val isGame: Boolean get() = !desktop && !bigPicture
}

@Serializable
data class GamesDto(val items: List<GameDto> = emptyList())

@Serializable
data class LaunchDto(
    val launchId: String,
    val gameId: String,
    val state: String,
    val errorCode: String? = null,
)

@Serializable
data class StartResponse(val challengeId: String, val pcNonce: String, val expiresAt: String)

data class Approved(val credential: String, val hostId: String)

sealed interface ApiResult<out T> {
    data class Ok<T>(val value: T) : ApiResult<T>

    /** The host answered with an error. [code] is the contract error code when the body had one. */
    data class Http(val status: Int, val code: String?, val retryable: Boolean) : ApiResult<Nothing>

    /** Could not reach the host (timeout, refused, no route). */
    data class Network(val cause: IOException) : ApiResult<Nothing>

    /** The TLS handshake failed or the certificate did not match the pin. */
    data class Identity(val cause: SSLException) : ApiResult<Nothing>
}

sealed interface ClaimResult {
    data object Pending : ClaimResult
    data class Approved(val credential: String, val hostId: String) : ClaimResult
}

/** Typed client for the companion API. All calls are blocking-free (they switch to the IO dispatcher). */
class HostApi(private val client: OkHttpClient, private val base: HttpUrl) {
    private val json = Json { ignoreUnknownKeys = true }
    private val mediaType = "application/json".toMediaType()

    /** Same trust and pinning as [client], with limits that fit the PC's streaming pairing wait. */
    private val longCall: OkHttpClient by lazy {
        client.newBuilder().readTimeout(100, TimeUnit.SECONDS).callTimeout(105, TimeUnit.SECONDS).build()
    }

    /** For closing a game: the PC asks it to close politely and waits several seconds before ending it. */
    private val mediumCall: OkHttpClient by lazy {
        client.newBuilder().readTimeout(25, TimeUnit.SECONDS).callTimeout(30, TimeUnit.SECONDS).build()
    }

    suspend fun health(): ApiResult<HostStatusDto> = get(listOf("health"), null) { json.decodeFromString<HostStatusDto>(it) }

    /** [screen] is the size of this device's own screen, for example 2400x1080; a TV sends none. */
    suspend fun hostStatus(credential: String, screen: String? = null): ApiResult<HostStatusDto> =
        get(listOf("host", "status"), credential, screen?.let { "screen" to it }) { json.decodeFromString<HostStatusDto>(it) }

    /** What to send to wake this PC later (contract 0.4.5). */
    suspend fun wake(credential: String): ApiResult<WakeDto> =
        get(listOf("host", "wake"), credential) { json.decodeFromString<WakeDto>(it) }

    /** Puts the PC to sleep; refused unless the PC's owner allows it and nothing is running (contract 0.4.9). */
    suspend fun sleep(credential: String): ApiResult<Unit> =
        post(listOf("host", "sleep"), null, credential) { }

    suspend fun games(credential: String): ApiResult<List<GameDto>> =
        get(listOf("games"), credential) { json.decodeFromString<GamesDto>(it).items }

    /** One game with its update state read on the PC at this moment. */
    suspend fun game(credential: String, gameId: String): ApiResult<GameDto> =
        get(listOf("games", gameId), credential) { json.decodeFromString<GameDto>(it) }

    /** The preview picture, as the PC stored it (a JPEG of at most 1.5 MB). The path is built from the id, not taken from the PC's answer. */
    suspend fun artwork(credential: String, gameId: String): ApiResult<ByteArray> =
        withContext(Dispatchers.IO) {
            try {
                val request = Request.Builder().url(urlOf(listOf("games", gameId, "artwork"))).header("Authorization", "Bearer $credential").build()
                client.newCall(request).execute().use { response ->
                    val bytes = response.body.bytes()
                    if (response.isSuccessful) ApiResult.Ok(bytes) else ApiResult.Http(response.code, null, false)
                }
            } catch (e: SSLException) {
                ApiResult.Identity(e)
            } catch (e: IOException) {
                ApiResult.Network(e)
            }
        }

    /**
     * Downloads the PC's test data and returns the speed in Mbit/s. Timing starts at the first byte, so connection
     * setup does not count against the link.
     */
    suspend fun networkTest(credential: String): ApiResult<Double> =
        withContext(Dispatchers.IO) {
            try {
                val request = Request.Builder().url(urlOf(listOf("network", "test"))).header("Authorization", "Bearer $credential").build()
                mediumCall.newCall(request).execute().use { response ->
                    if (!response.isSuccessful) return@use ApiResult.Http(response.code, null, false)
                    val stream = response.body.byteStream()
                    val buffer = ByteArray(64 * 1024)
                    var bytes = 0L
                    var start = 0L
                    while (true) {
                        val read = stream.read(buffer)
                        if (read < 0) break
                        if (start == 0L) start = System.nanoTime() else bytes += read
                    }
                    val seconds = (System.nanoTime() - start) / 1e9
                    if (bytes == 0L || seconds <= 0) ApiResult.Http(502, "bad_response", false) else ApiResult.Ok(bytes * 8 / seconds / 1e6)
                }
            } catch (e: SSLException) {
                ApiResult.Identity(e)
            } catch (e: IOException) {
                ApiResult.Network(e)
            }
        }

    /** Starts a game by id. There is deliberately no body: the PC decides what runs. */
    suspend fun launch(credential: String, gameId: String): ApiResult<LaunchDto> =
        post(listOf("games", gameId, "launch"), null, credential) { json.decodeFromString<LaunchDto>(it) }

    /** Closes the game's programs on the PC. A game a launcher started is not owned by the streaming host, so only the PC can do it. */
    suspend fun stop(credential: String, gameId: String): ApiResult<Unit> =
        post(listOf("games", gameId, "stop"), null, credential, mediumCall) { }

    suspend fun launchStatus(credential: String, launchId: String): ApiResult<LaunchDto> =
        get(listOf("launches", launchId), credential) { json.decodeFromString<LaunchDto>(it) }

    /**
     * Gives the PC the PIN of this TV's streaming pairing. The PC waits for the TV's own pairing request and then
     * confirms the PIN, so the answer can take most of a minute and a half; it uses a longer limit than other calls.
     */
    suspend fun pairStreaming(credential: String, pin: String): ApiResult<Unit> =
        post(listOf("streaming", "pairing"), buildJsonObject { put("pin", pin) }, credential, longCall) { }

    /**
     * Asks for the stream; the PC gives it to one device at a time (contract 0.6.0, an older PC answers 404). The PC notes
     * [gameId] as played now (contract 0.7.2), because it does not start a streamed game itself.
     */
    suspend fun beginStream(credential: String, gameId: String): ApiResult<Unit> =
        post(listOf("streaming", "session"), null, credential, query = "game" to gameId) { }

    suspend fun startPairing(deviceName: String, commit: String, claimSecretHash: String, deviceType: String = "tv"): ApiResult<StartResponse> =
        post(listOf("pairing", "challenges"), buildJsonObject {
            put("deviceName", deviceName)
            put("deviceType", deviceType)
            put("commit", commit)
            put("claimSecretHash", claimSecretHash)
        }) { json.decodeFromString<StartResponse>(it) }

    suspend fun reveal(challengeId: String, tvNonce: String): ApiResult<Unit> =
        post(listOf("pairing", "challenges", challengeId, "reveal"), buildJsonObject { put("tvNonce", tvNonce) }) { }

    suspend fun claim(challengeId: String, claimSecret: String): ApiResult<ClaimResult> =
        post(listOf("pairing", "challenges", challengeId, "claim"), buildJsonObject { put("claimSecret", claimSecret) }) { body ->
            val obj = json.parseToJsonElement(body) as JsonObject
            if (obj.str("status") == "approved") {
                ClaimResult.Approved(obj.str("credential").orEmpty(), obj.str("hostId").orEmpty())
            } else {
                ClaimResult.Pending
            }
        }

    private suspend fun <T> get(
        path: List<String>, credential: String?, query: Pair<String, String>? = null, parse: (String) -> T,
    ): ApiResult<T> =
        execute(
            Request.Builder().url(urlOf(path, query)).apply {
                if (credential != null) header("Authorization", "Bearer $credential")
            }.build(),
            client,
            parse,
        )

    private suspend fun <T> post(
        path: List<String>, body: JsonObject?, credential: String? = null, caller: OkHttpClient = client,
        query: Pair<String, String>? = null, parse: (String) -> T,
    ): ApiResult<T> =
        execute(
            Request.Builder().url(urlOf(path, query))
                .post((body?.toString() ?: "").toRequestBody(mediaType)).apply {
                    if (credential != null) header("Authorization", "Bearer $credential")
                }.build(),
            caller,
            parse,
        )

    private suspend fun <T> execute(request: Request, caller: OkHttpClient = client, parse: (String) -> T): ApiResult<T> =
        withContext(Dispatchers.IO) {
            try {
                caller.newCall(request).execute().use { response ->
                    val text = response.body.string()
                    if (response.isSuccessful) {
                        ApiResult.Ok(parse(text))
                    } else {
                        val obj = runCatching { json.parseToJsonElement(text) as JsonObject }.getOrNull()
                        ApiResult.Http(response.code, obj?.str("code"), (obj?.get("retryable") as? JsonPrimitive)?.content == "true")
                    }
                }
            } catch (e: SSLException) {
                ApiResult.Identity(e)
            } catch (e: IOException) {
                // OkHttp surfaces a rejected certificate as an SSLHandshakeException (an SSLException), handled above.
                ApiResult.Network(e)
            } catch (e: kotlinx.serialization.SerializationException) {
                ApiResult.Http(502, "bad_response", false)
            }
        }

    /** Each segment is encoded on its own, so an id containing a slash cannot change the route. */
    private fun urlOf(segments: List<String>, query: Pair<String, String>? = null): HttpUrl =
        base.newBuilder().addPathSegments("api/v1").apply {
            segments.forEach { addPathSegment(it) }
            query?.let { addQueryParameter(it.first, it.second) }
        }.build()

    private fun JsonObject.str(key: String): String? = (this[key] as? JsonPrimitive)?.takeIf { it.isString }?.content

    companion object {
        fun baseUrl(address: String, port: Int): HttpUrl = "https://$address:$port/".toHttpUrl()
    }
}

