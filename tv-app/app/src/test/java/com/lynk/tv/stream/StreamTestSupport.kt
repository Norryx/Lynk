package com.lynk.tv.stream

import kotlinx.coroutines.CompletableDeferred

/** Scripted engine: every call is recorded, every answer is set by the test. */
class FakeEngine : StreamEngine {
    val calls = mutableListOf<String>()
    var pairResult: suspend (String) -> EnginePairResult = { EnginePairResult.Paired(byteArrayOf(1, 2, 3)) }
    var hostResults: MutableList<EngineHostResult> = mutableListOf()
    var quitResult = EngineQuitResult.Quit
    var lastPin: String? = null
    @Volatile var pairCancelled = false

    override suspend fun pair(address: String, pin: String): EnginePairResult {
        calls += "pair:$address"
        lastPin = pin
        try {
            return pairResult(pin)
        } catch (e: kotlinx.coroutines.CancellationException) {
            pairCancelled = true
            throw e
        }
    }

    override suspend fun host(address: String, certificate: ByteArray): EngineHostResult {
        calls += "host:${certificate.joinToString(",")}"
        return if (hostResults.size > 1) hostResults.removeAt(0) else hostResults.first()
    }

    override suspend fun quit(address: String, certificate: ByteArray): EngineQuitResult {
        calls += "quit"
        return quitResult
    }

    override fun resetIdentity() {
        calls += "reset"
    }
}

class MemoryCertificates(var stored: ByteArray? = null) : StreamCertificateStore {
    override suspend fun load() = stored
    override suspend fun save(certificate: ByteArray) { stored = certificate }
    override suspend fun clear() { stored = null }
}

fun hostWith(vararg apps: StreamApp, running: Int = 0) = StreamHost("uuid-1", "Test PC", 47984, running, apps.toList())

/** Lets a test hold the engine's pairing open until it says so. */
fun gate(): CompletableDeferred<Unit> = CompletableDeferred()
