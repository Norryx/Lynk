package com.lynk.tv.pairing

import java.security.MessageDigest

/** Primitives of the pairing protocol in host-api.openapi.yaml. Independent of the PC implementation. */
object PairingCrypto {
    const val NONCE_BYTES = 16
    private val label = "lynk-pairing-v1".toByteArray(Charsets.US_ASCII)

    fun sha256(data: ByteArray): ByteArray = MessageDigest.getInstance("SHA-256").digest(data)

    fun sha256Hex(data: ByteArray): String = sha256(data).toHex()

    /** 6-digit code. The TV passes the fingerprint of the certificate it actually connected to. */
    fun computeCode(certFingerprint: ByteArray, pcNonce: ByteArray, tvNonce: ByteArray): String {
        require(certFingerprint.size == 32) { "fingerprint must be 32 bytes" }
        require(pcNonce.size == NONCE_BYTES && tvNonce.size == NONCE_BYTES) { "nonces must be 16 bytes" }
        val hash = sha256(label + byteArrayOf(0) + certFingerprint + pcNonce + tvNonce)
        val value = ((hash[0].toLong() and 0xFF) shl 24) or
            ((hash[1].toLong() and 0xFF) shl 16) or
            ((hash[2].toLong() and 0xFF) shl 8) or
            (hash[3].toLong() and 0xFF)
        return (value % 1_000_000L).toString().padStart(6, '0')
    }
}

fun ByteArray.toHex(): String = joinToString("") { "%02x".format(it) }

fun String.hexToBytes(): ByteArray {
    require(length % 2 == 0 && all { it in '0'..'9' || it in 'a'..'f' }) { "invalid hex" }
    return ByteArray(length / 2) { substring(it * 2, it * 2 + 2).toInt(16).toByte() }
}
