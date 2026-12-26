package com.lynk.tv.diagnostics

import android.view.KeyEvent
import android.view.MotionEvent

/** One thing a controller can do that the check asks for. [label] is shown as is: these are the printed names. */
enum class PadButton(val label: String, val keyCode: Int) {
    A("A", KeyEvent.KEYCODE_BUTTON_A),
    B("B", KeyEvent.KEYCODE_BUTTON_B),
    X("X", KeyEvent.KEYCODE_BUTTON_X),
    Y("Y", KeyEvent.KEYCODE_BUTTON_Y),
    LeftBumper("LB", KeyEvent.KEYCODE_BUTTON_L1),
    RightBumper("RB", KeyEvent.KEYCODE_BUTTON_R1),
    LeftStick("L3", KeyEvent.KEYCODE_BUTTON_THUMBL),
    RightStick("R3", KeyEvent.KEYCODE_BUTTON_THUMBR),
    Start("Start", KeyEvent.KEYCODE_BUTTON_START),
    Select("Select", KeyEvent.KEYCODE_BUTTON_SELECT),
    DpadUp("Up", KeyEvent.KEYCODE_DPAD_UP),
    DpadDown("Down", KeyEvent.KEYCODE_DPAD_DOWN),
    DpadLeft("Left", KeyEvent.KEYCODE_DPAD_LEFT),
    DpadRight("Right", KeyEvent.KEYCODE_DPAD_RIGHT),
}

/** What the controller reports right now. Sticks and triggers run from -1 to 1 and 0 to 1. */
data class PadReading(
    val leftX: Float = 0f, val leftY: Float = 0f,
    val rightX: Float = 0f, val rightY: Float = 0f,
    val leftTrigger: Float = 0f, val rightTrigger: Float = 0f,
)

/** The result of a check: buttons held now, buttons seen at least once, and the latest stick and trigger values. */
data class ProbeState(
    val held: Set<PadButton> = emptySet(),
    val seen: Set<PadButton> = emptySet(),
    val reading: PadReading = PadReading(),
    /** True once any trigger or stick moved clearly, so the user can tell "never moved" from "moved to zero". */
    val sticksMoved: Boolean = false,
    val triggersMoved: Boolean = false,
) {
    val complete: Boolean get() = seen.size == PadButton.entries.size && sticksMoved && triggersMoved
}

/** Turns raw key and motion events into a [ProbeState]. Pure, so it is tested without a controller. */
class ControllerProbe {
    var state = ProbeState()
        private set

    /** Returns true when the key is one a controller sends and was recorded. */
    fun onKey(keyCode: Int, down: Boolean): Boolean {
        val button = PadButton.entries.firstOrNull { it.keyCode == keyCode } ?: return false
        state = state.copy(
            held = if (down) state.held + button else state.held - button,
            seen = if (down) state.seen + button else state.seen,
        )
        return true
    }

    /** [axis] reads one axis of the motion event; the hat reports the D-pad as an axis on many controllers. */
    fun onMotion(axis: (Int) -> Float) {
        fun pick(vararg axes: Int): Float = axes.map(axis).maxByOrNull { kotlin.math.abs(it) } ?: 0f
        val reading = PadReading(
            leftX = axis(MotionEvent.AXIS_X), leftY = axis(MotionEvent.AXIS_Y),
            rightX = pick(MotionEvent.AXIS_Z, MotionEvent.AXIS_RX), rightY = pick(MotionEvent.AXIS_RZ, MotionEvent.AXIS_RY),
            leftTrigger = pick(MotionEvent.AXIS_LTRIGGER, MotionEvent.AXIS_BRAKE),
            rightTrigger = pick(MotionEvent.AXIS_RTRIGGER, MotionEvent.AXIS_GAS),
        )
        val hatX = axis(MotionEvent.AXIS_HAT_X)
        val hatY = axis(MotionEvent.AXIS_HAT_Y)
        var held = state.held - setOf(PadButton.DpadLeft, PadButton.DpadRight, PadButton.DpadUp, PadButton.DpadDown)
        if (hatX < -HAT) held = held + PadButton.DpadLeft
        if (hatX > HAT) held = held + PadButton.DpadRight
        if (hatY < -HAT) held = held + PadButton.DpadUp
        if (hatY > HAT) held = held + PadButton.DpadDown
        state = state.copy(
            held = held,
            seen = state.seen + (held - state.held),
            reading = reading,
            sticksMoved = state.sticksMoved || listOf(reading.leftX, reading.leftY, reading.rightX, reading.rightY).any { kotlin.math.abs(it) > MOVED },
            triggersMoved = state.triggersMoved || reading.leftTrigger > MOVED || reading.rightTrigger > MOVED,
        )
    }

    fun reset() { state = ProbeState() }

    private companion object {
        const val HAT = 0.5f
        const val MOVED = 0.5f
    }
}
