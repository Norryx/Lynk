package com.lynk.tv.ui

import androidx.compose.ui.test.assertIsFocused
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.performKeyInput
import androidx.compose.ui.test.pressKey
import com.lynk.tv.DiscoverUi
import com.lynk.tv.HostTarget
import com.lynk.tv.ManualError
import com.lynk.tv.ManualUi
import com.lynk.tv.discovery.DiscoveredHost
import com.lynk.tv.pairing.PairingFailure
import com.lynk.tv.pairing.PairingState
import com.lynk.tv.ui.pairing.DiscoverScreen
import com.lynk.tv.ui.pairing.ManualScreen
import com.lynk.tv.ui.pairing.PairingScreen
import com.lynk.tv.ui.pairing.PairingTags
import com.lynk.tv.ui.theme.LynkTheme
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@OptIn(ExperimentalTestApi::class)
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class PairingScreensTest {
    @get:Rule
    val rule = createComposeRule()

    private val target = HostTarget("Test PC", "192.168.1.10", 47600)

    @Test
    fun empty_discovery_explains_why_and_offers_manual_entry_with_focus() {
        rule.setContent { LynkTheme { DiscoverScreen(DiscoverUi(searching = false), {}, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithText("Your PC was not found").assertExists()
        rule.onNodeWithTag(PairingTags.EnterAddress).assertIsFocused()
        rule.onNodeWithTag(PairingTags.SearchAgain).assertExists()
    }

    @Test
    fun searching_state_shows_progress_text_not_an_empty_screen() {
        rule.setContent { LynkTheme { DiscoverScreen(DiscoverUi(searching = true), {}, {}, {}) } }
        rule.onNodeWithText("Looking for your PC on the network").assertExists()
    }

    @Test
    fun discovered_host_is_listed_focused_and_selectable() {
        var selected: DiscoveredHost? = null
        val host = DiscoveredHost("Living PC", "192.168.1.10", 47600, "host-1")
        rule.setContent { LynkTheme { DiscoverScreen(DiscoverUi(listOf(host)), { selected = it }, {}, {}) } }
        rule.waitForIdle()

        rule.onNodeWithTag(PairingTags.HostPrefix + "Living PC").assertIsFocused().performKeyInput { pressKey(Key.DirectionCenter) }

        assertEquals(host, selected)
    }

    @Test
    fun code_is_shown_grouped_with_the_comparison_instruction() {
        rule.setContent {
            LynkTheme { PairingScreen(target, PairingState.ShowCode("955978", System.nanoTime() / 1_000_000 + 60_000), {}, {}, {}) }
        }
        rule.onNodeWithText("955 978").assertExists()
        rule.onNodeWithText("Your PC should show the same code. Approve on the PC only if the codes match exactly.").assertExists()
        rule.onNodeWithTag(PairingTags.Cancel).assertIsFocused()
    }

    private fun assertOutcome(state: PairingState, message: String) {
        rule.setContent { LynkTheme { PairingScreen(target, state, {}, {}, {}) } }
        rule.onNodeWithText(message).assertExists()
        rule.onNodeWithText("Try again").assertExists()
        rule.onNodeWithText("Back").assertExists()
    }

    @Test
    fun rejected_pairing_offers_retry_and_back() =
        assertOutcome(PairingState.Rejected, "The PC did not accept this TV.")

    @Test
    fun expired_pairing_offers_retry_and_back() =
        assertOutcome(PairingState.Expired, "Pairing took too long and timed out.")

    @Test
    fun unreachable_pc_offers_retry_and_back() = assertOutcome(
        PairingState.Failed(PairingFailure.Unreachable),
        "The PC could not be reached. Check that it is on and on the same network.",
    )

    @Test
    fun manual_errors_are_explained() {
        rule.setContent { LynkTheme { ManualScreen(ManualUi(error = ManualError.Unreachable)) {} } }
        rule.onNodeWithText("Nothing answered at that address. Check the address and that Lynk is running on the PC.").assertExists()
    }
}
