package com.lynk.tv.pairing

import java.security.SecureRandom
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flow

enum class PairingFailure { Unreachable, IdentityError, RateLimited, Protocol }

sealed interface PairingState {
    data object Connecting : PairingState

    /** The user must confirm that the PC shows the same [code]. [remainingMs] counts down from the host's lifetime. */
    data class ShowCode(val code: String, val deadlineMs: Long) : PairingState

    data class Paired(val credential: String, val hostId: String, val fingerprint: String) : PairingState
    data object Rejected : PairingState
    data object Expired : PairingState
    data class Failed(val reason: PairingFailure) : PairingState
}

/**
 * Client side of the pairing protocol. Emits states until a terminal one (Paired, Rejected,
 * Expired, Failed). Cancelling the collector abandons the attempt; the PC lets it expire.
 */
class PairingFlow(
    private val trust: PinTrustManager,
    private val api: HostApi,
    private val deviceName: String,
    private val random: (Int) -> ByteArray = { n -> ByteArray(n).also { SecureRandom().nextBytes(it) } },
    private val pollIntervalMs: Long = 1500,
    private val lifetimeMs: Long = 120_000,
    private val now: () -> Long = { System.nanoTime() / 1_000_000 },
    private val deviceType: String = "tv",
) {
    fun run(): Flow<PairingState> = flow {
        emit(PairingState.Connecting)

        val tvNonce = random(PairingCrypto.NONCE_BYTES)
        val claimSecret = random(32)

        val started = when (
            val r = api.startPairing(deviceName, PairingCrypto.sha256Hex(tvNonce), PairingCrypto.sha256Hex(claimSecret), deviceType)
        ) {
            is ApiResult.Ok -> r.value
            else -> return@flow emit(PairingState.Failed(failureOf(r)))
        }
        val deadline = now() + lifetimeMs

        val pcNonce = runCatching { started.pcNonce.hexToBytes() }.getOrNull()
        if (pcNonce == null || pcNonce.size != PairingCrypto.NONCE_BYTES) {
            return@flow emit(PairingState.Failed(PairingFailure.Protocol))
        }

        when (val r = api.reveal(started.challengeId, tvNonce.toHex())) {
            is ApiResult.Ok -> Unit
            else -> return@flow emit(PairingState.Failed(failureOf(r)))
        }

        val fingerprint = trust.seenFingerprint ?: return@flow emit(PairingState.Failed(PairingFailure.Protocol))
        val code = PairingCrypto.computeCode(fingerprint.hexToBytes(), pcNonce, tvNonce)
        emit(PairingState.ShowCode(code, deadline))

        var failures = 0
        while (now() < deadline + 5_000) {
            delay(pollIntervalMs)
            when (val r = api.claim(started.challengeId, claimSecret.toHex())) {
                is ApiResult.Ok -> when (val v = r.value) {
                    is ClaimResult.Approved ->
                        return@flow emit(PairingState.Paired(v.credential, v.hostId, fingerprint))
                    ClaimResult.Pending -> failures = 0
                }
                is ApiResult.Http -> when {
                    r.status == 410 && r.code == "pairing_rejected" -> return@flow emit(PairingState.Rejected)
                    r.status == 410 || r.status == 404 -> return@flow emit(PairingState.Expired)
                    else -> return@flow emit(PairingState.Failed(failureOf(r)))
                }
                is ApiResult.Network -> if (++failures >= 3) return@flow emit(PairingState.Failed(PairingFailure.Unreachable))
                is ApiResult.Identity -> return@flow emit(PairingState.Failed(PairingFailure.IdentityError))
            }
        }
        emit(PairingState.Expired)
    }

    private fun failureOf(r: ApiResult<*>): PairingFailure = when (r) {
        is ApiResult.Network -> PairingFailure.Unreachable
        is ApiResult.Identity -> PairingFailure.IdentityError
        is ApiResult.Http -> if (r.status == 429) PairingFailure.RateLimited else PairingFailure.Protocol
        is ApiResult.Ok -> PairingFailure.Protocol
    }
}
