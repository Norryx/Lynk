package com.lynk.tv.wake

import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds
import kotlin.time.TimeSource
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow

sealed interface WakeState {
    /** Nothing has been sent; the PC did not answer. */
    data object Asleep : WakeState
    data class Waking(val elapsedSeconds: Long) : WakeState
    data object Awake : WakeState
    data object TimedOut : WakeState
    data object SendFailed : WakeState
}

/** Sends the wake packet and asks the PC until it answers or [timeout] passes, repeating the packet now and then. */
class WakeFlow(
    private val send: suspend () -> Boolean,
    private val answers: suspend () -> Boolean,
    private val timeout: Duration = 90.seconds,
    private val pause: Duration = 2.seconds,
    private val resendEvery: Duration = 10.seconds,
    private val time: TimeSource = TimeSource.Monotonic,
) {
    fun run(): Flow<WakeState> = flow {
        val start = time.markNow()
        if (!send()) {
            emit(WakeState.SendFailed)
            return@flow
        }
        var lastSent = start
        while (start.elapsedNow() < timeout) {
            emit(WakeState.Waking(start.elapsedNow().inWholeSeconds))
            if (answers()) {
                emit(WakeState.Awake)
                return@flow
            }
            if (lastSent.elapsedNow() >= resendEvery) {
                send()
                lastSent = time.markNow()
            }
            delay(pause)
        }
        emit(WakeState.TimedOut)
    }
}
