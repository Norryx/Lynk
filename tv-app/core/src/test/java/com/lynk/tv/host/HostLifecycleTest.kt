package com.lynk.tv.host

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class HostLifecycleTest {
    private fun reduce(from: HostSnapshot, e: HostEvent) = HostLifecycle.reduce(from, e)

    @Test
    fun initial_state_is_offline() {
        assertEquals(HostState.Offline, HostSnapshot.Initial.state)
    }

    @Test
    fun reported_states_map_to_the_contract_values() {
        assertEquals(HostState.Starting, reduce(HostSnapshot.Initial, HostEvent.Reported("starting")).state)
        assertEquals(HostState.Ready, reduce(HostSnapshot.Initial, HostEvent.Reported("ready")).state)
        assertEquals(HostState.Error, reduce(HostSnapshot.Initial, HostEvent.Reported("error")).state)
    }

    @Test
    fun streaming_carries_the_session_id() {
        val s = reduce(HostSnapshot.Initial, HostEvent.Reported("streaming", "s-1"))
        assertEquals(HostState.Streaming, s.state)
        assertEquals("s-1", s.activeSessionId)
    }

    @Test
    fun streaming_without_a_session_id_is_an_error() {
        val s = reduce(HostSnapshot.Initial, HostEvent.Reported("streaming", null))
        assertEquals(HostState.Error, s.state)
        assertEquals("missing_session_id", s.errorCode)
    }

    @Test
    fun leaving_streaming_clears_the_session() {
        val streaming = HostSnapshot(HostState.Streaming, "s-1")
        val ready = reduce(streaming, HostEvent.Reported("ready"))
        assertEquals(HostState.Ready, ready.state)
        assertNull(ready.activeSessionId)
    }

    @Test
    fun offline_is_never_a_reported_value() {
        assertNull(HostState.fromApi("offline"))
        val s = reduce(HostSnapshot(HostState.Ready), HostEvent.Reported("offline"))
        assertEquals(HostState.Error, s.state)
        assertEquals("unknown_host_state", s.errorCode)
    }

    @Test
    fun unknown_or_missing_state_is_an_error() {
        assertEquals("unknown_host_state", reduce(HostSnapshot.Initial, HostEvent.Reported("sleeping")).errorCode)
        assertEquals("unknown_host_state", reduce(HostSnapshot.Initial, HostEvent.Reported(null)).errorCode)
    }

    @Test
    fun unreachable_moves_any_state_to_offline_and_drops_the_session() {
        val s = reduce(HostSnapshot(HostState.Streaming, "s-1"), HostEvent.Unreachable)
        assertEquals(HostState.Offline, s.state)
        assertNull(s.activeSessionId)
    }

    @Test
    fun unreachable_while_offline_keeps_the_same_instance() {
        val offline = HostSnapshot.Initial
        assertEquals(true, reduce(offline, HostEvent.Unreachable) === offline)
    }

    @Test
    fun client_failure_becomes_error_with_its_code() {
        val s = reduce(HostSnapshot(HostState.Ready), HostEvent.Failed("unsupported_api_version"))
        assertEquals(HostState.Error, s.state)
        assertEquals("unsupported_api_version", s.errorCode)
    }

    @Test
    fun recovers_from_error_when_host_reports_ready() {
        val err = HostSnapshot(HostState.Error, errorCode = "x")
        val s = reduce(err, HostEvent.Reported("ready"))
        assertEquals(HostState.Ready, s.state)
        assertNull(s.errorCode)
    }
}
