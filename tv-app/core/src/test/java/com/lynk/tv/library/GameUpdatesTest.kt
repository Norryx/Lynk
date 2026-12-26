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
import org.junit.Assert.assertTrue
import org.junit.Test

class GameUpdatesTest {
    private val pc = FakePc().also { it.games = mutableListOf(Triple("g1", "Rocket League", true)) }
    private val api = HostApi(HostTls.client(PinTrustManager(pc.fingerprint)), HostApi.baseUrl("127.0.0.1", pc.port))
    private val game = GameDto("g1", "Rocket League")

    @org.junit.Test
    fun an_update_is_not_started_while_the_pc_streams_to_another_device() = kotlinx.coroutines.runBlocking {
        pc.games = mutableListOf(Triple("g9", "Other", true))
        pc.updateSteps = listOf("pending")
        pc.launchRejection = "host_streaming_elsewhere"
        var last: LaunchUi? = null
        GameUpdates(api, pc.credential, pollIntervalMs = 1).await(GameDto("g9", "Other")).collect { last = it }
        org.junit.Assert.assertEquals(LaunchUi.Problem("Other", LaunchProblem.StreamingElsewhere), last)
    }

    @After
    fun stop() = pc.close()

    private fun run(startTimeoutMs: Long = 30_000, credential: String = pc.credential) =
        runBlocking { GameUpdates(api, credential, pollIntervalMs = 5, startTimeoutMs = startTimeoutMs).await(game).toList() }

    @Test
    fun a_game_that_is_up_to_date_goes_straight_to_the_stream() {
        assertTrue(run().isEmpty())
        assertTrue(pc.requests.none { it.contains("/launch") })
    }

    @Test
    fun progress_is_shown_as_it_is_read_and_the_stream_waits_until_it_is_done() {
        pc.updateSteps = listOf("updating:10", "updating:10", "updating:55", "updating:90", "idle")

        val states = run()

        assertEquals(listOf<Int?>(10, 10, 55, 90), states.map { (it as LaunchUi.Updating).progress })
        assertTrue(states.none { (it as LaunchUi.Updating).waitingToStart })
        assertTrue(pc.requests.none { it.contains("/launch") }) // already running: nothing to start
    }

    @Test
    fun a_waiting_update_is_started_once_and_then_followed() {
        pc.updateSteps = listOf("pending", "updating:5", "updating:60", "idle")

        val states = run().map { it as LaunchUi.Updating }

        assertTrue(states.first().waitingToStart)
        assertEquals(listOf<Int?>(null, 5, 60), states.map { it.progress })
        assertEquals(1, pc.requests.count { it.endsWith("/launch") })
    }

    @Test
    fun a_paused_download_is_reported_as_paused() {
        pc.updateSteps = listOf("paused:40", "idle")

        assertTrue((run().single() as LaunchUi.Updating).paused)
    }

    @Test
    fun an_update_that_never_starts_does_not_block_the_stream_for_ever() {
        pc.updateSteps = listOf("pending")

        val states = run(startTimeoutMs = 150)

        assertTrue(states.isNotEmpty() && states.all { (it as LaunchUi.Updating).waitingToStart })
    }

    @Test
    fun a_rejected_credential_a_removed_game_and_a_lost_pc_end_the_wait() {
        assertEquals(listOf<LaunchUi>(LaunchUi.Unauthorized), run(credential = "00".repeat(32)))

        pc.games = mutableListOf()
        assertEquals(listOf<LaunchUi>(LaunchUi.Problem("Rocket League", LaunchProblem.GameRemoved)), run())

        pc.close()
        assertEquals(listOf<LaunchUi>(LaunchUi.Problem("Rocket League", LaunchProblem.Unreachable)), run())
    }

    @Test
    fun the_pc_dropping_out_during_the_update_is_reported_after_a_few_misses() {
        pc.updateSteps = listOf("updating:20")
        val flow = GameUpdates(api, pc.credential, pollIntervalMs = 5).await(game)

        val states = runBlocking {
            val seen = mutableListOf<LaunchUi>()
            flow.collect { seen += it; if (seen.size == 2) pc.close() }
            seen
        }

        assertEquals(LaunchUi.Problem("Rocket League", LaunchProblem.Unreachable), states.last())
    }

    @Test
    fun a_game_is_closed_on_the_pc_by_its_id_and_a_failure_is_visible() = runBlocking {
        assertTrue(api.stop(pc.credential, "g1") is com.lynk.tv.pairing.ApiResult.Ok)
        assertEquals(listOf("g1"), pc.stopped.toList())

        pc.stopAnswer = "fail"
        assertEquals(502, (api.stop(pc.credential, "g1") as com.lynk.tv.pairing.ApiResult.Http).status)
        assertEquals(404, (api.stop(pc.credential, "nope") as com.lynk.tv.pairing.ApiResult.Http).status)
        assertEquals(401, (api.stop("00".repeat(32), "g1") as com.lynk.tv.pairing.ApiResult.Http).status)
    }

    @Test
    fun artwork_is_fetched_by_game_id_with_the_credential() = runBlocking {
        pc.artwork = byteArrayOf(1, 2, 3)

        val ok = api.artwork(pc.credential, "g1") as com.lynk.tv.pairing.ApiResult.Ok
        assertEquals(listOf<Byte>(1, 2, 3), ok.value.toList())

        assertTrue(api.artwork("00".repeat(32), "g1") is com.lynk.tv.pairing.ApiResult.Http)
        pc.artwork = null
        assertEquals(404, (api.artwork(pc.credential, "g1") as com.lynk.tv.pairing.ApiResult.Http).status)
    }
}
