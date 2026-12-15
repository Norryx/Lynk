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
import com.lynk.tv.library.LibraryResult
import com.lynk.tv.pairing.ApiResult
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.ui.library.LibraryProblemKind
import com.lynk.tv.pairing.HostApi
import com.lynk.tv.pairing.HostTls
import com.lynk.tv.pairing.PairedHost
import com.lynk.tv.pairing.PairingFlow
import com.lynk.tv.pairing.PairingState
import com.lynk.tv.pairing.PinTrustManager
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
}

sealed interface LibraryUi {
    data object Loading : LibraryUi
    data class Loaded(val games: List<GameDto>) : LibraryUi
    data class Problem(val kind: LibraryProblemKind) : LibraryUi
}

data class DiscoverUi(val hosts: List<DiscoveredHost> = emptyList(), val searching: Boolean = true)

enum class ManualError { Invalid, Unreachable, NotLynk }
data class ManualUi(val busy: Boolean = false, val error: ManualError? = null)

enum class Notice { Unpaired, IdentityChanged }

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

    private var lastLaunched: GameDto? = null
    private var launchJob: Job? = null
    private var libraryJob: Job? = null
    private var discoveryJob: Job? = null
    private var pairingJob: Job? = null
    private var cachedApi: Pair<PairedHost, HostApi>? = null

    init {
        viewModelScope.launch {
            _paired.value = container.pairedHost.load()?.first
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
            Screen.Library -> if (_launch.value is LaunchUi.Idle) goHome() else backToLibrary()
            Screen.Discover, Screen.Paired -> goHome()
        }
    }

    private fun goHome() {
        launchJob?.cancel()
        libraryJob?.cancel()
        _launch.value = LaunchUi.Idle
        stopDiscovery()
        pairingJob?.cancel()
        _pairing.value = null
        _screen.value = Screen.Home
    }

    // ---- game library ----

    fun openLibrary() {
        _notice.value = null
        if (_paired.value == null) {
            openDiscover()
            return
        }
        _screen.value = Screen.Library
        loadLibrary()
    }

    fun loadLibrary() {
        libraryJob?.cancel()
        _library.value = LibraryUi.Loading
        libraryJob = viewModelScope.launch {
            val library = currentLibrary() ?: return@launch
            when (val r = library.load()) {
                is LibraryResult.Loaded -> _library.value = LibraryUi.Loaded(r.games)
                LibraryResult.Unauthorized -> onUnpaired()
                LibraryResult.Unreachable -> _library.value = LibraryUi.Problem(LibraryProblemKind.Unreachable)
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

    fun launchGame(game: GameDto) {
        if (_launch.value is LaunchUi.Starting) return
        lastLaunched = game
        launchJob?.cancel()
        launchJob = viewModelScope.launch {
            val library = currentLibrary() ?: return@launch
            library.launch(game).collect { state ->
                if (state is LaunchUi.Unauthorized) onUnpaired() else _launch.value = state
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
        _paired.value = null
        cachedApi = null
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
            val deviceName = android.os.Build.MODEL?.takeIf { it.isNotBlank() } ?: "Android TV"
            PairingFlow(trust, api, deviceName).run().collect { state ->
                _pairing.value = state
                if (state is PairingState.Paired) onPaired(target, state)
            }
        }
    }

    private suspend fun onPaired(target: HostTarget, state: PairingState.Paired) {
        val host = PairedHost(state.hostId, target.name, target.address, target.port, state.fingerprint)
        container.pairedHost.save(host, state.credential)
        _paired.value = host
        cachedApi = null
        _notice.value = null
        AppLog.i("pairing", "Paired", mapOf("hostId" to state.hostId))
        pollOnce()
    }

    fun finishPairing() = goHome()

    fun forget() {
        viewModelScope.launch {
            container.pairedHost.clear()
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

        when (val r = api.hostStatus(credential)) {
            is ApiResult.Ok -> onHostEvent(HostEvent.Reported(r.value.state, r.value.activeSessionId))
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
                relocate(host)
            }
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
