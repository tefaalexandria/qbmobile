package com.ahmed.qbviewer

import java.nio.ByteBuffer
import javax.crypto.Cipher
import javax.crypto.SecretKeyFactory
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.PBEKeySpec
import javax.crypto.spec.SecretKeySpec

class WrongPasswordOrCorrupt : Exception()
class NotQbMobile : Exception()

/** .QBMOBILE = "QBMOBILE"(8) | version(1) | iterations(4,BE) | salt(16) | iv(12) | AES-256-GCM(sqlite) ; header is the GCM AAD. */
object Crypto {
    private val MAGIC = "QBMOBILE".toByteArray()
    const val HEADER_LEN = 8 + 1 + 4 + 16 + 12
    const val VERSION_PLAIN = 2

    /** 1 = old encrypted container, 2 = plain container, -1 = not one of ours. */
    fun version(file: ByteArray): Int =
        if (file.size > 9 && file.copyOfRange(0, 8).contentEquals(MAGIC)) file[8].toInt() else -1

    /** Format v2: "QBMOBILE"(8) | version(1)=2 | the SQLite database bytes. */
    fun plain(file: ByteArray): ByteArray {
        if (version(file) != VERSION_PLAIN) throw NotQbMobile()
        return file.copyOfRange(9, file.size)
    }

    fun decrypt(file: ByteArray, password: String): ByteArray {
        if (file.size < HEADER_LEN + 16 || !file.copyOfRange(0, 8).contentEquals(MAGIC) || file[8].toInt() != 1) throw NotQbMobile()
        val iter = ByteBuffer.wrap(file, 9, 4).int
        if (iter < 10000 || iter > 5_000_000) throw NotQbMobile()
        val salt = file.copyOfRange(13, 29)
        val iv = file.copyOfRange(29, 41)
        val spec = PBEKeySpec(password.toCharArray(), salt, iter, 256)
        val key = SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256").generateSecret(spec).encoded
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.DECRYPT_MODE, SecretKeySpec(key, "AES"), GCMParameterSpec(128, iv))
        c.updateAAD(file, 0, HEADER_LEN)
        try { return c.doFinal(file, HEADER_LEN, file.size - HEADER_LEN) } catch (e: Exception) { throw WrongPasswordOrCorrupt() }
    }
}
