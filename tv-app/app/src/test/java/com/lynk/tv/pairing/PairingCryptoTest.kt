package com.lynk.tv.pairing

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertThrows
import org.junit.Test

/** Uses the fixed vector from host-api.openapi.yaml; the PC tests assert the same values. */
class PairingCryptoTest {
    private val fp = "2e880d182d8edef4e90347f346c0e3f0c32629a3210d857bdef20c2326901ff5".hexToBytes()
    private val pcNonce = "000102030405060708090a0b0c0d0e0f".hexToBytes()
    private val tvNonce = "101112131415161718191a1b1c1d1e1f".hexToBytes()

    @Test
    fun code_matches_the_contract_vector() {
        assertEquals("955978", PairingCrypto.computeCode(fp, pcNonce, tvNonce))
    }

    @Test
    fun commit_and_claim_hash_match_the_contract_vector() {
        assertEquals("fc2e2c73072bfa2bda03ff9307472debd3cc8105028a8a9e235e35ba8d2e37f4", PairingCrypto.sha256Hex(tvNonce))
        val secret = "202122232425262728292a2b2c2d2e2f303132333435363738393a3b3c3d3e3f".hexToBytes()
        assertEquals("72dbb7336c76780023f83da4c355f2eeea85733b13d3477697917790c1229084", PairingCrypto.sha256Hex(secret))
    }

    @Test
    fun fingerprint_vector_is_sha256_of_the_label() {
        assertEquals(fp.toHex(), PairingCrypto.sha256Hex("lynk-test-certificate".toByteArray()))
    }

    @Test
    fun a_different_certificate_gives_a_different_code() {
        val other = fp.copyOf().also { it[0] = 1 }
        assertNotEquals(PairingCrypto.computeCode(fp, pcNonce, tvNonce), PairingCrypto.computeCode(other, pcNonce, tvNonce))
    }

    @Test
    fun code_is_zero_padded_to_six_digits() {
        repeat(300) { i ->
            val nonce = ByteArray(16).also { it[0] = i.toByte() }
            assertEquals(6, PairingCrypto.computeCode(fp, nonce, tvNonce).length)
        }
    }

    @Test
    fun wrong_sizes_are_rejected() {
        assertThrows(IllegalArgumentException::class.java) { PairingCrypto.computeCode(ByteArray(31), pcNonce, tvNonce) }
        assertThrows(IllegalArgumentException::class.java) { PairingCrypto.computeCode(fp, ByteArray(8), tvNonce) }
    }

    @Test
    fun hex_round_trip_and_strictness() {
        assertEquals("00ff10", byteArrayOf(0, -1, 16).toHex())
        assertThrows(IllegalArgumentException::class.java) { "ZZ".hexToBytes() }
        assertThrows(IllegalArgumentException::class.java) { "ABCD".hexToBytes() }
        assertThrows(IllegalArgumentException::class.java) { "abc".hexToBytes() }
    }
}
