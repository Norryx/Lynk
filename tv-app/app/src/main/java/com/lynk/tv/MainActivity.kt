package com.lynk.tv

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.viewModels
import androidx.compose.runtime.getValue
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.lynk.tv.ui.home.HomeScreen
import com.lynk.tv.ui.theme.LynkTheme
import kotlinx.coroutines.launch

class MainActivity : ComponentActivity() {
    private val container get() = (application as TvApplication).container
    private val viewModel: HomeViewModel by viewModels { HomeViewModel.Factory(container) }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                viewModel.shareUris.collect { uri ->
                    startActivity(
                        container.diagnostics.shareIntent(uri, getString(R.string.export_share_title)),
                    )
                }
            }
        }

        setContent {
            LynkTheme {
                val host by viewModel.host.collectAsStateWithLifecycle()
                val export by viewModel.export.collectAsStateWithLifecycle()
                HomeScreen(
                    host = host,
                    exportState = export,
                    versionName = BuildConfig.VERSION_NAME + " (" + BuildConfig.GIT_SHA + ")",
                    onExportDiagnostics = viewModel::exportDiagnostics,
                )
            }
        }
    }
}
