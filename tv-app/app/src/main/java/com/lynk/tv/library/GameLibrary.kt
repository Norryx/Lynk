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
}

sealed interface LaunchUi {
    data object Idle : LaunchUi
    data class Starting(val title: String) : LaunchUi
    data class Running(val title: String) : LaunchUi
    data class Problem(val title: String, val problem: LaunchProblem) : LaunchUi

    /** The PC no longer recognises this TV. */
    data object Unauthorized : LaunchUi
}

/**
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
