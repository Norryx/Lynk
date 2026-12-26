package com.lynk.mobile.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import com.lynk.mobile.R
import com.lynk.tv.NetworkCheck
import com.lynk.tv.QualityUi
import com.lynk.tv.stream.LinkType
import com.lynk.tv.stream.StreamQuality
import com.lynk.tv.stream.VideoCodec
import com.lynk.tv.stream.VideoFps
import com.lynk.tv.stream.VideoResolution

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun QualitySheet(
    state: QualityUi,
    onBitrate: (Int?) -> Unit,
    onCodec: (VideoCodec) -> Unit,
    onResolution: (VideoResolution) -> Unit,
    onDeviceSize: () -> Unit,
    onFps: (VideoFps) -> Unit,
    onCheckAgain: () -> Unit,
    onRecord: (Boolean) -> Unit,
    onStats: (Boolean) -> Unit,
    onClose: () -> Unit,
) = ModalBottomSheet(onClose, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true), containerColor = LynkColors.Card) {
    QualityContent(state, onBitrate, onCodec, onResolution, onDeviceSize, onFps, onCheckAgain, onRecord, onStats)
}

@Composable
fun QualityContent(
    state: QualityUi,
    onBitrate: (Int?) -> Unit,
    onCodec: (VideoCodec) -> Unit,
    onResolution: (VideoResolution) -> Unit,
    onDeviceSize: () -> Unit,
    onFps: (VideoFps) -> Unit,
    onCheckAgain: () -> Unit,
    onRecord: (Boolean) -> Unit,
    onStats: (Boolean) -> Unit,
) = Column(
    Modifier.verticalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 24.dp),
    verticalArrangement = Arrangement.spacedBy(8.dp),
) {
    Text(stringResource(R.string.quality_title), style = MaterialTheme.typography.headlineSmall)

    // Null stands for the size of the device's own screen. It comes first because only it fills the whole screen.
    val own = state.deviceSize?.let { "${it.width} x ${it.height}" }.orEmpty()
    val ownLabel = stringResource(R.string.quality_device_size, own)
    Choice<VideoResolution?>(
        stringResource(R.string.quality_resolution),
        (if (state.deviceSizeReady == true) listOf(null) else emptyList()) + VideoResolution.available(state.maxHeight),
        if (state.usesDeviceSize) null else state.usedResolution,
        { it?.let { fixed -> "${fixed.height}p" } ?: ownLabel },
        { if (it == null) onDeviceSize() else onResolution(it) },
    )
    if (state.deviceSizeReady == false) Body(stringResource(R.string.quality_device_size_locked, own))
    Choice(stringResource(R.string.quality_fps), VideoFps.available(state.screenHz), state.usedFps, { "${it.value} FPS" }, onFps)
    val automatic = stringResource(R.string.quality_auto)
    Choice(
        stringResource(R.string.quality_bitrate), listOf<Int?>(null) + StreamQuality.PRESETS, state.chosenMbps,
        { if (it == null) "$automatic (${state.recommendedMbps} Mbps)" else "$it Mbps" }, onBitrate,
    )
    Choice(
        stringResource(R.string.quality_codec), VideoCodec.entries, state.codec,
        {
            when (it) {
                VideoCodec.H264 -> "H.264"
                VideoCodec.Hevc -> "HEVC"
                VideoCodec.Av1 -> "AV1"
            }
        },
        onCodec,
    )

    Text(stringResource(R.string.quality_network), style = MaterialTheme.typography.titleMedium)
    Body(
        stringResource(
            when (state.link) {
                LinkType.Ethernet -> R.string.quality_link_cable
                LinkType.Wifi5 -> R.string.quality_link_wifi5
                LinkType.Wifi24 -> R.string.quality_link_wifi24
                LinkType.Unknown -> R.string.quality_link_unknown
            },
        ),
    )
    if (state.link == LinkType.Wifi24) Body(stringResource(R.string.quality_hint_wifi24), LynkColors.Progress)
    val measured = state.measuredMbps
    when (state.check) {
        NetworkCheck.Running -> Body(stringResource(R.string.quality_checking))
        NetworkCheck.Failed -> Body(stringResource(R.string.quality_failed), LynkColors.Error)
        NetworkCheck.NoPc -> Body(stringResource(R.string.quality_no_pc))
        NetworkCheck.Idle -> if (measured != null) Body(stringResource(R.string.quality_measured, measured))
    }
    if (state.check != NetworkCheck.Running) OtherButton(stringResource(R.string.quality_check_again), onCheckAgain)

    Toggle(stringResource(R.string.quality_stats), state.statsOverlay, onStats)
    Toggle(stringResource(R.string.quality_log), state.record, onRecord)
}

@Composable
private fun <T> Choice(title: String, options: List<T>, chosen: T, label: (T) -> String, onChoose: (T) -> Unit) {
    Text(title, style = MaterialTheme.typography.titleMedium)
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        options.forEach { FilterChip(it == chosen, { onChoose(it) }, { Text(label(it)) }) }
    }
}

@Composable
private fun Toggle(text: String, checked: Boolean, onChange: (Boolean) -> Unit) = Row(
    Modifier.fillMaxWidth().toggleable(checked, role = Role.Switch, onValueChange = onChange).padding(vertical = 8.dp),
    horizontalArrangement = Arrangement.spacedBy(16.dp), verticalAlignment = Alignment.CenterVertically,
) {
    Text(text, Modifier.weight(1f))
    Switch(checked, onCheckedChange = null)
}
