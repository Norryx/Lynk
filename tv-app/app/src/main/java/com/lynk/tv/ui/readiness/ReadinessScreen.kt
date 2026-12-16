package com.lynk.tv.ui.readiness

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import com.lynk.tv.R
import com.lynk.tv.readiness.DecoderResult
import com.lynk.tv.readiness.GamepadResult
import com.lynk.tv.readiness.NetworkResult
import com.lynk.tv.readiness.ReadinessUi
import com.lynk.tv.stream.LinkType
import com.lynk.tv.ui.LynkButton
import com.lynk.tv.ui.RequestFocusWhenChanged
import com.lynk.tv.ui.theme.LynkColors

object ReadinessTags {
    const val Network = "readiness_network"
    const val Decoder = "readiness_decoder"
    const val Gamepad = "readiness_gamepad"
    const val Continue = "readiness_continue"
    const val Again = "readiness_again"
}

private data class Line(val value: String, val color: Color, val hint: String? = null)

@Composable
fun ReadinessScreen(pcName: String, state: ReadinessUi, onContinue: () -> Unit, onCheckAgain: () -> Unit) {
    val primary = remember { FocusRequester() }
    val failed = state.network == NetworkResult.NoAnswer
    // A failed check moves focus to "Check again"; otherwise OK just carries on.
    RequestFocusWhenChanged(failed, primary)

    Column(
        Modifier.fillMaxSize().background(LynkColors.Background).padding(start = 48.dp, end = 48.dp, top = 20.dp, bottom = 27.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(12.dp, Alignment.CenterVertically),
    ) {
        Text(
            stringResource(if (state.finished) R.string.readiness_done_title else R.string.readiness_title),
            fontSize = 30.sp, fontWeight = FontWeight.Bold, color = LynkColors.TextPrimary,
        )
        Text(stringResource(R.string.readiness_between, pcName), fontSize = 16.sp, color = LynkColors.TextSecondary)

        val running = Line(stringResource(R.string.readiness_running), LynkColors.TextSecondary)
        CheckRow(stringResource(R.string.readiness_network), ReadinessTags.Network, networkLine(state.network) ?: running)
        CheckRow(stringResource(R.string.readiness_decoder), ReadinessTags.Decoder, decoderLine(state.decoder) ?: running)
        CheckRow(stringResource(R.string.readiness_gamepad), ReadinessTags.Gamepad, gamepadLine(state.gamepad) ?: running)

        Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
            LynkButton(
                stringResource(R.string.readiness_continue), onContinue,
                Modifier.testTag(ReadinessTags.Continue).then(if (failed) Modifier else Modifier.focusRequester(primary)),
            )
            if (state.finished) {
                LynkButton(
                    stringResource(R.string.quality_check_again), onCheckAgain,
                    Modifier.testTag(ReadinessTags.Again).then(if (failed) Modifier.focusRequester(primary) else Modifier),
                )
            }
        }
    }
}

@Composable
private fun networkLine(result: NetworkResult?): Line? = when (result) {
    null -> null
    NetworkResult.NoAnswer -> Line(
        stringResource(R.string.readiness_network_failed), LynkColors.StatusError, stringResource(R.string.readiness_network_failed_hint),
    )
    is NetworkResult.Reached -> Line(
        stringResource(R.string.readiness_network_ms, result.milliseconds.toInt()),
        if (result.link == LinkType.Wifi24) LynkColors.StatusProgress else LynkColors.StatusOk,
        if (result.link == LinkType.Wifi24) stringResource(R.string.quality_hint_wifi24) else null,
    )
}

@Composable
private fun decoderLine(result: DecoderResult?): Line? = when (result) {
    null -> null
    DecoderResult.Hevc -> Line(stringResource(R.string.readiness_decoder_hevc), LynkColors.StatusOk)
    DecoderResult.H264 -> Line(stringResource(R.string.readiness_decoder_h264), LynkColors.StatusProgress, stringResource(R.string.readiness_decoder_h264_hint))
    DecoderResult.None -> Line(stringResource(R.string.readiness_decoder_none), LynkColors.StatusError, stringResource(R.string.readiness_decoder_none_hint))
}

@Composable
private fun gamepadLine(result: GamepadResult?): Line? = when (result) {
    null -> null
    is GamepadResult.Connected -> Line(result.name, LynkColors.StatusOk)
    GamepadResult.None -> Line(
        stringResource(R.string.readiness_gamepad_none), LynkColors.StatusProgress, stringResource(R.string.readiness_gamepad_none_hint),
    )
}

@Composable
private fun CheckRow(title: String, tag: String, line: Line) {
    val shape = RoundedCornerShape(12.dp)
    Column(
        Modifier.width(720.dp).background(LynkColors.Card, shape).border(1.dp, LynkColors.CardBorder, shape)
            .padding(horizontal = 20.dp, vertical = 10.dp).testTag(tag),
    ) {
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(16.dp)) {
            Text(title, Modifier.weight(1f), fontSize = 18.sp, color = LynkColors.TextPrimary)
            Text(line.value, Modifier.width(320.dp), fontSize = 18.sp, fontWeight = FontWeight.SemiBold, color = line.color, textAlign = TextAlign.End, maxLines = 2)
        }
        line.hint?.let { Text(it, fontSize = 14.sp, color = LynkColors.TextSecondary) }
    }
}
