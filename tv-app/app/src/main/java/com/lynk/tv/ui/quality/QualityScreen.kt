package com.lynk.tv.ui.quality

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.width
import androidx.compose.ui.Alignment
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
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

object QualityTags {
    const val Panel = "quality_panel"
    const val Done = "quality_done"
    const val Auto = "quality_auto"
    const val Check = "quality_check"
    const val Record = "quality_record"
    const val BitrateMenu = "quality_bitrate_menu"
    const val CodecMenu = "quality_codec_menu"
    const val FpsMenu = "quality_fps_menu"
    const val FpsAboveScreen = "quality_fps_above_screen"
    fun bitrate(mbps: Int) = "quality_mbps_$mbps"
    fun resolution(value: VideoResolution) = "quality_resolution_${value.name}"
    fun fps(value: VideoFps) = "quality_fps_${value.name}"
    fun codec(value: VideoCodec) = "quality_codec_${value.name}"
}

/**
 * Picture settings in a panel over the screen it was opened from. A dialog, so the D-pad cannot wander into that
 * screen, Back closes only the panel, and focus is where it was afterwards.
 */
@Composable
fun QualityPanel(
    state: QualityUi,
    onChoose: (Int?) -> Unit,
    onCodec: (VideoCodec) -> Unit,
    onResolution: (VideoResolution) -> Unit,
    onFps: (VideoFps) -> Unit,
    onCheckAgain: () -> Unit,
    onRecord: (Boolean) -> Unit,
    onClose: () -> Unit,
) {
    // The open list, if any. Back closes it first and the panel only afterwards.
    var open by remember { mutableStateOf<Menu?>(null) }
    val headers = remember { Menu.entries.associateWith { FocusRequester() } }
    fun collapse(menu: Menu) {
        // The header is always there, so focus can move before the list goes away.
        headers.getValue(menu).requestFocus()
        open = null
    }

    Dialog(onDismissRequest = { open?.let(::collapse) ?: onClose() }, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Box(Modifier.fillMaxSize().background(Color.Black.copy(alpha = 0.6f)), contentAlignment = Alignment.CenterEnd) {
            val first = remember { FocusRequester() }
            RequestFocusWhenChanged(Unit, first)

            Column(
                Modifier.width(460.dp).fillMaxHeight().background(LynkColors.Card).testTag(QualityTags.Panel)
                    .verticalScroll(rememberScrollState()).padding(horizontal = 32.dp, vertical = 27.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Text(stringResource(R.string.quality_title), fontSize = 26.sp, fontWeight = FontWeight.Bold, color = LynkColors.TextPrimary)

                Section(R.string.quality_resolution)
                val resolutions = VideoResolution.available(state.maxHeight)
                resolutions.forEach { resolution ->
                    LynkButton(
                        pictureLabel(resolution, state.fps), { onResolution(resolution) },
                        Modifier.rowEnds(0, 1).testTag(QualityTags.resolution(resolution))
                            // Focus starts on the current one, so a stray OK changes nothing.
                            .then(if (resolution == state.usedResolution) Modifier.focusRequester(first) else Modifier),
                        compact = true, selected = state.usedResolution == resolution,
                    )
                }
                if (resolutions.size < VideoResolution.entries.size) {
                    Text(stringResource(R.string.quality_resolution_limit), fontSize = 15.sp, color = LynkColors.TextSecondary)
                }

                Section(R.string.quality_fps)
                Dropdown(
                    header = stringResource(R.string.quality_fps_value, state.fps.value),
                    headerModifier = Modifier.focusRequester(headers.getValue(Menu.Fps)).testTag(QualityTags.FpsMenu),
                    headerSelected = null,
                    open = open == Menu.Fps,
                    onToggle = { open = if (open == Menu.Fps) null else Menu.Fps },
                    options = VideoFps.entries,
                    current = state.fps,
                    label = { stringResource(R.string.quality_fps_value, it.value) },
                    tag = QualityTags::fps,
                    onPick = { onFps(it); collapse(Menu.Fps) },
                )
                if (state.fps.aboveScreen(state.screenHz)) {
                    Text(
                        stringResource(R.string.quality_fps_above_screen, state.screenHz ?: 0),
                        Modifier.testTag(QualityTags.FpsAboveScreen), fontSize = 15.sp, color = LynkColors.StatusProgress,
                    )
                }

                Section(R.string.quality_bitrate)
                LynkButton(
                    stringResource(R.string.quality_auto), { onChoose(null) }, Modifier.rowEnds(0, 1).testTag(QualityTags.Auto),
                    supporting = stringResource(R.string.quality_recommended, state.recommendedMbps),
                    compact = true, selected = state.chosenMbps == null,
                )
                Dropdown(
                    header = state.chosenMbps?.let { stringResource(R.string.quality_value, it) }
                        ?: stringResource(R.string.quality_manual),
                    headerModifier = Modifier.focusRequester(headers.getValue(Menu.Bitrate)).testTag(QualityTags.BitrateMenu),
                    headerSelected = state.chosenMbps != null,
                    open = open == Menu.Bitrate,
                    onToggle = { open = if (open == Menu.Bitrate) null else Menu.Bitrate },
                    options = StreamQuality.PRESETS,
                    current = state.chosenMbps,
                    label = { stringResource(R.string.quality_value, it) },
                    tag = QualityTags::bitrate,
                    onPick = { onChoose(it); collapse(Menu.Bitrate) },
                )

                Section(R.string.quality_codec)
                Dropdown(
                    header = codecName(state.codec),
                    headerModifier = Modifier.focusRequester(headers.getValue(Menu.Codec)).testTag(QualityTags.CodecMenu),
                    headerSelected = null,
                    open = open == Menu.Codec,
                    onToggle = { open = if (open == Menu.Codec) null else Menu.Codec },
                    options = VideoCodec.entries,
                    current = state.codec,
                    label = { codecName(it) },
                    tag = QualityTags::codec,
                    onPick = { onCodec(it); collapse(Menu.Codec) },
                )

                Section(R.string.quality_network)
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
                Text(link, fontSize = 16.sp, color = LynkColors.TextPrimary)
                if (status.isNotEmpty()) Text(status, fontSize = 15.sp, color = LynkColors.TextSecondary)
                if (state.link == LinkType.Wifi24) {
                    Text(stringResource(R.string.quality_hint_wifi24), fontSize = 15.sp, color = LynkColors.StatusProgress)
                }
                LynkButton(
                    stringResource(if (state.check == NetworkCheck.Failed) R.string.retry else R.string.quality_check_again),
                    onCheckAgain, Modifier.rowEnds(0, 1).testTag(QualityTags.Check), compact = true,
                )
                LynkButton(
                    stringResource(if (state.record) R.string.quality_log_on else R.string.quality_log_off),
                    { onRecord(!state.record) }, Modifier.rowEnds(0, 1).testTag(QualityTags.Record), compact = true,
                )
                LynkButton(stringResource(R.string.quality_done), onClose, Modifier.rowEnds(0, 1).testTag(QualityTags.Done), compact = true)
            }
        }
    }
}

/** Left and right stay in their row; without this the focus jumps diagonally at a row's end. */
private fun Modifier.rowEnds(index: Int, count: Int) = focusProperties {
    if (index == 0) left = FocusRequester.Cancel
    if (index == count - 1) right = FocusRequester.Cancel
}

private enum class Menu { Fps, Bitrate, Codec }

/** "1440p • 60 FPS": the resolution together with the frame rate that is chosen. */
@Composable
fun pictureLabel(resolution: VideoResolution, fps: VideoFps): String = stringResource(
    R.string.library_picture,
    stringResource(
        when (resolution) {
            VideoResolution.FullHd -> R.string.quality_full_hd
            VideoResolution.QuadHd -> R.string.quality_quad_hd
            VideoResolution.Uhd -> R.string.quality_uhd
        },
    ),
    fps.value,
)

@Composable
private fun codecName(codec: VideoCodec): String = stringResource(
    when (codec) {
        VideoCodec.H264 -> R.string.quality_codec_h264
        VideoCodec.Hevc -> R.string.quality_codec_hevc
        VideoCodec.Av1 -> R.string.quality_codec_av1
    },
)

/**
 * A button showing the current value; OK unfolds the choices under it, inside the panel, so the D-pad keeps working.
 */
@Composable
private fun <T> Dropdown(
    header: String,
    headerModifier: Modifier,
    headerSelected: Boolean?,
    open: Boolean,
    onToggle: () -> Unit,
    options: List<T>,
    current: T?,
    label: @Composable (T) -> String,
    tag: (T) -> String,
    onPick: (T) -> Unit,
) {
    LynkButton("$header  \u25BE", onToggle, headerModifier.rowEnds(0, 1), compact = true, selected = headerSelected)
    if (!open) return
    val target = remember { FocusRequester() }
    RequestFocusWhenChanged(Unit, target)
    val focused = current ?: options.first()
    Column(Modifier.padding(start = 20.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        options.forEach { option ->
            LynkButton(
                label(option), { onPick(option) },
                Modifier.rowEnds(0, 1).testTag(tag(option)).then(if (option == focused) Modifier.focusRequester(target) else Modifier),
                compact = true, selected = option == current,
            )
        }
    }
}

@Composable
private fun Section(title: Int) =
    Text(stringResource(title), fontSize = 14.sp, fontWeight = FontWeight.SemiBold, color = LynkColors.TextSecondary)
