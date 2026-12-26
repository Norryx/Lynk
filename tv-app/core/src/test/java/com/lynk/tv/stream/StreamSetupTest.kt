package com.lynk.tv.stream

import com.lynk.tv.pairing.FakePc
import com.lynk.tv.pairing.HostApi
import com.lynk.tv.pairing.HostTls
import com.lynk.tv.pairing.PinTrustManager
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.CompletableDeferred
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test

class StreamSetupTest {
    private val pc = FakePc()
    private val engine = FakeEngine()
    private val api = HostApi(HostTls.client(PinTrustManager(pc.fingerprint)), HostApi.baseUrl("127.0.0.1", pc.port))

    @After
    fun stop() = pc.close()

    private fun setup(timeoutMs: Long = 20_000) = StreamSetup(api, engine, pin = { "4821" }, timeoutMs = timeoutMs)

    @Test
    fun both_sides_use_the_same_pin_and_the_certificate_comes_back() = runBlocking {
        val result = setup().run(pc.credential, "192.168.1.5")

        assertTrue(result is SetupResult.Done)
        assertEquals(listOf<Byte>(1, 2, 3), (result as SetupResult.Done).certificate.toList())
        assertEquals("4821", pc.lastStreamingPin)
        assertEquals("4821", engine.lastPin)
    }

    @Test
    fun the_tv_starts_its_pairing_while_the_pc_call_is_open() = runBlocking {
        // The PC only sees the TV's pairing while that call is open, so the PC call must not wait for the engine to finish first.
        val release = CompletableDeferred<Unit>()
        engine.pairResult = { release.await(); EnginePairResult.Paired(byteArrayOf(9)) }
        pc.streamingDelayMs = 300

        val job = this.async(Dispatchers.IO) { setup().run(pc.credential, "192.168.1.5") }
        delay(100)
        assertEquals(listOf("pair:192.168.1.5"), engine.calls) // started before the PC answered
        release.complete(Unit)

        assertTrue(job.await() is SetupResult.Done)
    }

    @Test
    fun a_wrong_credential_means_the_pc_forgot_this_tv() = runBlocking {
        engine.pairResult = { kotlinx.coroutines.awaitCancellation() }
        val result = setup().run("not-the-credential", "192.168.1.5")

        assertEquals(SetupResult.Failed(SetupFailure.Unauthorized), result)
        assertTrue(engine.pairCancelledEventually())
    }

    @Test
    fun errors_from_the_pc_map_to_reasons_and_the_tv_side_is_cancelled() = runBlocking {
        engine.pairResult = { kotlinx.coroutines.awaitCancellation() }
        for ((status, code, reason) in listOf(
            Triple(503, "streaming_unavailable", SetupFailure.NotReady),
            Triple(409, "pairing_busy", SetupFailure.Busy),
            Triple(504, "pairing_request_missing", SetupFailure.Failed),
            Triple(422, "pin_refused", SetupFailure.Failed),
        )) {
            pc.streamingRejection = status to code
            assertEquals(code, SetupResult.Failed(reason), setup().run(pc.credential, "192.168.1.5"))
        }
        assertTrue(engine.pairCancelledEventually())
    }

    @Test
    fun an_unreachable_pc_is_reported_as_unreachable() = runBlocking {
        pc.close()

        assertEquals(SetupResult.Failed(SetupFailure.Unreachable), setup().run(pc.credential, "192.168.1.5"))
    }

    @Test
    fun a_tv_side_that_fails_after_the_pc_accepted_is_a_failure() = runBlocking {
        engine.pairResult = { EnginePairResult.WrongPin }

        assertEquals(SetupResult.Failed(SetupFailure.Failed), setup().run(pc.credential, "192.168.1.5"))
    }

    @Test
    fun a_pairing_that_never_finishes_times_out() = runBlocking {
        engine.pairResult = { kotlinx.coroutines.awaitCancellation() }
        pc.streamingDelayMs = 3_000

        assertEquals(SetupResult.Failed(SetupFailure.TimedOut), setup(timeoutMs = 400).run(pc.credential, "192.168.1.5"))
        assertNotNull(pc.lastStreamingPin)
    }

    @Test
    fun random_pins_are_four_digits() {
        repeat(200) { assertTrue(Regex("^[0-9]{4}$").matches(StreamSetup.randomPin())) }
    }

    private suspend fun FakeEngine.pairCancelledEventually(): Boolean {
        repeat(50) { if (pairCancelled) return true; kotlinx.coroutines.delay(20) }
        return pairCancelled
    }
}
