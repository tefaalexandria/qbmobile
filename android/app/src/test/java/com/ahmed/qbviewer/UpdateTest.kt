package com.ahmed.qbviewer

import android.content.Intent
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows
import org.robolectric.annotation.Config
import java.io.File

/**
 * The update path end to end against the published build on GitHub: the app reads the latest release on its own,
 * downloads that release's APK, checks the bytes against the published sha256, and hands Android's installer exactly
 * those bytes. No other host is involved.
 */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class UpdateTest {
    private fun sha(b: ByteArray): String = Update.sha256Hex(b)
    private fun sha(f: File): String = Update.sha256Hex(f)

    @Test fun selfUpdate() {
        // 1. an older install asks GitHub what the newest release is
        val r = Update.check("0.9.10", 21)
        assertTrue("check said $r", r is Update.Result.Newer)
        val info = (r as Update.Result.Newer).info
        assertTrue("version must look like a version: '${info.version}'", info.version.firstOrNull()?.isDigit() == true)
        assertTrue("the APK must come from the release page: '${info.url}'",
            info.url.startsWith("https://github.com/tefaalexandria/qbmobile/releases/download/"))
        assertTrue("the release must publish a sha256, got '${info.sha256}'", info.sha256.length == 64)
        println("DETECTED version=${info.version} code=${info.code} sha=${info.sha256}")

        // 2. download it the way the app does, and check the bytes against the published hash
        val dir = File(System.getProperty("java.io.tmpdir"), "updtest").apply { mkdirs() }
        val dest = File(dir, "qbviewer-${info.version}.apk")
        val f = Update.download(info.url, dest, info.sha256) { }
        assertNotNull("download failed", f)
        assertTrue("downloaded file is not an APK (zip)", Update.isZip(f!!))
        assertEquals("downloaded bytes do not match the published sha256", info.sha256, sha(f))
        println("DOWNLOADED ${f.length()} bytes, sha ${sha(f)}")

        // 3. a file whose hash does not match is thrown away, never installed
        val bad = File(dir, "wrong-hash.apk")
        assertNull("a download with a wrong expected hash must be refused", Update.download(info.url, bad, "0".repeat(64)) { })
        assertFalse("the refused file must not be left on disk", bad.exists())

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
        assertEquals("the installer must receive the exact downloaded bytes", info.sha256, sha(served))
        println("INSTALL HANDOFF ok: ${i.data} served ${served.size} bytes")
    }

    /** The release JSON is read without a network, so the parsing rules are pinned down. */
    @Test fun releaseJsonIsReadTheGithubWay() {
        val json = """{"tag_name":"v1.40.2","assets":[
            {"name":"notes.txt","browser_download_url":"https://example.test/notes.txt","size":10},
            {"name":"qbmobile-1.40.2.apk","browser_download_url":"https://github.com/tefaalexandria/qbmobile/releases/download/v1.40.2/qbmobile-1.40.2.apk","size":1234,"digest":"sha256:${"a".repeat(64)}"}]}"""
        val r = Update.parseRelease(json, "1.38.14", 53)
        assertTrue("a newer tag must be reported as newer: $r", r is Update.Result.Newer)
        val info = (r as Update.Result.Newer).info
        assertEquals("1.40.2", info.version)
        assertEquals("a".repeat(64), info.sha256)
        assertEquals(1234L, info.size)
        assertTrue("the apk asset is picked, not the first asset", info.url.endsWith("qbmobile-1.40.2.apk"))
        assertTrue("the same release against the same build is not newer",
            Update.parseRelease(json, "1.40.2", 60) is Update.Result.Latest)
        assertTrue("a release without an apk is unusable",
            Update.parseRelease("""{"tag_name":"v9.9.9","assets":[]}""", "1.38.14", 53) is Update.Result.Unreachable)
        assertTrue("a body that is not a release is unusable",
            Update.parseRelease("<html>404</html>", "1.38.14", 53) is Update.Result.Unreachable)
        assertEquals("the sidecar hash file is found when a release ships one",
            "https://example.test/qbmobile-1.40.2.apk.sha256",
            Update.sidecarUrl("""{"assets":[{"name":"qbmobile-1.40.2.apk.sha256","browser_download_url":"https://example.test/qbmobile-1.40.2.apk.sha256"}]}"""))
    }
}
