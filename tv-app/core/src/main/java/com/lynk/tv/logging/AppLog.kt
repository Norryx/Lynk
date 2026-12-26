package com.lynk.tv.logging

import android.util.Log
import java.time.Instant

/**
 * Structured logging facade. Records go to logcat and, once [install] ran, to a rotating file.
 * Never log credentials, pairing codes or other secrets.
 */
object AppLog {
    @Volatile
    private var sink: FileLogSink? = null

    fun install(sink: FileLogSink) {
        this.sink = sink
        val previous = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, error ->
            e("crash", "Uncaught exception on ${thread.name}", error)
            previous?.uncaughtException(thread, error)
        }
    }

    fun d(tag: String, message: String, fields: Map<String, Any?> = emptyMap()) =
        log(LogLevel.Debug, tag, message, fields, null)

    fun i(tag: String, message: String, fields: Map<String, Any?> = emptyMap()) =
        log(LogLevel.Info, tag, message, fields, null)

    fun w(tag: String, message: String, fields: Map<String, Any?> = emptyMap(), throwable: Throwable? = null) =
        log(LogLevel.Warn, tag, message, fields, throwable)

    fun e(tag: String, message: String, throwable: Throwable? = null, fields: Map<String, Any?> = emptyMap()) =
        log(LogLevel.Error, tag, message, fields, throwable)

    private fun log(level: LogLevel, tag: String, message: String, fields: Map<String, Any?>, t: Throwable?) {
        val priority = when (level) {
            LogLevel.Debug -> Log.DEBUG
            LogLevel.Info -> Log.INFO
            LogLevel.Warn -> Log.WARN
            LogLevel.Error -> Log.ERROR
        }
        val text = if (fields.isEmpty()) message else "$message $fields"
        Log.println(priority, "Lynk/$tag", if (t == null) text else text + "\n" + Log.getStackTraceString(t))
        sink?.write(LogFormat.line(Instant.now(), level, tag, message, fields, t))
    }
}
