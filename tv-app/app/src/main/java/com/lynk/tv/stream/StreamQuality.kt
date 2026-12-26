package com.lynk.tv.stream

/** How the TV reaches the home network. */
enum class LinkType { Ethernet, Wifi5, Wifi24, Unknown }

/** Video format asked from the PC. [moonlightValue] is what the Moonlight module reads. */
enum class VideoCodec(val moonlightValue: String) { H264("neverh265"), Hevc("forceh265"), Av1("forceav1") }

enum class VideoResolution(val moonlightValue: String, val height: Int) {
    FullHd("1920x1080", 1080), QuadHd("2560x1440", 1440), Uhd("3840x2160", 2160);

    companion object {
        /** The sizes the PC screen can switch to; all of them while the PC has not said. */
        fun available(maxHeight: Int?): List<VideoResolution> =
            entries.filter { maxHeight == null || it.height <= maxHeight }.ifEmpty { listOf(FullHd) }
    }

    /** This size, or the largest one the PC screen has when it lacks this one. The stored choice stays. */
    fun within(maxHeight: Int?): VideoResolution = if (this in available(maxHeight)) this else available(maxHeight).last()
}

enum class VideoFps(val value: Int) {
    Fps30(30), Fps60(60), Fps90(90), Fps100(100), Fps120(120);

    companion object {
        /** The rates the TV's screen can show; all of them while its refresh rate is unknown. */
        fun available(refreshHz: Int?): List<VideoFps> =
            entries.filter { refreshHz == null || it.value <= refreshHz }.ifEmpty { listOf(Fps30) }
    }

    /** This rate, or the highest one the TV's screen shows when it cannot show this one. The stored choice stays. */
    fun within(refreshHz: Int?): VideoFps = if (this in available(refreshHz)) this else available(refreshHz).last()
}

/**
 * The stored choice. [chosenMbps] null means automatic. The measurement belongs to the link it was taken on and
 * is ignored once the TV is connected differently.
 */
data class QualitySettings(
    val chosenMbps: Int? = null,
    val measuredMbps: Int? = null,
    val measuredOn: LinkType? = null,
    val codec: VideoCodec = VideoCodec.Hevc,
    val resolution: VideoResolution = VideoResolution.FullHd,
    val fps: VideoFps = VideoFps.Fps60,
)

object StreamQuality {
    val PRESETS = listOf(10, 20, 30, 40, 50, 60)

    private const val MAX_RUNS = 6

    /**
     * Repeats [measure] until it stops getting clearly faster and returns the best result, or null if it never
     * worked. Right after an install the app is slow to receive data and the first runs read far too low
     * (seen on a TV with a 100 Mbit cable: 34, later 84 to 90).
     */
    suspend fun bestSpeed(measure: suspend () -> Double?): Double? {
        var best: Double? = null
        var settled = 0
        for (run in 1..MAX_RUNS) {
            val speed = measure() ?: break
            val previous = best
            settled = if (previous != null && speed < previous * 1.1) settled + 1 else 0
            best = maxOf(speed, previous ?: speed)
            if (settled == 2) break
        }
        return best
    }

    /**
     * The video bitrate to suggest. A download test shows what the link carries at best; a live stream arrives in
     * bursts and needs headroom, so only 40 percent of it is used. 2.4 GHz Wi-Fi is capped because it is shared and
     * unsteady even when a short test looks fast.
     */
    fun recommend(link: LinkType, measuredMbps: Int?): Int {
        if (measuredMbps == null) {
            return when (link) {
                LinkType.Ethernet, LinkType.Wifi5 -> 30
                LinkType.Wifi24 -> 10
                LinkType.Unknown -> 20
            }
        }
        val cap = if (link == LinkType.Wifi24) 20 else PRESETS.last()
        return PRESETS.lastOrNull { it <= measuredMbps * 0.4 && it <= cap } ?: PRESETS.first()
    }

    fun bitrateMbps(settings: QualitySettings, link: LinkType): Int =
        settings.chosenMbps ?: recommend(link, settings.measuredMbps.takeIf { settings.measuredOn == link })
}
