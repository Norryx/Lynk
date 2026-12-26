package com.lynk.tv.ui

import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import com.lynk.tv.ui.controller.ControllerPanel
import com.lynk.tv.ui.controller.ControllerTags
import com.lynk.tv.ui.theme.LynkTheme
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@OptIn(ExperimentalTestApi::class)
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "w960dp-h540dp-xhdpi")
class ControllerPanelTest {
    @get:Rule
    val rule = createComposeRule()

    @Test
    fun without_a_controller_the_panel_says_what_to_do() {
        rule.setContent { LynkTheme { ControllerPanel(onClose = {}, pads = { emptyList() }) } }
        rule.waitForIdle()
        rule.onNodeWithTag(ControllerTags.NoPad).assertIsDisplayed()
    }

    @Test
    fun a_connected_controller_is_listed_by_name() {
        rule.setContent { LynkTheme { ControllerPanel(onClose = {}, pads = { listOf("Xbox Wireless Controller") }) } }
        rule.waitForIdle()
        rule.onNodeWithText("Xbox Wireless Controller").assertIsDisplayed()
        rule.onNodeWithTag(ControllerTags.NoPad).assertDoesNotExist()
    }
}
