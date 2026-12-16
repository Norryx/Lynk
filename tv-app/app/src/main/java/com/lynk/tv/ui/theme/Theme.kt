package com.lynk.tv.ui.theme

import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.darkColorScheme

/** Flat colors only. Focus is shown by a full border plus scale, never by color alone. */
object LynkColors {
    val Background = Color(0xFF0B0F17)
    val Card = Color(0xFF131A27)
    val CardFocused = Color(0xFF1E293B)
    val CardBorder = Color(0xFF273244)
    val FocusRing = Color(0xFF38BDF8)
    val TextPrimary = Color(0xFFF1F5F9)
    val TextSecondary = Color(0xFFA5B4C8)
    val StatusOffline = Color(0xFF94A3B8)
    val StatusProgress = Color(0xFFFBBF24)
    val StatusOk = Color(0xFF34D399)
    val StatusError = Color(0xFFFB7185)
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
