package com.lynk.tv.diagnostics

import com.lynk.tv.logging.LogFormat
import java.io.File
import java.io.OutputStream
import java.time.Instant
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

data class BundleInfo(
    val versionName: String,
    val versionCode: Int,
    val gitSha: String,
    val apiVersion: String,
    val androidRelease: String,
    val sdkInt: Int,
    val device: String,
    val exportedAt: Instant,
    val hostState: String,
    val settingsSummary: Map<String, String>,
)

/** Writes the support bundle zip: version.json, settings.json and the log files. */
object DiagnosticBundle {
    fun write(out: OutputStream, info: BundleInfo, logFiles: List<File>) {
        ZipOutputStream(out).use { zip ->
            zip.entry("version.json", versionJson(info))
            zip.entry("settings.json", settingsJson(info.settingsSummary))
            for (file in logFiles) {
                zip.putNextEntry(ZipEntry("logs/${file.name}"))
                try {
                    file.inputStream().use { it.copyTo(zip) }
                } finally {
                    zip.closeEntry()
                }
            }
        }
    }

    internal fun versionJson(i: BundleInfo): String = obj(
        "versionName" to i.versionName,
        "versionCode" to i.versionCode,
        "gitSha" to i.gitSha,
        "apiVersion" to i.apiVersion,
        "android" to i.androidRelease,
        "sdkInt" to i.sdkInt,
        "device" to i.device,
        "exportedAt" to i.exportedAt.toString(),
        "hostState" to i.hostState,
    )

    private val secretFragments = listOf("secret", "token", "password", "credential", "key")

    internal fun settingsJson(summary: Map<String, String>): String =
        obj(*summary.map { (k, v) ->
            k to if (secretFragments.any { k.contains(it, ignoreCase = true) }) "[redacted]" else v
        }.toTypedArray())

    private fun obj(vararg pairs: Pair<String, Any>): String =
        pairs.joinToString(",", "{", "}") { (k, v) ->
            LogFormat.quote(k) + ":" + if (v is Number) v.toString() else LogFormat.quote(v.toString())
        }

    private fun ZipOutputStream.entry(name: String, content: String) {
        putNextEntry(ZipEntry(name))
        write(content.toByteArray(Charsets.UTF_8))
        closeEntry()
    }
}
