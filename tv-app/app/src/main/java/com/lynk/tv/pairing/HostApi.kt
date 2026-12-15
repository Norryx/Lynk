package com.lynk.tv.pairing

import java.io.IOException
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

    suspend fun health(): ApiResult<HostStatusDto> = get("health", null)

    suspend fun hostStatus(credential: String): ApiResult<HostStatusDto> = get("host/status", credential)

    suspend fun startPairing(deviceName: String, commit: String, claimSecretHash: String): ApiResult<StartResponse> =
        post("pairing/challenges", buildJsonObject {
            put("deviceName", deviceName)
            put("commit", commit)
            put("claimSecretHash", claimSecretHash)
        }) { json.decodeFromString<StartResponse>(it) }

    suspend fun reveal(challengeId: String, tvNonce: String): ApiResult<Unit> =
        post("pairing/challenges/$challengeId/reveal", buildJsonObject { put("tvNonce", tvNonce) }) { }

    suspend fun claim(challengeId: String, claimSecret: String): ApiResult<ClaimResult> =
        post("pairing/challenges/$challengeId/claim", buildJsonObject { put("claimSecret", claimSecret) }) { body ->
            val obj = json.parseToJsonElement(body) as JsonObject
            if (obj.str("status") == "approved") {
                ClaimResult.Approved(obj.str("credential").orEmpty(), obj.str("hostId").orEmpty())
            } else {
                ClaimResult.Pending
            }
        }

    private suspend fun get(path: String, credential: String?): ApiResult<HostStatusDto> =
        execute(
            Request.Builder().url(base.newBuilder().addPathSegments("api/v1/$path").build()).apply {
                if (credential != null) header("Authorization", "Bearer $credential")
            }.build(),
        ) { json.decodeFromString<HostStatusDto>(it) }

    private suspend fun <T> post(path: String, body: JsonObject, parse: (String) -> T): ApiResult<T> =
        execute(
            Request.Builder().url(base.newBuilder().addPathSegments("api/v1/$path").build())
                .post(body.toString().toRequestBody(mediaType)).build(),
            parse,
        )

    private suspend fun <T> execute(request: Request, parse: (String) -> T): ApiResult<T> =
        withContext(Dispatchers.IO) {
            try {
                client.newCall(request).execute().use { response ->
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

    private fun JsonObject.str(key: String): String? = (this[key] as? JsonPrimitive)?.takeIf { it.isString }?.content

    companion object {
        fun baseUrl(address: String, port: Int): HttpUrl = "https://$address:$port/".toHttpUrl()
    }
}

