package com.lynk.tv.stream

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.wifi.WifiManager

/** Reads how the TV is connected right now. */
fun currentLink(context: Context): LinkType {
    val connectivity = context.getSystemService(ConnectivityManager::class.java)
    val capabilities = connectivity.getNetworkCapabilities(connectivity.activeNetwork) ?: return LinkType.Unknown
    return when {
        capabilities.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) -> LinkType.Ethernet
        capabilities.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) -> {
            @Suppress("DEPRECATION")
            val frequency = context.applicationContext.getSystemService(WifiManager::class.java).connectionInfo.frequency
            when {
                frequency <= 0 -> LinkType.Unknown
                frequency < 4900 -> LinkType.Wifi24
                else -> LinkType.Wifi5
            }
        }
        else -> LinkType.Unknown
    }
}
