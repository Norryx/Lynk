package com.lynk.tv.stream

import android.preference.PreferenceManager
import com.lynk.tv.logging.FileLogSink
import java.io.File
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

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
    }
}
