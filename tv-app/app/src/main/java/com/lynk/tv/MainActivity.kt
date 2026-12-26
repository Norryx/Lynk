package com.lynk.tv

import android.content.Context
import android.os.Bundle
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.lynk.tv.ui.LynkHeader
import com.lynk.tv.ui.theme.LynkColors
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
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
import com.lynk.tv.ui.controller.ControllerPanel
import com.lynk.tv.ui.quality.QualityPanel
import com.lynk.tv.ui.quality.pictureLabel
import com.lynk.tv.ui.readiness.ReadinessScreen
import com.lynk.tv.ui.theme.LynkTheme
import com.lynk.tv.ui.wake.WakeScreen
import kotlinx.coroutines.launch

class MainActivity : ComponentActivity() {
    private val container get() = (application as TvApplication).container
    private val viewModel: HomeViewModel by viewModels { HomeViewModel.Factory(container) }

    // The stream screen belongs to the Moonlight module. Whatever way it closes, the shell asks what to do with the game.
    private val streamScreen = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        viewModel.onStreamReturned()
    }

    override fun attachBaseContext(newBase: Context) = super.attachBaseContext(AppLanguage.wrap(newBase))

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                viewModel.streamStarts.collect { target ->
                    streamScreen.launch(container.streamEngine.streamIntent(target, viewModel.streamBitrateMbps(), viewModel.recordStream(), viewModel.videoSettings(), viewModel.statsOverlay()))
                }
            }
        }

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
                val quality by viewModel.quality.collectAsStateWithLifecycle()
                val qualityOpen by viewModel.qualityOpen.collectAsStateWithLifecycle()
                val controllerOnly by viewModel.controllerOnly.collectAsStateWithLifecycle()

                var controllerOpen by remember { mutableStateOf(false) }

                BackHandler(enabled = screen != Screen.Home) { viewModel.back() }

                if (controllerOpen) ControllerPanel(onClose = { controllerOpen = false })

                if (qualityOpen) {
                    QualityPanel(
                        quality,
                        onChoose = viewModel::chooseQuality,
                        onCodec = viewModel::chooseCodec,
                        onResolution = viewModel::chooseResolution,
                        onFps = viewModel::chooseFps,
                        onCheckAgain = viewModel::checkNetwork,
                        onRecord = viewModel::setRecordStream,
                        onClose = viewModel::closeQuality,
                        onStats = viewModel::setStatsOverlay,
                    )
                }

                // Home draws the header itself; every other screen gets the same one above it.
                Column(Modifier.fillMaxSize().background(LynkColors.Background)) {
                    if (screen != Screen.Home) {
                        LynkHeader(host, paired?.name, Modifier.padding(start = 48.dp, end = 48.dp, top = 27.dp))
                    }
                    Box(Modifier.weight(1f)) {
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
                                onOpenQuality = viewModel::openQuality,
                                onOpenController = { controllerOpen = true },
                                language = AppLanguage.current(this@MainActivity),
                                onChangeLanguage = { AppLanguage.choose(this@MainActivity, AppLanguage.current(this@MainActivity).next()) },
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
                                    LibraryScreen(
                                        library, onLaunch = viewModel::launchGame, onRetry = viewModel::loadLibrary, onBack = viewModel::back,
                                        artwork = viewModel::artwork,
                                        pictureSetting = pictureLabel(quality.usedResolution, quality.usedFps),
                                        onOpenQuality = viewModel::openQuality,
                                        controllerOnly = controllerOnly,
                                        onControllerOnly = viewModel::setControllerOnly,
                                    )
                                } else {
                                    LaunchScreen(
                                        launch,
                                        onCancel = viewModel::backToLibrary,
                                        onRetry = { if (launch is LaunchUi.Ended) viewModel.quitGame() else viewModel.retryLaunch() },
                                        onBackToLibrary = viewModel::backToLibrary,
                                        onQuitGame = viewModel::quitGame,
                                        onLeaveRunning = viewModel::leaveGameRunning,
                                        onQuitRunning = viewModel::quitRunningAndRetry,
                                        onSleep = viewModel::sleepPc,
                                        canWake = paired?.wakeMac != null,
                                    )
                                }
                            Screen.Wake -> paired?.let {
                                val wake by viewModel.wake.collectAsStateWithLifecycle()
                                WakeScreen(it.name, it.wakeMac != null, wake, onWake = viewModel::wakePc, onBack = viewModel::back)
                            }
                            Screen.Paired -> paired?.let {
                                PairedScreen(
                                    it, stateLabel(host.state), onForget = viewModel::forget, onBack = viewModel::back,
                                    onCheckReadiness = viewModel::openReadiness,
                                )
                            }
                            Screen.Readiness -> {
                                val readiness by viewModel.readiness.collectAsStateWithLifecycle()
                                ReadinessScreen(
                                    paired?.name.orEmpty(), readiness,
                                    onContinue = viewModel::closeReadiness, onCheckAgain = viewModel::checkReadiness,
                                )
                            }
                        }
                    }
                }
            }
        }
    }
}
