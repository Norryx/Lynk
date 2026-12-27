package com.lynk.tv.stream

import com.lynk.tv.library.LaunchProblem
import com.lynk.tv.library.LaunchUi
import com.lynk.tv.library.QuitState
import com.lynk.tv.pairing.FakePc
import com.lynk.tv.pairing.GameDto
import com.lynk.tv.pairing.HostApi
import com.lynk.tv.pairing.HostTls
import com.lynk.tv.pairing.PinTrustManager
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class StreamCoordinatorTest {
    private val pc = FakePc()
    private val engine = FakeEngine()
    private val certs = MemoryCertificates()
    private val api = HostApi(HostTls.client(PinTrustManager(pc.fingerprint)), HostApi.baseUrl("127.0.0.1", pc.port))
    private val coordinator = StreamCoordinator(engine, certs, log = { _, _ -> }, closingPollMs = 1, hostRetryDelaysMs = listOf(1, 1)) { StreamSetup(it, engine, pin = { "1234" }, timeoutMs = 10_000) }
    private val doom = GameDto("g1", "Doom Eternal")
    private val desktopAndDoom = hostWith(StreamApp(3, "Desktop", false), StreamApp(7, "Doom Eternal", true))

    @After
    fun stop() = pc.close()

    private suspend fun launch(game: GameDto = doom) = coordinator.launch(game, api, pc.credential, "192.168.1.5").toList()

    @Test
    fun a_game_is_started_by_its_title_never_through_the_launch_call() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.hostResults = mutableListOf(EngineHostResult.Ok(desktopAndDoom))

        val states = launch(GameDto("g1", "doom ETERNAL"))

        assertEquals(LaunchUi.Starting("doom ETERNAL"), states.first())
        val streaming = states.last() as LaunchUi.Streaming
        assertEquals(7, streaming.target.app.id)
        assertEquals("192.168.1.5", streaming.target.address)
        assertEquals(47984, streaming.target.httpsPort)
        assertEquals("game=g1", pc.sessionQuery) // so that the PC knows what was played
        assertTrue(pc.requests.none { it.contains("/launch") }) // would start the game a second time
    }

    @Test
    fun the_stream_knows_whether_it_shows_the_desktop() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.hostResults = mutableListOf(EngineHostResult.Ok(desktopAndDoom))
        assertTrue((launch(GameDto("d", "Desktop", desktop = true)).last() as LaunchUi.Streaming).target.desktop)

        engine.hostResults = mutableListOf(EngineHostResult.Ok(desktopAndDoom))
        assertEquals(false, (launch().last() as LaunchUi.Streaming).target.desktop)
    }

    @Test
    fun the_desktop_and_big_picture_are_not_games_to_close() = runBlocking {
        certs.stored = byteArrayOf(5)
        suspend fun isGame(game: GameDto): Boolean {
            engine.hostResults = mutableListOf(EngineHostResult.Ok(desktopAndDoom))
            return (launch(game).last() as LaunchUi.Streaming).target.isGame
        }

        assertEquals(false, isGame(GameDto("d", "Desktop", desktop = true)))
        assertEquals(false, isGame(GameDto("d", "Desktop", bigPicture = true)))
        assertEquals(true, isGame(doom))
    }

    @Test
    fun leaving_them_ends_only_the_session_and_a_failure_is_not_shown() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.quitResult = EngineQuitResult.Unreachable

        coordinator.endSession("192.168.1.5")

        assertEquals(listOf("quit"), engine.calls)
        assertTrue(pc.requests.none { it.contains("/stop") })
    }

    @Test
    fun nothing_is_started_while_the_pc_streams_to_another_device() = runBlocking {
        certs.stored = byteArrayOf(5)
        pc.streamingElsewhere = true

        assertEquals(LaunchUi.Problem("Doom Eternal", LaunchProblem.StreamingElsewhere), launch().last())
        assertTrue(engine.calls.isEmpty())

        pc.streamingElsewhere = false
        engine.hostResults = mutableListOf(EngineHostResult.Ok(desktopAndDoom))
        assertTrue(launch().last() is LaunchUi.Streaming)
    }

    @Test
    fun the_first_launch_pairs_the_stream_and_remembers_the_certificate() = runBlocking {
        engine.hostResults = mutableListOf(EngineHostResult.Ok(desktopAndDoom))

        val states = launch()

        assertTrue(states.last() is LaunchUi.Streaming)
        assertEquals(listOf<Byte>(1, 2, 3), certs.stored?.toList())
        assertEquals(1, engine.calls.count { it.startsWith("pair:") })
    }

    @Test
    fun a_pairing_never_reuses_an_identity_the_host_may_already_trust() = runBlocking {
        engine.hostResults = mutableListOf(EngineHostResult.Ok(desktopAndDoom))

        launch()

        assertEquals("reset", engine.calls.first())
        assertTrue(engine.calls.indexOf("reset") < engine.calls.indexOfFirst { it.startsWith("pair:") })
    }

    @Test
    fun a_stored_certificate_means_no_second_pairing() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.hostResults = mutableListOf(EngineHostResult.Ok(desktopAndDoom))

        launch()
        launch()

        assertEquals(0, engine.calls.count { it.startsWith("pair:") })
        assertTrue(pc.requests.none { it.contains("streaming/pairing") })
    }

    @Test
    fun a_game_the_host_does_not_list_is_reported_and_nothing_starts() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.hostResults = mutableListOf(EngineHostResult.Ok(hostWith(StreamApp(3, "Desktop", false))))

        assertEquals(LaunchUi.Problem("Doom Eternal", LaunchProblem.GameNotShared), launch().last())
    }

    @Test
    fun another_running_game_is_reported_but_the_same_game_resumes() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.hostResults = mutableListOf(EngineHostResult.Ok(hostWith(StreamApp(3, "Desktop", false), StreamApp(7, "Doom Eternal", true), running = 3)))
        assertEquals(LaunchUi.Problem("Doom Eternal", LaunchProblem.OtherGameRunning, "Desktop"), launch().last())

        engine.hostResults = mutableListOf(EngineHostResult.Ok(hostWith(StreamApp(7, "Doom Eternal", true), running = 7)))
        assertTrue(launch().last() is LaunchUi.Streaming)
    }

    @Test
    fun a_host_that_forgot_this_tv_is_paired_again_once_from_a_new_identity() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.hostResults = mutableListOf(EngineHostResult.NotPaired, EngineHostResult.Ok(desktopAndDoom))

        val states = launch()

        assertTrue(states.last() is LaunchUi.Streaming)
        assertEquals(listOf("host:5", "reset", "pair:192.168.1.5", "host:1,2,3"), engine.calls)
    }

    @Test
    fun a_host_that_keeps_refusing_ends_in_a_problem_not_a_loop() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.hostResults = mutableListOf(EngineHostResult.NotPaired)

        assertEquals(LaunchUi.Problem("Doom Eternal", LaunchProblem.Failed), launch().last())
    }

    @Test
    fun setup_problems_become_launch_problems() = runBlocking {
        pc.streamingRejection = 503 to "streaming_unavailable"
        engine.pairResult = { kotlinx.coroutines.awaitCancellation() }
        assertEquals(LaunchUi.Problem("Doom Eternal", LaunchProblem.StreamingNotReady), launch().last())

        pc.streamingRejection = 409 to "pairing_busy"
        assertEquals(LaunchUi.Problem("Doom Eternal", LaunchProblem.Busy), launch().last())

        pc.streamingRejection = 401 to "unauthorized"
        assertEquals(LaunchUi.Unauthorized, launch().last())
        assertNull(certs.stored)
    }

    @Test
    fun an_unreachable_host_is_a_problem() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.hostResults = mutableListOf(EngineHostResult.Unreachable)

        assertEquals(LaunchUi.Problem("Doom Eternal", LaunchProblem.Unreachable), launch().last())
    }

    @Test
    fun a_host_that_answers_after_a_short_silence_is_not_a_problem() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.hostResults = mutableListOf(EngineHostResult.Unreachable, EngineHostResult.Unreachable, EngineHostResult.Ok(desktopAndDoom))

        val last = launch().last()

        assertTrue(last is LaunchUi.Streaming)
        assertEquals(3, engine.calls.count { it.startsWith("host:") })
    }

    @Test
    fun a_silent_host_is_asked_a_limited_number_of_times() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.hostResults = mutableListOf(EngineHostResult.Unreachable)

        assertEquals(LaunchUi.Problem("Doom Eternal", LaunchProblem.Unreachable), launch().last())
        assertEquals(3, engine.calls.count { it.startsWith("host:") }) // the first try and the two pauses of the test
    }

    @Test
    fun quitting_asks_the_host_and_ends_idle() = runBlocking {
        certs.stored = byteArrayOf(5)

        val states = coordinator.quit("Doom Eternal", "192.168.1.5").toList()

        assertEquals(listOf(LaunchUi.Ended("Doom Eternal", QuitState.Quitting), LaunchUi.Idle), states)
        assertEquals(listOf("quit"), engine.calls)
    }

    @Test
    fun a_failed_quit_can_be_tried_again_and_a_missing_certificate_cannot_quit() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.quitResult = EngineQuitResult.Unreachable
        assertEquals(LaunchUi.Ended("Doom Eternal", QuitState.Failed), coordinator.quit("Doom Eternal", "192.168.1.5").toList().last())

        certs.stored = null
        assertEquals(LaunchUi.Ended("Doom Eternal", QuitState.Failed), coordinator.quit("Doom Eternal", "192.168.1.5").toList().last())
    }

    @Test
    fun forgetting_clears_the_certificate_and_the_identity() = runBlocking {
        certs.stored = byteArrayOf(5)

        coordinator.forgetStreaming()

        assertNull(certs.stored)
        assertEquals(listOf("reset"), engine.calls)
    }

    private suspend fun resumeWhenPcSays(running: Boolean?) {
        certs.stored = byteArrayOf(5)
        pc.games = mutableListOf(Triple("g1", "Doom Eternal", true))
        pc.gameRunning = running
        engine.hostResults = mutableListOf(EngineHostResult.Ok(hostWith(StreamApp(7, "Doom Eternal", true), running = 7)))
        states = launch()
        assertTrue(states.last() is LaunchUi.Streaming)
    }

    private var states = emptyList<LaunchUi>()

    @Test
    fun a_session_whose_game_was_closed_on_the_pc_is_ended_before_streaming() = runBlocking {
        resumeWhenPcSays(false)

        assertEquals(1, engine.calls.count { it == "quit" })
    }

    @Test
    fun a_game_that_is_still_closing_is_waited_for() = runBlocking {
        pc.closingReads = 3
        resumeWhenPcSays(false)

        assertEquals(4, pc.requests.count { it == "GET /api/v1/games/g1" })
        assertEquals(1, engine.calls.count { it == "quit" })
        assertEquals(1, states.count { it == LaunchUi.Starting("Doom Eternal", waitingForExit = true) })
    }

    @Test
    fun the_game_in_the_way_is_named_so_that_it_is_the_one_closed() = runBlocking {
        certs.stored = byteArrayOf(5)
        engine.hostResults = mutableListOf(
            EngineHostResult.Ok(hostWith(StreamApp(7, "Doom Eternal", true), StreamApp(9, "Rocket League", false), running = 9)),
        )

        assertEquals(LaunchUi.Problem("Doom Eternal", LaunchProblem.OtherGameRunning, "Rocket League"), launch().last())
    }

    @Test
    fun a_game_that_still_runs_is_resumed() = runBlocking {
        resumeWhenPcSays(true)

        assertTrue("quit" !in engine.calls)
    }

    @Test
    fun a_game_the_pc_cannot_judge_is_resumed() = runBlocking {
        resumeWhenPcSays(null)

        assertTrue("quit" !in engine.calls)
    }
}
