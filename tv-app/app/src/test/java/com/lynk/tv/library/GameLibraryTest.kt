package com.lynk.tv.library

import com.lynk.tv.pairing.FakePc
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.pairing.HostApi
import com.lynk.tv.pairing.HostTls
import com.lynk.tv.pairing.PinTrustManager
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class GameLibraryTest {
    private val pcs = mutableListOf<FakePc>()

    @After
    fun cleanup() = pcs.forEach { it.close() }

    private fun pc(vararg games: Triple<String, String, Boolean>) =
        FakePc().also { it.games = games.toMutableList(); pcs += it }

    private fun library(pc: FakePc, credential: String = pc.credential, localTimeoutMs: Long = 30_000): GameLibrary {
        val api = HostApi(HostTls.client(PinTrustManager(pc.fingerprint)), HostApi.baseUrl("127.0.0.1", pc.port))
        return GameLibrary(api, credential, pollIntervalMs = 10, localTimeoutMs = localTimeoutMs)
    }

    private val doom = Triple("g1", "Doom", true)
    private val doomDto = GameDto("g1", "Doom")

    private fun launch(lib: GameLibrary, game: GameDto = doomDto) = runBlocking { lib.launch(game).toList() }

    @Test
    fun lists_games_from_the_pc() = runBlocking {
        val result = library(pc(doom, Triple("g2", "Gone", false))).load() as LibraryResult.Loaded

        assertEquals(listOf("Doom", "Gone"), result.games.map { it.title })
        assertEquals(listOf(true, false), result.games.map { it.launchable })
    }

    @Test
    fun an_empty_catalog_is_loaded_not_an_error() = runBlocking {
        assertEquals(LibraryResult.Loaded(emptyList()), library(pc()).load())
    }

    @Test
    fun a_rejected_credential_means_unauthorized() = runBlocking {
        assertEquals(LibraryResult.Unauthorized, library(pc(doom), credential = "00".repeat(32)).load())
    }

    @Test
    fun an_unreachable_pc_is_reported() = runBlocking {
        val pc = pc(doom)
        val lib = library(pc)
        pc.close()
        assertEquals(LibraryResult.Unreachable, lib.load())
    }

    @Test
    fun an_impostor_certificate_is_reported_as_identity_change() = runBlocking {
        val real = pc(doom)
        val impostor = pc(doom)
        val api = HostApi(HostTls.client(PinTrustManager(real.fingerprint)), HostApi.baseUrl("127.0.0.1", impostor.port))

        assertEquals(LibraryResult.IdentityChanged, GameLibrary(api, impostor.credential).load())
    }

    @Test
    fun launch_goes_through_starting_to_running_and_sends_no_body() {
        val pc = pc(doom).also { it.launchStates = listOf("launching" to null, "launching" to null, "running" to null) }

        val states = launch(library(pc))

        assertEquals(LaunchUi.Starting("Doom"), states.first())
        assertEquals(LaunchUi.Running("Doom"), states.last())
        assertTrue(pc.lastLaunchBody.isNullOrEmpty())
        assertTrue(pc.requests.contains("POST /api/v1/games/g1/launch"))
    }

    @Test
    fun a_failed_launch_reports_the_reason() {
        listOf(
            "launch_failed" to LaunchProblem.LaunchFailed,
            "launch_timeout" to LaunchProblem.TimedOut,
            "game_unavailable" to LaunchProblem.GameUnavailable,
        ).forEach { (code, problem) ->
            val pc = pc(doom).also { it.launchStates = listOf("failed" to code) }
            assertEquals(LaunchUi.Problem("Doom", problem), launch(library(pc)).last())
        }
    }

    @Test
    fun busy_and_not_ready_are_distinct_and_remove_is_a_404() {
        val busy = pc(doom).also { it.launchRejection = "host_busy" }
        assertEquals(LaunchUi.Problem("Doom", LaunchProblem.Busy), launch(library(busy)).last())

        val notReady = pc(doom).also { it.launchRejection = "host_not_ready" }
        assertEquals(LaunchUi.Problem("Doom", LaunchProblem.NotReady), launch(library(notReady)).last())

        val removed = pc() // PC has no such game any more
        assertEquals(LaunchUi.Problem("Doom", LaunchProblem.GameRemoved), launch(library(removed)).last())
    }

    @Test
    fun a_revoked_credential_during_launch_means_unauthorized() {
        val states = launch(library(pc(doom), credential = "00".repeat(32)))
        assertEquals(LaunchUi.Unauthorized, states.last())
    }

    @Test
    fun a_launch_stuck_in_launching_times_out_locally() {
        val pc = pc(doom).also { it.launchStates = listOf("launching" to null) }

        val last = launch(library(pc, localTimeoutMs = 150)).last()

        assertEquals(LaunchUi.Problem("Doom", LaunchProblem.TimedOut), last)
    }

    @Test
    fun an_unreachable_pc_ends_the_launch_with_unreachable() {
        val pc = pc(doom)
        val lib = library(pc)
        pc.close()

        assertEquals(LaunchUi.Problem("Doom", LaunchProblem.Unreachable), launch(lib).last())
    }

    @Test
    fun the_game_id_is_url_encoded_so_it_cannot_change_the_path() {
        val pc = pc(doom)
        val states = launch(library(pc), GameDto("../../pairing/challenges", "Evil"))

        assertEquals(LaunchUi.Problem("Evil", LaunchProblem.GameRemoved), states.last())
        assertFalse(pc.requests.any { it.contains("pairing/challenges") && !it.contains("%2F") })
    }
}
