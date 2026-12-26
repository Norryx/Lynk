package com.lynk.tv.library

import com.lynk.tv.pairing.ApiResult
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.pairing.HostApi
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow

/**
 * Before a game is streamed, checks on the PC (reading the launcher's manifest at that moment) whether its files are up to date.
 * If not, the update is started and its progress is shown live until it is done. Emits nothing when the game is ready, and
 * ends with a [LaunchUi.Problem] or [LaunchUi.Unauthorized] when it cannot go on.
 */
class GameUpdates(
    private val api: HostApi,
    private val credential: String,
    private val pollIntervalMs: Long = 1_000,
    /** How long an update that never starts is waited for before the stream is started anyway (the launcher then asks itself). */
    private val startTimeoutMs: Long = 60_000,
    private val now: () -> Long = { System.nanoTime() / 1_000_000 },
) {
    fun await(game: GameDto): Flow<LaunchUi> = flow {
        var status = when (val r = api.game(credential, game.id)) {
            is ApiResult.Ok -> r.value
            is ApiResult.Http -> return@flow when (r.status) {
                401 -> emit(LaunchUi.Unauthorized)
                404 -> emit(LaunchUi.Problem(game.title, LaunchProblem.GameRemoved))
                else -> Unit // an older PC without this call: just stream
            }
            is ApiResult.Network -> return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.Unreachable))
            is ApiResult.Identity -> return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.IdentityChanged))
        }
        if (!status.updating && !status.updatePending) return@flow

        if (status.updatePending) {
            // The launcher starts a waiting update when the game is started. Except for a PC that streams to another device
            // the result of this call does not matter, the status below shows whether it worked.
            val launched = api.launch(credential, game.id)
            if (launched is ApiResult.Http && launched.code == STREAMING_ELSEWHERE) {
                return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.StreamingElsewhere))
            }
        }

        var deadline = now() + startTimeoutMs
        var misses = 0
        while (true) {
            emit(LaunchUi.Updating(game.title, status.updateProgress, status.updatePaused, waitingToStart = status.updatePending))
            delay(pollIntervalMs)
            when (val r = api.game(credential, game.id)) {
                is ApiResult.Ok -> {
                    misses = 0
                    status = r.value
                    if (!status.updating && !status.updatePending) return@flow
                    if (status.updating) deadline = now() + startTimeoutMs
                    else if (now() >= deadline) return@flow
                }
                is ApiResult.Http -> return@flow emit(
                    if (r.status == 401) LaunchUi.Unauthorized else LaunchUi.Problem(game.title, LaunchProblem.Failed),
                )
                is ApiResult.Network -> if (++misses >= 3) return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.Unreachable))
                is ApiResult.Identity -> return@flow emit(LaunchUi.Problem(game.title, LaunchProblem.IdentityChanged))
            }
        }
    }
}
