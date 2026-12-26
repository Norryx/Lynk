package com.lynk.tv.pairing

import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class PairingFlowTest {
    private val pcs = mutableListOf<FakePc>()

    @After
    fun cleanup() = pcs.forEach { it.close() }

    private fun pc(decision: Decision = Decision.Approve, rateLimited: Boolean = false) =
        FakePc(decision = decision, rateLimited = rateLimited).also { pcs += it }

    private fun flow(pc: FakePc, trust: PinTrustManager = PinTrustManager(null)): PairingFlow {
        val api = HostApi(HostTls.client(trust), HostApi.baseUrl("127.0.0.1", pc.port))
        return PairingFlow(trust, api, "Bed TV", pollIntervalMs = 20)
    }

    private fun run(f: PairingFlow) = runBlocking { f.run().toList() }

    @Test
    fun happy_path_shows_the_code_the_pc_computed_then_pairs_with_the_pinned_identity() {
        val pc = pc()
        val states = run(flow(pc))

        assertEquals(PairingState.Connecting, states.first())
        val show = states.filterIsInstance<PairingState.ShowCode>().single()
        assertEquals(pc.lastCode, show.code)
        val paired = states.last() as PairingState.Paired
        assertEquals(pc.credential, paired.credential)
        assertEquals("host-1", paired.hostId)
        assertEquals(pc.fingerprint, paired.fingerprint)
    }

    @Test
    fun waits_while_the_pc_user_has_not_decided() {
        val pc = pc(Decision.Pending)
        val trust = PinTrustManager(null)
        val api = HostApi(HostTls.client(trust), HostApi.baseUrl("127.0.0.1", pc.port))
        val f = PairingFlow(trust, api, "Bed TV", pollIntervalMs = 10, lifetimeMs = 100)

        val states = run(f)

        assertTrue(states.any { it is PairingState.ShowCode })
        assertEquals(PairingState.Expired, states.last()) // local deadline reached with no decision
        assertTrue(pc.requests.count { it.endsWith("/claim") } >= 2)
    }

    @Test
    fun rejection_is_reported_and_yields_no_credential() {
        val states = run(flow(pc(Decision.Reject)))
        assertEquals(PairingState.Rejected, states.last())
        assertFalse(states.any { it is PairingState.Paired })
    }

    @Test
    fun expiry_reported_by_the_pc_is_terminal() {
        val states = run(flow(pc(Decision.Expire)))
        assertEquals(PairingState.Expired, states.last())
        assertFalse(states.any { it is PairingState.Paired })
    }

    @Test
    fun rate_limit_is_a_distinct_failure() {
        val states = run(flow(pc(rateLimited = true)))
        assertEquals(PairingState.Failed(PairingFailure.RateLimited), states.last())
    }

    @Test
    fun unreachable_host_fails_cleanly() {
        val pc = pc()
        val port = pc.port
        pc.close()
        val trust = PinTrustManager(null)
        val f = PairingFlow(trust, HostApi(HostTls.client(trust), HostApi.baseUrl("127.0.0.1", port)), "Bed TV")

        assertEquals(PairingState.Failed(PairingFailure.Unreachable), run(f).last())
    }

    @Test
    fun no_secret_is_sent_in_the_clear_by_the_flow() {
        val pc = pc()
        run(flow(pc))
        // The code is derived locally; nothing named code is ever requested or sent.
        assertTrue(pc.requests.none { it.contains("code") })
    }
}
