pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
        // Only for the Moonlight module's controller extension library.
        maven {
            url = uri("https://jitpack.io")
            content { includeGroup("com.github.cgutman") }
        }
    }
}

rootProject.name = "lynk-tv"
include(":app")
include(":core")
include(":mobile")
include(":moonlight")
