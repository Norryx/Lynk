package com.lynk.tv.library

import com.lynk.tv.pairing.ApiResult
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.pairing.HostApi
import com.lynk.tv.pairing.LaunchDto
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow

sealed interface LibraryResult {
    /** An empty list is a normal answer: nothing has been added on the PC yet. */
    data class Loaded(val games: List<GameDto>) : LibraryResult

    /** The PC no longer recognises this TV. The caller must send the user back to pairing. */
    data object Unauthorized : LibraryResult

    data object Unreachable : LibraryResult
    data object IdentityChanged : LibraryResult
    data object Failed : LibraryResult
}

enum class LaunchProblem {
    /** Another game is already starting, or the PC is streaming. Worth retrying shortly. */
    Busy,
    NotReady,
    GameRemoved,
    GameUnavailable,
    LaunchFailed,
    TimedOut,
    Unreachable,
    IdentityChanged,
    Failed,

    /** Streaming is not set up on the PC yet. */
    StreamingNotReady,

    /** The TV could not finish its one-time streaming setup with the PC. */
    SetupFailed,

    /** The PC's streaming list does not have this game yet (the PC syncs it when Lynk runs). */
    GameNotShared,

    /** A different game is still running on the PC from an earlier session. */
    OtherGameRunning,

    /** The PC streams to one device at a time and another one has it. */
    StreamingElsewhere,
}

/** Contract error code behind [LaunchProblem.StreamingElsewhere]. */
const val STREAMING_ELSEWHERE = "host_streaming_elsewhere"

enum class QuitState {
    /** The stream ended and the game may still run: ask whether to quit it. */
    Asking,
    Quitting,
    Failed,
}

enum class SleepState { Asking, Sending, Failed, Busy }

sealed interface LaunchUi {
    data object Idle : LaunchUi
    /** [waitingForExit]: the PC is still busy with the game's last run, which has to end first. */
    data class Starting(val title: String, val waitingForExit: Boolean = false) : LaunchUi
    data class Running(val title: String) : LaunchUi

    /** The stream screen is up (or about to be). The shell shows nothing of its own meanwhile. */
    data class Streaming(val title: String, val target: com.lynk.tv.stream.StreamTarget) : LaunchUi

    /** The stream is over. Whether the game keeps running on the PC is the user's choice. */
    data class Ended(val title: String, val quit: QuitState) : LaunchUi
    /** [runningTitle] is the game in the way, for [LaunchProblem.OtherGameRunning]. */
    data class Problem(val title: String, val problem: LaunchProblem, val runningTitle: String? = null) : LaunchUi

    /**
     * The game's files are being updated by its launcher; the stream starts when that is done. [progress] is null while unknown,
     * [waitingToStart] while the PC has not started the update yet, [paused] when the launcher paused the download.
     */
    data class Updating(val title: String, val progress: Int?, val paused: Boolean, val waitingToStart: Boolean) : LaunchUi

    /** The game was closed and the PC allows it: ask whether it should sleep now. */
    data class OfferSleep(val title: String, val state: SleepState = SleepState.Asking) : LaunchUi

    /** The PC no longer recognises this TV. */
    data object Unauthorized : LaunchUi
}

/**
 * Game list and the PC's own launch call. Playing a game does not use that call (the stream starts the game, see
 * StreamCoordinator); it stays for starting a program without a stream.
 *
 * Game list and launch against one paired PC. The TV only ever sends a game id; what runs is decided
 * by the PC. "Running" means the PC started the program or handed the launcher link to Windows, not
 * that a game window is visible.
 */
class GameLibrary(
    private val api: HostApi,
    private val credential: String,
    private val pollIntervalMs: Long = 500,
    private val localTimeoutMs: Long = 30_000,
    private val now: () -> Long = { System.nanoTime() / 1_000_000 },
) {
    suspend fun load(): LibraryResult = when (val r = api.games(credential)) {
        is ApiResult.Ok -> LibraryResult.Loaded(r.value)
        is ApiResult.Http -> if (r.status == 401) LibraryResult.Unauthorized else LibraryResult.Failed
        is ApiResult.Network -> LibraryResult.Unreachable
        is ApiResult.Identity -> LibraryResult.IdentityChanged
    }

    fun launch(game: GameDto): Flow<LaunchUi> = flow {
        emit(LaunchUi.Starting(game.title))

        val started = when (val r = api.launch(credential, game.id)) {
            is ApiResult.Ok -> r.value
            is ApiResult.Http -> return@flow emit(
                when {
                    r.status == 401 -> LaunchUi.Unauthorized
                    r.status == 404 -> LaunchUi.Problem(game.title, LaunchProblem.GameRemoved)
                    r.code == STREAMING_ELSEWHERE -> LaunchUi.Problem(game.title, LaunchProblem.StreamingElsewhere)
                    r.status == 409 && r.code == "host_busy" -> LaunchUi.Problem(game.title, LaunchProblem.Busy)
                    r.status == 409 -> LaunchUi.Problem(game.title, LaunchProblem.NotReady)
                    else -> LaunchUi.Problem(game.title, LaunchProblem.Failed)
                },
            )
            is ApiResult.Network -> return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.Unreachable))
            is ApiResult.Identity -> return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.IdentityChanged))
        }

        val deadline = now() + localTimeoutMs
        var misses = 0
        var current: LaunchDto = started
        while (true) {
            when (current.state) {
                "running" -> return@flow emit(LaunchUi.Running(game.title))
                "failed" -> return@flow emit(LaunchUi.Problem(game.title, problemOf(current.errorCode)))
            }
            if (now() >= deadline) return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.TimedOut))
            delay(pollIntervalMs)
            when (val r = api.launchStatus(credential, started.launchId)) {
                is ApiResult.Ok -> { current = r.value; misses = 0 }
                is ApiResult.Http -> return@flow emit(
                    if (r.status == 401) LaunchUi.Unauthorized else LaunchUi.Problem(game.title, LaunchProblem.Failed),
                )
                is ApiResult.Network -> if (++misses >= 3) return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.Unreachable))
                is ApiResult.Identity -> return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.IdentityChanged))
            }
        }
    }

    private fun problemOf(code: String?) = when (code) {
        "launch_timeout" -> LaunchProblem.TimedOut
        "game_unavailable" -> LaunchProblem.GameUnavailable
        else -> LaunchProblem.LaunchFailed
    }
}
