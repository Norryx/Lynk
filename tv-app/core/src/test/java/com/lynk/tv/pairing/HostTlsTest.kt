package com.lynk.tv.pairing

import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class HostTlsTest {
    private val pcs = mutableListOf<FakePc>()

    @After
    fun cleanup() = pcs.forEach { it.close() }

    private fun pc() = FakePc().also { pcs += it }
    private fun api(trust: PinTrustManager, pc: FakePc) = HostApi(HostTls.client(trust), HostApi.baseUrl("127.0.0.1", pc.port))

    @Test
    fun pinned_client_accepts_only_the_pinned_certificate() = runBlocking {
        val real = pc()
        val impostor = pc()

        val ok = api(PinTrustManager(real.fingerprint), real).health()
        val bad = api(PinTrustManager(real.fingerprint), impostor).health()

        assertTrue(ok is ApiResult.Ok)
        assertTrue("an impostor with a valid-looking self-signed certificate must be refused", bad is ApiResult.Identity)
    }

    @Test
    fun first_use_records_the_fingerprint_and_pins_it_for_later_connections() = runBlocking {
        val first = pc()
        val second = pc()
        val trust = PinTrustManager(null)
        assertNull(trust.seenFingerprint)

        assertTrue(api(trust, first).health() is ApiResult.Ok)
        assertEquals(first.fingerprint, trust.seenFingerprint)

        // Same trust manager, different certificate: refused.
        assertTrue(api(trust, second).health() is ApiResult.Identity)
        assertEquals(first.fingerprint, trust.seenFingerprint)
    }

    @Test
    fun authenticated_status_needs_the_credential() = runBlocking {
        val pc = pc()
        val a = api(PinTrustManager(pc.fingerprint), pc)

        val denied = a.hostStatus("00".repeat(32))
        val allowed = a.hostStatus(pc.credential)

        assertTrue(denied is ApiResult.Http && denied.status == 401 && denied.code == "unauthorized")
        assertEquals("streaming", (allowed as ApiResult.Ok).value.state)
    }

    @Test
    fun client_certificates_are_never_accepted() {
        val trust = PinTrustManager(null)
        org.junit.Assert.assertThrows(java.security.cert.CertificateException::class.java) {
            trust.checkClientTrusted(emptyArray(), "RSA")
        }
    }
}
