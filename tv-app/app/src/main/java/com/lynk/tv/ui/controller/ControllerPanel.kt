package com.lynk.tv.ui.controller

import android.hardware.input.InputManager
import android.view.InputDevice
import android.view.MotionEvent
import androidx.compose.foundation.background
import androidx.compose.foundation.focusable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.compose.ui.window.DialogWindowProvider
import androidx.tv.material3.Text
import com.lynk.tv.R
import com.lynk.tv.diagnostics.ControllerProbe
import com.lynk.tv.diagnostics.PadButton
import com.lynk.tv.diagnostics.ProbeState
import com.lynk.tv.ui.theme.LynkColors
import java.util.Locale

object ControllerTags {
    const val Panel = "controller_panel"
    const val NoPad = "controller_none"
    const val Done = "controller_done"
}

/** Names of the gamepads Android lists, in the order it lists them. */
fun gamepadNames(): List<String> = InputDevice.getDeviceIds().asSequence()
    .mapNotNull { InputDevice.getDevice(it) }
    .filter { !it.isVirtual && it.supportsSource(InputDevice.SOURCE_GAMEPAD) && it.supportsSource(InputDevice.SOURCE_JOYSTICK) }
    .map { it.name }
    .toList()

/**
 * A live check of the connected controller: which buttons arrive, how far the sticks and triggers move. Everything the
 * controller sends is shown instead of acted on, so a button that does nothing in a game can be told from one that is
 * not sent at all. Back closes it, as it does with the picture panel.
 */
@Composable
fun ControllerPanel(
    onClose: () -> Unit,
    pads: () -> List<String> = ::gamepadNames,
) {
    val probe = remember { ControllerProbe() }
    var state by remember { mutableStateOf(ProbeState()) }
    var names by remember { mutableStateOf(pads()) }

    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        val focus = remember { FocusRequester() }
        LaunchedEffect(Unit) { focus.requestFocus() }
        ListenForPads(onChange = { names = pads() })
        MotionFromWindow { event ->
            probe.onMotion { axis -> event.getAxisValue(axis) }
            state = probe.state
        }

        Box(Modifier.fillMaxSize().background(Color.Black.copy(alpha = 0.6f)), contentAlignment = Alignment.CenterEnd) {
            Column(
                Modifier.width(560.dp).fillMaxHeight().background(LynkColors.Card).testTag(ControllerTags.Panel)
                    .focusRequester(focus)
                    .onPreviewKeyEvent { event ->
                        val down = event.type == KeyEventType.KeyDown
                        val handled = probe.onKey(event.nativeKeyEvent.keyCode, down) || (!down && event.type != KeyEventType.KeyUp)
                        state = probe.state
                        // Buttons are recorded and swallowed, so A does not press anything underneath. Back still closes.
                        handled && event.nativeKeyEvent.keyCode != android.view.KeyEvent.KEYCODE_BACK
                    }
                    .focusable()
                    .verticalScroll(rememberScrollState()).padding(horizontal = 32.dp, vertical = 27.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Text(stringResource(R.string.controller_title), fontSize = 26.sp, fontWeight = FontWeight.Bold, color = LynkColors.TextPrimary)

                if (names.isEmpty()) {
                    Text(
                        stringResource(R.string.controller_none), Modifier.testTag(ControllerTags.NoPad),
                        fontSize = 18.sp, color = LynkColors.StatusProgress,
                    )
                } else {
                    names.forEach { Text(it, fontSize = 18.sp, color = LynkColors.TextPrimary) }
                    Text(stringResource(R.string.controller_hint), fontSize = 15.sp, color = LynkColors.TextSecondary)

                    Text(stringResource(R.string.controller_buttons, state.seen.size, PadButton.entries.size), fontSize = 18.sp, color = LynkColors.TextPrimary)
                    Text(
                        PadButton.entries.joinToString("   ") { button ->
                            when (button) {
                                in state.held -> "[${button.label}]"
                                in state.seen -> button.label
                                else -> "·"
                            }
                        },
                        fontSize = 20.sp, color = LynkColors.TextPrimary,
                    )
                    Text(stringResource(R.string.controller_legend), fontSize = 14.sp, color = LynkColors.TextSecondary)

                    val r = state.reading
                    Text(stringResource(R.string.controller_left_stick, r.leftX.fmt(), r.leftY.fmt()), fontSize = 18.sp, color = LynkColors.TextPrimary)
                    Text(stringResource(R.string.controller_right_stick, r.rightX.fmt(), r.rightY.fmt()), fontSize = 18.sp, color = LynkColors.TextPrimary)
                    Text(stringResource(R.string.controller_triggers, r.leftTrigger.fmt(), r.rightTrigger.fmt()), fontSize = 18.sp, color = LynkColors.TextPrimary)

                    Text(
                        stringResource(if (state.complete) R.string.controller_all_ok else R.string.controller_keep_going),
                        fontSize = 18.sp, color = if (state.complete) LynkColors.TextPrimary else LynkColors.TextSecondary,
                    )
                }
                Text(stringResource(R.string.controller_back), Modifier.testTag(ControllerTags.Done), fontSize = 15.sp, color = LynkColors.TextSecondary)
            }
        }
    }
}

private fun Float.fmt(): String = String.format(Locale.US, "%.2f", this)

/** The dialog's window gets the joystick events; Compose has no callback for them. */
@Composable
private fun MotionFromWindow(onMotion: (MotionEvent) -> Unit) {
    val view = LocalView.current
    DisposableEffect(view) {
        val window = (view.parent as? DialogWindowProvider)?.window
        val target = window?.decorView
        target?.setOnGenericMotionListener { _, event ->
            if (event.source and InputDevice.SOURCE_JOYSTICK == InputDevice.SOURCE_JOYSTICK && event.action == MotionEvent.ACTION_MOVE) {
                onMotion(event)
                true
            } else {
                false
            }
        }
        onDispose { target?.setOnGenericMotionListener(null) }
    }
}

/** Calls [onChange] when a controller is plugged in, switched on or removed. */
@Composable
private fun ListenForPads(onChange: () -> Unit) {
    val context = LocalContext.current
    DisposableEffect(Unit) {
        val manager = context.getSystemService(InputManager::class.java)
        val listener = object : InputManager.InputDeviceListener {
            override fun onInputDeviceAdded(deviceId: Int) = onChange()
            override fun onInputDeviceRemoved(deviceId: Int) = onChange()
            override fun onInputDeviceChanged(deviceId: Int) = onChange()
        }
        manager?.registerInputDeviceListener(listener, null)
        onDispose { manager?.unregisterInputDeviceListener(listener) }
    }
}
