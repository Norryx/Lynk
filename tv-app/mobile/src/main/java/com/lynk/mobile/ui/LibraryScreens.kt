package com.lynk.mobile.ui

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.material3.Card
import androidx.compose.material3.FilterChip
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.lynk.mobile.R
import com.lynk.tv.LibraryProblemKind
import com.lynk.tv.LibraryUi
import com.lynk.tv.library.LaunchProblem
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.library.QuitState
import com.lynk.tv.library.SleepState
import com.lynk.tv.pairing.GameDto

@Composable
fun LibraryScreen(
    state: LibraryUi,
    controllerOnly: Boolean,
    artwork: suspend (GameDto) -> ImageBitmap?,
    onPlay: (GameDto) -> Unit,
    onControllerOnly: (Boolean) -> Unit,
    onReload: () -> Unit,
    onQuality: () -> Unit,
    onBack: () -> Unit,
) = Page(
    stringResource(R.string.library_title), onBack,
    actions = { TextButton(onQuality) { Text(stringResource(R.string.open_settings)) } },
    scroll = state !is LibraryUi.Loaded || state.games.isEmpty(),
) {
    when (state) {
        LibraryUi.Loading -> {
            Body(stringResource(R.string.library_loading))
            LinearProgressIndicator(Modifier.fillMaxWidth())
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
                LynkColors.Error,
            )
            MainButton(stringResource(R.string.retry), onClick = onReload)
        }
        is LibraryUi.Loaded ->
            if (state.games.isEmpty()) {
                Text(stringResource(R.string.library_empty_title), style = MaterialTheme.typography.titleLarge)
                Body(stringResource(R.string.library_empty_body))
                MainButton(stringResource(R.string.library_check_again), onClick = onReload)
            } else {
                FilterChip(controllerOnly, { onControllerOnly(!controllerOnly) }, { Text(stringResource(R.string.library_controller_only)) })
                val shown = if (controllerOnly) state.games.filter { it.controllerSupport != null } else state.games
                if (shown.isEmpty()) {
                    Body(stringResource(R.string.library_no_controller_games))
                    OtherButton(stringResource(R.string.library_show_all)) { onControllerOnly(false) }
                } else {
                    LazyVerticalGrid(
                        GridCells.Adaptive(160.dp), Modifier.weight(1f),
                        horizontalArrangement = Arrangement.spacedBy(12.dp), verticalArrangement = Arrangement.spacedBy(12.dp),
                    ) { items(shown, key = { it.id }) { GameTile(it, artwork) { onPlay(it) } } }
                }
            }
    }
}

@Composable
private fun GameTile(game: GameDto, artwork: suspend (GameDto) -> ImageBitmap?, onPlay: () -> Unit) {
    val picture by produceState<ImageBitmap?>(null, game.id, game.artworkUrl) { value = artwork(game) }
    Card(onPlay, Modifier.fillMaxWidth(), enabled = game.launchable) {
        Box(Modifier.fillMaxWidth().aspectRatio(460f / 215f).background(LynkColors.CardHigh), contentAlignment = Alignment.Center) {
            picture?.let { Image(it, contentDescription = null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop) }
                ?: Text(game.title.take(1).uppercase(), color = LynkColors.TextSecondary, style = MaterialTheme.typography.headlineLarge)
        }
        Column(Modifier.padding(12.dp)) {
            Text(game.title, minLines = 2, maxLines = 2, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.titleSmall)
            val progress = game.updateProgress
            val status = when {
                !game.launchable -> stringResource(R.string.library_not_found_on_pc)
                game.updating && progress != null -> stringResource(R.string.library_updating_progress, progress)
                game.updating -> stringResource(R.string.library_updating)
                game.updatePending -> stringResource(R.string.library_update_available)
                else -> null
            }
            status?.let { Text(it, color = LynkColors.Progress, style = MaterialTheme.typography.bodySmall) }
        }
    }
}

@Composable
private fun Waiting(title: String, text: String, progress: Int? = null, onCancel: (() -> Unit)? = null) = Page(title, onBack = null) {
    Body(text)
    if (progress == null) LinearProgressIndicator(Modifier.fillMaxWidth()) else LinearProgressIndicator({ progress / 100f }, Modifier.fillMaxWidth())
    if (onCancel != null) OtherButton(stringResource(R.string.cancel), onCancel)
}

@Composable
fun LaunchScreen(
    state: LaunchUi,
    canWake: Boolean,
    onRetry: () -> Unit,
    onToLibrary: () -> Unit,
    onQuitGame: () -> Unit,
    onLeaveRunning: () -> Unit,
    onQuitRunning: () -> Unit,
    onSleep: () -> Unit,
) {
    when (state) {
        LaunchUi.Idle, LaunchUi.Unauthorized -> Unit
        is LaunchUi.Starting -> Waiting(
            state.title,
            if (state.waitingForExit) stringResource(R.string.launch_waiting_exit, state.title) else stringResource(R.string.launch_starting, state.title),
            onCancel = onToLibrary,
        )
        is LaunchUi.Streaming -> Waiting(state.title, stringResource(R.string.stream_connecting, state.title))
        is LaunchUi.Updating -> Waiting(
            stringResource(R.string.launch_updating_title, state.title),
            stringResource(
                when {
                    state.paused -> R.string.launch_updating_paused
                    state.waitingToStart -> R.string.launch_updating_waiting
                    else -> R.string.launch_updating_hint
                },
            ),
            state.progress,
            onCancel = onToLibrary,
        )
        is LaunchUi.Running -> Page(state.title, onBack = null) {
            Body(stringResource(R.string.launch_running, state.title))
            MainButton(stringResource(R.string.launch_back_to_library), onClick = onToLibrary)
        }
        is LaunchUi.Problem -> Page(state.title, onBack = onToLibrary) {
            Body(problemText(state), LynkColors.Error)
            when (state.problem) {
                LaunchProblem.OtherGameRunning -> MainButton(stringResource(R.string.launch_quit_running, state.title), onClick = onQuitRunning)
                LaunchProblem.GameRemoved -> Unit
                else -> MainButton(stringResource(R.string.retry), onClick = onRetry)
            }
            OtherButton(stringResource(R.string.launch_back_to_library), onToLibrary)
        }
        is LaunchUi.Ended ->
            if (state.quit == QuitState.Quitting) {
                Waiting(state.title, stringResource(R.string.stream_quitting))
            } else {
                Page(state.title, onBack = null) {
                    if (state.quit == QuitState.Failed) Body(stringResource(R.string.stream_quit_failed), LynkColors.Error)
                    else Body(stringResource(R.string.stream_ended_hint))
                    // A call or a glance at another app ends the stream, so going on is the first choice on a phone.
                    MainButton(stringResource(R.string.stream_continue), onClick = onRetry)
                    OtherButton(stringResource(R.string.stream_quit_game), onQuitGame)
                    OtherButton(stringResource(R.string.stream_leave_running), onLeaveRunning)
                }
            }
        is LaunchUi.OfferSleep -> Page(stringResource(R.string.sleep_title), onBack = null) {
            when (state.state) {
                SleepState.Asking -> Body(stringResource(R.string.sleep_body, state.title))
                SleepState.Sending -> Body(stringResource(R.string.sleep_sending))
                SleepState.Failed -> Body(stringResource(R.string.sleep_failed), LynkColors.Error)
                SleepState.Busy -> Body(stringResource(R.string.sleep_busy), LynkColors.Error)
            }
            if (!canWake) Body(stringResource(R.string.sleep_cannot_wake))
            MainButton(stringResource(R.string.sleep_keep), onClick = onToLibrary)
            if (state.state != SleepState.Sending) OtherButton(stringResource(R.string.sleep_now), onSleep)
        }
    }
}

@Composable
private fun problemText(state: LaunchUi.Problem): String = when (state.problem) {
    LaunchProblem.Busy -> stringResource(R.string.launch_busy)
    LaunchProblem.StreamingElsewhere -> stringResource(R.string.launch_streaming_elsewhere)
    LaunchProblem.NotReady -> stringResource(R.string.launch_not_ready)
    LaunchProblem.GameRemoved -> stringResource(R.string.launch_removed)
    LaunchProblem.GameUnavailable -> stringResource(R.string.launch_unavailable)
    LaunchProblem.LaunchFailed -> stringResource(R.string.launch_failed, state.title)
    LaunchProblem.TimedOut -> stringResource(R.string.launch_timed_out, state.title)
    LaunchProblem.Unreachable -> stringResource(R.string.launch_unreachable)
    LaunchProblem.IdentityChanged -> stringResource(R.string.launch_identity)
    LaunchProblem.Failed -> stringResource(R.string.launch_generic)
    LaunchProblem.StreamingNotReady -> stringResource(R.string.launch_streaming_not_ready)
    LaunchProblem.SetupFailed -> stringResource(R.string.launch_setup_failed)
    LaunchProblem.GameNotShared -> stringResource(R.string.launch_not_shared, state.title)
    LaunchProblem.OtherGameRunning -> state.runningTitle?.let { stringResource(R.string.launch_other_running_named, it) }
        ?: stringResource(R.string.launch_other_running)
}
