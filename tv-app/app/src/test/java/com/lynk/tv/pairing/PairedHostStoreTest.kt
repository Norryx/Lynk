package com.lynk.tv.pairing

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.emptyPreferences
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Test

class PairedHostStoreTest {
    /** In-memory DataStore. The file-backed one cannot rename over an open file on Windows, which breaks repeated writes in tests. */
    private class MemoryStore : DataStore<Preferences> {
        private val state = MutableStateFlow(emptyPreferences())
        override val data: Flow<Preferences> = state
        override suspend fun updateData(transform: suspend (t: Preferences) -> Preferences): Preferences {
            val next = transform(state.value)
            state.value = next
            return next
        }
    }

    /** Reversible stand-in for the Keystore: XOR, so tests can tell plain text from sealed text. */
    private class XorBox(var working: Boolean = true) : SecretBox {
        override fun encrypt(plain: ByteArray) = ByteArray(plain.size) { (plain[it].toInt() xor 0x5A).toByte() }
        override fun decrypt(sealed: ByteArray) = if (!working) null else ByteArray(sealed.size) { (sealed[it].toInt() xor 0x5A).toByte() }
    }

    private val host = PairedHost("host-1", "Test PC", "192.168.1.10", 47600, "ab".repeat(32))
    private val backing = MemoryStore()
    private fun store(box: SecretBox = XorBox()) = PairedHostStore(backing, box)

    @Test
    fun round_trip_and_credential_is_not_stored_in_clear() = runBlocking {
        val s = store()
        s.save(host, "my-secret-credential")

        val (loaded, credential) = s.load()!!

        assertEquals(host, loaded)
        assertEquals("my-secret-credential", credential)
        val raw = backing.data.first().asMap().values.joinToString("|")
        assertFalse(raw.contains("my-secret-credential"))
    }

    @Test
    fun wake_data_is_learned_later_and_a_new_pairing_drops_it() = runBlocking {
        val s = store()
        s.save(host, "secret")
        assertNull(s.load()!!.first.wakeMac) // a pairing made before this feature still loads

        s.updateWake("10:20:30:40:50:60", "192.168.1.255")
        assertEquals("10:20:30:40:50:60", s.load()!!.first.wakeMac)
        assertEquals("192.168.1.255", s.load()!!.first.wakeBroadcast)

        s.save(host.copy(hostId = "host-2"), "secret")
        assertNull(s.load()!!.first.wakeMac)
    }

    @Test
    fun unreadable_credential_counts_as_not_paired() = runBlocking {
        val box = XorBox()
        val s = store(box)
        s.save(host, "secret")
        box.working = false
        assertNull(s.load())
    }

    @Test
    fun clear_forgets_the_pc_and_address_updates_keep_the_identity() = runBlocking {
        val s = store()
        s.save(host, "secret")
        s.updateAddress("192.168.1.99", 47601)
        val (moved, _) = s.load()!!
        assertEquals("192.168.1.99", moved.address)
        assertEquals(host.fingerprint, moved.fingerprint)

        s.clear()
        assertNull(s.load())
    }

    @Test
    fun nothing_stored_means_not_paired() = runBlocking { assertNull(store().load()) }

    @Test
    fun the_streaming_certificate_is_sealed_survives_reads_and_is_dropped_with_the_pairing() = runBlocking {
        val s = store()
        s.save(host, "cred")
        s.saveStreamCertificate(byteArrayOf(1, 2, 3, 4))

        assertEquals(listOf<Byte>(1, 2, 3, 4), s.loadStreamCertificate()?.toList())
        assertFalse(backing.data.first().asMap().values.any { it == "01020304" }) // sealed, not the plain bytes

        s.clearStreamCertificate()
        assertNull(s.loadStreamCertificate())
        assertEquals(host, s.load()!!.first) // the Lynk pairing stays

        s.saveStreamCertificate(byteArrayOf(9))
        s.clear()
        assertNull(s.loadStreamCertificate())
    }
}
