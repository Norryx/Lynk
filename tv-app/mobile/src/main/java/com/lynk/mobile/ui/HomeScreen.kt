package com.lynk.mobile.ui

import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Card
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import com.lynk.mobile.R
import com.lynk.tv.AppLanguage
import com.lynk.tv.ExportState
import com.lynk.tv.Notice
import com.lynk.tv.host.HostSnapshot
import com.lynk.tv.host.HostState
import com.lynk.tv.pairing.PairedHost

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

fun stateColor(state: HostState): Color = when (state) {
    HostState.Offline -> LynkColors.Offline
    HostState.Starting -> LynkColors.Progress
    HostState.Ready, HostState.Streaming -> LynkColors.Ok
    HostState.Error -> LynkColors.Error
}

@Composable
fun HomeScreen(
    host: HostSnapshot,
    paired: PairedHost?,
    notice: Notice?,
    export: ExportState,
    version: String,
    language: AppLanguage,
    onGames: () -> Unit,
    onPc: () -> Unit,
    onQuality: () -> Unit,
    onExport: () -> Unit,
    onLanguage: () -> Unit,
) = Page(stringResource(R.string.app_name), onBack = null) {
    Image(painterResource(R.drawable.logo), contentDescription = null, Modifier.size(72.dp).align(Alignment.CenterHorizontally))
    notice?.let {
        Body(
            stringResource(
                when (it) {
                    Notice.Unpaired -> R.string.notice_unpaired
                    Notice.IdentityChanged -> R.string.notice_identity
                    Notice.Sleeping -> R.string.notice_sleeping
                },
            ),
            LynkColors.Progress,
        )
    }
    if (paired == null) {
        Body(stringResource(R.string.home_connect_body))
        MainButton(stringResource(R.string.home_connect), onClick = onPc)
    } else {
        Card(onPc, Modifier.fillMaxWidth()) {
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(stringResource(R.string.home_pc), color = LynkColors.TextSecondary, style = MaterialTheme.typography.labelLarge)
                Text(paired.name, style = MaterialTheme.typography.headlineSmall)
                Text(stateLabel(host.state), color = stateColor(host.state))
            }
        }
        MainButton(stringResource(R.string.home_open_games), onClick = onGames)
    }
    OtherButton(stringResource(R.string.open_settings), onQuality)
    OtherButton(
        stringResource(
            when (export) {
                ExportState.Idle -> R.string.export_diagnostics
                ExportState.Working -> R.string.export_working
                ExportState.Failed -> R.string.export_failed
            },
        ),
        onExport,
    )
    val name = when (language) {
        AppLanguage.System -> stringResource(R.string.language_system)
        AppLanguage.Czech -> "Čeština"
        AppLanguage.English -> "English"
    }
    TextButton(onLanguage, Modifier.align(Alignment.CenterHorizontally)) { Text(stringResource(R.string.language_button, name)) }
    Text(
        stringResource(R.string.version_label, version), Modifier.align(Alignment.CenterHorizontally),
        color = LynkColors.TextSecondary, style = MaterialTheme.typography.bodySmall,
    )
}
