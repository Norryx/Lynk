package com.lynk.tv.settings

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.emptyPreferences
import com.lynk.tv.stream.VideoResolution
import java.io.File
import java.nio.file.Files
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class SettingsRepositoryTest {
    private val dir: File = Files.createTempDirectory("lynk-ds").toFile()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val file get() = File(dir, "settings.preferences_pb")

    @After
    fun cleanup() {
        scope.cancel()
        dir.deleteRecursively()
    }

    private fun repo() = SettingsRepository(PreferenceDataStoreFactory.create(scope = scope) { file })

    @Test
    fun first_load_creates_a_device_id_and_it_is_persisted_in_the_store_file() = runBlocking {
        val id = repo().load().deviceId
        assertTrue(id.length == 32)
        assertTrue(file.exists())
    }

    @Test
    fun device_id_is_stable_across_loads() = runBlocking {
        val repository = repo()
        assertEquals(repository.load().deviceId, repository.load().deviceId)
    }

    @Test
    fun the_devices_own_size_is_remembered_until_another_is_chosen() = runBlocking {
        // In memory: on Windows the file-backed store cannot be written twice in a test.
        val repository = SettingsRepository(MemoryStore())
        repository.chooseDeviceSize()
        assertTrue(repository.quality.first().useDeviceSize)
        assertEquals(VideoResolution.FullHd, repository.quality.first().resolution)
        repository.chooseResolution(VideoResolution.QuadHd)
        assertEquals(false, repository.quality.first().useDeviceSize)
        assertEquals(VideoResolution.QuadHd, repository.quality.first().resolution)
    }

    @Test
    fun corrupt_store_file_falls_back_to_defaults_instead_of_crashing() = runBlocking {
        file.writeBytes(byteArrayOf(0x7f, 0x01, 0x02, 0x03, 0x04))
        val settings = repo().settings.first()
        assertEquals("", settings.deviceId)
    }
}

private class MemoryStore : DataStore<Preferences> {
    override val data = MutableStateFlow(emptyPreferences())
    override suspend fun updateData(transform: suspend (t: Preferences) -> Preferences): Preferences =
        transform(data.value).also { data.value = it }
}
