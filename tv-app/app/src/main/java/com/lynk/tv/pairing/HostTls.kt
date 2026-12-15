package com.lynk.tv.pairing

import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager
import okhttp3.OkHttpClient

/**
 * Trust decision for one host. There is no certificate authority: the host identity is the SHA-256
 * fingerprint of its self-signed certificate.
 *
 *  - [pin] set: only that fingerprint is accepted.
 *  - [pin] null (pairing): the first certificate seen is recorded and then pinned for every later
 *    connection of this client, so the code shown to the user cannot be computed for one certificate
 *    and the credential sent to another.
 *
 * This is scoped to the one OkHttpClient built from it and is never installed globally.
 */
class PinTrustManager(pin: String?) : X509TrustManager {
    @Volatile
    var pinnedFingerprint: String? = pin
        private set

    /** Fingerprint of the certificate of the (first) connection, or null before any handshake. */
    val seenFingerprint: String? get() = pinnedFingerprint

    @Synchronized
    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        val leaf = chain?.firstOrNull() ?: throw CertificateException("Empty certificate chain")
        val fingerprint = PairingCrypto.sha256Hex(leaf.encoded)
        val expected = pinnedFingerprint
        if (expected == null) {
            pinnedFingerprint = fingerprint
        } else if (!MessageDigest.isEqual(expected.toByteArray(), fingerprint.toByteArray())) {
            throw CertificateException("Host identity changed")
        }
    }

    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        throw CertificateException("Client certificates are not supported")
    }

    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
}

object HostTls {
    /** Builds a client that trusts only what [trust] allows. Hostname checks are replaced by the pin. */
    fun client(trust: PinTrustManager): OkHttpClient {
        val context = SSLContext.getInstance("TLS")
        context.init(null, arrayOf(trust), SecureRandom())
        return OkHttpClient.Builder()
            .sslSocketFactory(context.socketFactory, trust)
            .hostnameVerifier { _, _ -> true } // identity is the pinned fingerprint, not a DNS name
            .connectTimeout(4, TimeUnit.SECONDS)
            .readTimeout(6, TimeUnit.SECONDS)
            .callTimeout(10, TimeUnit.SECONDS)
            .build()
    }
}
