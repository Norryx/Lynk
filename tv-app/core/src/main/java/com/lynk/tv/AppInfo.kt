package com.lynk.tv

/** Version of host-api.openapi.yaml the Android apps are written against. */
const val API_VERSION = "0.7.0"

/** What the shared code has to know about the app it runs in. */
data class AppInfo(
    val versionName: String,
    val versionCode: Int,
    val gitSha: String,
    /** "tv", "phone" or "tablet", as the PC shows it (contract 0.5.0). */
    val deviceType: String,
    /** Name for the PC's device list when Android does not tell the model. */
    val fallbackName: String,
)
