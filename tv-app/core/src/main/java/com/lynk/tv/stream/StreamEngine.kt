package com.lynk.tv.stream

/** One game as the streaming host lists it. Its numeric [id] is looked up at launch time and never stored. */
data class StreamApp(val id: Int, val title: String, val hdr: Boolean)

class StreamHost(
    val uuid: String,
    val name: String,
    val httpsPort: Int,
    /** 0 when nothing runs on the host. */
    val runningAppId: Int,
    val apps: List<StreamApp>,
)

sealed interface EnginePairResult {
    class Paired(val certificate: ByteArray) : EnginePairResult
    data object WrongPin : EnginePairResult
    data object InProgress : EnginePairResult
    data object Failed : EnginePairResult
}

sealed interface EngineHostResult {
    class Ok(val host: StreamHost) : EngineHostResult

    /** The host does not trust this TV (it was unpaired on the PC, or the stored certificate is stale). */
    data object NotPaired : EngineHostResult
    data object Unreachable : EngineHostResult
    data object Failed : EngineHostResult
}

enum class EngineQuitResult { Quit, NotAllowed, Unreachable, Failed }

/**
 * The part of the Moonlight layer Lynk needs, behind an interface so the pairing, launch and quit logic is plain
 * Kotlin and can be tested without Moonlight's classes. The real implementation is [MoonlightEngine].
 */
interface StreamEngine {
    /** Runs the host's pairing exchange with [pin] and returns once the host has finished or given up. Cancellable. */
    suspend fun pair(address: String, pin: String): EnginePairResult

    suspend fun host(address: String, certificate: ByteArray): EngineHostResult

    /** Asks the host to close the running game. The host then restores the monitor. */
    suspend fun quit(address: String, certificate: ByteArray): EngineQuitResult

    /**
     * Forgets this TV's streaming identity (key pair and id) so the next pairing makes a fresh one. A certificate the
     * host already trusts must never be paired a second time, because the host then rejects both entries.
     */
    fun resetIdentity()
}

/** Everything the stream activity needs. Holds the host certificate, so it is not logged. */
class StreamTarget(
    val address: String,
    val httpsPort: Int,
    val app: StreamApp,
    val pcUuid: String,
    val pcName: String,
    val certificate: ByteArray,
    /** The PC's desktop: a mouse is needed, so the gamepad acts as one. */
    val desktop: Boolean = false,
    /** False for the desktop and Big Picture: leaving them asks nothing and closes nothing on the PC. */
    val isGame: Boolean = true,
)

/** Where the host certificate learned while pairing is kept between runs. */
interface StreamCertificateStore {
    suspend fun load(): ByteArray?
    suspend fun save(certificate: ByteArray)
    suspend fun clear()
}
