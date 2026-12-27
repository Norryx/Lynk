package com.lynk.tv

import android.net.Uri
import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.viewModelScope
import com.lynk.tv.discovery.DiscoveredHost
import com.lynk.tv.host.HostEvent
import com.lynk.tv.host.HostLifecycle
import com.lynk.tv.host.HostSnapshot
import com.lynk.tv.logging.AppLog
import com.lynk.tv.library.GameLibrary
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.library.ArtworkDecoder
import com.lynk.tv.library.LibraryResult
import com.lynk.tv.library.QuitState
import com.lynk.tv.library.SleepState
import com.lynk.tv.host.HostState
import com.lynk.tv.wake.WakeFlow
import com.lynk.tv.wake.WakeOnLan
import com.lynk.tv.wake.WakeState
import java.util.concurrent.TimeUnit
import com.lynk.tv.stream.LinkType
import com.lynk.tv.stream.QualitySettings
import com.lynk.tv.stream.StreamQuality
import com.lynk.tv.stream.VideoCodec
import com.lynk.tv.stream.VideoFps
import com.lynk.tv.stream.ScreenSize
import com.lynk.tv.stream.VideoResolution
import com.lynk.tv.stream.StreamTarget
import com.lynk.tv.pairing.ApiResult
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.pairing.HostApi
import com.lynk.tv.pairing.HostTls
import com.lynk.tv.pairing.PairedHost
import com.lynk.tv.pairing.PairingFlow
import com.lynk.tv.pairing.PairingState
import com.lynk.tv.pairing.PinTrustManager
import com.lynk.tv.readiness.ReadinessFlow
import com.lynk.tv.readiness.ReadinessUi
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

enum class ExportState { Idle, Working, Failed }

data class HostTarget(val name: String, val address: String, val port: Int)

sealed interface Screen {
    data object Home : Screen
    data object Discover : Screen
    data object Manual : Screen
    data class Pairing(val target: HostTarget) : Screen
    data object Paired : Screen
    data object Library : Screen
    data object Wake : Screen
    data object Readiness : Screen
}

enum class LibraryProblemKind { Unreachable, IdentityChanged, Failed }

sealed interface LibraryUi {
    data object Loading : LibraryUi
    data class Loaded(val games: List<GameDto>) : LibraryUi
    data class Problem(val kind: LibraryProblemKind) : LibraryUi
}

data class QualityUi(
    /** Null means automatic. */
    val chosenMbps: Int? = null,
    val recommendedMbps: Int = 20,
    val link: LinkType = LinkType.Unknown,
    val measuredMbps: Int? = null,
    val check: NetworkCheck = NetworkCheck.Idle,
    val record: Boolean = false,
    val codec: VideoCodec = VideoCodec.Hevc,
    val resolution: VideoResolution = VideoResolution.FullHd,
    val fps: VideoFps = VideoFps.Fps60,
    /** From the PC, see [VideoResolution.available]. */
    val maxHeight: Int? = null,
    /** The highest refresh rate of the TV's screen, null when unknown. */
    val screenHz: Int? = null,
    val statsOverlay: Boolean = false,
    /** The size of this device's own screen, null on a TV. */
    val deviceSize: ScreenSize? = null,
    /** Whether the PC can stream [deviceSize]; null while it has not said, and always from an older PC. */
    val deviceSizeReady: Boolean? = null,
    val wantsDeviceSize: Boolean = false,
) {
    val usesDeviceSize: Boolean get() = wantsDeviceSize && deviceSize != null && deviceSizeReady == true

    /** What a stream that starts now would use. */
    val usedResolution: VideoResolution get() = resolution.within(maxHeight)
    val usedFps: VideoFps get() = fps.within(screenHz)
}

enum class NetworkCheck { Idle, Running, Failed, NoPc }

data class DiscoverUi(val hosts: List<DiscoveredHost> = emptyList(), val searching: Boolean = true)

enum class ManualError { Invalid, Unreachable, NotLynk }
data class ManualUi(val busy: Boolean = false, val error: ManualError? = null)

enum class Notice { Unpaired, IdentityChanged, Sleeping }

class HomeViewModel(private val container: AppContainer) : ViewModel() {
    private val _host = MutableStateFlow(HostSnapshot.Initial)
    val host: StateFlow<HostSnapshot> = _host.asStateFlow()

    private val _export = MutableStateFlow(ExportState.Idle)
    val export: StateFlow<ExportState> = _export.asStateFlow()

    private val _shareUris = Channel<Uri>(Channel.BUFFERED)
    val shareUris = _shareUris.receiveAsFlow()

    private val _screen = MutableStateFlow<Screen>(Screen.Home)
    val screen: StateFlow<Screen> = _screen.asStateFlow()

    private val _paired = MutableStateFlow<PairedHost?>(null)
    val paired: StateFlow<PairedHost?> = _paired.asStateFlow()

    private val _discover = MutableStateFlow(DiscoverUi())
    val discover: StateFlow<DiscoverUi> = _discover.asStateFlow()

    private val _manual = MutableStateFlow(ManualUi())
    val manual: StateFlow<ManualUi> = _manual.asStateFlow()

    private val _pairing = MutableStateFlow<PairingState?>(null)
    val pairing: StateFlow<PairingState?> = _pairing.asStateFlow()

    private val _notice = MutableStateFlow<Notice?>(null)
    val notice: StateFlow<Notice?> = _notice.asStateFlow()

    private val _library = MutableStateFlow<LibraryUi>(LibraryUi.Loading)
    val library: StateFlow<LibraryUi> = _library.asStateFlow()

    private val _launch = MutableStateFlow<LaunchUi>(LaunchUi.Idle)
    val launch: StateFlow<LaunchUi> = _launch.asStateFlow()

    private val _streamStarts = Channel<StreamTarget>(Channel.BUFFERED)

    /** The stream screen to open. The activity builds its Intent; this class stays free of Android types. */
    val streamStarts = _streamStarts.receiveAsFlow()

    private val _quality = MutableStateFlow(QualityUi(screenHz = container.screenHz()))
    val quality: StateFlow<QualityUi> = _quality.asStateFlow()
    private val _qualityOpen = MutableStateFlow(false)
    /** The picture settings panel lies over whatever screen it was opened from. */
    val qualityOpen: StateFlow<Boolean> = _qualityOpen.asStateFlow()
    private var checkJob: Job? = null

    private val _controllerOnly = MutableStateFlow(false)
    /** The library filter; remembered across starts of games and of the app. */
    val controllerOnly: StateFlow<Boolean> = _controllerOnly.asStateFlow()

    fun setControllerOnly(enabled: Boolean) {
        _controllerOnly.value = enabled
        viewModelScope.launch { container.settings.setControllerOnly(enabled) }
    }

    private val _wake = MutableStateFlow<WakeState>(WakeState.Asleep)
    val wake: StateFlow<WakeState> = _wake.asStateFlow()
    private var wakeJob: Job? = null

    /** The host id whose wake data was read since it last went quiet. */
    private var wakeLearnedFor: String? = null

    private val _readiness = MutableStateFlow(ReadinessUi())
    val readiness: StateFlow<ReadinessUi> = _readiness.asStateFlow()
    private var readinessJob: Job? = null

    private var lastLaunched: GameDto? = null
    private var launchJob: Job? = null
    private var libraryJob: Job? = null
    private var sessionEnd: Job? = null
    private var discoveryJob: Job? = null
    private var pairingJob: Job? = null
    private var cachedApi: Pair<PairedHost, HostApi>? = null

    init {
        viewModelScope.launch { _controllerOnly.value = container.settings.controllerOnly.first() }
        // The library shows the picture setting, and it is reached in several ways (also straight from waking the PC).
        viewModelScope.launch {
            container.settings.quality.collect { stored ->
                _quality.update { it.copy(resolution = stored.resolution, fps = stored.fps) }
            }
        }
        viewModelScope.launch {
            _paired.value = container.pairedHost.load()?.first
            // A TV without a PC starts looking for one right away; Back leads home.
            if (_paired.value == null && _screen.value == Screen.Home) openDiscover()
            pollForever()
        }
    }

    fun onHostEvent(event: HostEvent) {
        _host.value = HostLifecycle.reduce(_host.value, event)
    }

    // ---- navigation ----

    fun openPc() {
        _notice.value = null
        if (_paired.value != null) _screen.value = Screen.Paired else openDiscover()
    }

    fun openDiscover() {
        _screen.value = Screen.Discover
        startDiscovery()
    }

    // ---- stream quality ----

    fun openQuality() {
        _notice.value = null
        _quality.update { it.copy(screenHz = container.screenHz()) }
        _qualityOpen.value = true
        checkNetwork()
    }

    fun closeQuality() {
        checkJob?.cancel()
        _qualityOpen.value = false
    }

    fun chooseCodec(codec: VideoCodec) {
        viewModelScope.launch {
            container.settings.chooseCodec(codec)
            _quality.update { it.copy(codec = codec) }
        }
    }

    fun chooseResolution(resolution: VideoResolution) {
        viewModelScope.launch {
            container.settings.chooseResolution(resolution)
            _quality.update { it.copy(resolution = resolution, wantsDeviceSize = false) }
        }
    }

    fun chooseDeviceSize() {
        viewModelScope.launch {
            container.settings.chooseDeviceSize()
            _quality.update { it.copy(wantsDeviceSize = true) }
        }
    }

    fun chooseFps(fps: VideoFps) {
        viewModelScope.launch {
            container.settings.chooseFps(fps)
            _quality.update { it.copy(fps = fps) }
        }
    }

    suspend fun videoSettings(): QualitySettings =
        container.settings.quality.first().let { stored ->
            val known = _quality.value
            stored.copy(
                resolution = stored.resolution.within(known.maxHeight),
                fps = stored.fps.within(container.screenHz()),
                // A foldable may have been opened since the PC was asked, so the size has to be the one it answered about.
                deviceSize = container.screenSize()?.takeIf { stored.useDeviceSize && known.deviceSizeReady == true && it == known.deviceSize },
            )
        }

    fun chooseQuality(mbps: Int?) {
        viewModelScope.launch {
            container.settings.chooseQuality(mbps)
            _quality.update { it.copy(chosenMbps = mbps) }
        }
    }

    fun setRecordStream(enabled: Boolean) {
        viewModelScope.launch {
            container.settings.setRecordStream(enabled)
            _quality.update { it.copy(record = enabled) }
        }
    }

    suspend fun recordStream(): Boolean = container.settings.recordStream.first()

    fun setStatsOverlay(enabled: Boolean) {
        viewModelScope.launch {
            container.settings.setStatsOverlay(enabled)
            _quality.update { it.copy(statsOverlay = enabled) }
        }
    }

    suspend fun statsOverlay(): Boolean = container.settings.statsOverlay.first()

    /** Times a download from the PC and remembers the result for this kind of connection. */
    fun checkNetwork() {
        checkJob?.cancel()
        checkJob = viewModelScope.launch {
            val link = container.networkLink()
            suspend fun show(check: NetworkCheck) {
                val stored = container.settings.quality.first()
                val measured = stored.measuredMbps.takeIf { stored.measuredOn == link }
                _quality.value = QualityUi(
                    stored.chosenMbps, StreamQuality.recommend(link, measured), link, measured, check,
                    container.settings.recordStream.first(),
                    stored.codec,
                    stored.resolution,
                    stored.fps,
                    _quality.value.maxHeight,
                    _quality.value.screenHz,
                    container.settings.statsOverlay.first(),
                    _quality.value.deviceSize,
                    _quality.value.deviceSizeReady,
                    stored.useDeviceSize,
                )
            }
            show(NetworkCheck.Running)
            val paired = container.pairedHost.load() ?: return@launch show(NetworkCheck.NoPc)
            val (host, credential) = paired
            val api = apiFor(host)
            val best = StreamQuality.bestSpeed { (api.networkTest(credential) as? ApiResult.Ok)?.value }
            if (best == null) return@launch show(NetworkCheck.Failed)
            container.settings.saveMeasurement(best.toInt(), link)
            show(NetworkCheck.Idle)
        }
    }

    /** The bitrate for a stream that starts now. Reads stored values only, so starting a game does not wait for a test. */
    suspend fun streamBitrateMbps(): Int =
        StreamQuality.bitrateMbps(container.settings.quality.first(), container.networkLink())

    fun openManual() {
        stopDiscovery()
        _manual.value = ManualUi()
        _screen.value = Screen.Manual
    }

    fun back() {
        when (_screen.value) {
            Screen.Home -> Unit
            is Screen.Pairing -> { pairingJob?.cancel(); _pairing.value = null; openDiscover() }
            Screen.Manual -> openDiscover()
            Screen.Library -> when (_launch.value) {
                LaunchUi.Idle -> goHome()
                // Back on the question is the harmless answer: the game keeps running.
                is LaunchUi.Ended -> leaveGameRunning()
                is LaunchUi.Streaming -> Unit
                // Back means no.
                is LaunchUi.OfferSleep -> backToLibrary()
                else -> backToLibrary()
            }
            Screen.Discover, Screen.Paired, Screen.Wake, Screen.Readiness -> goHome()
        }
    }

    private fun goHome() {
        _qualityOpen.value = false
        checkJob?.cancel()
        wakeJob?.cancel()
        launchJob?.cancel()
        libraryJob?.cancel()
        readinessJob?.cancel()
        _launch.value = LaunchUi.Idle
        stopDiscovery()
        pairingJob?.cancel()
        _pairing.value = null
        _screen.value = Screen.Home
    }

    // ---- preview pictures ----

    private val artworkCache = android.util.LruCache<String, androidx.compose.ui.graphics.ImageBitmap>(40)

    /** The preview picture of a game, or null when the PC has none or it cannot be loaded. Decoded small, kept in memory. */
    suspend fun artwork(game: GameDto): androidx.compose.ui.graphics.ImageBitmap? {
        if (game.artworkUrl == null) return null
        val key = game.id + game.artworkUrl
        artworkCache.get(key)?.let { return it }
        val (host, credential) = container.pairedHost.load() ?: return null
        val bytes = (apiFor(host).artwork(credential, game.id) as? ApiResult.Ok)?.value ?: return null
        val image = withContext(Dispatchers.Default) { ArtworkDecoder.decode(bytes, ARTWORK_WIDTH_PX) } ?: return null
        artworkCache.put(key, image)
        return image
    }

    // ---- game library ----

    fun openLibrary() {
        _notice.value = null
        if (_paired.value == null) {
            openDiscover()
            return
        }
        if (_host.value.state == HostState.Offline) {
            showWake()
            return
        }
        _screen.value = Screen.Library
        loadLibrary()
    }

    // ---- waking the PC ----

    private fun showWake() {
        wakeJob?.cancel()
        _wake.value = WakeState.Asleep
        _screen.value = Screen.Wake
    }

    fun wakePc() {
        val host = _paired.value ?: return
        val mac = host.wakeMac ?: return
        val broadcast = host.wakeBroadcast ?: return
        wakeJob?.cancel()
        wakeJob = viewModelScope.launch {
            val probe = HostApi(
                HostTls.client(PinTrustManager(host.fingerprint)).newBuilder()
                    .connectTimeout(2, TimeUnit.SECONDS).callTimeout(3, TimeUnit.SECONDS).build(),
                HostApi.baseUrl(host.address, host.port),
            )
            AppLog.i("wake", "Wake requested")
            WakeFlow(send = { WakeOnLan.send(mac, broadcast) }, answers = { probe.health() is ApiResult.Ok })
                .run().collect { state ->
                    _wake.value = state
                    if (state == WakeState.Awake) {
                        AppLog.i("wake", "The PC answered")
                        _screen.value = Screen.Library
                        loadLibrary()
                    } else if (state == WakeState.TimedOut) {
                        AppLog.w("wake", "The PC did not answer")
                    }
                }
        }
    }

    fun loadLibrary() {
        libraryJob?.cancel()
        _library.value = LibraryUi.Loading
        libraryJob = viewModelScope.launch {
            val library = currentLibrary() ?: return@launch
            when (val r = library.load()) {
                is LibraryResult.Loaded -> _library.value = LibraryUi.Loaded(r.games)
                LibraryResult.Unauthorized -> onUnpaired()
                LibraryResult.Unreachable -> {
                    _library.value = LibraryUi.Problem(LibraryProblemKind.Unreachable)
                    if (_screen.value == Screen.Library && _launch.value == LaunchUi.Idle) showWake()
                }
                LibraryResult.IdentityChanged -> _library.value = LibraryUi.Problem(LibraryProblemKind.IdentityChanged)
                LibraryResult.Failed -> _library.value = LibraryUi.Problem(LibraryProblemKind.Failed)
            }
        }
    }

    private suspend fun currentLibrary(): GameLibrary? {
        val (host, credential) = container.pairedHost.load() ?: run { onUnpaired(); return null }
        val api = HostApi(HostTls.client(PinTrustManager(host.fingerprint)), HostApi.baseUrl(host.address, host.port))
        return GameLibrary(api, credential)
    }

    /** Playing a game means starting its stream; the PC's own launch call is not used or the game would start twice. */
    fun launchGame(game: GameDto) {
        if (_launch.value is LaunchUi.Starting || _launch.value is LaunchUi.Updating) return
        lastLaunched = game
        launchJob?.cancel()
        launchJob = viewModelScope.launch {
            val (host, credential) = container.pairedHost.load() ?: return@launch onUnpaired()
            val api = apiFor(host)

            // Leaving the desktop or Big Picture ends its session in the background; a start must not overtake that.
            sessionEnd?.takeIf { it.isActive }?.let {
                _launch.value = LaunchUi.Starting(game.title)
                withTimeoutOrNull(SESSION_END_WAIT_MS) { it.join() }
            }

            // Files that are not up to date are allowed to start: the update runs first, with live progress, then the stream.
            var proceed = true
            var sawUpdate = false
            com.lynk.tv.library.GameUpdates(api, credential).await(game).collect { state ->
                if (state is LaunchUi.Updating && !sawUpdate) {
                    sawUpdate = true
                    AppLog.i("update", "Waiting for a game update", mapOf("progress" to state.progress, "waiting" to state.waitingToStart))
                }
                when (state) {
                    LaunchUi.Unauthorized -> { proceed = false; onUnpaired() }
                    is LaunchUi.Problem -> { proceed = false; _launch.value = state }
                    else -> _launch.value = state
                }
            }
            AppLog.i("update", "Update check finished", mapOf("sawUpdate" to sawUpdate, "proceed" to proceed))
            if (!proceed) return@launch

            container.streams.launch(game, api, credential, host.address).collect { state ->
                when (state) {
                    LaunchUi.Unauthorized -> onUnpaired()
                    is LaunchUi.Streaming -> {
                        _launch.value = state
                        _streamStarts.send(state.target)
                    }
                    else -> _launch.value = state
                }
            }
        }
    }

    private fun apiFor(host: PairedHost) =
        HostApi(HostTls.client(PinTrustManager(host.fingerprint)), HostApi.baseUrl(host.address, host.port))

    /** The stream screen closed (Back, the TV switched off, a failure). Ask what happens to the game. */
    fun onStreamReturned() {
        val current = _launch.value as? LaunchUi.Streaming ?: return
        if (current.target.isGame) {
            _launch.value = LaunchUi.Ended(current.title, QuitState.Asking)
            return
        }
        // The desktop and Big Picture are simply left: straight back to the games, with nothing to ask or to wait for.
        sessionEnd = viewModelScope.launch { container.streams.endSession(current.target.address) }
        backToLibrary()
    }

    private fun gameByTitle(title: String): GameDto? =
        lastLaunched?.takeIf { it.title == title }
            ?: (_library.value as? LibraryUi.Loaded)?.games?.firstOrNull { it.title == title }

    /**
     * Has the PC close the game's programs. The streaming host's own quit only ends the session: a game started through
     * a launcher keeps running. False when the PC says it could not close it.
     */
    private suspend fun closeOnPc(host: PairedHost, credential: String, title: String): Boolean {
        val game = gameByTitle(title) ?: return true
        return when (val r = apiFor(host).stop(credential, game.id)) {
            is ApiResult.Ok -> true
            is ApiResult.Http -> r.status == 404 // the game is gone from the PC already
            else -> false
        }
    }

    /** "Quit game": the PC closes it, which also puts its monitor back. */
    fun quitGame() {
        val ended = _launch.value as? LaunchUi.Ended ?: return
        if (ended.quit == QuitState.Quitting) return
        launchJob?.cancel()
        launchJob = viewModelScope.launch {
            val (host, credential) = container.pairedHost.load() ?: return@launch onUnpaired()
            container.streams.quit(ended.title, host.address).collect { state ->
                if (state is LaunchUi.Idle && !closeOnPc(host, credential, ended.title)) {
                    AppLog.w("stream", "The PC could not close the game")
                    _launch.value = LaunchUi.Ended(ended.title, QuitState.Failed)
                    return@collect
                }
                if (state is LaunchUi.Idle && sleepAllowed(host, credential)) {
                    _launch.value = LaunchUi.OfferSleep(ended.title)
                    return@collect
                }
                _launch.value = state
                if (state is LaunchUi.Idle) loadLibrary()
            }
        }
    }

    private suspend fun sleepAllowed(host: PairedHost, credential: String): Boolean =
        (apiFor(host).hostStatus(credential) as? ApiResult.Ok)?.value?.sleepAllowed == true

    /** The only thing that ever asks the PC to sleep: the user choosing it on the offer after closing a game. */
    fun sleepPc() {
        val offer = _launch.value as? LaunchUi.OfferSleep ?: return
        if (offer.state == SleepState.Sending) return
        launchJob?.cancel()
        launchJob = viewModelScope.launch {
            val (host, credential) = container.pairedHost.load() ?: return@launch onUnpaired()
            _launch.value = offer.copy(state = SleepState.Sending)
            when (val r = apiFor(host).sleep(credential)) {
                is ApiResult.Ok -> {
                    AppLog.i("sleep", "The PC is going to sleep")
                    goHome()
                    _notice.value = Notice.Sleeping
                }
                is ApiResult.Http ->
                    if (r.status == 401) onUnpaired()
                    else _launch.value = offer.copy(state = if (r.status == 409) SleepState.Busy else SleepState.Failed)
                else -> _launch.value = offer.copy(state = SleepState.Failed)
            }
        }
    }

    /** "Leave game running": nothing is closed; the next start of the same game resumes it. */
    fun leaveGameRunning() {
        if (_launch.value !is LaunchUi.Ended) return
        backToLibrary()
    }

    /** A different game is still running: close it, then start the one that was chosen. */
    fun quitRunningAndRetry() {
        val game = lastLaunched ?: return
        val problem = _launch.value as? LaunchUi.Problem ?: return
        launchJob?.cancel()
        launchJob = viewModelScope.launch {
            val (host, credential) = container.pairedHost.load() ?: return@launch onUnpaired()
            _launch.value = LaunchUi.Starting(game.title)
            var quit = false
            // The game in the way is the one to close, not the one just chosen.
            val running = problem.runningTitle ?: problem.title
            container.streams.quit(running, host.address).collect { state -> if (state is LaunchUi.Idle) quit = true }
            if (quit) quit = closeOnPc(host, credential, running)
            if (quit) {
                _launch.value = LaunchUi.Idle
                launchGame(game)
            } else {
                _launch.value = LaunchUi.Problem(game.title, com.lynk.tv.library.LaunchProblem.Failed)
            }
        }
    }

    fun retryLaunch() {
        lastLaunched?.let(::launchGame)
    }

    fun backToLibrary() {
        launchJob?.cancel()
        _launch.value = LaunchUi.Idle
        loadLibrary()
    }

    /** The PC rejected our credential (revoked or reset): forget it and send the user to connect again. */
    private suspend fun onUnpaired() {
        AppLog.w("pairing", "Host no longer recognises this TV")
        container.pairedHost.clear()
        container.streams.forgetStreaming()
        _paired.value = null
        cachedApi = null
        closeQuality()
        launchJob?.cancel()
        libraryJob?.cancel()
        _launch.value = LaunchUi.Idle
        _notice.value = Notice.Unpaired
        onHostEvent(HostEvent.Unreachable)
        goHome()
    }

    // ---- discovery and manual entry ----

    fun startDiscovery() {
        stopDiscovery()
        _discover.value = DiscoverUi()
        discoveryJob = viewModelScope.launch {
            val collector = launch {
                container.discovery.hosts().collect { hosts -> _discover.update { it.copy(hosts = hosts) } }
            }
            delay(DISCOVERY_WINDOW_MS)
            _discover.update { it.copy(searching = false) }
            collector.join()
        }
    }

    private fun stopDiscovery() {
        discoveryJob?.cancel()
        discoveryJob = null
    }

    fun selectHost(host: DiscoveredHost) = beginPairing(HostTarget(host.serviceName, host.address, host.port))

    fun submitManual(input: String) {
        val target = parseAddress(input)
        if (target == null) {
            _manual.value = ManualUi(error = ManualError.Invalid)
            return
        }
        _manual.value = ManualUi(busy = true)
        viewModelScope.launch {
            // Pairing trust is established later; this probe only checks that a Lynk PC answers.
            val api = HostApi(HostTls.client(PinTrustManager(null)), HostApi.baseUrl(target.address, target.port))
            when (val r = api.health()) {
                is ApiResult.Ok -> beginPairing(HostTarget(r.value.displayName, target.address, target.port))
                is ApiResult.Http -> _manual.value = ManualUi(error = ManualError.NotLynk)
                else -> _manual.value = ManualUi(error = ManualError.Unreachable)
            }
        }
    }

    // ---- pairing ----

    private fun beginPairing(target: HostTarget) {
        stopDiscovery()
        _screen.value = Screen.Pairing(target)
        runPairing(target)
    }

    fun retryPairing() {
        (_screen.value as? Screen.Pairing)?.let { runPairing(it.target) }
    }

    private fun runPairing(target: HostTarget) {
        pairingJob?.cancel()
        _pairing.value = PairingState.Connecting
        pairingJob = viewModelScope.launch {
            val trust = PinTrustManager(null)
            val api = HostApi(HostTls.client(trust), HostApi.baseUrl(target.address, target.port))
            val deviceName = android.os.Build.MODEL?.takeIf { it.isNotBlank() } ?: container.app.fallbackName
            PairingFlow(trust, api, deviceName, deviceType = container.app.deviceType).run().collect { state ->
                _pairing.value = state
                if (state is PairingState.Paired) onPaired(target, state)
            }
        }
    }

    private suspend fun onPaired(target: HostTarget, state: PairingState.Paired) {
        val host = PairedHost(state.hostId, target.name, target.address, target.port, state.fingerprint)
        container.pairedHost.save(host, state.credential)
        // A new Lynk pairing starts from a new streaming identity and pairs the stream in the background, so that the
        // first game starts without a wait. If that cannot finish now, the first launch tries again and shows progress.
        container.streams.forgetStreaming()
        viewModelScope.launch { container.streams.ensureSetup(apiFor(host), state.credential, host.address) }
        _paired.value = host
        cachedApi = null
        _notice.value = null
        AppLog.i("pairing", "Paired", mapOf("hostId" to state.hostId))
        pollOnce()
    }

    /** The readiness check is shown once by itself, after the first pairing; later only on request. */
    fun finishPairing() {
        viewModelScope.launch {
            if (container.settings.readinessSeen.first()) goHome() else openReadiness()
        }
    }

    // ---- readiness ----

    fun openReadiness() {
        _screen.value = Screen.Readiness
        checkReadiness()
    }

    fun closeReadiness() = goHome()

    fun checkReadiness() {
        readinessJob?.cancel()
        _readiness.value = ReadinessUi()
        readinessJob = viewModelScope.launch {
            container.settings.setReadinessSeen()
            ReadinessFlow(::pingPc, container.networkLink, container.decoders, container.gamepad)
                .run().collect { _readiness.value = it }
        }
    }

    /** One answer from the PC over an already open connection, or null. The first call pays for the TLS handshake. */
    private suspend fun pingPc(): Long? {
        val host = container.pairedHost.load()?.first ?: return null
        val api = HostApi(
            HostTls.client(PinTrustManager(host.fingerprint)).newBuilder()
                .connectTimeout(2, TimeUnit.SECONDS).callTimeout(3, TimeUnit.SECONDS).build(),
            HostApi.baseUrl(host.address, host.port),
        )
        if (api.health() !is ApiResult.Ok) return null
        val start = System.nanoTime()
        if (api.health() !is ApiResult.Ok) return null
        return TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - start)
    }

    fun forget() {
        viewModelScope.launch {
            container.pairedHost.clear()
            container.streams.forgetStreaming()
            _paired.value = null
            cachedApi = null
            onHostEvent(HostEvent.Unreachable)
            goHome()
        }
    }

    // ---- host status ----

    private suspend fun pollForever() {
        while (true) {
            pollOnce()
            delay(POLL_MS)
        }
    }

    private suspend fun pollOnce() {
        val (host, credential) = container.pairedHost.load() ?: run {
            _paired.value = null
            onHostEvent(HostEvent.Unreachable)
            return
        }
        _paired.value = host
        val api = cachedApi?.takeIf { it.first == host }?.second
            ?: HostApi(HostTls.client(PinTrustManager(host.fingerprint)), HostApi.baseUrl(host.address, host.port))
                .also { cachedApi = host to it }

        val screen = container.screenSize()
        when (val r = api.hostStatus(credential, screen?.toString())) {
            is ApiResult.Ok -> {
                onHostEvent(HostEvent.Reported(r.value.state, r.value.activeSessionId))
                _quality.update { it.copy(maxHeight = r.value.maxVideoHeight, deviceSize = screen, deviceSizeReady = r.value.screenReady) }
                learnWake(host, api, credential)
                // The PC came back by itself, for example it was woken with its own power button.
                if (_screen.value == Screen.Wake && wakeJob?.isActive != true) {
                    _screen.value = Screen.Library
                    loadLibrary()
                }
            }
            is ApiResult.Http ->
                if (r.status == 401) {
                    if (_screen.value != Screen.Home) _screen.value = Screen.Home
                    onUnpaired()
                } else {
                    onHostEvent(HostEvent.Failed("host_http_${r.status}"))
                }
            is ApiResult.Identity -> {
                AppLog.w("pairing", "Host identity changed")
                _notice.value = Notice.IdentityChanged
                onHostEvent(HostEvent.Failed("identity_changed"))
            }
            is ApiResult.Network -> {
                onHostEvent(HostEvent.Unreachable)
                wakeLearnedFor = null
                relocate(host)
            }
        }
    }

    /** Kept from every time the PC is on, so it can be woken later; a PC without the route (older Lynk) is skipped. */
    private suspend fun learnWake(host: PairedHost, api: HostApi, credential: String) {
        if (wakeLearnedFor == host.hostId) return
        val wake = (api.wake(credential) as? ApiResult.Ok)?.value ?: return
        wakeLearnedFor = host.hostId
        if (wake.mac != host.wakeMac || wake.broadcast != host.wakeBroadcast) {
            container.pairedHost.updateWake(wake.mac, wake.broadcast)
        }
    }

    /** The address may have changed (DHCP). Rediscover by host id; the pinned identity still decides trust. */
    private suspend fun relocate(host: PairedHost) {
        val found = withTimeoutOrNull(RELOCATE_MS) {
            container.discovery.hosts().first { list -> list.any { it.hostId == host.hostId } }
        }?.firstOrNull { it.hostId == host.hostId } ?: return
        if (found.address != host.address || found.port != host.port) {
            container.pairedHost.updateAddress(found.address, found.port)
            cachedApi = null
            AppLog.i("discovery", "Paired host moved", mapOf("address" to found.address))
        }
    }

    // ---- diagnostics ----

    fun exportDiagnostics() {
        if (_export.value == ExportState.Working) return
        _export.value = ExportState.Working
        viewModelScope.launch {
            try {
                val uri = withContext(Dispatchers.IO) {
                    container.diagnostics.export(container.settings.load(), _host.value)
                }
                _shareUris.send(uri)
                _export.value = ExportState.Idle
            } catch (e: Exception) {
                AppLog.e("diagnostics", "Export failed", e)
                _export.value = ExportState.Failed
            }
        }
    }

    class Factory(private val container: AppContainer) : ViewModelProvider.Factory {
        @Suppress("UNCHECKED_CAST")
        override fun <T : ViewModel> create(modelClass: Class<T>): T = HomeViewModel(container) as T
    }

    companion object {
        const val DISCOVERY_WINDOW_MS = 8_000L
        const val POLL_MS = 5_000L
        const val RELOCATE_MS = 3_000L
        const val SESSION_END_WAIT_MS = 5_000L
        const val ARTWORK_WIDTH_PX = 480

        /** Accepts `host`, `host:port`, IPv4 or a name. Returns null for anything else. */
        fun parseAddress(input: String, defaultPort: Int = 47600): HostTarget? {
            val text = input.trim().removePrefix("https://").trimEnd('/')
            if (text.isEmpty() || text.any { it.isWhitespace() || it == '/' || it == '@' }) return null
            val parts = text.split(':')
            if (parts.size > 2) return null
            val host = parts[0]
            if (!Regex("^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?$").matches(host)) return null
            val port = if (parts.size == 2) parts[1].toIntOrNull() ?: return null else defaultPort
            if (port !in 1..65535) return null
            return HostTarget(host, host, port)
        }
    }
}
