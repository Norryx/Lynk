package com.lynk.tv.ui.pairing

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.ui.Alignment
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import com.lynk.tv.DiscoverUi
import com.lynk.tv.HostTarget
import com.lynk.tv.ManualError
import com.lynk.tv.ManualUi
import com.lynk.tv.R
import com.lynk.tv.discovery.DiscoveredHost
import com.lynk.tv.pairing.PairedHost
import com.lynk.tv.pairing.PairingFailure
import com.lynk.tv.pairing.PairingState
import com.lynk.tv.ui.LynkButton
import com.lynk.tv.ui.RequestFocusWhenChanged
import com.lynk.tv.ui.theme.LynkColors
import kotlinx.coroutines.delay

object PairingTags {
    const val SearchAgain = "discover_search_again"
    const val EnterAddress = "discover_enter_address"
    const val HostPrefix = "discover_host_"
    const val ManualField = "manual_field"
    const val ManualConnect = "manual_connect"
    const val Code = "pairing_code"
    const val Cancel = "pairing_cancel"
    const val Forget = "paired_forget"
    const val Readiness = "paired_readiness"
}

@Composable
private fun Page(title: String, modifier: Modifier = Modifier, content: @Composable () -> Unit) {
    val shape = RoundedCornerShape(24.dp)
    Box(
        modifier.fillMaxSize().background(LynkColors.Background).padding(start = 48.dp, end = 48.dp, top = 16.dp, bottom = 27.dp),
        contentAlignment = Alignment.Center,
    ) {
        Column(
            Modifier.width(864.dp).background(LynkColors.Card.copy(alpha = 0.55f), shape).border(1.dp, LynkColors.CardBorder, shape)
                .verticalScroll(rememberScrollState()).padding(horizontal = 40.dp, vertical = 24.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            Text(title, fontSize = 30.sp, fontWeight = FontWeight.Bold, color = LynkColors.TextPrimary)
            content()
        }
    }
}

@Composable
private fun Body(text: String, modifier: Modifier = Modifier) =
    Text(text, fontSize = 20.sp, color = LynkColors.TextSecondary, modifier = modifier)

@Composable
fun DiscoverScreen(
    state: DiscoverUi,
    onSelect: (DiscoveredHost) -> Unit,
    onSearchAgain: () -> Unit,
    onEnterAddress: () -> Unit,
) {
    val first = remember { FocusRequester() }
    // Focus the first host when one appears, otherwise the manual fallback, so a remote works at once.
    RequestFocusWhenChanged(state.hosts.isEmpty(), first)

    Page(stringResource(R.string.discover_title)) {
        when {
            // A plain Column (not lazy): the list is short, and its items must exist when focus is requested.
            state.hosts.isNotEmpty() -> Column(verticalArrangement = Arrangement.spacedBy(16.dp)) {
                state.hosts.forEach { host ->
                    LynkButton(
                        text = host.serviceName,
                        supporting = host.address,
                        onClick = { onSelect(host) },
                        modifier = Modifier
                            .width(520.dp)
                            .testTag(PairingTags.HostPrefix + host.serviceName)
                            .then(if (host == state.hosts.first()) Modifier.focusRequester(first) else Modifier),
                    )
                }
            }
            state.searching -> Body(stringResource(R.string.discover_searching))
            else -> {
                Text(stringResource(R.string.discover_empty_title), fontSize = 26.sp, fontWeight = FontWeight.SemiBold, color = LynkColors.TextPrimary)
                Body(stringResource(R.string.discover_empty_body), Modifier.fillMaxWidth())
            }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
            LynkButton(
                stringResource(R.string.discover_enter_address), onEnterAddress,
                Modifier.testTag(PairingTags.EnterAddress).then(if (state.hosts.isEmpty()) Modifier.focusRequester(first) else Modifier),
            )
            LynkButton(stringResource(R.string.discover_search_again), onSearchAgain, Modifier.testTag(PairingTags.SearchAgain))
        }
    }
}

@Composable
fun ManualScreen(state: ManualUi, onConnect: (String) -> Unit) {
    var text by remember { mutableStateOf("") }
    val field = remember { FocusRequester() }
    LaunchedEffect(Unit) { runCatching { field.requestFocus() } }
    var focused by remember { mutableStateOf(false) }

    Page(stringResource(R.string.manual_title)) {
        Body(stringResource(R.string.manual_hint), Modifier.fillMaxWidth())
        BasicTextField(
            value = text,
            onValueChange = { text = it },
            singleLine = true,
            textStyle = TextStyle(color = LynkColors.TextPrimary, fontSize = 28.sp, fontFamily = FontFamily.Monospace),
            cursorBrush = SolidColor(LynkColors.FocusRing),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, imeAction = ImeAction.Go),
            keyboardActions = KeyboardActions(onGo = { onConnect(text) }),
            modifier = Modifier
                .width(520.dp)
                .focusRequester(field)
                .onFocusChanged { focused = it.isFocused }
                .testTag(PairingTags.ManualField)
                .background(LynkColors.Card, RoundedCornerShape(12.dp))
                .border(
                    BorderStroke(if (focused) 4.dp else 2.dp, if (focused) LynkColors.FocusRing else LynkColors.CardBorder),
                    RoundedCornerShape(12.dp),
                )
                .padding(20.dp),
        )
        when {
            state.busy -> Body(stringResource(R.string.manual_checking))
            state.error == ManualError.Invalid -> ErrorText(stringResource(R.string.manual_error_invalid))
            state.error == ManualError.Unreachable -> ErrorText(stringResource(R.string.manual_error_unreachable))
            state.error == ManualError.NotLynk -> ErrorText(stringResource(R.string.manual_error_not_lynk))
        }
        LynkButton(stringResource(R.string.manual_connect), { onConnect(text) }, Modifier.testTag(PairingTags.ManualConnect))
    }
}

@Composable
private fun ErrorText(text: String) = Text(text, fontSize = 20.sp, color = LynkColors.StatusError, modifier = Modifier.fillMaxWidth())

@Composable
fun PairingScreen(target: HostTarget, state: PairingState?, onCancel: () -> Unit, onTryAgain: () -> Unit, onDone: () -> Unit) {
    val primary = remember { FocusRequester() }
    RequestFocusWhenChanged(state?.javaClass, primary)

    Page(stringResource(R.string.pairing_title)) {
        when (state) {
            null, PairingState.Connecting -> {
                Body(stringResource(R.string.pairing_connecting))
                LynkButton(stringResource(R.string.cancel), onCancel, Modifier.focusRequester(primary).testTag(PairingTags.Cancel))
            }
            is PairingState.ShowCode -> {
                Text(
                    state.code.chunked(3).joinToString(" "),
                    fontSize = 80.sp, fontWeight = FontWeight.Bold, fontFamily = FontFamily.Monospace,
                    color = LynkColors.FocusRing,
                    modifier = Modifier.background(LynkColors.Background, RoundedCornerShape(16.dp))
                        .padding(horizontal = 28.dp, vertical = 4.dp).testTag(PairingTags.Code),
                )
                Body(stringResource(R.string.pairing_code_help), Modifier.fillMaxWidth())
                val left by produceState(secondsLeft(state.deadlineMs), state.deadlineMs) {
                    while (true) { value = secondsLeft(state.deadlineMs); delay(500) }
                }
                Body(stringResource(R.string.pairing_seconds_left, left))
                LynkButton(stringResource(R.string.cancel), onCancel, Modifier.focusRequester(primary).testTag(PairingTags.Cancel))
            }
            is PairingState.Paired -> {
                Body(stringResource(R.string.pairing_done, target.name))
                LynkButton(stringResource(R.string.done), onDone, Modifier.focusRequester(primary))
            }
            PairingState.Rejected -> Outcome(stringResource(R.string.pairing_rejected), primary, onTryAgain, onCancel)
            PairingState.Expired -> Outcome(stringResource(R.string.pairing_expired), primary, onTryAgain, onCancel)
            is PairingState.Failed -> Outcome(
                stringResource(
                    when (state.reason) {
                        PairingFailure.Unreachable -> R.string.pairing_failed_unreachable
                        PairingFailure.IdentityError -> R.string.pairing_failed_identity
                        PairingFailure.RateLimited -> R.string.pairing_failed_rate
                        PairingFailure.Protocol -> R.string.pairing_failed_protocol
                    },
                ),
                primary, onTryAgain, onCancel,
            )
        }
    }
}

private fun secondsLeft(deadlineMs: Long): Int = (((deadlineMs - System.nanoTime() / 1_000_000) / 1000).toInt()).coerceAtLeast(0)

@Composable
private fun Outcome(message: String, primary: FocusRequester, onTryAgain: () -> Unit, onBack: () -> Unit) {
    ErrorText(message)
    Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
        LynkButton(stringResource(R.string.pairing_try_again), onTryAgain, Modifier.focusRequester(primary))
        LynkButton(stringResource(R.string.back), onBack, Modifier.testTag(PairingTags.Cancel))
    }
}

@Composable
fun PairedScreen(host: PairedHost, statusLabel: String, onForget: () -> Unit, onBack: () -> Unit, onCheckReadiness: () -> Unit = {}) {
    val first = remember { FocusRequester() }
    LaunchedEffect(Unit) { runCatching { first.requestFocus() } }
    Page(stringResource(R.string.paired_title)) {
        Text(host.name, fontSize = 32.sp, fontWeight = FontWeight.SemiBold, color = LynkColors.TextPrimary)
        Body(statusLabel)
        Body(stringResource(R.string.paired_address, "${host.address}:${host.port}"))
        Spacer(Modifier.height(8.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
            LynkButton(stringResource(R.string.back), onBack, Modifier.focusRequester(first))
            LynkButton(stringResource(R.string.paired_readiness), onCheckReadiness, Modifier.testTag(PairingTags.Readiness))
            LynkButton(stringResource(R.string.paired_forget), onForget, Modifier.testTag(PairingTags.Forget))
        }
    }
}
