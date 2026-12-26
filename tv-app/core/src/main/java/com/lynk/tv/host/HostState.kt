package com.lynk.tv.host

/**
 * Lifecycle state of the paired PC host as seen from the TV.
 *
 * The host reports only [Starting], [Ready], [Streaming] and [Error] over the companion API
 * (see host-api.openapi.yaml). [Offline] is computed here when the host cannot be reached.
 */
enum class HostState {
    Offline,
    Starting,
    Ready,
    Streaming,
    Error;

    companion object {
        /** Maps the wire value of `HostStatus.state`; null when the value is not part of the contract. */
        fun fromApi(value: String?): HostState? = when (value) {
            "starting" -> Starting
            "ready" -> Ready
            "streaming" -> Streaming
            "error" -> Error
            else -> null
        }
    }
}

data class HostSnapshot(
    val state: HostState = HostState.Offline,
    val activeSessionId: String? = null,
    val errorCode: String? = null,
) {
    companion object {
        val Initial = HostSnapshot()
    }
}
