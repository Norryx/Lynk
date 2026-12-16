package com.lynk.tv

import android.app.Activity
import android.app.LocaleManager
import android.content.Context
import android.content.res.Configuration
import android.os.Build
import android.os.LocaleList
import java.util.Locale

/** The language of the app: the TV's, or one the user picked. [tag] is empty for the TV's. */
enum class AppLanguage(val tag: String) {
    System(""),
    Czech("cs"),
    English("en");

    fun next(): AppLanguage = entries[(ordinal + 1) % entries.size]

    companion object {
        private const val STORE = "language"
        private const val KEY = "tag"

        fun of(tag: String?): AppLanguage = entries.firstOrNull { it.tag == tag } ?: System

        /** Android 13 and newer keep a language per app themselves; older versions need it stored and applied here. */
        fun current(context: Context): AppLanguage =
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                val locales = context.getSystemService(LocaleManager::class.java).applicationLocales
                of(if (locales.isEmpty) "" else locales[0].language)
            } else {
                of(context.getSharedPreferences(STORE, Context.MODE_PRIVATE).getString(KEY, ""))
            }

        /** Switches the language and redraws [activity] in it. */
        fun choose(activity: Activity, language: AppLanguage) {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                activity.getSystemService(LocaleManager::class.java).applicationLocales = LocaleList.forLanguageTags(language.tag)
            } else {
                activity.getSharedPreferences(STORE, Context.MODE_PRIVATE).edit().putString(KEY, language.tag).apply()
                activity.recreate()
            }
        }

        /** The context whose texts are in the chosen language, for Activity.attachBaseContext. */
        fun wrap(base: Context): Context {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) return base
            val language = current(base)
            if (language == System) return base
            val configuration = Configuration(base.resources.configuration)
            configuration.setLocale(Locale.forLanguageTag(language.tag))
            return base.createConfigurationContext(configuration)
        }
    }
}
