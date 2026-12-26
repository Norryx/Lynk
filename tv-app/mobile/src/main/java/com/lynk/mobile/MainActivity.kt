package com.lynk.mobile

import android.content.Context
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.graphics.toArgb
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.lynk.mobile.ui.DiscoverScreen
import com.lynk.mobile.ui.HomeScreen
import com.lynk.mobile.ui.LaunchScreen
import com.lynk.mobile.ui.LibraryScreen
import com.lynk.mobile.ui.LynkColors
import com.lynk.mobile.ui.LynkTheme
import com.lynk.mobile.ui.ManualScreen
import com.lynk.mobile.ui.PairedScreen
import com.lynk.mobile.ui.PairingScreen
import com.lynk.mobile.ui.QualitySheet
import com.lynk.mobile.ui.ReadinessScreen
import com.lynk.mobile.ui.WakeScreen
import com.lynk.tv.AppLanguage
import com.lynk.tv.HomeViewModel
import com.lynk.tv.Screen
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.stream.StreamTarget
import kotlinx.coroutines.launch

class MainActivity : ComponentActivity() {
    private val container get() = (application as MobileApplication).container
    private val viewModel: HomeViewModel by viewModels { HomeViewModel.Factory(container) }

    // The stream screen belongs to the Moonlight module. It also closes when a call or another app takes over the
    // screen; the game then keeps running and the user is asked whether to go on.
    private val streamScreen = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        viewModel.onStreamReturned()
    }

    override fun attachBaseContext(newBase: Context) = super.attachBaseContext(AppLanguage.wrap(newBase))

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val bar = SystemBarStyle.dark(LynkColors.Background.toArgb())
        enableEdgeToEdge(bar, bar)

        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) { viewModel.streamStarts.collect { openStream(it) } }
        }
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                viewModel.shareUris.collect { startActivity(container.diagnostics.shareIntent(it, getString(R.string.export_share_title))) }
            }
        }

        setContent { LynkTheme { App() } }
    }

    private suspend fun openStream(target: StreamTarget) {
        streamScreen.launch(
            container.streamEngine.streamIntent(
                target, viewModel.streamBitrateMbps(), viewModel.recordStream(), viewModel.videoSettings(), viewModel.statsOverlay(),
                touchControls = container.gamepad() == null,
            ),
        )
    }

    @Composable
    private fun App() {
        val screen by viewModel.screen.collectAsStateWithLifecycle()
        val host by viewModel.host.collectAsStateWithLifecycle()
        val paired by viewModel.paired.collectAsStateWithLifecycle()
        val launch by viewModel.launch.collectAsStateWithLifecycle()
        val quality by viewModel.quality.collectAsStateWithLifecycle()
        val qualityOpen by viewModel.qualityOpen.collectAsStateWithLifecycle()

        BackHandler(enabled = screen != Screen.Home) { viewModel.back() }

        if (qualityOpen) {
            QualitySheet(
                quality,
                onBitrate = viewModel::chooseQuality,
                onCodec = viewModel::chooseCodec,
                onResolution = viewModel::chooseResolution,
                onDeviceSize = viewModel::chooseDeviceSize,
                onFps = viewModel::chooseFps,
                onCheckAgain = viewModel::checkNetwork,
                onRecord = viewModel::setRecordStream,
                onStats = viewModel::setStatsOverlay,
                onClose = viewModel::closeQuality,
            )
        }

        when (val current = screen) {
            Screen.Home -> {
                val notice by viewModel.notice.collectAsStateWithLifecycle()
                val export by viewModel.export.collectAsStateWithLifecycle()
                HomeScreen(
                    host, paired, notice, export,
                    version = BuildConfig.VERSION_NAME + " (" + BuildConfig.GIT_SHA + ")",
                    language = AppLanguage.current(this),
                    onGames = viewModel::openLibrary,
                    onPc = viewModel::openPc,
                    onQuality = viewModel::openQuality,
                    onExport = viewModel::exportDiagnostics,
                    onLanguage = { AppLanguage.choose(this, AppLanguage.current(this).next()) },
                )
            }
            Screen.Discover -> {
                val discover by viewModel.discover.collectAsStateWithLifecycle()
                DiscoverScreen(discover, viewModel::selectHost, viewModel::startDiscovery, viewModel::openManual, viewModel::back)
            }
            Screen.Manual -> {
                val manual by viewModel.manual.collectAsStateWithLifecycle()
                ManualScreen(manual, viewModel::submitManual, viewModel::back)
            }
            is Screen.Pairing -> {
                val pairing by viewModel.pairing.collectAsStateWithLifecycle()
                PairingScreen(current.target.name, pairing, viewModel::retryPairing, viewModel::finishPairing, viewModel::back)
            }
            Screen.Paired -> paired?.let {
                PairedScreen(it, host.state, viewModel::openReadiness, viewModel::forget, viewModel::back)
            }
            Screen.Readiness -> {
                val readiness by viewModel.readiness.collectAsStateWithLifecycle()
                ReadinessScreen(readiness, viewModel::checkReadiness, viewModel::closeReadiness)
            }
            Screen.Wake -> paired?.let {
                val wake by viewModel.wake.collectAsStateWithLifecycle()
                WakeScreen(it.name, it.wakeMac != null, wake, viewModel::wakePc, viewModel::back)
            }
            Screen.Library ->
                if (launch == LaunchUi.Idle) {
                    val library by viewModel.library.collectAsStateWithLifecycle()
                    val controllerOnly by viewModel.controllerOnly.collectAsStateWithLifecycle()
                    LibraryScreen(
                        library, controllerOnly, viewModel::artwork,
                        onPlay = viewModel::launchGame,
                        onControllerOnly = viewModel::setControllerOnly,
                        onReload = viewModel::loadLibrary,
                        onQuality = viewModel::openQuality,
                        onBack = viewModel::back,
                    )
                } else {
                    LaunchScreen(
                        launch,
                        canWake = paired?.wakeMac != null,
                        onRetry = viewModel::retryLaunch,
                        onToLibrary = viewModel::backToLibrary,
                        onQuitGame = viewModel::quitGame,
                        onLeaveRunning = viewModel::leaveGameRunning,
                        onQuitRunning = viewModel::quitRunningAndRetry,
                        onSleep = viewModel::sleepPc,
                    )
                }
        }
    }
}
