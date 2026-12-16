package com.lynk.tv.stream

import com.limelight.LynkInputStats
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Test

class StreamRecorderTest {
    @Test
    fun controllerDelaysAreSummedUpAndStartOverAfterReading() {
        LynkInputStats.drain()
        LynkInputStats.record(2)
        LynkInputStats.record(10)

        assertArrayEquals(longArrayOf(2, 6, 10), LynkInputStats.drain())
        assertArrayEquals(longArrayOf(0, 0, 0), LynkInputStats.drain())
    }

    @Test
    fun aSampleIsOneReadableLineWithDecimalPoints() {
        assertEquals(
            "video_mbps=28.4 frames=60 lost=2 rtt_ms=3 jitter_ms=1 decode_ms=4.5 pc_ms=2.0",
            StreamRecorder.sampleText(28.44, 60, 2, 3, 1, 4.5, 2.0),
        )
    }
}
