package com.lynk.tv.diagnostics

import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.file.Files
import java.time.Instant
import java.util.zip.ZipInputStream
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class DiagnosticBundleTest {
    private val info = BundleInfo(
        versionName = "0.1.0", versionCode = 1, gitSha = "abc1234", apiVersion = "0.1.1",
        androidRelease = "14", sdkInt = 34, device = "Acme TV", exportedAt = Instant.parse("2026-01-01T00:00:00Z"),
        hostState = "Offline", settingsSummary = mapOf("deviceId" to "dev1"),
    )

    private fun unzip(bytes: ByteArray): Map<String, String> {
        val result = linkedMapOf<String, String>()
        ZipInputStream(ByteArrayInputStream(bytes)).use { zip ->
            generateSequence { zip.nextEntry }.forEach { e -> result[e.name] = zip.readBytes().toString(Charsets.UTF_8) }
        }
        return result
    }

    @Test
    fun bundle_contains_version_settings_and_logs() {
        val log = File.createTempFile("tv-app", ".log").apply { writeText("{\"msg\":\"hello\"}\n"); deleteOnExit() }
        val out = ByteArrayOutputStream()

        DiagnosticBundle.write(out, info, listOf(log))

        val entries = unzip(out.toByteArray())
        assertEquals(setOf("version.json", "settings.json", "logs/${log.name}"), entries.keys)
        assertTrue(entries.getValue("version.json").contains("\"gitSha\":\"abc1234\""))
        assertTrue(entries.getValue("version.json").contains("\"sdkInt\":34"))
        assertTrue(entries.getValue("settings.json").contains("\"deviceId\":\"dev1\""))
        assertTrue(entries.getValue("logs/${log.name}").contains("hello"))
    }

    @Test
    fun secret_looking_settings_are_redacted() {
        val json = DiagnosticBundle.settingsJson(mapOf("deviceId" to "d", "pairingToken" to "s3cret", "apiKey" to "k"))
        assertTrue(json.contains("\"deviceId\":\"d\""))
        assertTrue(json.contains("\"pairingToken\":\"[redacted]\""))
        assertTrue(json.contains("\"apiKey\":\"[redacted]\""))
        assertTrue(!json.contains("s3cret"))
    }

    @Test
    fun empty_log_list_still_produces_a_valid_zip() {
        val dir = Files.createTempDirectory("lrs").toFile()
        val out = ByteArrayOutputStream()
        DiagnosticBundle.write(out, info, emptyList())
        assertEquals(setOf("version.json", "settings.json"), unzip(out.toByteArray()).keys)
        dir.deleteRecursively()
    }
}
