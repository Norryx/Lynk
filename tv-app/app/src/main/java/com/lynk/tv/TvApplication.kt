package com.lynk.tv

import android.app.Application

class TvApplication : Application() {
    val container: AppContainer by lazy {
        AppContainer(this, AppInfo(BuildConfig.VERSION_NAME, BuildConfig.VERSION_CODE, BuildConfig.GIT_SHA, "tv", "Android TV"))
    }

    override fun onCreate() {
        super.onCreate()
        // Install logging and the crash handler as early as possible.
        container
    }
}
