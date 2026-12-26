package com.lynk.tv.readiness

import com.lynk.tv.stream.LinkType
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ReadinessFlowTest {
    private val hevc = DecoderCandidate("video/hevc", hardware = true, fullHd60 = true)
    private val avc = DecoderCandidate("video/avc", hardware = true, fullHd60 = true)

    @Test
    fun only_hardware_decoders_that_reach_1080p60_count() {
        assertEquals(DecoderResult.Hevc, pickDecoder(listOf(avc, hevc)))
        assertEquals(DecoderResult.H264, pickDecoder(listOf(avc, hevc.copy(hardware = false))))
        assertEquals(DecoderResult.None, pickDecoder(listOf(avc.copy(fullHd60 = false))))
    }

    @Test
    fun results_arrive_one_by_one() = runBlocking {
        val states = ReadinessFlow({ 3L }, { LinkType.Ethernet }, { listOf(hevc) }, { "Pad" }).run().toList()

        assertFalse(states.first().finished)
        assertEquals(
            ReadinessUi(NetworkResult.Reached(3, LinkType.Ethernet), DecoderResult.Hevc, GamepadResult.Connected("Pad")),
            states.last(),
        )
        assertEquals(4, states.size)
    }

    @Test
    fun a_silent_pc_times_out_and_the_other_checks_still_run() = runBlocking {
        val last = ReadinessFlow({ awaitCancellation() }, { LinkType.Unknown }, { error("no codec list") }, { null }, timeoutMs = 50)
            .run().toList().last()

        assertTrue(last.finished)
        assertEquals(NetworkResult.NoAnswer, last.network)
        assertEquals(DecoderResult.None, last.decoder)
        assertEquals(GamepadResult.None, last.gamepad)
    }
}
