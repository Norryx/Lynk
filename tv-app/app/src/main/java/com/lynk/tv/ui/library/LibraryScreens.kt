package com.lynk.tv.ui.library

import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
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
import com.lynk.tv.LibraryProblemKind
import com.lynk.tv.LibraryUi
import com.lynk.tv.R
import com.lynk.tv.library.LaunchProblem
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.library.QuitState
import com.lynk.tv.library.SleepState
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.ui.LynkButton
import com.lynk.tv.ui.RequestFocusWhenChanged
import com.lynk.tv.ui.theme.LynkColors

object LibraryTags {
    const val TilePrefix = "game_tile_"
    const val RecentPrefix = "recent_tile_"
    const val BigPicture = "quick_big_picture"
    const val Desktop = "quick_desktop"
    const val Retry = "library_retry"
    const val Back = "library_back"
    const val CheckAgain = "library_check_again"
    const val QuitGame = "stream_quit_game"
    const val LeaveRunning = "stream_leave_running"
    const val QuitRunning = "stream_quit_running"
    const val KeepAwake = "sleep_keep_awake"
    const val Sleep = "sleep_now"
    const val UpdateProgress = "update_progress"
    const val Artwork = "game_artwork"
    const val HeroTitle = "hero_title"
    const val HeroStatus = "hero_status"
    const val HeroArtwork = "hero_artwork"
    const val Play = "hero_play"
    const val Picture = "hero_picture_setting"
    const val Filter = "library_controller_filter"
    const val ShowAll = "library_show_all"
    const val HeroController = "hero_controller"
}

@Composable
private fun Page(title: String?, dense: Boolean = false, content: @Composable ColumnScope.() -> Unit) {
    Column(
        Modifier.fillMaxSize().background(LynkColors.Background).padding(start = 48.dp, end = 48.dp, top = if (dense) 16.dp else 28.dp, bottom = if (dense) 16.dp else 27.dp),
        verticalArrangement = Arrangement.spacedBy(if (dense) 12.dp else 20.dp),
    ) {
        if (title != null) Text(title, style = MaterialTheme.typography.displaySmall, color = LynkColors.TextPrimary)
        content()
    }
}

@Composable
private fun Body(text: String, modifier: Modifier = Modifier, color: androidx.compose.ui.graphics.Color = LynkColors.TextSecondary) =
    Text(text, fontSize = 20.sp, color = color, modifier = modifier)

@Composable
fun LibraryScreen(
    state: LibraryUi,
    onLaunch: (GameDto) -> Unit,
    onRetry: () -> Unit,
    onBack: () -> Unit,
    /** Loads the preview picture of a game, or null when there is none. Suspends while it is fetched. */
    artwork: suspend (GameDto) -> ImageBitmap? = { null },
    /** The current picture setting, shown next to Play; opens the settings panel. */
    pictureSetting: String = "",
    onOpenQuality: () -> Unit = {},
    controllerOnly: Boolean = false,
    onControllerOnly: (Boolean) -> Unit = {},
) {
    val first = remember { FocusRequester() }
    RequestFocusWhenChanged(state, first)

    // The hero is the heading of a filled library; the other states need one.
    val (options, games) = remember(state) {
        (state as? LibraryUi.Loaded)?.games.orEmpty().partition { !it.isGame }
    }
    val filled = games.isNotEmpty()
    Page(if (filled) null else stringResource(R.string.library_title), dense = filled) {
        when (state) {
            LibraryUi.Loading -> Body(stringResource(R.string.library_loading))

            is LibraryUi.Loaded ->
                if (!filled) {
                    QuickStart(options, onLaunch, down = first)
                    Text(stringResource(R.string.library_empty_title), fontSize = 26.sp, fontWeight = FontWeight.SemiBold, color = LynkColors.TextPrimary)
                    Body(stringResource(R.string.library_empty_body), Modifier.width(900.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
                        LynkButton(stringResource(R.string.library_check_again), onRetry, Modifier.focusRequester(first).testTag(LibraryTags.CheckAgain))
                        LynkButton(stringResource(R.string.back), onBack, Modifier.testTag(LibraryTags.Back))
                    }
                } else {
                    Shelf(games, options, first, onLaunch, artwork, pictureSetting, onOpenQuality, controllerOnly, onControllerOnly)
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

/** Things to start that are not games: Steam's own screen and the PC's desktop. Nothing when the PC offers neither. */
@Composable
private fun QuickStart(options: List<GameDto>, onLaunch: (GameDto) -> Unit, first: FocusRequester = FocusRequester(), down: FocusRequester = FocusRequester.Default) {
    if (options.isEmpty()) return
    Row(horizontalArrangement = Arrangement.spacedBy(16.dp), verticalAlignment = Alignment.CenterVertically) {
        SectionTitle(stringResource(R.string.library_quick_start))
        options.forEachIndexed { index, option ->
            LynkButton(
                stringResource(if (option.desktop) R.string.library_desktop else R.string.library_big_picture), { onLaunch(option) },
                Modifier.then(if (index == 0) Modifier.focusRequester(first) else Modifier)
                    .focusProperties { this.down = down }
                    .testTag(if (option.desktop) LibraryTags.Desktop else LibraryTags.BigPicture),
                compact = true,
            )
        }
    }
}

@Composable
private fun SectionTitle(text: String) =
    Text(text, fontSize = 16.sp, fontWeight = FontWeight.SemiBold, color = LynkColors.TextSecondary)

/** Games started from Lynk, the last one first. The PC sends UTC times in one format, so their text sorts by time. */
internal fun recentlyPlayed(games: List<GameDto>): List<GameDto> =
    games.filter { it.lastPlayedAt != null }.sortedByDescending { it.lastPlayedAt }.take(10)

/**
 * The filled library. The quick start and the chosen game stay on top; below them the recently played games and all
 * games scroll, because a TV is not high enough for both rows.
 */
@Composable
private fun ColumnScope.Shelf(
    games: List<GameDto>,
    options: List<GameDto>,
    first: FocusRequester,
    onLaunch: (GameDto) -> Unit,
    artwork: suspend (GameDto) -> ImageBitmap?,
    pictureSetting: String,
    onOpenQuality: () -> Unit,
    controllerOnly: Boolean,
    onControllerOnly: (Boolean) -> Unit,
) {
    val recent = remember(games) { recentlyPlayed(games) }
    val shown = if (controllerOnly) games.filter { it.controllerSupport != null } else games
    // The section focus was in last, and the last tile focused in each. A game can be in both, so an id alone is not enough.
    var inRecent by remember { mutableStateOf(recent.isNotEmpty()) }
    var recentId by remember { mutableStateOf(recent.firstOrNull()?.id) }
    var gameId by remember { mutableStateOf(games.first().id) }
    val recentGame = recent.firstOrNull { it.id == recentId } ?: recent.firstOrNull()
    val game = shown.firstOrNull { it.id == gameId } ?: shown.firstOrNull()
    // It stays in the hero while focus is up there.
    val chosen = if (inRecent) recentGame else game

    val option = remember { FocusRequester() }
    val hero = remember { FocusRequester() }
    val recentTile = remember { FocusRequester() }
    val filter = remember { FocusRequester() }
    val gameTile = remember { FocusRequester() }
    val aboveHero = if (options.isEmpty()) FocusRequester.Default else option
    val belowHero = if (recent.isEmpty()) filter else recentTile

    val sections = rememberScrollState()
    val row = rememberLazyListState()
    // The chosen tile has to be on screen, or "down" would have nowhere to go.
    LaunchedEffect(controllerOnly) { row.scrollToItem(shown.indexOfFirst { it.id == game?.id }.coerceAtLeast(0)) }
    // Shows the whole section with its title, not only the focused tile.
    LaunchedEffect(inRecent, sections.maxValue) { sections.animateScrollTo(if (inRecent) 0 else sections.maxValue) }
    val picture by produceState<ImageBitmap?>(null, chosen?.id, chosen?.artworkUrl) {
        value = null
        value = chosen?.let { artwork(it) }
    }

    QuickStart(options, onLaunch, option, hero)

    if (chosen == null) {
        Column(Modifier.height(HeroHeight), verticalArrangement = Arrangement.spacedBy(16.dp, Alignment.CenterVertically)) {
            Text(stringResource(R.string.library_no_controller_games), fontSize = 26.sp, fontWeight = FontWeight.SemiBold, color = LynkColors.TextPrimary)
            LynkButton(
                stringResource(R.string.library_show_all),
                {
                    // This button disappears with the filter; focus must not disappear with it.
                    filter.requestFocus()
                    onControllerOnly(false)
                },
                Modifier.focusRequester(hero).focusProperties { up = aboveHero; down = belowHero }.testTag(LibraryTags.ShowAll),
            )
        }
    } else Row(Modifier.height(HeroHeight).fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(32.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(
                chosen.title, fontSize = 32.sp, lineHeight = 38.sp, fontWeight = FontWeight.Bold, color = LynkColors.TextPrimary,
                maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.testTag(LibraryTags.HeroTitle),
            )
            Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                statusText(chosen)?.let {
                    Text(it, fontSize = 16.sp, maxLines = 1, color = LynkColors.StatusProgress, modifier = Modifier.testTag(LibraryTags.HeroStatus))
                }
                chosen.controllerSupport?.let {
                    Text(
                        stringResource(if (it == "full") R.string.library_controller_full else R.string.library_controller_partial),
                        fontSize = 16.sp, maxLines = 1, color = LynkColors.TextSecondary, modifier = Modifier.testTag(LibraryTags.HeroController),
                    )
                }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(20.dp), verticalAlignment = Alignment.CenterVertically) {
                LynkButton(
                    stringResource(R.string.library_play), { onLaunch(chosen) },
                    Modifier.focusRequester(hero).focusProperties { up = aboveHero; down = belowHero }.testTag(LibraryTags.Play),
                )
                if (pictureSetting.isNotEmpty()) {
                    LynkButton(
                        pictureSetting, onOpenQuality,
                        Modifier.focusProperties { up = aboveHero; down = belowHero }.testTag(LibraryTags.Picture), compact = true,
                    )
                }
            }
        }
        // Shown near its own size: the PC's preview pictures are small and would look soft any larger.
        picture?.let {
            Image(
                it, contentDescription = null, contentScale = ContentScale.Crop,
                modifier = Modifier.size(width = 288.dp, height = 135.dp).clip(RoundedCornerShape(16.dp)).testTag(LibraryTags.HeroArtwork),
            )
        }
    }

    BoxWithConstraints(Modifier.weight(1f)) {
        val viewport = maxHeight
        Column(Modifier.verticalScroll(sections), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            if (recent.isNotEmpty()) {
                SectionTitle(stringResource(R.string.library_recent))
                TileRow {
                    itemsIndexed(recent, key = { _, it -> it.id }) { index, it ->
                        GameTile(
                            it, { onLaunch(it) }, artwork,
                            Modifier.onFocusChanged { focus ->
                                if (focus.isFocused) {
                                    recentId = it.id
                                    inRecent = true
                                }
                            }
                                .then(if (index == 0) Modifier.focusRequester(first) else Modifier)
                                .focusProperties { up = hero; down = filter }
                                .then(if (it.id == recentGame?.id) Modifier.focusRequester(recentTile) else Modifier),
                            LibraryTags.RecentPrefix,
                        )
                    }
                }
            }

            // As high as the view, so that scrolling here leaves no cut-off rest of the row above.
            Column(Modifier.heightIn(min = viewport), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(Modifier.padding(vertical = 4.dp), horizontalArrangement = Arrangement.spacedBy(20.dp), verticalAlignment = Alignment.CenterVertically) {
                    SectionTitle(stringResource(R.string.library_count, shown.size))
                    LynkButton(
                        stringResource(R.string.library_controller_only), { onControllerOnly(!controllerOnly) },
                        Modifier.focusRequester(filter)
                            .onFocusChanged { if (it.isFocused) inRecent = false }
                            .focusProperties {
                                // With nothing left to show, the way out is the button in the hero.
                                up = if (recent.isEmpty() || game == null) hero else recentTile
                                if (game != null) down = gameTile
                            }
                            .testTag(LibraryTags.Filter),
                        compact = true, selected = controllerOnly,
                    )
                }
                TileRow(row) {
                    itemsIndexed(shown, key = { _, it -> it.id }) { index, it ->
                        GameTile(
                            it, { onLaunch(it) }, artwork,
                            Modifier.onFocusChanged { focus ->
                                if (focus.isFocused) {
                                    gameId = it.id
                                    inRecent = false
                                }
                            }
                                .then(if (index == 0 && recent.isEmpty()) Modifier.focusRequester(first) else Modifier)
                                .focusProperties { up = filter }
                                .then(if (it.id == game?.id) Modifier.focusRequester(gameTile) else Modifier),
                        )
                    }
                }
            }
        }
    }
}

/** Fixed, so the rows below do not jump when the chosen game has more or less to say. */
private val HeroHeight = 140.dp

@Composable
private fun TileRow(state: LazyListState = rememberLazyListState(), content: LazyListScope.() -> Unit) = LazyRow(
    Modifier.fillMaxWidth(),
    state = state,
    horizontalArrangement = Arrangement.spacedBy(20.dp),
    // Room for the scaled focus border, which is otherwise clipped.
    contentPadding = PaddingValues(8.dp),
    content = content,
)

/** What the user should know before starting the game, or null. */
@Composable
private fun statusText(game: GameDto): String? = when {
    !game.launchable -> stringResource(R.string.library_not_found_on_pc)
    game.updating ->
        game.updateProgress?.let { stringResource(R.string.library_updating_progress, it) }
            ?: stringResource(R.string.library_updating)
    game.updatePending -> stringResource(R.string.library_update_available)
    else -> null
}

@Composable
private fun GameTile(game: GameDto, onClick: () -> Unit, artwork: suspend (GameDto) -> ImageBitmap?, modifier: Modifier = Modifier, tag: String = LibraryTags.TilePrefix) {
    val picture by produceState<ImageBitmap?>(null, game.id, game.artworkUrl) { value = artwork(game) }
    val shape = RoundedCornerShape(16.dp)
    Surface(
        onClick = onClick,
        modifier = modifier.size(width = 176.dp, height = 132.dp).testTag(tag + game.id),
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
        Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            // Initials stand in while there is no picture.
            Box(
                Modifier.size(width = 156.dp, height = 72.dp).background(LynkColors.CardBorder, RoundedCornerShape(8.dp)),
                contentAlignment = Alignment.Center,
            ) {
                val image = picture
                if (image != null) {
                    Image(
                        image, contentDescription = null, contentScale = ContentScale.Crop,
                        modifier = Modifier.size(width = 156.dp, height = 72.dp).clip(RoundedCornerShape(8.dp)).testTag(LibraryTags.Artwork),
                    )
                } else {
                    Text(initials(game.title), fontSize = 28.sp, fontWeight = FontWeight.Bold, color = LynkColors.TextPrimary)
                }
            }
            Text(game.title, fontSize = 15.sp, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
            statusText(game)?.let { Text(it, fontSize = 12.sp, color = LynkColors.StatusProgress, maxLines = 1, overflow = TextOverflow.Ellipsis) }
        }
    }
}

/** A plain bar: the filled part plus the number below it, so progress never depends on color alone. */
@Composable
private fun ProgressBar(percent: Int?, modifier: Modifier = Modifier) {
    Box(modifier.height(16.dp).background(LynkColors.CardBorder, RoundedCornerShape(8.dp))) {
        Box(
            Modifier.fillMaxHeight().fillMaxWidth((percent ?: 0).coerceIn(0, 100) / 100f)
                .background(LynkColors.FocusRing, RoundedCornerShape(8.dp)),
        )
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
fun LaunchScreen(
    state: LaunchUi,
    onCancel: () -> Unit,
    onRetry: () -> Unit,
    onBackToLibrary: () -> Unit,
    onQuitGame: () -> Unit = {},
    onLeaveRunning: () -> Unit = {},
    onQuitRunning: () -> Unit = {},
    onSleep: () -> Unit = {},
    /** Whether the TV has learned how to wake the PC again. */
    canWake: Boolean = true,
) {
    val primary = remember { FocusRequester() }
    RequestFocusWhenChanged(state, primary)

    when (state) {
        LaunchUi.Idle, LaunchUi.Unauthorized -> Unit
        is LaunchUi.Starting -> Page(stringResource(R.string.launch_starting, state.title)) {
            Body(
                if (state.waitingForExit) stringResource(R.string.launch_waiting_exit, state.title)
                else stringResource(R.string.launch_starting_hint),
            )
            LynkButton(stringResource(R.string.cancel), onCancel, Modifier.focusRequester(primary).testTag(LibraryTags.Back))
        }
        // The stream screen is on top; this page only shows if it closes before the state moves on.
        is LaunchUi.Streaming -> Page(stringResource(R.string.stream_connecting, state.title)) {}
        is LaunchUi.Ended -> Page(stringResource(R.string.stream_ended_title, state.title)) {
            when (state.quit) {
                QuitState.Quitting -> Body(stringResource(R.string.stream_quitting))
                QuitState.Asking, QuitState.Failed -> {
                    Body(
                        stringResource(if (state.quit == QuitState.Failed) R.string.stream_quit_failed else R.string.stream_ended_hint),
                        Modifier.width(900.dp),
                        if (state.quit == QuitState.Failed) LynkColors.StatusError else LynkColors.TextSecondary,
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
                        // Leaving the game running is the safe answer, so it has focus: a double press loses nothing.
                        LynkButton(stringResource(R.string.stream_leave_running), onLeaveRunning, Modifier.focusRequester(primary).testTag(LibraryTags.LeaveRunning))
                        LynkButton(
                            stringResource(if (state.quit == QuitState.Failed) R.string.library_retry else R.string.stream_quit_game),
                            onQuitGame, Modifier.testTag(LibraryTags.QuitGame),
                        )
                    }
                }
            }
        }
        is LaunchUi.OfferSleep -> Page(stringResource(R.string.sleep_title)) {
            Body(stringResource(R.string.sleep_body, state.title), Modifier.width(900.dp))
            if (!canWake) Body(stringResource(R.string.sleep_cannot_wake), Modifier.width(900.dp), LynkColors.StatusProgress)
            when (state.state) {
                SleepState.Sending -> Body(stringResource(R.string.sleep_sending))
                SleepState.Failed -> Body(stringResource(R.string.sleep_failed), Modifier.width(900.dp), LynkColors.StatusError)
                SleepState.Busy -> Body(stringResource(R.string.sleep_busy), Modifier.width(900.dp), LynkColors.StatusError)
                SleepState.Asking -> Unit
            }
            Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
                // Keeping it on has focus, so a repeated OK after "Quit game" cannot put the PC to sleep.
                LynkButton(stringResource(R.string.sleep_keep), onBackToLibrary, Modifier.focusRequester(primary).testTag(LibraryTags.KeepAwake))
                if (state.state != SleepState.Sending) {
                    LynkButton(stringResource(R.string.sleep_now), onSleep, Modifier.testTag(LibraryTags.Sleep))
                }
            }
        }
        is LaunchUi.Updating -> Page(stringResource(R.string.launch_updating_title, state.title)) {
            val percent = state.progress
            Body(
                stringResource(
                    when {
                        state.paused -> R.string.launch_updating_paused
                        state.waitingToStart -> R.string.launch_updating_waiting
                        else -> R.string.launch_updating_hint
                    },
                ),
                Modifier.width(900.dp),
            )
            ProgressBar(percent, Modifier.width(900.dp).testTag(LibraryTags.UpdateProgress))
            Text(
                if (percent != null) stringResource(R.string.launch_updating_percent, percent) else stringResource(R.string.launch_updating_unknown),
                fontSize = 28.sp, fontWeight = FontWeight.SemiBold, color = LynkColors.TextPrimary,
            )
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
                    LaunchProblem.StreamingNotReady -> stringResource(R.string.launch_streaming_not_ready)
                    LaunchProblem.StreamingElsewhere -> stringResource(R.string.launch_streaming_elsewhere)
                    LaunchProblem.SetupFailed -> stringResource(R.string.launch_setup_failed)
                    LaunchProblem.GameNotShared -> stringResource(R.string.launch_not_shared, state.title)
                    LaunchProblem.OtherGameRunning -> state.runningTitle?.let { stringResource(R.string.launch_other_running_named, it) }
                        ?: stringResource(R.string.launch_other_running)
                },
                Modifier.width(900.dp), LynkColors.StatusError,
            )
            Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
                // A removed game cannot be retried; everything else can.
                if (state.problem == LaunchProblem.OtherGameRunning) {
                    LynkButton(stringResource(R.string.launch_quit_running, state.title), onQuitRunning, Modifier.focusRequester(primary).testTag(LibraryTags.QuitRunning))
                } else if (state.problem != LaunchProblem.GameRemoved) {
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
