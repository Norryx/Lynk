package com.lynk.tv.ui

import android.content.Context
import android.hardware.input.InputManager
import android.text.format.DateFormat
import android.view.InputDevice
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Text
import com.lynk.tv.R
import com.lynk.tv.host.HostSnapshot
import com.lynk.tv.host.HostState
import com.lynk.tv.ui.home.stateLabel
import com.lynk.tv.ui.theme.LynkColors
import java.util.Date
import kotlinx.coroutines.delay

/** The bar every screen starts with: logo, the PC and its state, the connected gamepad and the time. */
@Composable
fun LynkHeader(host: HostSnapshot, pcName: String?, modifier: Modifier = Modifier) {
    val color = when (host.state) {
        HostState.Offline -> LynkColors.StatusOffline
        HostState.Starting -> LynkColors.StatusProgress
        HostState.Ready, HostState.Streaming -> LynkColors.StatusOk
        HostState.Error -> LynkColors.StatusError
    }
    Row(modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(16.dp)) {
        Image(painterResource(R.drawable.logo), contentDescription = null, Modifier.size(40.dp))
        Text(stringResource(R.string.home_title), fontSize = 24.sp, fontWeight = FontWeight.Bold, color = LynkColors.TextPrimary)
        Spacer(Modifier.width(8.dp))
        // The text carries the state; the dot and its color are decoration only.
        val state = stateLabel(host.state)
        Chip(if (pcName == null) state else stringResource(R.string.header_pc_state, pcName, state), dot = color)
        Spacer(Modifier.weight(1f))
        gamepadName()?.let { Chip(it) }
        Text(clock(), fontSize = 16.sp, color = LynkColors.TextSecondary)
    }
}

@Composable
private fun Chip(text: String, dot: androidx.compose.ui.graphics.Color? = null) {
    Row(
        Modifier.background(LynkColors.Card, CircleShape).border(1.dp, LynkColors.CardBorder, CircleShape)
            .padding(horizontal = 16.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (dot != null) Spacer(Modifier.size(10.dp).background(dot, CircleShape))
        Text(text, Modifier.widthIn(max = 420.dp), fontSize = 16.sp, color = LynkColors.TextPrimary, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

private fun connectedGamepad(): String? = InputDevice.getDeviceIds().asSequence()
    .mapNotNull { InputDevice.getDevice(it) }
    // A real pad has sticks too; some TVs list a search or remote service with gamepad buttons only.
    .firstOrNull { !it.isVirtual && it.supportsSource(InputDevice.SOURCE_GAMEPAD) && it.supportsSource(InputDevice.SOURCE_JOYSTICK) }
    ?.name

@Composable
private fun gamepadName(): String? {
    var name by remember { mutableStateOf(connectedGamepad()) }
    val context = LocalContext.current
    DisposableEffect(context) {
        val input = context.getSystemService(Context.INPUT_SERVICE) as InputManager
        val listener = object : InputManager.InputDeviceListener {
            override fun onInputDeviceAdded(deviceId: Int) { name = connectedGamepad() }
            override fun onInputDeviceRemoved(deviceId: Int) { name = connectedGamepad() }
            override fun onInputDeviceChanged(deviceId: Int) { name = connectedGamepad() }
        }
        input.registerInputDeviceListener(listener, null)
        onDispose { input.unregisterInputDeviceListener(listener) }
    }
    return name
}

@Composable
private fun clock(): String {
    val context = LocalContext.current
    val format = remember(context) { DateFormat.getTimeFormat(context) }
    val time by produceState(format.format(Date()), format) {
        while (true) {
            delay(10_000)
            value = format.format(Date())
        }
    }
    return time
}
