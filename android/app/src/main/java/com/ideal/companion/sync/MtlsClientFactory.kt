package com.ideal.companion.sync

import com.ideal.companion.security.PairingCredentials
import okhttp3.OkHttpClient
import java.io.ByteArrayInputStream
import java.security.KeyStore
import java.security.cert.CertificateFactory
import java.security.cert.X509Certificate
import java.util.concurrent.TimeUnit
import javax.net.ssl.KeyManagerFactory
import javax.net.ssl.SSLContext
import javax.net.ssl.TrustManagerFactory
import javax.net.ssl.X509TrustManager

object MtlsClientFactory {
    fun create(credentials: PairingCredentials): OkHttpClient {
        val certificate = CertificateFactory.getInstance("X.509")
            .generateCertificate(ByteArrayInputStream(credentials.caCertificate)) as X509Certificate
        val trustStore = KeyStore.getInstance(KeyStore.getDefaultType()).apply {
            load(null)
            setCertificateEntry("ideal-local-ca", certificate)
        }
        val trustFactory = TrustManagerFactory.getInstance(TrustManagerFactory.getDefaultAlgorithm()).apply {
            init(trustStore)
        }
        val trustManager = trustFactory.trustManagers.filterIsInstance<X509TrustManager>().single()

        val clientStore = KeyStore.getInstance("PKCS12").apply {
            load(ByteArrayInputStream(credentials.clientPfx), null)
        }
        val keyFactory = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm()).apply {
            init(clientStore, null)
        }
        val context = SSLContext.getInstance("TLS").apply {
            init(keyFactory.keyManagers, arrayOf(trustManager), null)
        }
        return OkHttpClient.Builder()
            .sslSocketFactory(context.socketFactory, trustManager)
            .connectTimeout(15, TimeUnit.SECONDS)
            .readTimeout(30, TimeUnit.SECONDS)
            .writeTimeout(30, TimeUnit.SECONDS)
            .build()
    }
}
