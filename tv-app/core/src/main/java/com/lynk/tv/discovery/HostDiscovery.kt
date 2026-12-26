package com.lynk.tv.discovery

import android.content.Context
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.os.Build
import com.lynk.tv.logging.AppLog
import java.net.Inet4Address
import java.util.concurrent.Executors
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow

/** A Lynk PC found on the network. [hostId] comes from the TXT record and is not a secret or a proof of identity. */
data class DiscoveredHost(val serviceName: String, val address: String, val port: Int, val hostId: String?)

/**
 * DNS-SD discovery of `_lynk._tcp` through NsdManager. Resolution is queued one at a time because
 * older Android versions fail concurrent resolves. Discovery is best effort: callers must offer a
 * manual fallback.
 */
class HostDiscovery(context: Context) {
    private val nsd = context.applicationContext.getSystemService(Context.NSD_SERVICE) as NsdManager

    /** Emits the current set of discovered hosts whenever it changes. Collecting starts discovery; cancelling stops it. */
    fun hosts(): Flow<List<DiscoveredHost>> = callbackFlow {
        val found = LinkedHashMap<String, DiscoveredHost>()
        val resolver = Executors.newSingleThreadExecutor()
        val queue = ArrayDeque<NsdServiceInfo>()
        var resolving = false

        fun publish() { trySend(found.values.toList()) }

        fun record(info: NsdServiceInfo) {
            val address = hostAddress(info) ?: return
            val id = info.attributes["id"]?.toString(Charsets.UTF_8)
            synchronized(found) { found[info.serviceName] = DiscoveredHost(info.serviceName, address, info.port, id) }
            publish()
        }

        fun next() {
            val info = synchronized(queue) {
                if (resolving || queue.isEmpty()) return
                resolving = true
                queue.removeFirst()
            }
            val done = { synchronized(queue) { resolving = false }; next() }
            @Suppress("DEPRECATION")
            nsd.resolveService(info, object : NsdManager.ResolveListener {
                override fun onResolveFailed(serviceInfo: NsdServiceInfo, errorCode: Int) {
                    AppLog.w("discovery", "Resolve failed", mapOf("error" to errorCode))
                    done()
                }

                override fun onServiceResolved(serviceInfo: NsdServiceInfo) {
                    record(serviceInfo)
                    done()
                }
            })
        }

        val listener = object : NsdManager.DiscoveryListener {
            override fun onDiscoveryStarted(serviceType: String) = AppLog.i("discovery", "Started")
            override fun onDiscoveryStopped(serviceType: String) = AppLog.i("discovery", "Stopped")
            override fun onStartDiscoveryFailed(serviceType: String, errorCode: Int) {
                AppLog.w("discovery", "Start failed", mapOf("error" to errorCode))
                close()
            }

            override fun onStopDiscoveryFailed(serviceType: String, errorCode: Int) = Unit

            override fun onServiceFound(serviceInfo: NsdServiceInfo) {
                synchronized(queue) { queue.addLast(serviceInfo) }
                next()
            }

            override fun onServiceLost(serviceInfo: NsdServiceInfo) {
                synchronized(found) { found.remove(serviceInfo.serviceName) }
                publish()
            }
        }

        trySend(emptyList())
        nsd.discoverServices(SERVICE_TYPE, NsdManager.PROTOCOL_DNS_SD, listener)
        awaitClose {
            runCatching { nsd.stopServiceDiscovery(listener) }
            resolver.shutdownNow()
        }
    }

    @Suppress("DEPRECATION")
    private fun hostAddress(info: NsdServiceInfo): String? {
        if (Build.VERSION.SDK_INT >= 34) {
            val addresses = info.hostAddresses
            return (addresses.firstOrNull { it is Inet4Address } ?: addresses.firstOrNull())?.hostAddress
        }
        return info.host?.hostAddress
    }

    companion object {
        const val SERVICE_TYPE = "_lynk._tcp."
    }
}
