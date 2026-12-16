package com.lynk.tv.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.border
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Border
import androidx.tv.material3.ClickableSurfaceDefaults
import androidx.tv.material3.Surface
import androidx.tv.material3.Text
import com.lynk.tv.ui.theme.LynkColors

/**
 * Moves focus to [requester] whenever [key] changes. The target may not be attached yet when the
 * screen content has just been swapped for another state, and an early request fails silently, so
 * this retries over the next few frames until the request is accepted.
 */
@Composable
fun RequestFocusWhenChanged(key: Any?, requester: FocusRequester) {
    LaunchedEffect(key) {
        repeat(20) {
            withFrameNanos { }
            if (runCatching { requester.requestFocus() }.getOrDefault(false)) return@LaunchedEffect
        }
    }
}

/** Focusable action. Focus is a full border plus scale so it never depends on color alone. */
@Composable
fun LynkButton(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    supporting: String? = null,
    /** Smaller, for narrow panels. */
    compact: Boolean = false,
    /** Null for an action; for one choice of several, whether it is the current one (filled, not only recoloured). */
    selected: Boolean? = null,
) {
    val filled = selected == true
    val shape = RoundedCornerShape(12.dp)
    // Drawn from the real focus state: a button focused programmatically right after a screen swap
    // was seen to be focused (accessibility confirmed) without the Surface painting its own ring.
    var focused by remember { mutableStateOf(false) }
    Surface(
        onClick = onClick,
        modifier = modifier
            .then(if (selected != null) Modifier.semantics { this.selected = selected } else Modifier)
            .onFocusChanged { focused = it.isFocused }
            // White on a filled button: an accent ring would vanish into the fill.
            .then(if (focused) Modifier.border(BorderStroke(4.dp, if (filled) LynkColors.TextPrimary else LynkColors.FocusRing), shape) else Modifier),
        shape = ClickableSurfaceDefaults.shape(shape),
        colors = ClickableSurfaceDefaults.colors(
            containerColor = if (filled) LynkColors.FocusRing else LynkColors.Card,
            focusedContainerColor = if (filled) LynkColors.FocusRing else LynkColors.CardFocused,
            pressedContainerColor = if (filled) LynkColors.FocusRing else LynkColors.CardFocused,
            contentColor = if (filled) LynkColors.Background else LynkColors.TextPrimary,
            focusedContentColor = if (filled) LynkColors.Background else LynkColors.TextPrimary,
        ),
        border = ClickableSurfaceDefaults.border(
            border = Border(BorderStroke(2.dp, LynkColors.CardBorder), shape = shape),
            // Same as unfocused: the focus ring is drawn by the modifier above, so it is never doubled.
            focusedBorder = Border(BorderStroke(2.dp, LynkColors.CardBorder), shape = shape),
        ),
        // No scaling: the ring is drawn outside the Surface and would not follow a scaled body.
        scale = ClickableSurfaceDefaults.scale(focusedScale = 1f),
    ) {
        Column(
            Modifier.padding(horizontal = if (compact) 14.dp else 28.dp, vertical = if (compact) 9.dp else 16.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            Text(text, fontSize = if (compact) 16.sp else 22.sp, fontWeight = FontWeight.SemiBold)
            if (supporting != null) Text(supporting, fontSize = 16.sp, color = LynkColors.TextSecondary)
        }
    }
}
