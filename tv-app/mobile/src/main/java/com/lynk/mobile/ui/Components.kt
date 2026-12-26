package com.lynk.mobile.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.lynk.mobile.R

/** The same flat colors as the TV app. */
object LynkColors {
    val Background = Color(0xFF0B0F17)
    val Card = Color(0xFF131A27)
    val CardHigh = Color(0xFF1E293B)
    val Accent = Color(0xFF38BDF8)
    val TextPrimary = Color(0xFFF1F5F9)
    val TextSecondary = Color(0xFFA5B4C8)
    val Offline = Color(0xFF94A3B8)
    val Progress = Color(0xFFFBBF24)
    val Ok = Color(0xFF34D399)
    val Error = Color(0xFFFB7185)
}

@Composable
fun LynkTheme(content: @Composable () -> Unit) = MaterialTheme(
    colorScheme = darkColorScheme(
        primary = LynkColors.Accent,
        onPrimary = LynkColors.Background,
        secondaryContainer = LynkColors.CardHigh,
        onSecondaryContainer = LynkColors.TextPrimary,
        background = LynkColors.Background,
        onBackground = LynkColors.TextPrimary,
        surface = LynkColors.Background,
        onSurface = LynkColors.TextPrimary,
        onSurfaceVariant = LynkColors.TextSecondary,
        surfaceContainer = LynkColors.Card,
        surfaceContainerLow = LynkColors.Card,
        surfaceContainerHigh = LynkColors.CardHigh,
        surfaceContainerHighest = LynkColors.Card,
        outline = LynkColors.TextSecondary,
        error = LynkColors.Error,
    ),
    content = content,
)

/** A screen with a title bar. Its content scrolls, so nothing is lost on a phone held sideways or with large text. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun Page(
    title: String,
    onBack: (() -> Unit)?,
    actions: @Composable RowScope.() -> Unit = {},
    scroll: Boolean = true,
    content: @Composable ColumnScope.() -> Unit,
) {
    Scaffold(
        topBar = {
            TopAppBar(
                title = { Text(title, maxLines = 1, overflow = TextOverflow.Ellipsis) },
                navigationIcon = { if (onBack != null) TextButton(onBack) { Text(stringResource(R.string.back)) } },
                actions = actions,
            )
        },
    ) { inner ->
        Box(Modifier.fillMaxSize().padding(inner).imePadding(), contentAlignment = Alignment.TopCenter) {
            val column = if (scroll) Modifier.widthIn(max = 600.dp).verticalScroll(rememberScrollState()) else Modifier
            Column(column.fillMaxWidth().padding(16.dp), verticalArrangement = Arrangement.spacedBy(16.dp), content = content)
        }
    }
}

@Composable
fun Body(text: String, color: Color = LynkColors.TextSecondary) = Text(text, color = color, style = MaterialTheme.typography.bodyLarge)

private val fullWidth = Modifier.fillMaxWidth().heightIn(min = 52.dp)

@Composable
fun MainButton(text: String, enabled: Boolean = true, onClick: () -> Unit) = Button(onClick, fullWidth, enabled) { Text(text) }

@Composable
fun OtherButton(text: String, onClick: () -> Unit) = OutlinedButton(onClick, fullWidth) { Text(text) }
