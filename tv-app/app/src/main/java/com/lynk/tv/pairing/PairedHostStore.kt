package com.lynk.tv.pairing

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import kotlinx.coroutines.flow.first

/** The PC this TV is paired with. The host identity is [fingerprint]; [address] is only where it was last seen. */
data class PairedHost(
    val hostId: String,
    val name: String,
    val address: String,
    val port: Int,
    val fingerprint: String,
)

/**
 * Persists the paired host. The credential is encrypted with a [SecretBox] before it reaches
 * DataStore, so it is never stored in the clear. A credential that cannot be decrypted counts as
 * "not paired" rather than as an error.
 */
class PairedHostStore(private val store: DataStore<Preferences>, private val box: SecretBox) {
    suspend fun save(host: PairedHost, credential: String) {
        val sealed = box.encrypt(credential.toByteArray(Charsets.UTF_8)).toHex()
        store.edit { p ->
            p[HOST_ID] = host.hostId
            p[NAME] = host.name
            p[ADDRESS] = host.address
            p[PORT] = host.port
            p[FINGERPRINT] = host.fingerprint
            p[CREDENTIAL] = sealed
        }
    }

    /** The paired host and its credential, or null when unpaired or the credential is unreadable. */
    suspend fun load(): Pair<PairedHost, String>? {
        val p = store.data.first()
        val sealed = p[CREDENTIAL]?.let { runCatching { it.hexToBytes() }.getOrNull() } ?: return null
        val credential = box.decrypt(sealed)?.toString(Charsets.UTF_8) ?: return null
        val host = PairedHost(
            hostId = p[HOST_ID] ?: return null,
            name = p[NAME] ?: return null,
            address = p[ADDRESS] ?: return null,
            port = p[PORT] ?: return null,
            fingerprint = p[FINGERPRINT] ?: return null,
        )
        return host to credential
    }

    suspend fun updateAddress(address: String, port: Int) {
        store.edit { p ->
            p[ADDRESS] = address
            p[PORT] = port
        }
    }

    suspend fun clear() {
        store.edit { it.clear() }
    }

    private companion object {
        val HOST_ID = stringPreferencesKey("host_id")
        val NAME = stringPreferencesKey("host_name")
        val ADDRESS = stringPreferencesKey("host_address")
        val PORT = intPreferencesKey("host_port")
        val FINGERPRINT = stringPreferencesKey("host_fingerprint")
        val CREDENTIAL = stringPreferencesKey("host_credential")
    }
}
