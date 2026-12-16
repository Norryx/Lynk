package com.lynk.tv.stream

import com.limelight.LynkInputStats
import com.limelight.LynkStreamStats
import com.lynk.tv.logging.FileLogSink
import java.time.Instant
import java.util.Locale
import java.util.concurrent.Executors

/** Writes the stream's statistics to their own small rotating log, only while the user has turned that on. */
class StreamRecorder(private val sink: FileLogSink, private val now: () -> Instant = Instant::now) : LynkStreamStats.Listener {
    // Disk writes must not hold up the thread that decodes video.
    private val writer = Executors.newSingleThreadExecutor { Thread(it, "lynk-stream-log").apply { isDaemon = true } }

    fun start(enabled: Boolean, bitrateMbps: Int, link: LinkType, video: QualitySettings) {
        LynkStreamStats.listener = if (enabled) this else null
        LynkInputStats.drain() // Events from before this stream do not belong in it.
        if (enabled) write("start requested_mbps=$bitrateMbps link=$link codec=${video.codec} resolution=${video.resolution} fps=${video.fps.value}")
    }

    override fun onSample(
        videoMbps: Double, framesReceived: Int, framesLost: Int, rttMs: Int, rttVarianceMs: Int, decodeMs: Double, hostMs: Double,
    ) {
        val (events, average, longest) = LynkInputStats.drain().toList()
        val video = sampleText(videoMbps, framesReceived, framesLost, rttMs, rttVarianceMs, decodeMs, hostMs)
        write("$video ${padText(events, average, longest)}")
    }

    override fun onControllerChange(change: String) = write("controller=$change")

    override fun onConnectionStatus(weak: Boolean) = write(if (weak) "connection=weak" else "connection=ok")

    private fun write(text: String) {
        val line = "${now()} $text"
        writer.execute { sink.write(line) }
    }

    companion object {
        fun padText(events: Long, averageMs: Long, longestMs: Long): String =
            "pad_events=$events pad_delay_ms=$averageMs pad_delay_max_ms=$longestMs"

        fun sampleText(
            videoMbps: Double, framesReceived: Int, framesLost: Int, rttMs: Int, rttVarianceMs: Int, decodeMs: Double, hostMs: Double,
        ): String = String.format(
            Locale.ROOT, "video_mbps=%.1f frames=%d lost=%d rtt_ms=%d jitter_ms=%d decode_ms=%.1f pc_ms=%.1f",
            videoMbps, framesReceived, framesLost, rttMs, rttVarianceMs, decodeMs, hostMs,
        )
    }
}
