package com.ahmed.qbviewer

import android.content.Intent
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows
import org.robolectric.annotation.Config
import java.io.File
import java.net.URL
import java.security.MessageDigest

/**
 * The update path end to end against the published build: the app reads the published version on its own, downloads
 * that file through the hosting service's interstitial, and hands Android's installer the exact bytes it downloaded.
 */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class UpdateTest {
    private fun sha(b: ByteArray): String = MessageDigest.getInstance("SHA-256").digest(b).joinToString("") { "%02x".format(it) }
    private fun sha(f: File): String = sha(f.readBytes())
    private fun idOf(url: String): String = Regex("id=([A-Za-z0-9_-]+)").find(url)?.groupValues?.get(1) ?: error("no id in $url")

    @Test fun selfUpdate() {
        // 1. an older install (the oldest build in the field) asks the published file what the newest build is
        val r = Update.check("0.9.10", 21)
        assertTrue("check said $r", r is Update.Result.Newer)
        val info = (r as Update.Result.Newer).info
        val published = JSONObject(URL(Update.URL_VERSION).readText())
        assertEquals("published version", published.getString("version"), info.version)
        assertEquals("published versionCode", published.getInt("versionCode"), info.code)
        println("DETECTED version=${info.version} code=${info.code}")

        // 2. download it the way the app does, from the real host
        val dir = File(System.getProperty("java.io.tmpdir"), "updtest").apply { mkdirs() }
        val dest = File(dir, "qbviewer-${info.version}.apk")
        var last = -1
        val f = Update.download(info.url, dest) { last = it }
        assertNotNull("download failed", f)
        assertTrue("downloaded file is not an APK (zip)", Update.isZip(f!!))
        assertEquals("downloaded bytes are not the published build", published.getString("sha256"), sha(f))
        println("DOWNLOADED ${f.length()} bytes, progress $last%, sha ${sha(f)}")

        // 3. the same file through the short Drive link, which answers with the interstitial page first
        val f2 = Update.download("https://drive.google.com/uc?export=download&id=" + idOf(info.url), File(dir, "via-interstitial.apk")) { }
        assertNotNull("interstitial download failed", f2)
        assertTrue("interstitial result is not an APK", Update.isZip(f2!!))
        assertEquals("interstitial bytes differ from the published build", published.getString("sha256"), sha(f2))
        println("INTERSTITIAL ok: ${f2.length()} bytes")

        // 4. hand it to Android's installer, and read the bytes back through the URI it fires
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        val cached = File(a.cacheDir, "qbviewer-${info.version}.apk")
        f.copyTo(cached, overwrite = true)
        a.installApk(cached)
        val i = Shadows.shadowOf(a).nextStartedActivity
        assertNotNull("no install intent was fired", i)
        assertEquals(Intent.ACTION_VIEW, i!!.action)
        assertEquals("application/vnd.android.package-archive", i.type)
        assertEquals("content", i.data!!.scheme)
        assertEquals("${a.packageName}.apk", i.data!!.authority)
        assertTrue("read grant missing", i.flags and Intent.FLAG_GRANT_READ_URI_PERMISSION != 0)
        val served = a.contentResolver.openInputStream(i.data!!)!!.use { it.readBytes() }
        assertEquals("the installer must receive the exact downloaded bytes", published.getString("sha256"), sha(served))
        println("INSTALL HANDOFF ok: ${i.data} served ${served.size} bytes")

        // 5. the build being shipped right now: same download, same interstitial, same hash check, by its own URL,
        //    so the bytes proven here are the bytes of this build and not of whatever the channel points at yet
        val fresh = File("src/test/resources/new_apk.txt")
        if (fresh.isFile) {
            val (url, want) = fresh.readLines().filter { it.isNotBlank() }.let { it[0] to it[1] }
            val f3 = Update.download(url, File(dir, "new-build.apk")) { }
            assertNotNull("new build download failed", f3)
            assertTrue("new build is not an APK", Update.isZip(f3!!))
            assertEquals("new build bytes differ from its published hash", want, sha(f3))
            println("NEW BUILD ok: ${f3.length()} bytes, sha ${sha(f3)}")
        }
    }
}
