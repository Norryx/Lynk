package com.lynk.tv.ui.quality

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import com.lynk.tv.NetworkCheck
import com.lynk.tv.QualityUi
import com.lynk.tv.R
import com.lynk.tv.stream.LinkType
import com.lynk.tv.stream.StreamQuality
import com.lynk.tv.stream.VideoCodec
import com.lynk.tv.stream.VideoFps
import com.lynk.tv.stream.VideoResolution
import com.lynk.tv.ui.LynkButton
import com.lynk.tv.ui.RequestFocusWhenChanged
import com.lynk.tv.ui.theme.LynkColors

@Composable
fun QualityScreen(
    state: QualityUi,
    onChoose: (Int?) -> Unit,
    onCodec: (VideoCodec) -> Unit,
    onResolution: (VideoResolution) -> Unit,
    onFps: (VideoFps) -> Unit,
    onCheckAgain: () -> Unit,
    onRecord: (Boolean) -> Unit,
    onBack: () -> Unit,
) {
    val first = remember { FocusRequester() }
    RequestFocusWhenChanged(Unit, first)

    Column(
        Modifier.fillMaxSize().background(LynkColors.Background).verticalScroll(rememberScrollState()).padding(start = 48.dp, end = 48.dp, top = 28.dp, bottom = 27.dp),
        verticalArrangement = Arrangement.spacedBy(20.dp),
    ) {
        Text(stringResource(R.string.quality_title), style = MaterialTheme.typography.headlineMedium, color = LynkColors.TextPrimary)

        val link = stringResource(
            when (state.link) {
                LinkType.Ethernet -> R.string.quality_link_cable
                LinkType.Wifi5 -> R.string.quality_link_wifi5
                LinkType.Wifi24 -> R.string.quality_link_wifi24
                LinkType.Unknown -> R.string.quality_link_unknown
            },
        )
        val status = when (state.check) {
            NetworkCheck.Running -> stringResource(R.string.quality_checking)
            NetworkCheck.Failed -> stringResource(R.string.quality_failed)
            NetworkCheck.NoPc -> stringResource(R.string.quality_no_pc)
            NetworkCheck.Idle -> state.measuredMbps?.let { stringResource(R.string.quality_measured, it) }.orEmpty()
        }
        Text(link, fontSize = 20.sp, color = LynkColors.TextPrimary)
        Text(status, fontSize = 18.sp, color = LynkColors.TextSecondary)
        if (state.link == LinkType.Wifi24) {
            Text(stringResource(R.string.quality_hint_wifi24), fontSize = 18.sp, color = LynkColors.StatusProgress)
        }

        LynkButton(
            label(stringResource(R.string.quality_auto), state.chosenMbps == null),
            onClick = { onChoose(null) },
            modifier = Modifier.focusRequester(first),
            supporting = stringResource(R.string.quality_recommended, state.recommendedMbps),
        )
        StreamQuality.PRESETS.chunked(4).forEach { row ->
            Row(horizontalArrangement = Arrangement.spacedBy(20.dp)) {
                row.forEach { mbps ->
                    LynkButton(
                        label(stringResource(R.string.quality_value, mbps), state.chosenMbps == mbps),
                        onClick = { onChoose(mbps) },
                    )
                }
            }
        }
        Text(stringResource(R.string.quality_resolution), fontSize = 18.sp, color = LynkColors.TextSecondary)
        Row(horizontalArrangement = Arrangement.spacedBy(20.dp)) {
            VideoResolution.entries.forEach { resolution ->
                val name = stringResource(
                    when (resolution) {
                        VideoResolution.FullHd -> R.string.quality_full_hd
                        VideoResolution.QuadHd -> R.string.quality_quad_hd
                    },
                )
                LynkButton(label(name, state.resolution == resolution), onClick = { onResolution(resolution) })
            }
        }
        Text(stringResource(R.string.quality_fps), fontSize = 18.sp, color = LynkColors.TextSecondary)
        Row(horizontalArrangement = Arrangement.spacedBy(20.dp)) {
            VideoFps.entries.forEach { fps ->
                LynkButton(
                    label(stringResource(R.string.quality_fps_value, fps.value), state.fps == fps),
                    onClick = { onFps(fps) },
                )
            }
        }
        Text(stringResource(R.string.quality_codec), fontSize = 18.sp, color = LynkColors.TextSecondary)
        Row(horizontalArrangement = Arrangement.spacedBy(20.dp)) {
            VideoCodec.entries.forEach { codec ->
                val name = stringResource(
                    when (codec) {
                        VideoCodec.H264 -> R.string.quality_codec_h264
                        VideoCodec.Hevc -> R.string.quality_codec_hevc
                        VideoCodec.Av1 -> R.string.quality_codec_av1
                    },
                )
                LynkButton(label(name, state.codec == codec), onClick = { onCodec(codec) })
            }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(20.dp)) {
            LynkButton(
                stringResource(if (state.check == NetworkCheck.Failed) R.string.retry else R.string.quality_check_again),
                onClick = onCheckAgain,
            )
            LynkButton(
                stringResource(if (state.record) R.string.quality_log_on else R.string.quality_log_off),
                onClick = { onRecord(!state.record) },
            )
            LynkButton(stringResource(R.string.quality_back), onClick = onBack)
        }
    }
}

@Composable
private fun label(text: String, selected: Boolean): String =
    if (selected) stringResource(R.string.quality_selected, text) else text
