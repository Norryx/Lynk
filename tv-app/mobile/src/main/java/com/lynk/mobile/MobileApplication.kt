package com.lynk.mobile

import android.app.Application
import com.lynk.tv.AppContainer
import com.lynk.tv.AppInfo

class MobileApplication : Application() {
    val container: AppContainer by lazy {
        // 600 dp is Android's own line between a phone and a tablet.
        val type = if (resources.configuration.smallestScreenWidthDp >= 600) "tablet" else "phone"
        AppContainer(this, AppInfo(BuildConfig.VERSION_NAME, BuildConfig.VERSION_CODE, BuildConfig.GIT_SHA, type, "Android"))
    }

    override fun onCreate() {
        super.onCreate()
        // Install logging and the crash handler as early as possible.
        container
    }
}
