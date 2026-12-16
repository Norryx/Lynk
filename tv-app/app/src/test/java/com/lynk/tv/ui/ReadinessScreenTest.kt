package com.lynk.tv.ui

import androidx.compose.ui.test.assertIsFocused
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import com.lynk.tv.readiness.DecoderResult
import com.lynk.tv.readiness.GamepadResult
import com.lynk.tv.readiness.NetworkResult
import com.lynk.tv.readiness.ReadinessUi
import com.lynk.tv.stream.LinkType
import com.lynk.tv.ui.readiness.ReadinessScreen
import com.lynk.tv.ui.readiness.ReadinessTags
import com.lynk.tv.ui.theme.LynkTheme
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w960dp-h540dp")
class ReadinessScreenTest {
    @get:Rule
    val rule = createComposeRule()

    @Test
    fun a_passed_check_focuses_continue() {
        val state = ReadinessUi(NetworkResult.Reached(3, LinkType.Ethernet), DecoderResult.Hevc, GamepadResult.None)
        rule.setContent { LynkTheme { ReadinessScreen("PC", state, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithText("3 ms").assertExists()
        rule.onNodeWithText("None connected").assertExists()
        rule.onNodeWithTag(ReadinessTags.Continue).assertIsFocused()
    }

    @Test
    fun a_silent_pc_focuses_check_again() {
        val state = ReadinessUi(NetworkResult.NoAnswer, DecoderResult.Hevc, GamepadResult.None)
        rule.setContent { LynkTheme { ReadinessScreen("PC", state, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithTag(ReadinessTags.Again).assertIsFocused()
    }
}
