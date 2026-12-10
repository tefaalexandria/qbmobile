package com.ahmed.qbviewer

import java.io.File
import java.net.HttpURLConnection
import java.net.URL

/**
 * The only place this app ever touches the network: the update check and the update download, and only after he
 * presses the button. Nothing runs on launch, nothing repeats, nothing is sent. Every other screen stays offline.
 */
object Update {
    /** The published file: a version name, a version code, and a direct APK URL. Read only when the button is pressed. */
    @JvmStatic var URL_VERSION = "https://drive.google.com/uc?export=download&id=1MwuqAQTJGCQeBoWk9zMoCV8SworULv6D"

    data class Info(val version: String, val code: Int, val url: String)

    sealed class Result {
        class Newer(val info: Info) : Result()
        object Latest : Result()
        object Unreachable : Result()
    }

    /** Reads the published file and compares it with the installed build. Never throws, never waits long. */
    fun check(installedVersion: String, installedCode: Int, endpoint: String = URL_VERSION): Result = try {
        val text = get(endpoint)
        val o = org.json.JSONObject(text)
        val v = pick(o, "version", "versionName", "version_name", "latest")
        val c = o.optInt("versionCode", 0)
        val u = pick(o, "url", "apk", "download_url", "downloadUrl")
        when {
            v.isBlank() && c <= 0 -> Result.Unreachable
            isNewer(v, c, installedVersion, installedCode) -> Result.Newer(Info(v.trim(), c, u.trim()))
            else -> Result.Latest
        }
    } catch (e: Throwable) { Result.Unreachable }

    private fun pick(o: org.json.JSONObject, vararg keys: String): String {
        for (k in keys) { val s = o.optString(k, ""); if (s.isNotBlank()) return s }
        return ""
    }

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

    /** Streams the APK to [dest], reporting 0..100. A failure leaves nothing behind: no half file is ever kept.
     *  The hosting service can answer with an HTML page instead of the file (its virus-scan interstitial), so the
     *  body is inspected: an HTML page is followed through its own form once, and only a real zip is ever returned. */
    fun download(url: String, dest: File, onProgress: (Int) -> Unit): File? {
        if (url.isBlank()) return null
        var target = url
        for (attempt in 0..2) {
            if (!fetch(target, dest, onProgress)) { dest.delete(); return null }
            if (isZip(dest)) return dest
            // not the file: the interstitial carries the parameters the real download needs. When it does not, the
            // host's own confirm parameter is tried once, which is what its page does when it is submitted.
            val html = try { dest.readText(Charsets.UTF_8).take(200_000) } catch (e: Throwable) { "" }
            dest.delete()
            val next = confirmUrl(target, html)
                ?: if (target.contains("confirm=")) null else target + (if (target.contains('?')) "&" else "?") + "confirm=t"
            if (next == null || next == target) return null
            target = next
        }
        return null
    }

    /** The form the interstitial prints, turned into the request that returns the bytes. */
    fun confirmUrl(base: String, html: String): String? {
        if (html.isBlank()) return null
        val action = Regex("""<form[^>]*action="([^"]+)"""", RegexOption.IGNORE_CASE).find(html)?.groupValues?.get(1)?.replace("&amp;", "&")
        val fields = Regex("""<input[^>]*type="hidden"[^>]*name="([^"]+)"[^>]*value="([^"]*)"""", RegexOption.IGNORE_CASE)
            .findAll(html).map { it.groupValues[1] to it.groupValues[2].replace("&amp;", "&") }.toList()
        if (fields.isEmpty()) return null
        val root = action ?: base.substringBefore('?')
        val q = fields.joinToString("&") { (k, v) -> k + "=" + java.net.URLEncoder.encode(v, "UTF-8") }
        return (if (root.contains('?')) root + "&" else root + "?") + q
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

    private fun get(url: String): String {
        val c = (URL(url).openConnection() as HttpURLConnection).apply {
            connectTimeout = 8000; readTimeout = 8000; instanceFollowRedirects = true
            requestMethod = "GET"; setRequestProperty("Cache-Control", "no-cache")
        }
        try {
            if (c.responseCode !in 200..299) return ""
            return c.inputStream.use { it.readBytes().toString(Charsets.UTF_8) }.take(65536)
        } finally { try { c.disconnect() } catch (_: Throwable) { } }
    }
                           }
