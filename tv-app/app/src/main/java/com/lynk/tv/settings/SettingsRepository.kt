package com.lynk.tv.settings

import androidx.datastore.core.DataStore
import androidx.datastore.core.IOException
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.emptyPreferences
import androidx.datastore.preferences.core.stringPreferencesKey
import java.util.UUID
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.catch
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map

/**
 * Settings on top of Preferences DataStore, which writes atomically (temp file + rename), so a
 * crash cannot leave a half-written file. A corrupt or unreadable store falls back to defaults.
 */
class SettingsRepository(private val store: DataStore<Preferences>) {

    val settings: Flow<AppSettings> = store.data
        .catch { e ->
            if (e is IOException) emit(emptyPreferences()) else throw e
        }
        .map { prefs -> AppSettings(deviceId = prefs[DEVICE_ID].orEmpty()) }

    /** Returns the settings, creating and persisting the device id on first use. */
    suspend fun load(): AppSettings {
        val current = settings.first()
        if (current.deviceId.isNotEmpty()) return current
        val id = UUID.randomUUID().toString().replace("-", "")
        store.edit { prefs ->
            if (prefs[DEVICE_ID].isNullOrEmpty()) prefs[DEVICE_ID] = id
        }
        return settings.first()
    }

    private companion object {
        val DEVICE_ID = stringPreferencesKey("device_id")
    }
}
