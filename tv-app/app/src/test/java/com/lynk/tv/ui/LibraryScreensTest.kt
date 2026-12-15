package com.lynk.tv.ui

import androidx.compose.ui.input.key.Key
import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.assertIsFocused
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performKeyInput
import androidx.compose.ui.test.pressKey
import com.lynk.tv.LibraryUi
import com.lynk.tv.library.LaunchProblem
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.ui.library.LaunchScreen
import com.lynk.tv.ui.library.LibraryProblemKind
import com.lynk.tv.ui.library.LibraryScreen
import com.lynk.tv.ui.library.LibraryTags
import com.lynk.tv.ui.library.initials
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
class LibraryScreensTest {
    @get:Rule
    val rule = createComposeRule()

    private val games = listOf(GameDto("a", "Doom Eternal"), GameDto("b", "Hades"), GameDto("c", "Gone Game", launchable = false))

    @Test
    fun loading_shows_progress_text() {
        rule.setContent { LynkTheme { LibraryScreen(LibraryUi.Loading, {}, {}, {}) } }
        rule.onNodeWithText("Loading your games").assertExists()
    }

    @Test
    fun empty_library_tells_the_user_what_to_do_and_focuses_an_action() {
        rule.setContent { LynkTheme { LibraryScreen(LibraryUi.Loaded(emptyList()), {}, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithText("No games yet").assertExists()
        rule.onNodeWithText("Add a game in Lynk on your PC, then check again here.").assertExists()
        rule.onNodeWithTag(LibraryTags.CheckAgain).assertIsFocused()
    }

    @Test
    fun games_are_listed_the_first_is_focused_and_select_launches_it() {
        var launched: GameDto? = null
        rule.setContent { LynkTheme { LibraryScreen(LibraryUi.Loaded(games), { launched = it }, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithTag(LibraryTags.TilePrefix + "a").assertIsFocused().performKeyInput { pressKey(Key.DirectionCenter) }

        assertEquals(games[0], launched)
        rule.onNodeWithText("Hades").assertExists()
        rule.onNodeWithText("Not found on the PC").assertExists()
    }

    @Test
    fun d_pad_right_moves_focus_to_the_next_tile() {
        rule.setContent { LynkTheme { LibraryScreen(LibraryUi.Loaded(games), {}, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithTag(LibraryTags.TilePrefix + "a").performKeyInput { pressKey(Key.DirectionRight) }

        rule.onNodeWithTag(LibraryTags.TilePrefix + "b").assertIsFocused()
    }

    @Test
    fun load_problems_offer_retry_with_focus() {
        rule.setContent { LynkTheme { LibraryScreen(LibraryUi.Problem(LibraryProblemKind.Unreachable), {}, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithText("Your PC could not be reached. Check that it is on and on the same network.").assertExists()
        rule.onNodeWithTag(LibraryTags.Retry).assertIsFocused()
    }

    @Test
    fun starting_shows_progress_and_a_focused_cancel() {
        rule.setContent { LynkTheme { LaunchScreen(LaunchUi.Starting("Hades"), {}, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithText("Starting Hades on your PC").assertExists()
        rule.onNodeWithTag(LibraryTags.Back).assertIsFocused()
    }

    @Test
    fun running_confirms_and_returns_to_the_library() {
        var back = 0
        rule.setContent { LynkTheme { LaunchScreen(LaunchUi.Running("Hades"), {}, {}, { back++ }) } }
        rule.waitForIdle()

        rule.onNodeWithText("Hades was started on your PC.").assertExists()
        rule.onNodeWithTag(LibraryTags.Back).assertIsFocused().performKeyInput { pressKey(Key.DirectionCenter) }
        assertEquals(1, back)
    }

    private fun assertProblem(problem: LaunchProblem, message: String, retry: Boolean = true) {
        rule.setContent { LynkTheme { LaunchScreen(LaunchUi.Problem("Hades", problem), {}, {}, {}) } }
        rule.onNodeWithText(message).assertExists()
        rule.onNodeWithText("Back to games").assertExists()
        if (retry) rule.onNodeWithText("Try again").assertExists()
    }

    @Test fun busy_message() = assertProblem(LaunchProblem.Busy, "The PC is already starting a game. Wait a moment and try again.")
    @Test fun failed_message() = assertProblem(LaunchProblem.LaunchFailed, "The PC could not start Hades.")
    @Test fun timeout_message() = assertProblem(LaunchProblem.TimedOut, "Hades did not start in time.")
    @Test fun removed_game_cannot_be_retried() =
        assertProblem(LaunchProblem.GameRemoved, "This game was removed on the PC.", retry = false)

    @Test
    fun initials_handle_one_word_many_words_and_blank() {
        assertEquals("DE", initials("Doom Eternal"))
        assertEquals("HA", initials("hades"))
        assertEquals("?", initials("   "))
    }
}
