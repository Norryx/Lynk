package com.lynk.tv

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class ParseAddressTest {
    private fun parse(s: String) = HomeViewModel.parseAddress(s)

    @Test
    fun plain_ip_uses_the_default_port() {
        assertEquals(HostTarget("192.168.1.20", "192.168.1.20", 47600), parse("192.168.1.20"))
    }

    @Test
    fun explicit_port_and_whitespace_and_scheme_are_handled() {
        assertEquals(47601, parse("  192.168.1.20:47601 ")!!.port)
        assertEquals("pc.local", parse("https://pc.local/")!!.address)
    }

    @Test
    fun rejects_garbage_that_could_redirect_the_request() {
        listOf("", " ", "a b", "host/path", "user@host", "a:b:c", "host:0", "host:70000", "host:abc", "-bad", "bad-", "http://x@y").forEach {
            assertNull("should reject '$it'", parse(it))
        }
    }
}
