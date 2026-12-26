package com.lynk.tv.controller

import android.view.KeyEvent
import android.view.MotionEvent
import com.lynk.tv.diagnostics.ControllerProbe
import com.lynk.tv.diagnostics.PadButton
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ControllerProbeTest {
    private fun axes(vararg values: Pair<Int, Float>): (Int) -> Float = { axis -> values.toMap()[axis] ?: 0f }

    @Test
    fun aButtonIsHeldWhileDownAndRemainsSeenAfterRelease() {
        val probe = ControllerProbe()
        assertTrue(probe.onKey(KeyEvent.KEYCODE_BUTTON_A, true))
        assertEquals(setOf(PadButton.A), probe.state.held)
        probe.onKey(KeyEvent.KEYCODE_BUTTON_A, false)
        assertEquals(emptySet<PadButton>(), probe.state.held)
        assertEquals(setOf(PadButton.A), probe.state.seen)
    }

    @Test
    fun keysThatAreNotControllerButtonsAreIgnored() {
        val probe = ControllerProbe()
        assertFalse(probe.onKey(KeyEvent.KEYCODE_BACK, true))
        assertFalse(probe.onKey(KeyEvent.KEYCODE_ENTER, true))
        assertEquals(emptySet<PadButton>(), probe.state.seen)
    }

    @Test
    fun theHatCountsAsTheDpadAndReleases() {
        val probe = ControllerProbe()
        probe.onMotion(axes(MotionEvent.AXIS_HAT_X to -1f))
        assertEquals(setOf(PadButton.DpadLeft), probe.state.held)
        probe.onMotion(axes())
        assertEquals(emptySet<PadButton>(), probe.state.held)
        assertEquals(setOf(PadButton.DpadLeft), probe.state.seen)
    }

    @Test
    fun sticksAndTriggersAreReadFromEitherAxisSet() {
        val probe = ControllerProbe()
        probe.onMotion(axes(MotionEvent.AXIS_X to 0.9f, MotionEvent.AXIS_RX to -0.7f, MotionEvent.AXIS_GAS to 1f))
        val reading = probe.state.reading
        assertEquals(0.9f, reading.leftX, 0f)
        assertEquals(-0.7f, reading.rightX, 0f)
        assertEquals(1f, reading.rightTrigger, 0f)
        assertTrue(probe.state.sticksMoved)
        assertTrue(probe.state.triggersMoved)
    }

    @Test
    fun smallStickDriftDoesNotCountAsMoved() {
        val probe = ControllerProbe()
        probe.onMotion(axes(MotionEvent.AXIS_X to 0.1f, MotionEvent.AXIS_LTRIGGER to 0.05f))
        assertFalse(probe.state.sticksMoved)
        assertFalse(probe.state.triggersMoved)
    }

    @Test
    fun theCheckIsCompleteOnlyWhenEverythingWasSeen() {
        val probe = ControllerProbe()
        PadButton.entries.forEach { probe.onKey(it.keyCode, true) }
        assertFalse(probe.state.complete)
        probe.onMotion(axes(MotionEvent.AXIS_Y to 1f, MotionEvent.AXIS_RTRIGGER to 1f))
        assertTrue(probe.state.complete)
        probe.reset()
        assertFalse(probe.state.complete)
    }
}
