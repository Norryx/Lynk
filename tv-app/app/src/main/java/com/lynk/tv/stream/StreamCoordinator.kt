package com.lynk.tv.stream

import com.lynk.tv.library.LaunchProblem
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.library.QuitState
import com.lynk.tv.logging.AppLog
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.pairing.HostApi
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/**
 * Starting a game is starting a stream: the PC keeps the game list in the streaming host, the TV looks the game up by
 * title there and connects. Lynk's own launch call is not used while streaming, or the game would start twice.
 */
class StreamCoordinator(
    private val engine: StreamEngine,
    private val certificates: StreamCertificateStore,
    private val log: (String, Map<String, Any?>) -> Unit = { message, fields -> AppLog.w("stream", message, fields) },
    private val setupFor: (HostApi) -> StreamSetup,
) {
    private val setupLock = Mutex()

    /** The stored host certificate, or a fresh pairing when there is none. Calls never overlap. */
    suspend fun ensureSetup(api: HostApi, credential: String, address: String): SetupResult = setupLock.withLock {
        certificates.load()?.let { return@withLock SetupResult.Done(it) }
        // Every pairing starts from a new identity. A key the host already trusted (from an earlier install, a test, or a
        // pairing whose certificate was lost) would be paired a second time, and the host then rejects both entries.
        engine.resetIdentity()
        val result = setupFor(api).run(credential, address)
        if (result is SetupResult.Done) certificates.save(result.certificate)
        else log("Streaming setup did not finish", mapOf("result" to result.toString()))
        result
    }

    /** A fresh Lynk pairing starts from nothing: a new streaming identity and no stored certificate. */
    suspend fun forgetStreaming() {
        certificates.clear()
        engine.resetIdentity()
    }

    fun launch(game: GameDto, api: HostApi, credential: String, address: String): Flow<LaunchUi> = flow {
        emit(LaunchUi.Starting(game.title))

        var retriedSetup = false
        while (true) {
            val certificate = when (val setup = ensureSetup(api, credential, address)) {
                is SetupResult.Done -> setup.certificate
                is SetupResult.Failed -> return@flow emit(problemOf(game.title, setup.reason))
            }

            when (val r = engine.host(address, certificate)) {
                is EngineHostResult.Ok -> return@flow emit(resolve(game, r.host, address, certificate))
                EngineHostResult.Unreachable -> return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.Unreachable))
                EngineHostResult.Failed -> return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.Failed))
                EngineHostResult.NotPaired -> {
                    // The host forgot this TV (unpaired on the PC). Pair again once from a clean identity.
                    if (retriedSetup) return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.Failed))
                    retriedSetup = true
                    certificates.clear() // the next setup starts from a new identity by itself
                }
            }
        }
    }

    private fun resolve(game: GameDto, host: StreamHost, address: String, certificate: ByteArray): LaunchUi {
        val app = host.apps.firstOrNull { it.title.equals(game.title, ignoreCase = true) }
            ?: return LaunchUi.Problem(game.title, LaunchProblem.GameNotShared)
        if (host.runningAppId != 0 && host.runningAppId != app.id) {
            return LaunchUi.Problem(game.title, LaunchProblem.OtherGameRunning)
        }
        return LaunchUi.Streaming(game.title, StreamTarget(address, host.httpsPort, app, host.uuid, host.name, certificate))
    }

    /** Closes the running game on the PC. Emits [QuitState.Quitting] first and [LaunchUi.Idle] when it is done. */
    fun quit(title: String, address: String): Flow<LaunchUi> = flow {
        emit(LaunchUi.Ended(title, QuitState.Quitting))
        val certificate = certificates.load() ?: return@flow emit(LaunchUi.Ended(title, QuitState.Failed))
        when (val r = engine.quit(address, certificate)) {
            EngineQuitResult.Quit -> emit(LaunchUi.Idle)
            else -> {
                log("Quitting the game failed", mapOf("result" to r.toString()))
                emit(LaunchUi.Ended(title, QuitState.Failed))
            }
        }
    }

    private fun problemOf(title: String, reason: SetupFailure): LaunchUi = when (reason) {
        SetupFailure.Unauthorized -> LaunchUi.Unauthorized
        SetupFailure.NotReady -> LaunchUi.Problem(title, LaunchProblem.StreamingNotReady)
        SetupFailure.Busy -> LaunchUi.Problem(title, LaunchProblem.Busy)
        SetupFailure.Unreachable -> LaunchUi.Problem(title, LaunchProblem.Unreachable)
        SetupFailure.IdentityChanged -> LaunchUi.Problem(title, LaunchProblem.IdentityChanged)
        SetupFailure.Failed, SetupFailure.TimedOut -> LaunchUi.Problem(title, LaunchProblem.SetupFailed)
    }
}
