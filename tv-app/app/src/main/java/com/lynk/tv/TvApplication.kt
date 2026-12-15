package com.lynk.tv

import android.app.Application

class TvApplication : Application() {
    val container: AppContainer by lazy { AppContainer(this) }

    override fun onCreate() {
        super.onCreate()
        // Install logging and the crash handler as early as possible.
        container
    }
}
