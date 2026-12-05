package com.ideal.companion.sync

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager

@Serializable
data class PairClaimRequest(
    val pairingId: String,
    val code: String,
    val sas: String,
    val deviceName: String
)

@Serializable
data class PairClaimResponse(
    val ok: Boolean = false,
    val deviceId: String = "",
    val certificatePfxBase64: String = "",
    val caCertificateBase64: String = "",
    val serverFingerprint: String = "",
    val serverHost: String = "",
    val serverPort: Int = 8443,
    val serverId: String = "",
    val message: String = ""
)

class PairingApiClient {
    private val json = Json { ignoreUnknownKeys = true }

    suspend fun claim(
        serverHost: String,
        serverPort: Int,
        expectedFingerprint: String,
        pairingId: String,
        code: String,
        sas: String,
        deviceName: String
    ): PairClaimResponse = withContext(Dispatchers.IO) {
        val expected = expectedFingerprint.replace(":", "").replace(" ", "").uppercase()
        require(expected.matches(Regex("[0-9A-F]{64}"))) { "Server fingerprint must be 64 hexadecimal characters." }
        val pinManager = object : X509TrustManager {
            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
            override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) {
                throw CertificateException("Client certificate is not used during initial pairing.")
            }
            override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
                val leaf = chain.firstOrNull() ?: throw CertificateException("Server did not present a certificate.")
                val actual = MessageDigest.getInstance("SHA-256").digest(leaf.encoded)
                    .joinToString("") { "%02X".format(it) }
                if (actual != expected) throw CertificateException("Server TLS fingerprint mismatch.")
            }
        }
        val ssl = SSLContext.getInstance("TLS").apply { init(null, arrayOf(pinManager), null) }
        val client = OkHttpClient.Builder()
            .sslSocketFactory(ssl.socketFactory, pinManager)
            .connectTimeout(15, TimeUnit.SECONDS)
            .readTimeout(20, TimeUnit.SECONDS)
            .build()
        val base = "https://$serverHost:$serverPort"
        val body = json.encodeToString(PairClaimRequest.serializer(), PairClaimRequest(pairingId, code, sas, deviceName))
            .toRequestBody("application/json".toMediaType())
        val request = Request.Builder().url("$base/v1/pair/claim").post(body).build()
        return client.newCall(request).execute().use { response ->
            val raw = response.body?.string().orEmpty()
            if (!response.isSuccessful) throw IllegalStateException("Pairing rejected (" + response.code + ").")
            json.decodeFromString(PairClaimResponse.serializer(), raw)
        }
    }
}
