package com.lynk.tv.settings

/**
 * Non-secret settings. Credentials for the paired PC must never be stored here; they belong in
 * Android Keystore-backed storage (Phase 2).
 */
data class AppSettings(
    /** Stable, non-secret identifier for this TV, generated on first launch. */
    val deviceId: String,
)
