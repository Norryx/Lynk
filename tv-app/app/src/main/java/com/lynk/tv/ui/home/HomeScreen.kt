package com.lynk.tv.ui.home

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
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
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Border
import androidx.tv.material3.ClickableSurfaceDefaults
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Surface
import androidx.tv.material3.Text
import com.lynk.tv.AppLanguage
import com.lynk.tv.ExportState
import com.lynk.tv.Notice
import com.lynk.tv.pairing.PairedHost
import com.lynk.tv.R
import com.lynk.tv.host.HostSnapshot
import com.lynk.tv.host.HostState
import com.lynk.tv.ui.LynkButton
import com.lynk.tv.ui.LynkHeader
import com.lynk.tv.ui.theme.LynkColors

/** Test tags used by UI tests. */
object HomeTags {
    const val GamesCard = "card_games"
    const val PcCard = "card_pc"
    const val HelpCard = "card_help"
}

@Composable
fun HomeScreen(
    host: HostSnapshot,
    paired: PairedHost?,
    notice: Notice?,
    exportState: ExportState,
    versionName: String,
    onOpenGames: () -> Unit,
    onOpenPc: () -> Unit,
    onExportDiagnostics: () -> Unit,
    modifier: Modifier = Modifier,
    onOpenQuality: () -> Unit = {},
    onOpenController: () -> Unit = {},
    language: AppLanguage = AppLanguage.System,
    onChangeLanguage: () -> Unit = {},
) {
    val firstCardFocus = remember { FocusRequester() }
    // The first card owns focus on launch so a remote or gamepad works immediately.
    LaunchedEffect(Unit) { firstCardFocus.requestFocus() }

    Column(
        modifier
            .fillMaxSize()
            .background(LynkColors.Background)
            .padding(horizontal = 48.dp, vertical = 27.dp),
    ) {
        LynkHeader(host, paired?.name)

        Spacer(Modifier.height(32.dp))

        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(32.dp)) {
            HomeCard(
                title = stringResource(R.string.home_games_title),
                body = stringResource(if (paired == null) R.string.home_games_empty else R.string.home_games_ready),
                tag = HomeTags.GamesCard,
                onClick = onOpenGames,
                modifier = Modifier.weight(1f).focusRequester(firstCardFocus),
            )
            HomeCard(
                title = stringResource(R.string.home_pc_title),
                body = if (paired == null) {
                    stringResource(R.string.pc_not_connected)
                } else {
                    stringResource(R.string.pc_connected_as, paired.name, stateLabel(host.state))
                },
                tag = HomeTags.PcCard,
                onClick = onOpenPc,
                modifier = Modifier.weight(1f),
            )
            HomeCard(
                title = stringResource(R.string.home_settings_title),
                body = when (exportState) {
                    ExportState.Idle -> stringResource(R.string.home_settings_body)
                    ExportState.Working -> stringResource(R.string.export_working)
                    ExportState.Failed -> stringResource(R.string.export_failed)
                },
                actionLabel = when (exportState) {
                    ExportState.Failed -> stringResource(R.string.retry)
                    else -> stringResource(R.string.export_diagnostics)
                },
                tag = HomeTags.HelpCard,
                onClick = onExportDiagnostics,
                modifier = Modifier.weight(1f),
            )
        }

        Spacer(Modifier.height(32.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
            LynkButton(stringResource(R.string.quality_title), onClick = onOpenQuality)
            LynkButton(stringResource(R.string.controller_button), onClick = onOpenController)
            val name = stringResource(
                when (language) {
                    AppLanguage.System -> R.string.language_system
                    AppLanguage.Czech -> R.string.language_czech
                    AppLanguage.English -> R.string.language_english
                },
            )
            LynkButton(stringResource(R.string.language_button, name), onClick = onChangeLanguage)
        }

        if (notice != null) {
            Spacer(Modifier.height(24.dp))
            Text(
                stringResource(
                    when (notice) {
                        Notice.Unpaired -> R.string.notice_unpaired
                        Notice.IdentityChanged -> R.string.notice_identity
                        Notice.Sleeping -> R.string.notice_sleeping
                    },
                ),
                fontSize = 20.sp, color = LynkColors.StatusProgress,
            )
        }

        Spacer(Modifier.weight(1f))
        Text(
            stringResource(R.string.version_label, versionName),
            style = MaterialTheme.typography.bodySmall,
            color = LynkColors.TextSecondary,
        )
    }
}

@Composable
private fun HomeCard(
    title: String,
    body: String,
    tag: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    actionLabel: String? = null,
) {
    Surface(
        onClick = onClick,
        modifier = modifier
            .height(220.dp)
            .testTag(tag),
        shape = ClickableSurfaceDefaults.shape(RoundedCornerShape(16.dp)),
        colors = ClickableSurfaceDefaults.colors(
            containerColor = LynkColors.Card,
            focusedContainerColor = LynkColors.CardFocused,
            pressedContainerColor = LynkColors.CardFocused,
            contentColor = LynkColors.TextPrimary,
            focusedContentColor = LynkColors.TextPrimary,
        ),
        // Full-perimeter border plus scale: visible even for users who cannot rely on color.
        border = ClickableSurfaceDefaults.border(
            border = Border(BorderStroke(2.dp, LynkColors.CardBorder), shape = RoundedCornerShape(16.dp)),
            focusedBorder = Border(BorderStroke(4.dp, LynkColors.FocusRing), shape = RoundedCornerShape(16.dp)),
        ),
        scale = ClickableSurfaceDefaults.scale(focusedScale = 1.08f),
    ) {
        Column(Modifier.padding(24.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text(title, fontSize = 26.sp, fontWeight = FontWeight.SemiBold)
            Text(body, fontSize = 18.sp, color = LynkColors.TextSecondary)
            if (actionLabel != null) {
                Spacer(Modifier.weight(1f))
                Text(actionLabel, fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
            }
        }
    }
}

@Composable
fun stateLabel(state: HostState): String = stringResource(
    when (state) {
        HostState.Offline -> R.string.state_offline
        HostState.Starting -> R.string.state_starting
        HostState.Ready -> R.string.state_ready
        HostState.Streaming -> R.string.state_streaming
        HostState.Error -> R.string.state_error
    },
)
