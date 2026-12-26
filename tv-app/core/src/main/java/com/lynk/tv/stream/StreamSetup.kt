package com.lynk.tv.stream

import com.lynk.tv.pairing.ApiResult
import com.lynk.tv.pairing.HostApi
import java.security.SecureRandom
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.withTimeoutOrNull

enum class SetupFailure {
    /** Streaming is not set up on the PC yet, or not answering. */
    NotReady,

    /** The PC is setting up another TV right now. */
    Busy,
    Unreachable,
    IdentityChanged,

    /** The PC no longer recognises this TV. */
    Unauthorized,

    /** The pairing did not finish (wrong PIN, the TV's side failed, the PC gave up). */
    Failed,
    TimedOut,
}

sealed interface SetupResult {
    class Done(val certificate: ByteArray) : SetupResult
    data class Failed(val reason: SetupFailure) : SetupResult
}

/**
 * Pairs this TV with the PC's streaming host without the user typing anything: the TV makes up a PIN, starts its side
 * of the pairing and, at the same time, tells the PC the PIN over the authenticated companion API. The PC confirms it
 * with the host. Both calls must run together, because the host only lists the pairing while the TV's call is open.
 */
class StreamSetup(
    private val api: HostApi,
    private val engine: StreamEngine,
    private val pin: () -> String = ::randomPin,
    private val timeoutMs: Long = 100_000,
) {
    suspend fun run(credential: String, address: String): SetupResult {
        val result = withTimeoutOrNull(timeoutMs) {
            coroutineScope {
                val pin = pin()
                val pairing = async(start = CoroutineStart.UNDISPATCHED) { engine.pair(address, pin) }
                when (val bridge = api.pairStreaming(credential, pin)) {
                    is ApiResult.Ok -> when (val e = pairing.await()) {
                        is EnginePairResult.Paired -> SetupResult.Done(e.certificate)
                        else -> SetupResult.Failed(SetupFailure.Failed)
                    }
                    else -> {
                        pairing.cancel()
                        SetupResult.Failed(failureOf(bridge))
                    }
                }
            }
        }
        return result ?: SetupResult.Failed(SetupFailure.TimedOut)
    }

    private fun failureOf(r: ApiResult<*>): SetupFailure = when (r) {
        is ApiResult.Network -> SetupFailure.Unreachable
        is ApiResult.Identity -> SetupFailure.IdentityChanged
        is ApiResult.Ok -> SetupFailure.Failed
        is ApiResult.Http -> when {
            r.status == 401 -> SetupFailure.Unauthorized
            r.status == 503 -> SetupFailure.NotReady
            r.status == 409 -> SetupFailure.Busy
            else -> SetupFailure.Failed
        }
    }

    companion object {
        fun randomPin(): String = "%04d".format(SecureRandom().nextInt(10_000))
    }
}
