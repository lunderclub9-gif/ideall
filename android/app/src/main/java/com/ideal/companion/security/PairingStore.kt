package com.ideal.companion.security

import android.content.Context
import android.util.Base64
import org.json.JSONObject

data class PairingCredentials(
    val serverUrl: String,
    val serverHost: String,
    val serverPort: Int,
    val serverId: String,
    val serverFingerprint: String,
    val deviceId: String,
    val clientPfx: ByteArray,
    val caCertificate: ByteArray
)

class PairingStore(context: Context) {
    private val prefs = context.getSharedPreferences("ideal_pairing", Context.MODE_PRIVATE)
    private val secure = DatabaseKeyStore(context)

    fun save(credentials: PairingCredentials) {
        val json = JSONObject()
            .put("serverUrl", credentials.serverUrl)
            .put("serverHost", credentials.serverHost)
            .put("serverPort", credentials.serverPort)
            .put("serverId", credentials.serverId)
            .put("serverFingerprint", credentials.serverFingerprint)
            .put("deviceId", credentials.deviceId)
            .put("clientPfx", Base64.encodeToString(credentials.clientPfx, Base64.NO_WRAP))
            .put("caCertificate", Base64.encodeToString(credentials.caCertificate, Base64.NO_WRAP))
            .toString()
        val encrypted = secure.encrypt(json.toByteArray(Charsets.UTF_8))
        prefs.edit().putString("credentials", Base64.encodeToString(encrypted, Base64.NO_WRAP)).apply()
    }

    fun load(): PairingCredentials? {
        val value = prefs.getString("credentials", null) ?: return null
        return try {
            val json = JSONObject(String(secure.decrypt(Base64.decode(value, Base64.NO_WRAP)), Charsets.UTF_8))
            PairingCredentials(
                serverUrl = json.getString("serverUrl"),
                serverHost = json.getString("serverHost"),
                serverPort = json.getInt("serverPort"),
                serverId = json.getString("serverId"),
                serverFingerprint = json.getString("serverFingerprint"),
                deviceId = json.getString("deviceId"),
                clientPfx = Base64.decode(json.getString("clientPfx"), Base64.NO_WRAP),
                caCertificate = Base64.decode(json.getString("caCertificate"), Base64.NO_WRAP)
            )
        } catch (_: Exception) { null }
    }

    fun clear() { prefs.edit().remove("credentials").apply() }
}
