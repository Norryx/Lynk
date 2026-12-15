package com.lynk.tv.ui

import androidx.compose.ui.input.key.Key
import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.assertIsFocused
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performKeyInput
import androidx.compose.ui.test.pressKey
import androidx.compose.ui.test.onRoot
import androidx.compose.ui.test.assertIsNotFocused
import com.lynk.tv.ExportState
import com.lynk.tv.host.HostSnapshot
import com.lynk.tv.ui.home.HomeScreen
import com.lynk.tv.ui.home.HomeTags
import com.lynk.tv.ui.theme.LynkTheme
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@OptIn(ExperimentalTestApi::class)
@RunWith(RobolectricTestRunner::class)
// 1080p TV: 960 x 540 dp at xhdpi.
@Config(sdk = [35], qualifiers = "w960dp-h540dp-xhdpi")
class HomeScreenFocusTest {
    @get:Rule
    val rule = createComposeRule()

    private var exportClicks = 0

    private fun show(export: ExportState = ExportState.Idle) {
        exportClicks = 0
        // A TV is never in touch mode; key events must drive focus as they do with a remote.
        androidx.test.platform.app.InstrumentationRegistry.getInstrumentation().setInTouchMode(false)
        rule.setContent {
            LynkTheme {
                HomeScreen(HostSnapshot.Initial, null, null, export, "0.1.0 (test)", onOpenGames = {}, onOpenPc = {}, onExportDiagnostics = { exportClicks++ })
            }
        }
    }

    private fun press(key: Key) {
        rule.onNode(androidx.compose.ui.test.isFocused()).performKeyInput { pressKey(key) }
        rule.waitForIdle()
    }

    @Test
    fun first_card_has_focus_on_launch() {
        show()
        rule.waitForIdle()
        rule.onNodeWithTag(HomeTags.GamesCard).assertIsFocused()
    }

    @Test
    fun dpad_right_and_left_move_focus_between_cards() {
        show()
        rule.waitForIdle()

        press(Key.DirectionRight)
        rule.onNodeWithTag(HomeTags.PcCard).assertIsFocused()
        rule.onNodeWithTag(HomeTags.GamesCard).assertIsNotFocused()

        press(Key.DirectionRight)
        rule.onNodeWithTag(HomeTags.HelpCard).assertIsFocused()

        press(Key.DirectionLeft)
        rule.onNodeWithTag(HomeTags.PcCard).assertIsFocused()
    }

    @Test
    fun dpad_center_activates_the_focused_card() {
        show()
        rule.waitForIdle()
        press(Key.DirectionRight)
        press(Key.DirectionRight)

        press(Key.DirectionCenter)

        assertEquals(1, exportClicks)
    }

    @Test
    fun enter_key_also_activates_so_a_gamepad_a_button_works() {
        show()
        rule.waitForIdle()
        press(Key.DirectionRight)
        press(Key.DirectionRight)

        press(Key.Enter)

        assertEquals(1, exportClicks)
    }

    @Test
    fun empty_games_state_and_offline_status_are_shown_as_text() {
        show()
        rule.onNodeWithText("No games yet. Connect your PC to see your library here.").assertExists()
        rule.onNodeWithText("PC offline").assertExists()
    }

    @Test
    fun failed_export_offers_a_retry() {
        show(ExportState.Failed)
        rule.onNodeWithText("Try again").assertExists()
        rule.onNodeWithText("Could not create the report. Try again.").assertExists()
    }
}
