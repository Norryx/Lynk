import java.util.Properties

// Top-level build file. Plugin versions come from gradle/libs.versions.toml.
plugins {
    alias(libs.plugins.android.application) apply false
    alias(libs.plugins.android.library) apply false
    alias(libs.plugins.kotlin.compose) apply false
    alias(libs.plugins.kotlin.serialization) apply false
}

// Short git sha for version metadata; falls back to "unknown" outside a git checkout.
val gitSha: String by extra(try {
    providers.exec {
        commandLine("git", "rev-parse", "--short", "HEAD")
        isIgnoreExitValue = true
    }.standardOutput.asText.get().trim().ifEmpty { "unknown" }
} catch (e: Exception) {
    "unknown"
})

// Release signing. The key never lives in the repository: `tv-app/keystore.properties` (git-ignored) with storeFile,
// storePassword, keyAlias and keyPassword, or the environment variables LYNK_KEYSTORE, LYNK_KEYSTORE_PASSWORD,
// LYNK_KEY_ALIAS and LYNK_KEY_PASSWORD. With neither, assembleRelease produces an unsigned APK. Both apps use the same key.
val signing: Map<String, String> by extra(run {
    val file = rootProject.file("keystore.properties")
    val fromFile = Properties().takeIf { file.exists() }?.also { props -> file.inputStream().use { props.load(it) } }
    fun pick(key: String, env: String): String? = fromFile?.getProperty(key) ?: System.getenv(env)
    listOfNotNull(
        pick("storeFile", "LYNK_KEYSTORE")?.let { "storeFile" to it },
        pick("storePassword", "LYNK_KEYSTORE_PASSWORD")?.let { "storePassword" to it },
        pick("keyAlias", "LYNK_KEY_ALIAS")?.let { "keyAlias" to it },
        pick("keyPassword", "LYNK_KEY_PASSWORD")?.let { "keyPassword" to it },
    ).toMap().takeIf { it.size == 4 } ?: emptyMap()
})
