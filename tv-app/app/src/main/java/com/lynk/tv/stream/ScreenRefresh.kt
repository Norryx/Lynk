package com.lynk.tv.stream

import android.content.Context
import android.hardware.display.DisplayManager
import android.view.Display
import kotlin.math.roundToInt

/** The highest refresh rate any mode of the TV's screen offers, or null when the screen cannot be read. */
fun screenRefreshHz(context: Context): Int? =
    context.getSystemService(DisplayManager::class.java)?.getDisplay(Display.DEFAULT_DISPLAY)
        ?.supportedModes?.maxOfOrNull { it.refreshRate }?.roundToInt()
