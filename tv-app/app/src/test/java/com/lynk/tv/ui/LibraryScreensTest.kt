package com.lynk.tv.ui

import androidx.compose.ui.input.key.Key
import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsFocused
import androidx.compose.ui.test.assertIsSelected
import androidx.compose.ui.test.isFocused
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.test.assertTextEquals
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.test.assertCountEquals
import androidx.compose.ui.test.onAllNodesWithTag
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performKeyInput
import androidx.compose.ui.test.pressKey
import com.lynk.tv.LibraryUi
import com.lynk.tv.library.LaunchProblem
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.library.QuitState
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.ui.library.LaunchScreen
import com.lynk.tv.LibraryProblemKind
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
    @Test
    fun the_sleep_offer_never_starts_on_sleep() {
        var slept = 0
        rule.setContent {
            LynkTheme { LaunchScreen(LaunchUi.OfferSleep("Hades"), {}, {}, {}, onSleep = { slept++ }) }
        }
        rule.waitForIdle()

        rule.onNodeWithTag(LibraryTags.KeepAwake).assertIsFocused()
        rule.onNodeWithTag(LibraryTags.Sleep).assertExists()
        assertEquals(0, slept)
    }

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
        rule.onNodeWithText("Not found on the PC", useUnmergedTree = true).assertExists()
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

    @Test
    fun after_a_stream_the_safe_answer_has_focus_and_both_answers_work_with_the_remote() {
        var quit = 0
        var left = 0
        rule.setContent {
            LynkTheme { LaunchScreen(LaunchUi.Ended("Hades", QuitState.Asking), {}, {}, {}, onQuitGame = { quit++ }, onLeaveRunning = { left++ }) }
        }
        rule.waitForIdle()

        rule.onNodeWithText("Hades").assertExists()
        rule.onNodeWithTag(LibraryTags.LeaveRunning).assertIsFocused().performKeyInput { pressKey(Key.DirectionCenter) }
        assertEquals(1, left)

        rule.onNodeWithTag(LibraryTags.LeaveRunning).performKeyInput { pressKey(Key.DirectionRight) }
        rule.onNodeWithTag(LibraryTags.QuitGame).assertIsFocused().performKeyInput { pressKey(Key.DirectionCenter) }
        assertEquals(1, quit)
    }

    @Test
    fun a_failed_quit_says_so_and_offers_another_try() {
        var quit = 0
        rule.setContent {
            LynkTheme { LaunchScreen(LaunchUi.Ended("Hades", QuitState.Failed), {}, {}, {}, onQuitGame = { quit++ }) }
        }
        rule.waitForIdle()

        rule.onNodeWithText("The game could not be closed. Try again, or leave it running.").assertExists()
        rule.onNodeWithTag(LibraryTags.LeaveRunning).performKeyInput { pressKey(Key.DirectionRight) }
        rule.onNodeWithTag(LibraryTags.QuitGame).assertIsFocused().performKeyInput { pressKey(Key.DirectionCenter) }
        assertEquals(1, quit)
    }

    @Test
    fun while_the_game_closes_there_is_a_message_and_no_buttons() {
        rule.setContent { LynkTheme { LaunchScreen(LaunchUi.Ended("Hades", QuitState.Quitting), {}, {}, {}) } }

        rule.onNodeWithText("Closing the game on your PC.").assertExists()
        rule.onNodeWithTag(LibraryTags.QuitGame).assertDoesNotExist()
    }

    @Test
    fun another_running_game_offers_to_close_it_first() {
        var closed = 0
        rule.setContent {
            LynkTheme {
                LaunchScreen(LaunchUi.Problem("Hades", LaunchProblem.OtherGameRunning), {}, {}, {}, onQuitRunning = { closed++ })
            }
        }
        rule.waitForIdle()

        rule.onNodeWithText("Another game is still running on your PC.").assertExists()
        rule.onNodeWithTag(LibraryTags.QuitRunning).assertIsFocused().performKeyInput { pressKey(Key.DirectionCenter) }
        assertEquals(1, closed)
    }

    @Test
    fun an_updating_game_shows_its_progress_on_the_tile() {
        rule.setContent {
            LynkTheme {
                LibraryScreen(LibraryUi.Loaded(listOf(GameDto("r", "Rocket League", updating = true, updateProgress = 12))), {}, {}, {})
            }
        }
        rule.onNodeWithTag(LibraryTags.HeroStatus).assertTextEquals("Updating 12%")
        rule.onAllNodesWithText("Updating 12%", useUnmergedTree = true).assertCountEquals(2) // hero and tile
    }

    @Test
    fun a_game_that_needs_an_update_says_so_on_its_tile() {
        rule.setContent {
            LynkTheme { LibraryScreen(LibraryUi.Loaded(listOf(GameDto("r", "Rocket League", updatePending = true))), {}, {}, {}) }
        }
        rule.onNodeWithTag(LibraryTags.HeroStatus).assertTextEquals("Update needed")
        rule.onAllNodesWithText("Update needed", useUnmergedTree = true).assertCountEquals(2)
    }

    @Test
    fun the_update_screen_shows_the_percentage_and_only_offers_to_cancel() {
        var cancelled = 0
        rule.setContent {
            LynkTheme { LaunchScreen(LaunchUi.Updating("Rocket League", 42, paused = false, waitingToStart = false), { cancelled++ }, {}, {}) }
        }
        rule.waitForIdle()

        rule.onNodeWithText("Updating Rocket League").assertExists()
        rule.onNodeWithText("42%").assertExists()
        rule.onNodeWithTag(LibraryTags.UpdateProgress).assertExists()
        rule.onNodeWithTag(LibraryTags.Back).assertIsFocused().performKeyInput { pressKey(Key.DirectionCenter) }
        assertEquals(1, cancelled)
    }

    @Test
    fun the_update_screen_explains_waiting_and_paused_states() {
        rule.setContent {
            LynkTheme { LaunchScreen(LaunchUi.Updating("Rocket League", null, paused = true, waitingToStart = false), {}, {}, {}) }
        }
        rule.onNodeWithText("The update is paused. Resume it in Steam on your PC.").assertExists()
    }

    @Test
    fun a_tile_shows_the_preview_picture_when_the_pc_has_one() {
        val picture = android.graphics.Bitmap.createBitmap(8, 8, android.graphics.Bitmap.Config.ARGB_8888).asImageBitmap()
        rule.setContent {
            LynkTheme {
                LibraryScreen(
                    LibraryUi.Loaded(listOf(GameDto("a", "Hades", artworkUrl = "/api/v1/games/a/artwork"), GameDto("b", "Doom"))),
                    {}, {}, {}, artwork = { if (it.id == "a") picture else null },
                )
            }
        }
        rule.waitForIdle()

        rule.onAllNodesWithTag(LibraryTags.Artwork, useUnmergedTree = true).assertCountEquals(1) // Doom keeps its initials
        rule.onNodeWithText("DO").assertExists()
        rule.onNodeWithTag(LibraryTags.HeroArtwork).assertExists()
    }

    @Test
    fun the_hero_follows_the_tiles_and_play_starts_the_game_it_shows() {
        var launched: GameDto? = null
        rule.setContent { LynkTheme { LibraryScreen(LibraryUi.Loaded(games), { launched = it }, {}, {}) } }
        rule.waitForIdle()
        rule.onNodeWithTag(LibraryTags.HeroTitle).assertTextEquals("Doom Eternal")

        rule.onNodeWithTag(LibraryTags.TilePrefix + "a").performKeyInput { pressKey(Key.DirectionRight) }
        rule.onNodeWithTag(LibraryTags.HeroTitle).assertTextEquals("Hades")

        rule.onNodeWithTag(LibraryTags.TilePrefix + "b").performKeyInput { pressKey(Key.DirectionUp) }
        rule.onNodeWithTag(LibraryTags.Filter).assertIsFocused().performKeyInput { pressKey(Key.DirectionUp) }
        rule.onNodeWithTag(LibraryTags.Play).assertIsFocused()
        rule.onNodeWithTag(LibraryTags.HeroTitle).assertTextEquals("Hades")
        rule.onNodeWithTag(LibraryTags.Play).performKeyInput { pressKey(Key.DirectionCenter) }
        assertEquals(games[1], launched)

        rule.onNodeWithTag(LibraryTags.Play).performKeyInput { pressKey(Key.DirectionDown) }
        rule.onNodeWithTag(LibraryTags.Filter).assertIsFocused().performKeyInput { pressKey(Key.DirectionDown) }
        rule.onNodeWithTag(LibraryTags.TilePrefix + "b").assertIsFocused()
    }

    @Test
    fun the_picture_setting_next_to_play_opens_the_settings() {
        var opened = 0
        rule.setContent {
            LynkTheme { LibraryScreen(LibraryUi.Loaded(games), {}, {}, {}, pictureSetting = "1440p", onOpenQuality = { opened++ }) }
        }
        rule.waitForIdle()

        rule.onNodeWithTag(LibraryTags.TilePrefix + "a").performKeyInput { pressKey(Key.DirectionUp) }
        rule.onNodeWithTag(LibraryTags.Filter).performKeyInput { pressKey(Key.DirectionUp) }
        rule.onNodeWithTag(LibraryTags.Play).performKeyInput { pressKey(Key.DirectionRight) }
        rule.onNodeWithTag(LibraryTags.Picture).assertIsFocused().performKeyInput { pressKey(Key.DirectionCenter) }
        assertEquals(1, opened)
    }

    private fun showFiltered(list: List<GameDto>) {
        rule.setContent {
            var only by remember { mutableStateOf(false) }
            LynkTheme { LibraryScreen(LibraryUi.Loaded(list), {}, {}, {}, controllerOnly = only, onControllerOnly = { only = it }) }
        }
        rule.waitForIdle()
    }

    private fun press(key: Key) {
        rule.onNode(isFocused()).performKeyInput { pressKey(key) }
        rule.waitForIdle()
    }

    @Test
    fun the_controller_filter_keeps_full_and_partial_support_and_can_be_turned_off() {
        showFiltered(
            listOf(GameDto("a", "TrackMania"), GameDto("b", "Hades", controllerSupport = "full"), GameDto("c", "Rocket League", controllerSupport = "partial")),
        )

        press(Key.DirectionUp)
        press(Key.DirectionCenter)

        rule.onNodeWithTag(LibraryTags.Filter).assertIsFocused().assertIsSelected()
        rule.onNodeWithTag(LibraryTags.TilePrefix + "a").assertDoesNotExist()
        rule.onNodeWithTag(LibraryTags.TilePrefix + "c").assertExists()
        rule.onNodeWithTag(LibraryTags.HeroTitle).assertTextEquals("Hades")
        rule.onNodeWithTag(LibraryTags.HeroController).assertTextEquals("Full controller support")
        rule.onNodeWithText("Game library (2)").assertExists()
        press(Key.DirectionDown)
        rule.onNodeWithTag(LibraryTags.TilePrefix + "b").assertIsFocused()

        press(Key.DirectionUp)
        press(Key.DirectionCenter)
        rule.onNodeWithTag(LibraryTags.TilePrefix + "a").assertExists()
    }

    @Test
    fun a_filter_that_leaves_nothing_says_so_and_offers_to_show_all() {
        showFiltered(listOf(GameDto("a", "TrackMania")))

        press(Key.DirectionUp)
        press(Key.DirectionCenter)

        rule.onNodeWithText("No game here is known to support a controller.").assertExists()
        press(Key.DirectionUp)
        rule.onNodeWithTag(LibraryTags.ShowAll).assertIsFocused()
        press(Key.DirectionCenter)
        rule.onNodeWithTag(LibraryTags.TilePrefix + "a").assertExists()
        rule.onNode(isFocused()).assertExists()
    }

    private val bigPicture = GameDto("s", "Steam Big Picture", bigPicture = true, lastPlayedAt = "2026-12-27T09:00:00+00:00")
    private val desktop = GameDto("w", "Plocha Windows", desktop = true, lastPlayedAt = "2026-12-27T10:00:00+00:00")
    private val played = listOf(
        GameDto("a", "Doom Eternal"),
        GameDto("b", "Hades", lastPlayedAt = "2026-12-20T10:00:00.5+00:00"),
        GameDto("c", "Celeste", lastPlayedAt = "2026-12-26T10:00:00+00:00"),
    )

    @Test
    fun big_picture_and_the_desktop_are_buttons_and_not_games() {
        val launched = mutableListOf<GameDto>()
        rule.setContent { LynkTheme { LibraryScreen(LibraryUi.Loaded(listOf(bigPicture, desktop) + games), { launched += it }, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithText("Game library (3)").assertExists()
        rule.onNodeWithTag(LibraryTags.TilePrefix + "s").assertDoesNotExist()
        rule.onNodeWithTag(LibraryTags.TilePrefix + "w").assertDoesNotExist()
        rule.onNodeWithText("Recently played").assertDoesNotExist() // started, but not games
        rule.onNodeWithTag(LibraryTags.TilePrefix + "a").assertIsFocused()

        repeat(3) { press(Key.DirectionUp) }
        rule.onNodeWithTag(LibraryTags.BigPicture).assertIsFocused().assertIsDisplayed()
        press(Key.DirectionCenter)
        press(Key.DirectionRight)
        rule.onNodeWithTag(LibraryTags.Desktop).assertIsFocused()
        press(Key.DirectionCenter)
        assertEquals(listOf(bigPicture, desktop), launched)

        press(Key.DirectionDown)
        rule.onNodeWithTag(LibraryTags.Play).assertIsFocused()
    }

    @Test
    fun without_games_the_quick_start_still_works() {
        var launched: GameDto? = null
        rule.setContent { LynkTheme { LibraryScreen(LibraryUi.Loaded(listOf(desktop)), { launched = it }, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithText("No games yet").assertExists()
        rule.onNodeWithTag(LibraryTags.BigPicture).assertDoesNotExist()
        rule.onNodeWithTag(LibraryTags.CheckAgain).assertIsFocused()
        press(Key.DirectionUp)
        rule.onNodeWithTag(LibraryTags.Desktop).assertIsFocused()
        press(Key.DirectionCenter)
        assertEquals(desktop, launched)
    }

    @Test
    fun recently_played_games_have_their_own_row_with_the_last_one_first() {
        assertEquals(listOf("c", "b"), com.lynk.tv.ui.library.recentlyPlayed(played).map { it.id })
        rule.setContent { LynkTheme { LibraryScreen(LibraryUi.Loaded(played + desktop), {}, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithTag(LibraryTags.RecentPrefix + "c").assertIsFocused().assertIsDisplayed()
        rule.onNodeWithText("Recently played").assertIsDisplayed()
        rule.onNodeWithTag(LibraryTags.HeroTitle).assertIsDisplayed().assertTextEquals("Celeste")
        rule.onNodeWithTag(LibraryTags.Play).assertIsDisplayed()
        press(Key.DirectionRight)
        rule.onNodeWithTag(LibraryTags.RecentPrefix + "b").assertIsFocused()
        rule.onNodeWithTag(LibraryTags.HeroTitle).assertTextEquals("Hades")
        rule.onNodeWithText("Game library (3)").assertExists()
    }

    @Test
    fun the_remote_walks_through_every_section_and_back_to_the_same_tiles() {
        rule.setContent { LynkTheme { LibraryScreen(LibraryUi.Loaded(played + desktop), {}, {}, {}) } }
        rule.waitForIdle()
        press(Key.DirectionRight)

        press(Key.DirectionDown)
        rule.onNodeWithTag(LibraryTags.Filter).assertIsFocused()
        press(Key.DirectionDown)
        rule.onNodeWithTag(LibraryTags.TilePrefix + "a").assertIsFocused().assertIsDisplayed()
        rule.onNodeWithTag(LibraryTags.HeroTitle).assertTextEquals("Doom Eternal")

        press(Key.DirectionUp)
        press(Key.DirectionUp)
        rule.onNodeWithTag(LibraryTags.RecentPrefix + "b").assertIsFocused().assertIsDisplayed()
        rule.onNodeWithText("Recently played").assertIsDisplayed()
        press(Key.DirectionUp)
        rule.onNodeWithTag(LibraryTags.Play).assertIsFocused()
        rule.onNodeWithTag(LibraryTags.HeroTitle).assertTextEquals("Hades")
        press(Key.DirectionUp)
        rule.onNodeWithTag(LibraryTags.Desktop).assertIsFocused()
        press(Key.DirectionDown)
        press(Key.DirectionDown)
        rule.onNodeWithTag(LibraryTags.RecentPrefix + "b").assertIsFocused()
    }

    @Test
    fun an_empty_filter_can_be_left_even_with_recent_games() {
        showFiltered(played)
        press(Key.DirectionDown)
        press(Key.DirectionCenter)

        press(Key.DirectionUp)
        rule.onNodeWithTag(LibraryTags.ShowAll).assertIsFocused()
        press(Key.DirectionCenter)
        rule.onNodeWithTag(LibraryTags.Filter).assertIsFocused()
        rule.onNodeWithTag(LibraryTags.TilePrefix + "a").assertExists()
    }

    @Test
    fun controller_support_is_read_from_the_pc_and_is_optional() {
        val json = kotlinx.serialization.json.Json { ignoreUnknownKeys = true }
        assertEquals("partial", json.decodeFromString<GameDto>("""{"id":"a","title":"A","controllerSupport":"partial"}""").controllerSupport)
        assertEquals(null, json.decodeFromString<GameDto>("""{"id":"a","title":"A"}""").controllerSupport)
    }
}
