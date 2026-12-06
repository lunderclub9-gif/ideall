package com.ideal.companion.security

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** Protects the SQLCipher key and pairing credentials with a non-exportable Android Keystore key. */
class DatabaseKeyStore(context: Context) {
    private val prefs = context.getSharedPreferences("ideal_secure_store", Context.MODE_PRIVATE)
    private val alias = "ideal_companion_master_key"

    private fun masterKey(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (store.getKey(alias, null) as? SecretKey)?.let { return it }
        val generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        generator.init(
            KeyGenParameterSpec.Builder(
                alias,
                KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT
            ).setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setRandomizedEncryptionRequired(true)
                .build()
        )
        return generator.generateKey()
    }

    fun getOrCreatePassphrase(): ByteArray {
        val stored = prefs.getString("sqlcipher_passphrase", null)
        if (stored != null) return decrypt(Base64.decode(stored, Base64.NO_WRAP))
        val raw = ByteArray(32).also { java.security.SecureRandom().nextBytes(it) }
        prefs.edit().putString("sqlcipher_passphrase", Base64.encodeToString(encrypt(raw), Base64.NO_WRAP)).apply()
        return raw
    }

    fun encrypt(bytes: ByteArray): ByteArray {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, masterKey())
        val encrypted = cipher.doFinal(bytes)
        return cipher.iv + encrypted
    }

    fun decrypt(bytes: ByteArray): ByteArray {
        require(bytes.size > 12) { "Encrypted IDEAL secret is truncated." }
        val iv = bytes.copyOfRange(0, 12)
        val payload = bytes.copyOfRange(12, bytes.size)
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, masterKey(), GCMParameterSpec(128, iv))
        return cipher.doFinal(payload)
    }
}
