package com.lynk.tv.readiness

import com.lynk.tv.stream.LinkType
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.withTimeoutOrNull

data class DecoderCandidate(val mime: String, val hardware: Boolean, val fullHd60: Boolean)

enum class DecoderResult { Hevc, H264, None }

/** The best format this TV decodes in hardware at 1080p and 60 fps. */
fun pickDecoder(candidates: List<DecoderCandidate>): DecoderResult {
    val usable = candidates.filter { it.hardware && it.fullHd60 }.map { it.mime.lowercase() }
    return when {
        "video/hevc" in usable -> DecoderResult.Hevc
        "video/avc" in usable -> DecoderResult.H264
        else -> DecoderResult.None
    }
}

sealed interface NetworkResult {
    /** [milliseconds] is one answer from the PC over an open connection. */
    data class Reached(val milliseconds: Long, val link: LinkType) : NetworkResult
    data object NoAnswer : NetworkResult
}

sealed interface GamepadResult {
    data class Connected(val name: String) : GamepadResult
    data object None : GamepadResult
}

/** Null means that check is still running. */
data class ReadinessUi(
    val network: NetworkResult? = null,
    val decoder: DecoderResult? = null,
    val gamepad: GamepadResult? = null,
) {
    val finished: Boolean get() = network != null && decoder != null && gamepad != null
}

/** Runs the three checks one after another and reports after each. */
class ReadinessFlow(
    private val ping: suspend () -> Long?,
    private val link: () -> LinkType,
    private val decoders: () -> List<DecoderCandidate>,
    private val gamepad: () -> String?,
    private val timeoutMs: Long = 8_000,
) {
    fun run(): Flow<ReadinessUi> = flow {
        var state = ReadinessUi()
        emit(state)
        val milliseconds = withTimeoutOrNull(timeoutMs) { ping() }
        state = state.copy(network = milliseconds?.let { NetworkResult.Reached(it, link()) } ?: NetworkResult.NoAnswer)
        emit(state)
        // Some firmware throws while listing codecs; that must not end the app.
        val found = try {
            decoders()
        } catch (e: RuntimeException) {
            emptyList()
        }
        state = state.copy(decoder = pickDecoder(found))
        emit(state)
        state = state.copy(gamepad = gamepad()?.let(GamepadResult::Connected) ?: GamepadResult.None)
        emit(state)
    }
}
