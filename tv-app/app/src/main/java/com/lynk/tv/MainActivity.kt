package com.lynk.tv

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.activity.viewModels
import androidx.compose.runtime.getValue
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.ui.home.HomeScreen
import com.lynk.tv.ui.library.LaunchScreen
import com.lynk.tv.ui.library.LibraryScreen
import com.lynk.tv.ui.home.stateLabel
import com.lynk.tv.ui.pairing.DiscoverScreen
import com.lynk.tv.ui.pairing.ManualScreen
import com.lynk.tv.ui.pairing.PairedScreen
import com.lynk.tv.ui.pairing.PairingScreen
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
                val screen by viewModel.screen.collectAsStateWithLifecycle()
                val paired by viewModel.paired.collectAsStateWithLifecycle()
                val notice by viewModel.notice.collectAsStateWithLifecycle()
                val discover by viewModel.discover.collectAsStateWithLifecycle()
                val manual by viewModel.manual.collectAsStateWithLifecycle()
                val pairing by viewModel.pairing.collectAsStateWithLifecycle()
                val library by viewModel.library.collectAsStateWithLifecycle()
                val launch by viewModel.launch.collectAsStateWithLifecycle()

                BackHandler(enabled = screen != Screen.Home) { viewModel.back() }

                when (val current = screen) {
                    Screen.Home -> HomeScreen(
                        host = host,
                        paired = paired,
                        notice = notice,
                        exportState = export,
                        versionName = BuildConfig.VERSION_NAME + " (" + BuildConfig.GIT_SHA + ")",
                        onOpenGames = viewModel::openLibrary,
                        onOpenPc = viewModel::openPc,
                        onExportDiagnostics = viewModel::exportDiagnostics,
                    )
                    Screen.Discover -> DiscoverScreen(
                        state = discover,
                        onSelect = viewModel::selectHost,
                        onSearchAgain = viewModel::startDiscovery,
                        onEnterAddress = viewModel::openManual,
                    )
                    Screen.Manual -> ManualScreen(manual, onConnect = viewModel::submitManual)
                    is Screen.Pairing -> PairingScreen(
                        target = current.target,
                        state = pairing,
                        onCancel = viewModel::back,
                        onTryAgain = viewModel::retryPairing,
                        onDone = viewModel::finishPairing,
                    )
                    Screen.Library ->
                        if (launch is LaunchUi.Idle) {
                            LibraryScreen(library, onLaunch = viewModel::launchGame, onRetry = viewModel::loadLibrary, onBack = viewModel::back)
                        } else {
                            LaunchScreen(launch, onCancel = viewModel::backToLibrary, onRetry = viewModel::retryLaunch, onBackToLibrary = viewModel::backToLibrary)
                        }
                    Screen.Paired -> paired?.let {
                        PairedScreen(it, stateLabel(host.state), onForget = viewModel::forget, onBack = viewModel::back)
                    }
                }
            }
        }
    }
}
