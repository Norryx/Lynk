package com.lynk.tv.settings

import androidx.datastore.core.DataStore
import androidx.datastore.core.IOException
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.emptyPreferences
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import com.lynk.tv.stream.LinkType
import com.lynk.tv.stream.QualitySettings
import com.lynk.tv.stream.StreamQuality
import com.lynk.tv.stream.VideoCodec
import com.lynk.tv.stream.VideoFps
import com.lynk.tv.stream.VideoResolution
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

    val quality: Flow<QualitySettings> = store.data
        .catch { e ->
            if (e is IOException) emit(emptyPreferences()) else throw e
        }
        .map { prefs ->
            QualitySettings(
                chosenMbps = prefs[QUALITY_CHOICE]?.takeIf { it in StreamQuality.PRESETS },
                measuredMbps = prefs[QUALITY_MEASURED],
                measuredOn = LinkType.entries.firstOrNull { it.name == prefs[QUALITY_LINK] },
                codec = VideoCodec.entries.firstOrNull { it.name == prefs[VIDEO_CODEC] } ?: VideoCodec.Hevc,
                resolution = VideoResolution.entries.firstOrNull { it.name == prefs[VIDEO_RESOLUTION] } ?: VideoResolution.FullHd,
                fps = VideoFps.entries.firstOrNull { it.name == prefs[VIDEO_FPS] } ?: VideoFps.Fps60,
                useDeviceSize = prefs[VIDEO_RESOLUTION] == DEVICE_SIZE,
            )
        }

    val recordStream: Flow<Boolean> = store.data
        .catch { e ->
            if (e is IOException) emit(emptyPreferences()) else throw e
        }
        .map { prefs -> prefs[RECORD_STREAM] == true }

    suspend fun setRecordStream(enabled: Boolean) {
        store.edit { prefs -> prefs[RECORD_STREAM] = enabled }
    }

    /** Whether the stream screen shows Moonlight's live statistics (frame rate, delay, dropped frames). */
    val statsOverlay: Flow<Boolean> = store.data
        .catch { e ->
            if (e is IOException) emit(emptyPreferences()) else throw e
        }
        .map { prefs -> prefs[STATS_OVERLAY] == true }

    suspend fun setStatsOverlay(enabled: Boolean) {
        store.edit { prefs -> prefs[STATS_OVERLAY] = enabled }
    }

    /** Whether the library lists only games that support a controller. */
    val controllerOnly: Flow<Boolean> = store.data
        .catch { e ->
            if (e is IOException) emit(emptyPreferences()) else throw e
        }
        .map { prefs -> prefs[CONTROLLER_ONLY] == true }

    suspend fun setControllerOnly(enabled: Boolean) {
        store.edit { prefs -> prefs[CONTROLLER_ONLY] = enabled }
    }

    /** Whether the readiness check has been shown once, after the first pairing. */
    val readinessSeen: Flow<Boolean> = store.data
        .catch { e ->
            if (e is IOException) emit(emptyPreferences()) else throw e
        }
        .map { prefs -> prefs[READINESS_SEEN] == true }

    suspend fun setReadinessSeen() {
        store.edit { prefs -> prefs[READINESS_SEEN] = true }
    }

    /** Null means automatic. */
    suspend fun chooseCodec(codec: VideoCodec) {
        store.edit { prefs -> prefs[VIDEO_CODEC] = codec.name }
    }

    suspend fun chooseResolution(resolution: VideoResolution) {
        store.edit { prefs -> prefs[VIDEO_RESOLUTION] = resolution.name }
    }

    /** The size of the device's own screen instead of one of the fixed ones. */
    suspend fun chooseDeviceSize() {
        store.edit { prefs -> prefs[VIDEO_RESOLUTION] = DEVICE_SIZE }
    }

    suspend fun chooseFps(fps: VideoFps) {
        store.edit { prefs -> prefs[VIDEO_FPS] = fps.name }
    }

    suspend fun chooseQuality(mbps: Int?) {
        store.edit { prefs -> if (mbps == null) prefs.remove(QUALITY_CHOICE) else prefs[QUALITY_CHOICE] = mbps }
    }

    suspend fun saveMeasurement(mbps: Int, link: LinkType) {
        store.edit { prefs ->
            prefs[QUALITY_MEASURED] = mbps
            prefs[QUALITY_LINK] = link.name
        }
    }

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
        val READINESS_SEEN = booleanPreferencesKey("readiness_seen")
        val RECORD_STREAM = booleanPreferencesKey("record_stream")
        val STATS_OVERLAY = booleanPreferencesKey("stats_overlay")
        val CONTROLLER_ONLY = booleanPreferencesKey("library_controller_only")
        val QUALITY_CHOICE = intPreferencesKey("quality_mbps")
        val VIDEO_CODEC = stringPreferencesKey("video_codec")
        val VIDEO_FPS = stringPreferencesKey("video_fps")
        const val DEVICE_SIZE = "Device"
        val VIDEO_RESOLUTION = stringPreferencesKey("video_resolution")
        val QUALITY_MEASURED = intPreferencesKey("quality_measured_mbps")
        val QUALITY_LINK = stringPreferencesKey("quality_measured_link")
    }
}
