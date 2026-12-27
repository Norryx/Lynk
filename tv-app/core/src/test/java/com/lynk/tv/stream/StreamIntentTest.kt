package com.lynk.tv.stream

import android.preference.PreferenceManager
import android.view.InputDevice
import com.limelight.LynkDesktopLegend
import com.lynk.tv.logging.FileLogSink
import java.io.File
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.InputDeviceBuilder

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class StreamIntentTest {
    @Test
    fun the_phone_does_not_vibrate_for_the_game_even_with_buttons_on_the_screen() {
        val context = RuntimeEnvironment.getApplication()
        val engine = MoonlightEngine(context, StreamRecorder(FileLogSink(File(context.filesDir, "logs"))))
        val target = StreamTarget("192.168.1.5", 47984, StreamApp(1, "Doom", false), "uuid", "PC", byteArrayOf(1))

        engine.streamIntent(target, 20, record = false, video = QualitySettings(), touchControls = true)

        val settings = PreferenceManager.getDefaultSharedPreferences(context)
        assertTrue(settings.getBoolean("checkbox_show_onscreen_controls", false))
        assertFalse(settings.getBoolean("checkbox_vibrate_osc", true))
        assertFalse(settings.getBoolean("checkbox_vibrate_fallback", true))
        assertFalse(settings.getBoolean("checkbox_mouse_emulation", true)) // games use Start themselves
        assertFalse(settings.getBoolean("lynk_mouse_from_start", false))
        assertFalse(settings.getBoolean("checkbox_gamepad_touchpad_as_mouse", false))
    }

    @Test
    fun the_desktop_explains_the_connected_gamepad_and_a_game_does_not() {
        val context = RuntimeEnvironment.getApplication()
        val engine = MoonlightEngine(context, StreamRecorder(FileLogSink(File(context.filesDir, "logs"))))
        fun legend(desktop: Boolean) = engine.streamIntent(
            StreamTarget("192.168.1.5", 47984, StreamApp(1, "x", false), "uuid", "PC", byteArrayOf(1), desktop = desktop),
            20, record = false, video = QualitySettings(),
        ).getStringExtra(LynkDesktopLegend.EXTRA_MOUSE)
        assertNull(legend(desktop = true)) // no gamepad, nothing to explain

        shadowOf(context.getSystemService(android.hardware.input.InputManager::class.java)).addInputDevice(
            InputDeviceBuilder.newBuilder().setId(1).setName("DualSense").setVendorId(0x054c).setSources(InputDevice.SOURCE_GAMEPAD or InputDevice.SOURCE_JOYSTICK).build(),
        )
        assertTrue(legend(desktop = true)!!.contains("Options"))
        assertNull(legend(desktop = false))
    }

    @Test
    fun the_desktop_gets_a_mouse_instead_of_game_buttons() {
        val context = RuntimeEnvironment.getApplication()
        val engine = MoonlightEngine(context, StreamRecorder(FileLogSink(File(context.filesDir, "logs"))))
        val target = StreamTarget("192.168.1.5", 47984, StreamApp(1, "Windows desktop", false), "uuid", "PC", byteArrayOf(1), desktop = true)

        engine.streamIntent(target, 20, record = false, video = QualitySettings(), touchControls = true)

        val settings = PreferenceManager.getDefaultSharedPreferences(context)
        assertTrue(settings.getBoolean("checkbox_mouse_emulation", false))
        assertTrue(settings.getBoolean("lynk_mouse_from_start", false))
        assertTrue(settings.getBoolean("checkbox_gamepad_touchpad_as_mouse", false))
        assertFalse(settings.getBoolean("checkbox_show_onscreen_controls", true))
    }
}
