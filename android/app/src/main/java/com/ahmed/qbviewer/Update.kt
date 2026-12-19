package com.ahmed.qbviewer

import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

/**
 * The only place this app ever touches the network: the update check and the update download, and only after he
 * presses the button. Nothing runs on launch, nothing repeats, nothing is sent. Every other screen stays offline.
 *
 * The update channel is the GitHub release page of this app: the latest published release says which version is
 * current, which file is its APK, and what the APK's sha256 is. The downloaded file is checked against that hash
 * before Android's installer is allowed to see it.
 */
object Update {
    /** The published releases of this app. Read only when he presses the button. */
    @JvmStatic var URL_RELEASE = "https://api.github.com/repos/tefaalexandria/qbmobile/releases/latest"
    const val RELEASES_PAGE = "https://github.com/tefaalexandria/qbmobile/releases/latest"

    /** A published release: its version, the APK, and the hash the bytes must match. */
    data class Info(val version: String, val code: Int, val url: String, val sha256: String, val size: Long)

    sealed class Result {
        class Newer(val info: Info) : Result()
        object Latest : Result()
        object Unreachable : Result()
    }

    /** Reads the latest GitHub release and compares it with the installed build. Never throws, never waits long. */
    fun check(installedVersion: String, installedCode: Int, endpoint: String = URL_RELEASE): Result {
        return try {
        val text = get(endpoint) ?: return Result.Unreachable
        val r = parseRelease(text, installedVersion, installedCode)
        if (r is Result.Newer && r.info.sha256.isBlank()) {
            // no digest on the asset: the release may carry the hash as its own small file
            val side = sidecarUrl(text)
            val s = if (side == null) "" else shaFromText(get(side) ?: "")
            if (s.isNotBlank()) Result.Newer(r.info.copy(sha256 = s)) else r
        } else r
        } catch (e: Throwable) { Result.Unreachable }
    }

    /** The release JSON, read on its own so the parsing can be tested without a network. */
    fun parseRelease(json: String, installedVersion: String, installedCode: Int): Result {
        return try {
        val o = org.json.JSONObject(json)
        val tag = o.optString("tag_name", "")
        if (tag.isBlank()) return Result.Unreachable
        val version = tag.trim().removePrefix("v").removePrefix("V")
        val assets = o.optJSONArray("assets")
        val names = ArrayList<String>(); val urls = ArrayList<String>()
        val digests = ArrayList<String>(); val sizes = ArrayList<Long>()
        if (assets != null) for (i in 0 until assets.length()) {
            val a = assets.optJSONObject(i) ?: continue
            names.add(a.optString("name", ""))
            urls.add(a.optString("browser_download_url", ""))
            digests.add(a.optString("digest", ""))
            sizes.add(a.optLong("size", 0L))
        }
        val i = pickApkIndex(names)
        if (i < 0 || urls[i].isBlank()) return Result.Unreachable
        val sha = digests[i].trim().removePrefix("sha256:").lowercase()
        val info = Info(version, 0, urls[i], sha, sizes[i])
        if (isNewer(version, 0, installedVersion, installedCode)) Result.Newer(info) else Result.Latest
        } catch (e: Throwable) { Result.Unreachable }
    }

    /** The first asset whose name is an APK; -1 when there is none. */
    fun pickApkIndex(names: List<String>): Int {
        for (i in names.indices) if (names[i].endsWith(".apk", ignoreCase = true)) return i
        return -1
    }

    /** The address of a `<apk>.sha256` companion file, when the release publishes one. */
    fun sidecarUrl(json: String): String? {
        return try {
        val assets = org.json.JSONObject(json).optJSONArray("assets") ?: return null
        for (i in 0 until assets.length()) {
            val a = assets.optJSONObject(i) ?: continue
            val n = a.optString("name", "")
            if (n.endsWith(".apk.sha256", ignoreCase = true) || n.equals("sha256.txt", ignoreCase = true)) {
                val u = a.optString("browser_download_url", "")
                if (u.isNotBlank()) return u
            }
        }
        null
        } catch (e: Throwable) { null }
    }

    /** The first 64-character hex run in a checksum file. */
    fun shaFromText(text: String): String =
        Regex("\\b[0-9a-fA-F]{64}\\b").find(text)?.value?.lowercase() ?: ""

    /** The version code decides when both sides carry one: it is the number Android itself compares. Otherwise the
     *  name is compared by number, not by text, so 0.9.9 reads as older than 0.9.13. */
    fun isNewer(remote: String, remoteCode: Int, installed: String, installedCode: Int): Boolean {
        if (remoteCode > 0 && installedCode > 0) return remoteCode > installedCode
        val a = parts(remote); val b = parts(installed)
        for (i in 0 until maxOf(a.size, b.size)) {
            val x = a.getOrElse(i) { 0 }; val y = b.getOrElse(i) { 0 }
            if (x != y) return x > y
        }
        return false
    }

    private fun parts(v: String): List<Int> = v.trim().split('.', '-', '+', ' ')
        .filter { it.isNotEmpty() }.map { it.takeWhile { c -> c.isDigit() }.toIntOrNull() ?: 0 }

    /** Streams the APK to [dest], reporting 0..100. The bytes are only kept when they are a real APK and, when the
     *  release published a hash, when they match it. Anything else leaves no file behind. */
    fun download(url: String, dest: File, expectedSha256: String = "", onProgress: (Int) -> Unit): File? {
        if (url.isBlank()) return null
        if (!fetch(url, dest, onProgress)) { dest.delete(); return null }
        if (!isZip(dest)) { dest.delete(); return null }
        if (expectedSha256.isNotBlank() && sha256Hex(dest) != expectedSha256.trim().lowercase()) {
            dest.delete(); return null
        }
        return dest
    }

    fun sha256Hex(f: File): String = sha256Hex(f.readBytes())

    fun sha256Hex(bytes: ByteArray): String {
        val d = MessageDigest.getInstance("SHA-256").digest(bytes)
        val sb = StringBuilder(d.size * 2)
        for (b in d) sb.append(String.format("%02x", b))
        return sb.toString()
    }

    /** A real APK is a zip: it starts with PK and ends with an end-of-central-directory record. */
    fun isZip(f: File): Boolean {
        if (f.length() < 1024) return false
        val head = ByteArray(2)
        f.inputStream().use { it.read(head) }
        if (head[0] != 'P'.code.toByte() || head[1] != 'K'.code.toByte()) return false
        val tailLen = minOf(f.length(), 66000L).toInt()
        val tail = ByteArray(tailLen)
        java.io.RandomAccessFile(f, "r").use { it.seek(f.length() - tailLen); it.readFully(tail) }
        for (i in tail.size - 22 downTo 0) if (tail[i] == 0x50.toByte() && tail[i + 1] == 0x4b.toByte() &&
            tail[i + 2] == 0x05.toByte() && tail[i + 3] == 0x06.toByte()) return true
        return false
    }

    /** One request to one file. Returns false on anything that is not a complete body. */
    private fun fetch(url: String, dest: File, onProgress: (Int) -> Unit): Boolean {
        var conn: HttpURLConnection? = null
        try {
            dest.parentFile?.mkdirs()
            if (dest.exists()) dest.delete()
            conn = (URL(url).openConnection() as HttpURLConnection).apply {
                connectTimeout = 10000; readTimeout = 20000; instanceFollowRedirects = true
                requestMethod = "GET"; setRequestProperty("Cache-Control", "no-cache")
                setRequestProperty("User-Agent", "QBMOBILE-Android")
            }
            if (conn.responseCode !in 200..299) return false
            val total = conn.contentLengthLong
            conn.inputStream.use { input ->
                dest.outputStream().use { out ->
                    val buf = ByteArray(64 * 1024)
                    var read = 0L; var last = -1
                    while (true) {
                        val n = input.read(buf); if (n <= 0) break
                        out.write(buf, 0, n); read += n
                        if (total > 0) {
                            val p = (read * 100 / total).toInt()
                            if (p != last) { last = p; onProgress(p) }
                        }
                    }
                    out.flush()
                }
            }
            return dest.length() > 0
        } catch (e: Throwable) { return false }
        finally { try { conn?.disconnect() } catch (_: Throwable) { } }
    }

    private fun get(url: String): String? {
        var c: HttpURLConnection? = null
        return try {
            c = (URL(url).openConnection() as HttpURLConnection).apply {
                connectTimeout = 8000; readTimeout = 8000; instanceFollowRedirects = true
                requestMethod = "GET"; setRequestProperty("Cache-Control", "no-cache")
                setRequestProperty("User-Agent", "QBMOBILE-Android")
                setRequestProperty("Accept", "application/vnd.github+json")
            }
            if (c.responseCode !in 200..299) return null
            c.inputStream.use { it.readBytes().toString(Charsets.UTF_8) }.take(65536)
        } catch (e: Throwable) { null }
        finally { try { c?.disconnect() } catch (_: Throwable) { } }
    }
}
