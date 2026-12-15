package com.lynk.tv.logging

import java.io.File
import java.nio.file.Files
import java.time.Instant
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class LoggingTest {
    private val dir: File = Files.createTempDirectory("lynk-log").toFile()

    @After
    fun cleanup() {
        dir.deleteRecursively()
    }

    @Test
    fun line_is_single_line_json_with_fields_and_escapes() {
        val line = LogFormat.line(
            Instant.parse("2026-01-02T03:04:05Z"), LogLevel.Warn, "net",
            "said \"hi\"\nthere", mapOf("port" to 47600, "ok" to true, "name" to "tv", "none" to null),
        )
        assertFalse(line.contains('\n'))
        assertEquals(
            "{\"t\":\"2026-01-02T03:04:05Z\",\"level\":\"warn\",\"tag\":\"net\"," +
                "\"msg\":\"said \\\"hi\\\"\\nthere\",\"port\":47600,\"ok\":true,\"name\":\"tv\",\"none\":null}",
            line,
        )
    }

    @Test
    fun line_includes_exception_details() {
        val line = LogFormat.line(Instant.EPOCH, LogLevel.Error, "t", "boom", throwable = IllegalStateException("bad"))
        assertTrue(line.contains("\"exception\":\"java.lang.IllegalStateException\""))
        assertTrue(line.contains("\"stack\":"))
    }

    @Test
    fun control_characters_are_escaped() {
        assertEquals("\"a\\u0001b\"", LogFormat.quote("a\u0001b"))
    }

    @Test
    fun sink_appends_lines_and_rotates_when_too_large() {
        val sink = FileLogSink(dir, maxBytes = 100)
        repeat(10) { sink.write("x".repeat(30) + it) }

        val files = sink.files()
        assertEquals(2, files.size)
        assertTrue(sink.current.exists())
        // Newest line is in the current file, and total retention stays bounded.
        assertTrue(sink.current.readText().contains("x".repeat(30) + "9"))
        assertTrue(files.sumOf { it.length() } < 10 * 40)
    }

    @Test
    fun sink_never_throws_when_directory_is_unwritable() {
        val blocker = File(dir, "file").apply { writeText("not a dir") }
        FileLogSink(File(blocker, "sub")).write("line") // parent is a file, so mkdirs fails
    }
}
