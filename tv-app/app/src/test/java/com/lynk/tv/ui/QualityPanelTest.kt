package com.lynk.tv.ui

import androidx.compose.ui.input.key.Key
import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.assertIsFocused
import androidx.compose.ui.test.assertIsSelected
import androidx.compose.ui.test.isFocused
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.performKeyInput
import androidx.compose.ui.test.pressKey
import com.lynk.tv.QualityUi
import com.lynk.tv.stream.StreamQuality
import com.lynk.tv.stream.VideoCodec
import com.lynk.tv.stream.VideoFps
import com.lynk.tv.stream.VideoResolution
import com.lynk.tv.ui.quality.QualityPanel
import com.lynk.tv.ui.quality.QualityTags
import com.lynk.tv.ui.theme.LynkTheme
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@OptIn(ExperimentalTestApi::class)
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w960dp-h540dp-xhdpi")
class QualityPanelTest {
    @get:Rule
    val rule = createComposeRule()

    private fun show(state: QualityUi = QualityUi(), onClose: () -> Unit = {}) {
        rule.setContent { LynkTheme { QualityPanel(state, {}, {}, {}, {}, {}, {}, onClose) } }
        rule.waitForIdle()
    }

    private fun press(key: Key) {
        rule.onNode(isFocused()).performKeyInput { pressKey(key) }
        rule.waitForIdle()
    }

    @Test
    fun opens_with_focus_and_marks_the_current_choices() {
        show()

        rule.onNodeWithTag(QualityTags.resolution(VideoResolution.FullHd)).assertIsFocused()
        rule.onNodeWithTag(QualityTags.Auto).assertIsSelected()
        press(Key.DirectionLeft)
        rule.onNodeWithTag(QualityTags.resolution(VideoResolution.FullHd)).assertIsFocused()
    }

    @Test
    fun focus_starts_on_the_chosen_resolution() {
        show(QualityUi(resolution = VideoResolution.QuadHd))

        rule.onNodeWithTag(QualityTags.resolution(VideoResolution.QuadHd)).assertIsFocused()
    }

    private fun focused(tag: String) = runCatching { rule.onNodeWithTag(tag).assertIsFocused() }.isSuccess

    /** Down the panel one control at a time, then to the right along each row. */
    private fun reach(wanted: List<String>): Set<String> {
        val reached = mutableSetOf<String>()
        fun note() = wanted.forEach { if (focused(it)) reached += it }
        repeat(20) {
            repeat(3) { press(Key.DirectionLeft) }
            note()
            repeat(2) { press(Key.DirectionRight); note() }
            press(Key.DirectionDown)
        }
        return reached
    }

    @Test
    fun the_d_pad_reaches_every_control_and_done_closes() {
        var closed = 0
        show(onClose = { closed++ })
        val wanted = VideoResolution.entries.map(QualityTags::resolution) +
            listOf(QualityTags.FpsMenu, QualityTags.Auto, QualityTags.BitrateMenu, QualityTags.CodecMenu, QualityTags.Check, QualityTags.Record, QualityTags.Stats, QualityTags.Done)

        assertEquals(emptyList<String>(), wanted - reach(wanted))
        rule.onNodeWithTag(QualityTags.Done).assertIsFocused()
        press(Key.DirectionCenter)
        assertEquals(1, closed)
    }

    private fun walkTo(tag: String) {
        repeat(20) { if (!focused(tag)) press(Key.DirectionDown) }
        rule.onNodeWithTag(tag).assertIsFocused()
    }

    @Test
    fun a_list_unfolds_on_the_current_value_and_picking_returns_to_its_button() {
        var picked: Int? = null
        rule.setContent {
            LynkTheme { QualityPanel(QualityUi(chosenMbps = 40), { picked = it }, {}, {}, {}, {}, {}, {}) }
        }
        rule.waitForIdle()
        rule.onNodeWithTag(QualityTags.bitrate(10)).assertDoesNotExist()

        walkTo(QualityTags.BitrateMenu)
        press(Key.DirectionCenter)
        rule.onNodeWithTag(QualityTags.bitrate(40)).assertIsFocused().assertIsSelected()
        StreamQuality.PRESETS.forEach { rule.onNodeWithTag(QualityTags.bitrate(it)).assertExists() }

        press(Key.DirectionDown)
        press(Key.DirectionCenter)
        assertEquals(50, picked)
        rule.onNodeWithTag(QualityTags.BitrateMenu).assertIsFocused()
        rule.onNodeWithTag(QualityTags.bitrate(10)).assertDoesNotExist()
    }

    @Test
    fun the_frame_rate_list_offers_only_what_the_screen_shows() {
        var picked: VideoFps? = null
        rule.setContent { LynkTheme { QualityPanel(QualityUi(fps = VideoFps.Fps120, screenHz = 100), {}, {}, {}, { picked = it }, {}, {}, {}) } }
        rule.waitForIdle()

        walkTo(QualityTags.FpsMenu)
        press(Key.DirectionCenter)
        VideoFps.entries.filter { it.value <= 100 }.forEach { rule.onNodeWithTag(QualityTags.fps(it)).assertExists() }
        rule.onNodeWithTag(QualityTags.fps(VideoFps.Fps120)).assertDoesNotExist()
        press(Key.DirectionUp)
        press(Key.DirectionCenter)

        assertEquals(VideoFps.Fps90, picked)
        rule.onNodeWithTag(QualityTags.FpsMenu).assertIsFocused()
    }

    @Test
    fun the_codec_list_offers_all_three() {
        var picked: VideoCodec? = null
        rule.setContent { LynkTheme { QualityPanel(QualityUi(), {}, { picked = it }, {}, {}, {}, {}, {}) } }
        rule.waitForIdle()

        walkTo(QualityTags.CodecMenu)
        press(Key.DirectionCenter)
        VideoCodec.entries.forEach { rule.onNodeWithTag(QualityTags.codec(it)).assertExists() }
        press(Key.DirectionDown)
        press(Key.DirectionCenter)

        assertEquals(VideoCodec.Av1, picked)
        rule.onNodeWithTag(QualityTags.CodecMenu).assertIsFocused()
    }

    @Test
    fun aSizeThePcScreenLacksIsNotOfferedAndTheNextOneIsUsed() {
        val state = QualityUi(resolution = VideoResolution.Uhd, maxHeight = 1440)
        rule.setContent { LynkTheme { QualityPanel(state, {}, {}, {}, {}, {}, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithTag(QualityTags.resolution(VideoResolution.Uhd)).assertDoesNotExist()
        rule.onNodeWithTag(QualityTags.resolution(VideoResolution.QuadHd)).assertIsFocused().assertIsSelected()
    }
}
