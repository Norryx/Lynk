package com.lynk.tv.ui.wake

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import com.lynk.tv.R
import com.lynk.tv.ui.LynkButton
import com.lynk.tv.ui.RequestFocusWhenChanged
import com.lynk.tv.ui.theme.LynkColors
import com.lynk.tv.wake.WakeState

/** Shown when the paired PC does not answer. The TV cannot tell asleep from off or unplugged, so it does not claim to. */
@Composable
fun WakeScreen(pcName: String, canWake: Boolean, state: WakeState, onWake: () -> Unit, onBack: () -> Unit) {
    val focus = remember { FocusRequester() }
    val waking = state is WakeState.Waking
    RequestFocusWhenChanged(waking to canWake, focus)

    Column(
        Modifier.fillMaxSize().background(LynkColors.Background).padding(start = 48.dp, end = 48.dp, top = 28.dp, bottom = 27.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(24.dp, Alignment.CenterVertically),
    ) {
        Text(
            stringResource(
                when (state) {
                    is WakeState.Waking -> R.string.wake_waking_title
                    WakeState.TimedOut -> R.string.wake_timeout_title
                    else -> R.string.wake_asleep_title
                },
                pcName,
            ),
            fontSize = 34.sp, fontWeight = FontWeight.Bold, color = LynkColors.TextPrimary, textAlign = TextAlign.Center,
        )
        Text(
            when {
                !canWake -> stringResource(R.string.wake_unknown_body)
                state is WakeState.Waking -> stringResource(R.string.wake_waking_body, state.elapsedSeconds)
                state == WakeState.TimedOut -> stringResource(R.string.wake_timeout_body)
                state == WakeState.SendFailed -> stringResource(R.string.wake_send_failed)
                else -> stringResource(R.string.wake_asleep_body)
            },
            fontSize = 20.sp, color = LynkColors.TextSecondary, textAlign = TextAlign.Center,
            modifier = Modifier.widthIn(max = 700.dp),
        )
        Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
            when {
                waking -> LynkButton(stringResource(R.string.wake_cancel), onClick = onBack, modifier = Modifier.focusRequester(focus))
                canWake -> {
                    LynkButton(
                        stringResource(if (state == WakeState.Asleep) R.string.wake_button else R.string.wake_again),
                        onClick = onWake, modifier = Modifier.focusRequester(focus),
                    )
                    LynkButton(stringResource(R.string.wake_back), onClick = onBack)
                }
                else -> LynkButton(stringResource(R.string.wake_back), onClick = onBack, modifier = Modifier.focusRequester(focus))
            }
        }
    }
}
