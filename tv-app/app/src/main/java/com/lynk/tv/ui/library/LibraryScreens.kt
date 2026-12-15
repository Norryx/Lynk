package com.lynk.tv.ui.library

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Border
import androidx.tv.material3.ClickableSurfaceDefaults
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Surface
import androidx.tv.material3.Text
import androidx.compose.foundation.BorderStroke
import com.lynk.tv.LibraryUi
import com.lynk.tv.R
import com.lynk.tv.library.LaunchProblem
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.ui.LynkButton
import com.lynk.tv.ui.RequestFocusWhenChanged
import com.lynk.tv.ui.theme.LynkColors

object LibraryTags {
    const val TilePrefix = "game_tile_"
    const val Retry = "library_retry"
    const val Back = "library_back"
    const val CheckAgain = "library_check_again"
}

@Composable
private fun Page(title: String, content: @Composable () -> Unit) {
    Column(
        Modifier.fillMaxSize().background(LynkColors.Background).padding(horizontal = 64.dp, vertical = 48.dp),
        verticalArrangement = Arrangement.spacedBy(20.dp),
    ) {
        Text(title, style = MaterialTheme.typography.displaySmall, color = LynkColors.TextPrimary)
        content()
    }
}

@Composable
private fun Body(text: String, modifier: Modifier = Modifier, color: androidx.compose.ui.graphics.Color = LynkColors.TextSecondary) =
    Text(text, fontSize = 20.sp, color = color, modifier = modifier)

@Composable
fun LibraryScreen(state: LibraryUi, onLaunch: (GameDto) -> Unit, onRetry: () -> Unit, onBack: () -> Unit) {
    val first = remember { FocusRequester() }
    RequestFocusWhenChanged(state, first)

    Page(stringResource(R.string.library_title)) {
        when (state) {
            LibraryUi.Loading -> Body(stringResource(R.string.library_loading))

            is LibraryUi.Loaded ->
                if (state.games.isEmpty()) {
                    Text(stringResource(R.string.library_empty_title), fontSize = 26.sp, fontWeight = FontWeight.SemiBold, color = LynkColors.TextPrimary)
                    Body(stringResource(R.string.library_empty_body), Modifier.width(900.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
                        LynkButton(stringResource(R.string.library_check_again), onRetry, Modifier.focusRequester(first).testTag(LibraryTags.CheckAgain))
                        LynkButton(stringResource(R.string.back), onBack, Modifier.testTag(LibraryTags.Back))
                    }
                } else {
                    // Rows of tiles in a scrolling column: D-pad focus scrolls the focused tile into view.
                    // Padding inside the scroll area leaves room for the scaled focus border, which is otherwise clipped.
                    Column(Modifier.verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Arrangement.spacedBy(24.dp)) {
                        state.games.chunked(3).forEachIndexed { row, games ->
                            Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
                                games.forEachIndexed { col, game ->
                                    GameTile(
                                        game, { onLaunch(game) },
                                        Modifier.then(if (row == 0 && col == 0) Modifier.focusRequester(first) else Modifier),
                                    )
                                }
                            }
                        }
                    }
                }

            is LibraryUi.Problem -> {
                Body(
                    stringResource(
                        when (state.kind) {
                            LibraryProblemKind.Unreachable -> R.string.library_unreachable
                            LibraryProblemKind.IdentityChanged -> R.string.library_identity
                            LibraryProblemKind.Failed -> R.string.library_failed
                        },
                    ),
                    Modifier.width(900.dp), LynkColors.StatusError,
                )
                Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
                    LynkButton(stringResource(R.string.library_retry), onRetry, Modifier.focusRequester(first).testTag(LibraryTags.Retry))
                    LynkButton(stringResource(R.string.back), onBack, Modifier.testTag(LibraryTags.Back))
                }
            }
        }
    }
}

enum class LibraryProblemKind { Unreachable, IdentityChanged, Failed }

@Composable
private fun GameTile(game: GameDto, onClick: () -> Unit, modifier: Modifier = Modifier) {
    val shape = RoundedCornerShape(16.dp)
    Surface(
        onClick = onClick,
        modifier = modifier.size(width = 240.dp, height = 200.dp).testTag(LibraryTags.TilePrefix + game.id),
        shape = ClickableSurfaceDefaults.shape(shape),
        colors = ClickableSurfaceDefaults.colors(
            containerColor = LynkColors.Card,
            focusedContainerColor = LynkColors.CardFocused,
            contentColor = LynkColors.TextPrimary,
            focusedContentColor = LynkColors.TextPrimary,
        ),
        border = ClickableSurfaceDefaults.border(
            border = Border(BorderStroke(2.dp, LynkColors.CardBorder), shape = shape),
            focusedBorder = Border(BorderStroke(4.dp, LynkColors.FocusRing), shape = shape),
        ),
        scale = ClickableSurfaceDefaults.scale(focusedScale = 1.06f),
    ) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            // Artwork placeholder: initials on a flat tile until the PC can send artwork.
            Box(
                Modifier.size(width = 208.dp, height = 96.dp).background(LynkColors.CardBorder, RoundedCornerShape(10.dp)),
                contentAlignment = Alignment.Center,
            ) {
                Text(initials(game.title), fontSize = 36.sp, fontWeight = FontWeight.Bold, color = LynkColors.TextPrimary)
            }
            Text(game.title, fontSize = 20.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (!game.launchable) {
                Text(stringResource(R.string.library_not_found_on_pc), fontSize = 14.sp, color = LynkColors.StatusProgress)
            }
        }
    }
}

internal fun initials(title: String): String {
    val words = title.trim().split(Regex("\\s+")).filter { it.isNotEmpty() }
    return when {
        words.isEmpty() -> "?"
        words.size == 1 -> words[0].take(2).uppercase()
        else -> (words[0].take(1) + words[1].take(1)).uppercase()
    }
}

@Composable
fun LaunchScreen(state: LaunchUi, onCancel: () -> Unit, onRetry: () -> Unit, onBackToLibrary: () -> Unit) {
    val primary = remember { FocusRequester() }
    RequestFocusWhenChanged(state, primary)

    when (state) {
        LaunchUi.Idle, LaunchUi.Unauthorized -> Unit
        is LaunchUi.Starting -> Page(stringResource(R.string.launch_starting, state.title)) {
            Body(stringResource(R.string.launch_starting_hint))
            LynkButton(stringResource(R.string.cancel), onCancel, Modifier.focusRequester(primary).testTag(LibraryTags.Back))
        }
        is LaunchUi.Running -> Page(stringResource(R.string.launch_running, state.title)) {
            LynkButton(stringResource(R.string.launch_back_to_library), onBackToLibrary, Modifier.focusRequester(primary).testTag(LibraryTags.Back))
        }
        is LaunchUi.Problem -> Page(state.title) {
            Body(
                when (state.problem) {
                    LaunchProblem.Busy -> stringResource(R.string.launch_busy)
                    LaunchProblem.NotReady -> stringResource(R.string.launch_not_ready)
                    LaunchProblem.GameRemoved -> stringResource(R.string.launch_removed)
                    LaunchProblem.GameUnavailable -> stringResource(R.string.launch_unavailable)
                    LaunchProblem.LaunchFailed -> stringResource(R.string.launch_failed, state.title)
                    LaunchProblem.TimedOut -> stringResource(R.string.launch_timed_out, state.title)
                    LaunchProblem.Unreachable -> stringResource(R.string.launch_unreachable)
                    LaunchProblem.IdentityChanged -> stringResource(R.string.launch_identity)
                    LaunchProblem.Failed -> stringResource(R.string.launch_generic)
                },
                Modifier.width(900.dp), LynkColors.StatusError,
            )
            Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
                // A removed game cannot be retried; everything else can.
                if (state.problem != LaunchProblem.GameRemoved) {
                    LynkButton(stringResource(R.string.library_retry), onRetry, Modifier.focusRequester(primary).testTag(LibraryTags.Retry))
                }
                LynkButton(
                    stringResource(R.string.launch_back_to_library), onBackToLibrary,
                    Modifier.then(if (state.problem == LaunchProblem.GameRemoved) Modifier.focusRequester(primary) else Modifier)
                        .testTag(LibraryTags.Back),
                )
            }
        }
    }
}
