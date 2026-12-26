package com.lynk.tv.wake

import kotlin.time.Duration.Companion.seconds
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.testTimeSource
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class WakeTest {
    @Test
    fun the_packet_is_six_ff_bytes_and_the_address_sixteen_times() {
        val packet = WakeOnLan.magicPacket("10:20:30:40:50:FF")!!
        val address = byteArrayOf(0x10, 0x20, 0x30, 0x40, 0x50, 0xFF.toByte())

        assertEquals(102, packet.size)
        assertArrayEquals(ByteArray(6) { 0xFF.toByte() }, packet.copyOfRange(0, 6))
        for (i in 0 until 16) assertArrayEquals(address, packet.copyOfRange(6 + i * 6, 12 + i * 6))
    }

    @Test
    fun something_that_is_not_an_address_makes_no_packet() {
        assertNull(WakeOnLan.magicPacket("10:20:30:40:50"))
        assertNull(WakeOnLan.magicPacket("10:20:30:40:50:GG"))
    }

    @Test
    fun waking_ends_when_the_pc_answers_and_repeats_the_packet_meanwhile() = runTest {
        var sends = 0
        var asks = 0
        val states = WakeFlow(send = { sends++; true }, answers = { ++asks == 12 }, time = testTimeSource).run().toList()

        assertEquals(WakeState.Awake, states.last())
        assertEquals(WakeState.Waking(22), states[states.size - 2])
        assertEquals(3, sends)
    }

    @Test
    fun waking_gives_up_after_the_limit() = runTest {
        val states = WakeFlow(send = { true }, answers = { false }, timeout = 6.seconds, time = testTimeSource).run().toList()

        assertEquals(WakeState.TimedOut, states.last())
        assertEquals(4, states.size)
    }

    @Test
    fun a_packet_that_cannot_be_sent_is_reported_at_once() = runTest {
        val states = WakeFlow(send = { false }, answers = { true }, time = testTimeSource).run().toList()

        assertEquals(listOf(WakeState.SendFailed), states)
    }
}
