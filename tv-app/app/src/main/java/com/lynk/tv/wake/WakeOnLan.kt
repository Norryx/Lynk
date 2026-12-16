package com.lynk.tv.wake

import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Wake-on-LAN. Waking a PC grants nothing: talking to it afterwards still needs the pairing. */
object WakeOnLan {
    private const val PORT = 9

    /** Six 0xFF bytes and the hardware address sixteen times; null when [mac] is not a hardware address. */
    fun magicPacket(mac: String): ByteArray? {
        val parts = mac.split(':', '-')
        if (parts.size != 6 || parts.any { it.length != 2 }) return null
        val address = ByteArray(6) { (parts[it].toIntOrNull(16) ?: return null).toByte() }
        return ByteArray(6 + 16 * 6) { if (it < 6) 0xFF.toByte() else address[(it - 6) % 6] }
    }

    /** Sends the packet a few times to the PC's subnet and to the local broadcast address. True when one left the TV. */
    suspend fun send(mac: String, broadcast: String): Boolean = withContext(Dispatchers.IO) {
        val packet = magicPacket(mac) ?: return@withContext false
        var sent = false
        DatagramSocket().use { socket ->
            socket.broadcast = true
            repeat(3) {
                for (target in listOf(broadcast, "255.255.255.255")) {
                    runCatching { socket.send(DatagramPacket(packet, packet.size, InetAddress.getByName(target), PORT)) }
                        .onSuccess { sent = true }
                }
            }
        }
        sent
    }
}
