package com.lynk.tv.logging

import java.io.File

/**
 * Appends JSON lines to `<dir>/tv-app.log`. When the file exceeds [maxBytes] it is moved to
 * `tv-app.1.log` (replacing the previous one), so at most about 2 x [maxBytes] stay on disk.
 * Each write is flushed so lines survive a crash.
 */
class FileLogSink(private val dir: File, private val maxBytes: Long = 512 * 1024, private val name: String = "tv-app") {
    private val lock = Any()
    val current: File get() = File(dir, "$name.log")
    private val previous: File get() = File(dir, "$name.1.log")

    fun write(line: String) {
        synchronized(lock) {
            try {
                dir.mkdirs()
                if (current.length() > maxBytes) {
                    previous.delete()
                    current.renameTo(previous)
                }
                current.appendText(line + "\n", Charsets.UTF_8)
            } catch (_: java.io.IOException) {
                // Logging must never crash the app.
            }
        }
    }

    /** Existing log files, oldest first. */
    fun files(): List<File> = listOf(previous, current).filter { it.exists() }
}
