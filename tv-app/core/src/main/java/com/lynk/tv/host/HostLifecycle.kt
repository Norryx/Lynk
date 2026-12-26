package com.lynk.tv.host

/** Observations that drive the TV-side host state. */
sealed interface HostEvent {
    /** The host answered a status request with the given wire state. */
    data class Reported(val apiState: String?, val activeSessionId: String? = null) : HostEvent

    /** The host could not be reached (timeout, connection refused, no network). */
    data object Unreachable : HostEvent

    /** A client-side failure, for example an unsupported API version. */
    data class Failed(val code: String) : HostEvent
}

/**
 * Pure reducer. The TV observes the host rather than commanding it, so every observation is
 * accepted; an unknown wire state becomes an explicit error instead of being ignored.
 */
object HostLifecycle {
    fun reduce(current: HostSnapshot, event: HostEvent): HostSnapshot = when (event) {
        HostEvent.Unreachable ->
            if (current.state == HostState.Offline) current else HostSnapshot(HostState.Offline)

        is HostEvent.Failed -> HostSnapshot(HostState.Error, errorCode = event.code)

        is HostEvent.Reported -> {
            val state = HostState.fromApi(event.apiState)
            when {
                state == null -> HostSnapshot(HostState.Error, errorCode = "unknown_host_state")
                state == HostState.Streaming && event.activeSessionId.isNullOrBlank() ->
                    // A streaming host without a session id violates the contract.
                    HostSnapshot(HostState.Error, errorCode = "missing_session_id")
                state == HostState.Streaming -> HostSnapshot(state, activeSessionId = event.activeSessionId)
                state == HostState.Error -> HostSnapshot(state, errorCode = "host_reported_error")
                else -> HostSnapshot(state)
            }
        }
    }
}
