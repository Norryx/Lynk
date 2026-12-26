package com.lynk.mobile.ui

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Card
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import com.lynk.mobile.R
import com.lynk.tv.DiscoverUi
import com.lynk.tv.ManualError
import com.lynk.tv.ManualUi
import com.lynk.tv.discovery.DiscoveredHost
import com.lynk.tv.host.HostState
import com.lynk.tv.pairing.PairedHost
import com.lynk.tv.pairing.PairingFailure
import com.lynk.tv.pairing.PairingState
import com.lynk.tv.readiness.DecoderResult
import com.lynk.tv.readiness.GamepadResult
import com.lynk.tv.readiness.NetworkResult
import com.lynk.tv.readiness.ReadinessUi
import com.lynk.tv.wake.WakeState
import kotlinx.coroutines.delay

@Composable
fun DiscoverScreen(
    state: DiscoverUi,
    onSelect: (DiscoveredHost) -> Unit,
    onSearchAgain: () -> Unit,
    onManual: () -> Unit,
    onBack: () -> Unit,
) = Page(stringResource(R.string.discover_title), onBack) {
    state.hosts.forEach { host ->
        Card({ onSelect(host) }, Modifier.fillMaxWidth()) {
            Column(Modifier.padding(16.dp)) {
                Text(host.serviceName, style = MaterialTheme.typography.titleLarge)
                Text(host.address, color = LynkColors.TextSecondary)
            }
        }
    }
    if (state.searching) {
        Body(stringResource(R.string.discover_searching))
        LinearProgressIndicator(Modifier.fillMaxWidth())
    } else {
        if (state.hosts.isEmpty()) {
            Text(stringResource(R.string.discover_empty_title), style = MaterialTheme.typography.titleLarge)
            Body(stringResource(R.string.discover_empty_body))
        }
        OtherButton(stringResource(R.string.discover_search_again), onSearchAgain)
    }
    OtherButton(stringResource(R.string.discover_enter_address), onManual)
}

@Composable
fun ManualScreen(state: ManualUi, onConnect: (String) -> Unit, onBack: () -> Unit) = Page(stringResource(R.string.manual_title), onBack) {
    var text by rememberSaveable { mutableStateOf("") }
    val error = state.error?.let {
        stringResource(
            when (it) {
                ManualError.Invalid -> R.string.manual_error_invalid
                ManualError.Unreachable -> R.string.manual_error_unreachable
                ManualError.NotLynk -> R.string.manual_error_not_lynk
            },
        )
    }
    OutlinedTextField(
        text, { text = it }, Modifier.fillMaxWidth(),
        label = { Text(stringResource(R.string.manual_title)) },
        supportingText = { Text(error ?: stringResource(R.string.manual_hint)) },
        isError = error != null,
        singleLine = true,
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, imeAction = ImeAction.Go),
        keyboardActions = KeyboardActions(onGo = { onConnect(text) }),
    )
    MainButton(stringResource(if (state.busy) R.string.manual_checking else R.string.manual_connect), enabled = !state.busy) { onConnect(text) }
}

@Composable
fun PairingScreen(pcName: String, state: PairingState?, onRetry: () -> Unit, onDone: () -> Unit, onBack: () -> Unit) =
    Page(stringResource(R.string.pairing_title), onBack) {
        when (state) {
            null, PairingState.Connecting -> {
                Body(stringResource(R.string.pairing_connecting))
                LinearProgressIndicator(Modifier.fillMaxWidth())
            }
            is PairingState.ShowCode -> {
                Text(
                    state.code.chunked(3).joinToString(" "), Modifier.align(Alignment.CenterHorizontally),
                    color = LynkColors.Accent, style = MaterialTheme.typography.displayMedium,
                    fontFamily = FontFamily.Monospace, fontWeight = FontWeight.Bold,
                )
                Body(stringResource(R.string.pairing_code_help))
                val left by produceState(secondsLeft(state.deadlineMs), state.deadlineMs) {
                    while (true) { value = secondsLeft(state.deadlineMs); delay(500) }
                }
                Body(stringResource(R.string.pairing_seconds_left, left))
                OtherButton(stringResource(R.string.cancel), onBack)
            }
            is PairingState.Paired -> {
                Body(stringResource(R.string.pairing_done, pcName), LynkColors.Ok)
                MainButton(stringResource(R.string.done), onClick = onDone)
            }
            PairingState.Rejected -> Outcome(R.string.pairing_rejected, onRetry)
            PairingState.Expired -> Outcome(R.string.pairing_expired, onRetry)
            is PairingState.Failed -> Outcome(
                when (state.reason) {
                    PairingFailure.Unreachable -> R.string.pairing_failed_unreachable
                    PairingFailure.IdentityError -> R.string.pairing_failed_identity
                    PairingFailure.RateLimited -> R.string.pairing_failed_rate
                    PairingFailure.Protocol -> R.string.pairing_failed_protocol
                },
                onRetry,
            )
        }
    }

@Composable
private fun Outcome(text: Int, onRetry: () -> Unit) {
    Body(stringResource(text), LynkColors.Error)
    MainButton(stringResource(R.string.retry), onClick = onRetry)
}

private fun secondsLeft(deadlineMs: Long): Int = ((deadlineMs - System.nanoTime() / 1_000_000) / 1000).toInt().coerceAtLeast(0)

@Composable
fun PairedScreen(pc: PairedHost, state: HostState, onReadiness: () -> Unit, onForget: () -> Unit, onBack: () -> Unit) =
    Page(stringResource(R.string.paired_title), onBack) {
        Text(pc.name, style = MaterialTheme.typography.headlineMedium)
        Body(stateLabel(state), stateColor(state))
        Body(stringResource(R.string.paired_address, "${pc.address}:${pc.port}"))
        OtherButton(stringResource(R.string.paired_readiness), onReadiness)
        OtherButton(stringResource(R.string.paired_forget), onForget)
    }

@Composable
fun ReadinessScreen(state: ReadinessUi, onCheckAgain: () -> Unit, onContinue: () -> Unit) =
    Page(stringResource(R.string.readiness_done_title), onContinue) {
        val network = state.network
        Check(
            stringResource(R.string.readiness_network), network != null, network is NetworkResult.Reached,
            if (network is NetworkResult.Reached) stringResource(R.string.readiness_network_ms, network.milliseconds)
            else stringResource(R.string.readiness_network_failed),
            if (network == NetworkResult.NoAnswer) stringResource(R.string.readiness_network_failed_hint) else null,
        )
        Check(
            stringResource(R.string.readiness_decoder), state.decoder != null, state.decoder == DecoderResult.Hevc,
            stringResource(
                when (state.decoder) {
                    DecoderResult.Hevc -> R.string.readiness_decoder_hevc
                    DecoderResult.H264 -> R.string.readiness_decoder_h264
                    else -> R.string.readiness_decoder_none
                },
            ),
            when (state.decoder) {
                DecoderResult.H264 -> stringResource(R.string.readiness_decoder_h264_hint)
                DecoderResult.None -> stringResource(R.string.readiness_decoder_none_hint)
                else -> null
            },
        )
        val pad = state.gamepad
        // Playing without a controller is fine here: the stream shows buttons on the screen.
        Check(
            stringResource(R.string.readiness_gamepad), pad != null, true,
            if (pad is GamepadResult.Connected) pad.name else stringResource(R.string.readiness_gamepad_none),
            if (pad == GamepadResult.None) stringResource(R.string.readiness_gamepad_none_hint) else null,
        )
        MainButton(stringResource(R.string.readiness_continue), onClick = onContinue)
        if (state.finished) OtherButton(stringResource(R.string.library_check_again), onCheckAgain)
    }

@Composable
private fun Check(title: String, finished: Boolean, good: Boolean, result: String, hint: String?) = Card(Modifier.fillMaxWidth()) {
    Column(Modifier.padding(16.dp)) {
        Text(title, style = MaterialTheme.typography.titleMedium)
        if (!finished) {
            Text(stringResource(R.string.readiness_running), color = LynkColors.TextSecondary)
        } else {
            Text(result, color = if (good) LynkColors.Ok else LynkColors.Progress)
            hint?.let { Text(it, color = LynkColors.TextSecondary) }
        }
    }
}

@Composable
fun WakeScreen(pcName: String, canWake: Boolean, state: WakeState, onWake: () -> Unit, onBack: () -> Unit) = Page(
    stringResource(
        when (state) {
            is WakeState.Waking, WakeState.Awake -> R.string.wake_waking_title
            WakeState.TimedOut -> R.string.wake_timeout_title
            else -> R.string.wake_asleep_title
        },
        pcName,
    ),
    onBack,
) {
    when {
        !canWake -> Body(stringResource(R.string.wake_unknown_body))
        state is WakeState.Waking -> {
            Body(stringResource(R.string.wake_waking_body, state.elapsedSeconds))
            LinearProgressIndicator(Modifier.fillMaxWidth())
        }
        state == WakeState.Awake -> LinearProgressIndicator(Modifier.fillMaxWidth())
        else -> {
            Body(
                stringResource(
                    when (state) {
                        WakeState.TimedOut -> R.string.wake_timeout_body
                        WakeState.SendFailed -> R.string.wake_send_failed
                        else -> R.string.wake_asleep_body
                    },
                ),
            )
            MainButton(stringResource(if (state == WakeState.Asleep) R.string.wake_button else R.string.wake_again), onClick = onWake)
        }
    }
}
