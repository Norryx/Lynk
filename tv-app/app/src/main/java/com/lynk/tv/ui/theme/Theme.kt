package com.lynk.tv.ui.theme

import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.darkColorScheme

/** Flat colors only. Focus is shown by a full border plus scale, never by color alone. */
object LynkColors {
    val Background = Color(0xFF12161C)
    val Card = Color(0xFF1E252E)
    val CardFocused = Color(0xFF2A3441)
    val CardBorder = Color(0xFF3A4554)
    val FocusRing = Color(0xFFFFFFFF)
    val TextPrimary = Color(0xFFF2F5F9)
    val TextSecondary = Color(0xFFB4BFCC)
    val StatusOffline = Color(0xFF9AA5B1)
    val StatusProgress = Color(0xFFE5B84B)
    val StatusOk = Color(0xFF5BD18A)
    val StatusError = Color(0xFFFF7B72)
}

@Composable
fun LynkTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = darkColorScheme(
            background = LynkColors.Background,
            surface = LynkColors.Card,
            onSurface = LynkColors.TextPrimary,
            onBackground = LynkColors.TextPrimary,
        ),
        content = content,
    )
}
