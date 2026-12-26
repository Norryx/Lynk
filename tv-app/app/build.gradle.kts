import java.util.Properties

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.kotlin.serialization)
}

// Short git sha for version metadata; falls back to "unknown" outside a git checkout.
val gitSha: String = try {
    providers.exec {
        commandLine("git", "rev-parse", "--short", "HEAD")
        isIgnoreExitValue = true
    }.standardOutput.asText.get().trim().ifEmpty { "unknown" }
} catch (e: Exception) {
    "unknown"
}

// Release signing. The key never lives in the repository: `tv-app/keystore.properties` (git-ignored) with storeFile,
// storePassword, keyAlias and keyPassword, or the environment variables LYNK_KEYSTORE, LYNK_KEYSTORE_PASSWORD,
// LYNK_KEY_ALIAS and LYNK_KEY_PASSWORD. With neither, assembleRelease produces an unsigned APK.
val signing: Map<String, String> = run {
    val file = rootProject.file("keystore.properties")
    val fromFile = Properties().takeIf { file.exists() }?.also { props -> file.inputStream().use { props.load(it) } }
    fun pick(key: String, env: String): String? = fromFile?.getProperty(key) ?: System.getenv(env)
    listOfNotNull(
        pick("storeFile", "LYNK_KEYSTORE")?.let { "storeFile" to it },
        pick("storePassword", "LYNK_KEYSTORE_PASSWORD")?.let { "storePassword" to it },
        pick("keyAlias", "LYNK_KEY_ALIAS")?.let { "keyAlias" to it },
        pick("keyPassword", "LYNK_KEY_PASSWORD")?.let { "keyPassword" to it },
    ).toMap().takeIf { it.size == 4 } ?: emptyMap()
}

android {
    namespace = "com.lynk.tv"
    compileSdk = 37

    defaultConfig {
        applicationId = "com.lynk.tv"
        // androidx.tv:tv-material 1.1.0 and androidx.datastore 1.3.0 declare minSdk 23 and 24. The Moonlight module's minSdk was
        // raised from upstream's 21 to match.
        minSdk = 24
        targetSdk = 36
        // CI passes -PlynkVersionCode=<build number>; a local build keeps 1.
        versionCode = (project.findProperty("lynkVersionCode") as String?)?.toIntOrNull() ?: 1
        versionName = "0.1.0"

        buildConfigField("String", "GIT_SHA", "\"$gitSha\"")
        // Semver of host-api.openapi.yaml this build was written against.
        buildConfigField("String", "API_VERSION", "\"0.4.9\"")
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }

    signingConfigs {
        if (signing.isNotEmpty()) {
            create("release") {
                storeFile = rootProject.file(signing.getValue("storeFile"))
                storePassword = signing.getValue("storePassword")
                keyAlias = signing.getValue("keyAlias")
                keyPassword = signing.getValue("keyPassword")
            }
        }
    }

    buildTypes {
        release {
            // Moonlight's native code and reflection break under R8 and nothing was proven to be safe to strip.
            isMinifyEnabled = false
            if (signing.isNotEmpty()) signingConfig = signingConfigs.getByName("release")
        }
    }

    compileOptions {
        // java.time on API < 26.
        isCoreLibraryDesugaringEnabled = true
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    testOptions {
        unitTests {
            isIncludeAndroidResources = true
            all {
                // Robolectric installs Conscrypt as a JVM-wide security provider, which breaks the plain
                // JDK TLS used by the pairing tests when both run in one JVM. One JVM per test class.
                it.forkEvery = 1
                it.testLogging {
                    events("failed")
                    exceptionFormat = org.gradle.api.tasks.testing.logging.TestExceptionFormat.FULL
                }
            }
        }
    }

    lint {
        abortOnError = true
        warningsAsErrors = false
    }
}

dependencies {
    coreLibraryDesugaring("com.android.tools:desugar_jdk_libs:2.1.5")
    // Upstream Moonlight Android with a short patch list (see tv-app/README.md). Only its stream activity is used.
    implementation(project(":moonlight"))
    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(libs.androidx.datastore.preferences)
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.foundation)
    implementation(libs.androidx.compose.ui.tooling.preview)
    implementation(libs.androidx.tv.material)
    implementation(libs.kotlinx.coroutines.android)
    implementation(libs.okhttp)
    implementation(libs.kotlinx.serialization.json)

    debugImplementation(libs.androidx.compose.ui.tooling)
    debugImplementation(libs.androidx.compose.ui.test.manifest)

    testImplementation(libs.junit)
    testImplementation(libs.kotlinx.coroutines.test)
    testImplementation(libs.robolectric)
    testImplementation(libs.okhttp.tls)
    testImplementation(platform(libs.androidx.compose.bom))
    testImplementation(libs.androidx.compose.ui.test.junit4)
}
