package com.lynk.tv.logging

import java.time.Instant

enum class LogLevel(val tag: String) { Debug("D"), Info("I"), Warn("W"), Error("E") }

/** Formats one structured log record as a single JSON line (compact, no trailing newline). */
object LogFormat {
    fun line(
        time: Instant,
        level: LogLevel,
        tag: String,
        message: String,
        fields: Map<String, Any?> = emptyMap(),
        throwable: Throwable? = null,
    ): String = buildString {
        append('{')
        append("\"t\":\"").append(time.toString()).append('"')
        append(",\"level\":\"").append(level.name.lowercase()).append('"')
        append(",\"tag\":").append(quote(tag))
        append(",\"msg\":").append(quote(message))
        for ((key, value) in fields) {
            append(',').append(quote(key)).append(':')
            when (value) {
                null -> append("null")
                is Number, is Boolean -> append(value.toString())
                else -> append(quote(value.toString()))
            }
        }
        if (throwable != null) {
            append(",\"exception\":").append(quote(throwable.javaClass.name))
            append(",\"stack\":").append(quote(throwable.stackTraceToString()))
        }
        append('}')
    }

    fun quote(s: String): String = buildString(s.length + 2) {
        append('"')
        for (c in s) {
            when {
                c == '"' -> append("\\\"")
                c == '\\' -> append("\\\\")
                c == '\n' -> append("\\n")
                c == '\r' -> append("\\r")
                c == '\t' -> append("\\t")
                c < ' ' -> append("\\u%04x".format(c.code))
                else -> append(c)
            }
        }
        append('"')
    }
}
