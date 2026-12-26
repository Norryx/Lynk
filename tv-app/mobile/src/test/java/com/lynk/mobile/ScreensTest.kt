package com.lynk.mobile

import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.assertIsNotSelected
import androidx.compose.ui.test.assertIsSelected
import androidx.compose.ui.test.hasClickAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import com.lynk.mobile.ui.LaunchScreen
import com.lynk.mobile.ui.LibraryScreen
import com.lynk.mobile.ui.LynkTheme
import com.lynk.mobile.ui.PairingScreen
import com.lynk.mobile.ui.QualityContent
import com.lynk.tv.LibraryUi
import com.lynk.tv.QualityUi
import com.lynk.tv.library.LaunchProblem
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.library.QuitState
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.pairing.PairingState
import com.lynk.tv.stream.ScreenSize
import java.io.File
import javax.xml.parsers.DocumentBuilderFactory
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.w3c.dom.Element

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34], application = android.app.Application::class)
class ScreensTest {
    @get:Rule
    val compose = createComposeRule()

    private val calls = mutableListOf<String>()

    private fun launch(state: LaunchUi) = compose.setContent {
        LynkTheme {
            LaunchScreen(
                state, canWake = true, onRetry = { calls += "retry" }, onToLibrary = { calls += "library" }, onQuitGame = { calls += "quit" },
                onLeaveRunning = { calls += "leave" }, onQuitRunning = { calls += "quitRunning" }, onSleep = { calls += "sleep" },
            )
        }
    }

    @Test
    fun an_interrupted_game_can_be_continued_closed_or_left_running() {
        launch(LaunchUi.Ended("Doom", QuitState.Asking))
        listOf("Continue playing", "Quit game", "Leave game running").forEach { compose.onNodeWithText(it).performClick() }
        assertEquals(listOf("retry", "quit", "leave"), calls)
    }

    @Test
    fun a_stream_on_another_device_is_explained_and_can_be_tried_again() {
        launch(LaunchUi.Problem("Doom", LaunchProblem.StreamingElsewhere))
        compose.onNodeWithText("another device", substring = true).assertExists()
        compose.onNodeWithText("Try again").performClick()
        assertEquals(listOf("retry"), calls)
    }

    @Test
    fun a_tap_plays_a_game_and_a_missing_one_cannot_be_tapped() {
        val games = listOf(GameDto("1", "Doom"), GameDto("2", "Gone", launchable = false))
        compose.setContent {
            LynkTheme { LibraryScreen(LibraryUi.Loaded(games), false, { null }, { calls += it.id }, {}, {}, {}, {}) }
        }
        compose.onNodeWithText("Doom").performClick()
        compose.onNode(hasText("Gone") and hasClickAction()).assertIsNotEnabled()
        assertEquals(listOf("1"), calls)
    }

    @Test
    fun the_pairing_code_is_shown_in_two_groups() {
        val code = PairingState.ShowCode("123456", System.nanoTime() / 1_000_000 + 60_000)
        compose.setContent { LynkTheme { PairingScreen("PC", code, {}, {}, {}) } }
        compose.onNodeWithText("123 456").assertExists()
    }

    @Test
    fun only_rates_the_display_can_show_are_offered() {
        compose.setContent { LynkTheme { QualityContent(QualityUi(screenHz = 90), {}, {}, {}, {}, { calls += it.name }, {}, {}, {}) } }
        compose.onNodeWithText("90 FPS").performScrollTo().performClick()
        compose.onNodeWithText("120 FPS").assertDoesNotExist()
        assertEquals(listOf("Fps90"), calls)
    }

    private fun quality(state: QualityUi) = compose.setContent {
        LynkTheme { QualityContent(state, {}, {}, { calls += it.name }, { calls += "own" }, {}, {}, {}, {}) }
    }

    @Test
    fun the_size_of_the_phone_can_be_chosen_once_the_pc_has_it() {
        quality(QualityUi(deviceSize = ScreenSize(2400, 1080), deviceSizeReady = true, wantsDeviceSize = true))
        compose.onNodeWithText("This device (2400 x 1080)").assertIsSelected().performClick()
        compose.onNodeWithText("1080p").assertIsNotSelected().performClick()
        assertEquals(listOf("own", "FullHd"), calls)
    }

    @Test
    fun until_the_pc_has_the_size_the_phone_says_where_to_allow_it() {
        quality(QualityUi(deviceSize = ScreenSize(2400, 1080), deviceSizeReady = false, wantsDeviceSize = true))
        compose.onNodeWithText("This device (2400 x 1080)").assertDoesNotExist()
        compose.onNodeWithText("Allow it on the PC", substring = true).assertExists()
        compose.onNodeWithText("1080p").assertIsSelected()
    }
}

class TranslationTest {
    private fun strings(folder: String): Map<String, List<String>> {
        val file = File("src/main/res/$folder/strings.xml")
        val nodes = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(file).getElementsByTagName("string")
        return (0 until nodes.length).map { nodes.item(it) as Element }
            .filter { it.getAttribute("translatable") != "false" }
            .associate { node -> node.getAttribute("name") to Regex("""%\d\$[sd]""").findAll(node.textContent).map { it.value }.sorted().toList() }
    }

    @Test
    fun czech_has_every_text_with_the_same_placeholders() = assertEquals(strings("values"), strings("values-cs"))
}
