package com.lynk.tv.stream

import com.lynk.tv.library.LaunchProblem
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.library.QuitState
import com.lynk.tv.library.STREAMING_ELSEWHERE
import com.lynk.tv.logging.AppLog
import com.lynk.tv.pairing.ApiResult
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.pairing.HostApi
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.FlowCollector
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
    private val closingPollMs: Long = 1_000,
    /** Pauses before each new try when the streaming host does not answer. A host that was just restarted needs seconds. */
    private val hostRetryDelaysMs: List<Long> = listOf(1_000, 2_000, 4_000),
    private val setupFor: (HostApi) -> StreamSetup,
) {
    private companion object {
        const val CLOSING_READS = 45
    }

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

        // Any other answer (an older PC, a short network failure) does not decide anything: the steps below report it.
        val begun = api.beginStream(credential, game.id)
        if (begun is ApiResult.Http && begun.code == STREAMING_ELSEWHERE) {
            return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.StreamingElsewhere))
        }

        var retriedSetup = false
        var unanswered = 0
        while (true) {
            val certificate = when (val setup = ensureSetup(api, credential, address)) {
                is SetupResult.Done -> setup.certificate
                is SetupResult.Failed -> return@flow emit(problemOf(game.title, setup.reason))
            }

            when (val r = engine.host(address, certificate)) {
                is EngineHostResult.Ok -> {
                    val resolved = resolve(game, r.host, address, certificate)
                    if (resolved is LaunchUi.Streaming && r.host.runningAppId == resolved.target.app.id) {
                        endIfGameIsGone(game, api, credential, address, certificate)
                    }
                    return@flow emit(resolved)
                }
                EngineHostResult.Unreachable -> {
                    // The streaming host drops its connections for a few seconds when it restarts. Try again with growing
                    // pauses before telling the user the PC cannot be reached.
                    val pause = hostRetryDelaysMs.getOrNull(unanswered++)
                        ?: return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.Unreachable))
                    log("Streaming host did not answer, trying again", mapOf("attempt" to unanswered, "pauseMs" to pause))
                    delay(pause)
                }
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

    /**
     * The streaming host still counts a game as running after it was closed on the PC, and resuming would show only the
     * desktop. Ending that session first makes the stream start the game again. When the PC cannot tell, it resumes.
     */
    private suspend fun FlowCollector<LaunchUi>.endIfGameIsGone(game: GameDto, api: HostApi, credential: String, address: String, certificate: ByteArray) {
        var answer = api.game(credential, game.id)
        // A game can take long to end after its window is gone (Rocket League: about 20 seconds). It is not killed: it may
        // still be saving.
        var reads = 0
        while (answer is ApiResult.Ok && answer.value.closing && reads++ < CLOSING_READS) {
            if (reads == 1) emit(LaunchUi.Starting(game.title, waitingForExit = true))
            delay(closingPollMs)
            answer = api.game(credential, game.id)
        }
        if (answer !is ApiResult.Ok || answer.value.running != false) return
        val quit = engine.quit(address, certificate)
        if (quit != EngineQuitResult.Quit) log("Ending the old session failed", mapOf("result" to quit.toString()))
    }

    private fun resolve(game: GameDto, host: StreamHost, address: String, certificate: ByteArray): LaunchUi {
        val app = host.apps.firstOrNull { it.title.equals(game.title, ignoreCase = true) }
            ?: return LaunchUi.Problem(game.title, LaunchProblem.GameNotShared)
        if (host.runningAppId != 0 && host.runningAppId != app.id) {
            val running = host.apps.firstOrNull { it.id == host.runningAppId }?.title
            return LaunchUi.Problem(game.title, LaunchProblem.OtherGameRunning, running)
        }
        return LaunchUi.Streaming(game.title, StreamTarget(address, host.httpsPort, app, host.uuid, host.name, certificate, game.desktop, game.isGame))
    }

    /**
     * Ends the session on the streaming host without telling the user. Programs on the PC stay as they are, but the host
     * would otherwise count the session as a running game and refuse to start another one.
     */
    suspend fun endSession(address: String) {
        val certificate = certificates.load() ?: return
        val result = engine.quit(address, certificate)
        if (result != EngineQuitResult.Quit) log("Ending the session failed", mapOf("result" to result.toString()))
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
