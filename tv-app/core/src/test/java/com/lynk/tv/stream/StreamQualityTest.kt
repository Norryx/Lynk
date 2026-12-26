package com.lynk.tv.stream

import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Test

class StreamQualityTest {
    @Test
    fun aMeasurementPicksTheLargestPresetWithHeadroom() {
        assertEquals(30, StreamQuality.recommend(LinkType.Ethernet, 88))
        assertEquals(60, StreamQuality.recommend(LinkType.Ethernet, 400))
        assertEquals(10, StreamQuality.recommend(LinkType.Ethernet, 8))
        assertEquals(20, StreamQuality.recommend(LinkType.Wifi24, 200))
    }

    @Test
    fun slowFirstRunsDoNotDecideTheResult() = runBlocking {
        val speeds = ArrayDeque(listOf(25.0, 34.0, 70.0, 86.0, 84.0, 88.0, 1.0))
        assertEquals(88.0, StreamQuality.bestSpeed { speeds.removeFirst() }!!, 0.0)
        assertEquals(1, speeds.size)
        assertEquals(null, StreamQuality.bestSpeed { null })
    }

    @Test
    fun theDefaultVideoIsFullHdHevcAndEachChoiceHasItsMoonlightValue() {
        assertEquals(VideoCodec.Hevc, QualitySettings().codec)
        assertEquals(VideoResolution.FullHd, QualitySettings().resolution)
        assertEquals(VideoFps.Fps60, QualitySettings().fps)
        assertEquals(listOf(30, 60, 90, 100, 120), VideoFps.entries.map { it.value })
        assertEquals(listOf(30, 60), VideoFps.available(60).map { it.value })
        assertEquals(listOf(30, 60, 90, 100), VideoFps.available(100).map { it.value })
        assertEquals(VideoFps.entries, VideoFps.available(null))
        assertEquals(listOf(VideoFps.Fps30), VideoFps.available(24))
        assertEquals(VideoFps.Fps60, VideoFps.Fps120.within(60))
        assertEquals(VideoFps.Fps90, VideoFps.Fps90.within(null))
        assertEquals(listOf("neverh265", "forceh265", "forceav1"), VideoCodec.entries.map { it.moonlightValue })
        assertEquals(listOf("1920x1080", "2560x1440", "3840x2160"), VideoResolution.entries.map { it.moonlightValue })
    }

    @Test
    fun theDevicesOwnSizeIsAskedForLyingOnItsSideAndEven() {
        assertEquals("2400x1080", ScreenSize.of(1080, 2400).toString())
        assertEquals("2208x1840", ScreenSize.of(1841, 2209).toString())
        assertEquals("1920x1080", QualitySettings(useDeviceSize = true).size)
        assertEquals("2400x1080", QualitySettings(useDeviceSize = true, deviceSize = ScreenSize(2400, 1080)).size)
    }

    @Test
    fun withoutAMeasurementTheLinkDecides() {
        assertEquals(30, StreamQuality.recommend(LinkType.Ethernet, null))
        assertEquals(10, StreamQuality.recommend(LinkType.Wifi24, null))
    }

    @Test
    fun aChoiceWinsAndAMeasurementFromAnotherLinkIsIgnored() {
        assertEquals(50, StreamQuality.bitrateMbps(QualitySettings(chosenMbps = 50), LinkType.Wifi24))
        val cable = QualitySettings(measuredMbps = 400, measuredOn = LinkType.Ethernet)
        assertEquals(60, StreamQuality.bitrateMbps(cable, LinkType.Ethernet))
        assertEquals(10, StreamQuality.bitrateMbps(cable, LinkType.Wifi24))
    }

    @Test
    fun aSizeThePcScreenLacksBecomesTheLargestItHas() {
        assertEquals(VideoResolution.QuadHd, VideoResolution.Uhd.within(1440))
        assertEquals(VideoResolution.Uhd, VideoResolution.Uhd.within(null))
        assertEquals(VideoResolution.FullHd, VideoResolution.QuadHd.within(1080))
        assertEquals(VideoResolution.FullHd, VideoResolution.FullHd.within(2160))
    }
}
