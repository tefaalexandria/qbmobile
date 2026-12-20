package com.ahmed.qbviewer

import android.graphics.*
import android.view.View
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File
import java.net.InetAddress
import java.net.ServerSocket

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = "w411dp-h1100dp-xhdpi")
class AboutTest {

    /** These screens are reached after the first launch has been answered; the gate itself is ConsentTest's job. */
    @org.junit.Before fun consented() {
        org.robolectric.RuntimeEnvironment.getApplication()
            .getSharedPreferences("consent", android.content.Context.MODE_PRIVATE)
            .edit().putBoolean("accepted", true).commit()
    }

    /** A stand-in for the published files on the loopback, the same shape the real ones will have. */
    private class Srv {
        val ss = ServerSocket(0, 50, InetAddress.getByName("127.0.0.1"))
        val port = ss.localPort
        private val routes = java.util.concurrent.ConcurrentHashMap<String, Pair<String, ByteArray>>()
        fun route(path: String, type: String, body: ByteArray) { routes[path] = type to body }
        @Volatile private var running = true
        init {
            Thread {
                while (running) {
                    val s = try { ss.accept() } catch (e: Throwable) { break }
                    Thread {
                        try {
                            s.use { sock ->
                                val input = sock.getInputStream().bufferedReader(Charsets.ISO_8859_1)
                                val path = (input.readLine() ?: "").split(" ").getOrNull(1) ?: "/"
                                while (true) { val h = input.readLine() ?: break; if (h.isEmpty()) break }
                                val out = sock.getOutputStream()
                                val r = routes[path]
                                if (r == null) out.write("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".toByteArray())
                                else {
                                    out.write(("HTTP/1.1 200 OK\r\nContent-Type: ${r.first}\r\nContent-Length: ${r.second.size}\r\nConnection: close\r\n\r\n").toByteArray())
                                    out.write(r.second)
                                }
                                out.flush()
                            }
                        } catch (_: Throwable) { }
                    }.apply { isDaemon = true }.start()
                }
            }.apply { isDaemon = true }.start()
        }
        fun stop() { running = false; try { ss.close() } catch (_: Throwable) { } }
    }

    private fun settle() {
        Thread.sleep(300)
        org.robolectric.Shadows.shadowOf(android.os.Looper.getMainLooper()).idle()
        Thread.sleep(400)
        org.robolectric.Shadows.shadowOf(android.os.Looper.getMainLooper()).idle()
    }
    private fun shot(a: android.app.Activity, name: String) {
        val v = a.window.decorView
        v.measure(View.MeasureSpec.makeMeasureSpec(1080, View.MeasureSpec.EXACTLY), View.MeasureSpec.makeMeasureSpec(2200, View.MeasureSpec.EXACTLY))
        v.layout(0, 0, 1080, 2200)
        val bmp = Bitmap.createBitmap(1080, 2200, Bitmap.Config.ARGB_8888)
        v.draw(Canvas(bmp))
        File("/tmp/shots").mkdirs()
        File("/tmp/shots/$name.png").outputStream().use { bmp.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }
    private fun texts(a: android.app.Activity): String {
        val sb = StringBuilder()
        fun walk(v: View) {
            if (v is android.widget.TextView && v.visibility == View.VISIBLE) sb.append(v.text).append("\n")
            if (v is android.view.ViewGroup) for (i in 0 until v.childCount) walk(v.getChildAt(i))
        }
        walk(a.window.decorView)
        return sb.toString()
    }

    @Test fun offline_screen_reads_and_says_it_cannot_check() {
        Update.URL_RELEASE = "http://127.0.0.1:1/qbviewer-version.json"   // nothing listening: no network at all
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openAbout(); settle()
        val t = texts(a)
        assertTrue("the office row is gone at his request:\n$t", !t.contains("مكتب أحمد توفيق للمحاسبة"))
        // The designer is the first row of the card now, with his name beside it, and the two lines that used to sit
        // under the mark are gone.
        assertTrue("the designer row:\n$t", t.contains("تصميم") && t.contains("المحاسب القانوني أحمد توفيق"))
        assertTrue("the old accountant row is gone:\n$t", !t.contains("أحمد توفيق — محاسب قانوني"))
        assertTrue("designer row comes before the place row:\n$t", t.indexOf("تصميم") < t.indexOf("الإسكندرية"))
        assertTrue(t.contains("الإسكندرية"))
        assertTrue(t.contains("01270180195"))
        assertTrue(t.contains("ebnalex@gmail.com"))
        assertTrue(t.contains("github.com/tefaalexandria"))
        val vn = a.packageManager.getPackageInfo(a.packageName, 0).versionName
        assertTrue("the version comes from the build, not from the source:\n$t", t.contains("الإصدار " + vn))
        assertTrue("nothing may be fetched before the button is pressed", !t.contains("بجرب أتصل"))
        shot(a, "70_about_offline")
        a.pressUpdate(); settle()
        val after = texts(a)
        assertTrue("a calm line, no error code:\n$after", after.contains("مش قادر أتأكد من التحديث دلوقتي"))
        shot(a, "71_about_check_failed")
    }

    @Test fun newer_version_downloads_and_hands_over_to_the_installer() {
        val apk = File("build/outputs/apk/debug/app-debug.apk")
        assertTrue("the test needs the built apk to serve", apk.isFile)
        // the served build must be newer than whatever this build is, or the app is right to say it is current
        val me = org.robolectric.RuntimeEnvironment.getApplication().packageManager.getPackageInfo("com.ahmed.qbviewer", 0)
        val nextName = "9.9.9"
        val srv = Srv()
        val digest = Update.sha256Hex(apk.readBytes())
        srv.route("/qbviewer-version.json", "application/json; charset=utf-8",
            """{"tag_name":"v$nextName","assets":[{"name":"qbmobile-$nextName.apk","browser_download_url":"http://127.0.0.1:${srv.port}/qbviewer.apk","size":${apk.length()},"digest":"sha256:$digest"}]}""".toByteArray())
        srv.route("/qbviewer.apk", "application/vnd.android.package-archive", apk.readBytes())
        Update.URL_RELEASE = "http://127.0.0.1:${srv.port}/qbviewer-version.json"
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        org.robolectric.Shadows.shadowOf(a.packageManager).setCanRequestPackageInstalls(true)
        a.openAbout(); settle()
        a.pressUpdate(); settle(); settle(); settle()
        val t = texts(a)
        assertTrue("it must say there is a newer version:\n$t", t.contains(nextName))
        val cached = File(a.cacheDir, "qbviewer-$nextName.apk")
        assertTrue("the apk must be on disk and whole, got ${cached.length()} of ${apk.length()}", cached.isFile && cached.length() == apk.length())
        assertTrue("it must say the download finished or that a permission is needed:\n$t", t.contains("التنزيل خلص") || t.contains("محتاج إذن"))
        shot(a, "72_about_update_ready")
        val started = org.robolectric.Shadows.shadowOf(a).nextStartedActivity
        if (started != null) {
            assertEquals(android.content.Intent.ACTION_VIEW, started.action)
            assertEquals("application/vnd.android.package-archive", started.type)
            assertTrue("the installer must get a read grant", started.flags and android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION != 0)
        }
        srv.stop()
    }

    /** A body that is not the published APK, or whose bytes do not match the published hash, never reaches the installer. */
    @Test fun a_wrong_body_or_a_wrong_hash_is_never_handed_over() {
        val apk = File("build/outputs/apk/debug/app-debug.apk")
        assertTrue("the test needs the built apk to serve", apk.isFile)
        val srv = Srv()
        srv.route("/qbviewer.apk", "application/vnd.android.package-archive", apk.readBytes())
        srv.route("/page.html", "text/html", "<!DOCTYPE html><html><body>not an apk</body></html>".toByteArray())
        val dir = File(System.getProperty("java.io.tmpdir"), "qbhash").apply { mkdirs() }
        assertNull("an HTML body must never be taken for an APK",
            Update.download("http://127.0.0.1:${srv.port}/page.html", File(dir, "page.apk")) { })
        assertNull("a download whose hash does not match must be refused",
            Update.download("http://127.0.0.1:${srv.port}/qbviewer.apk", File(dir, "bad.apk"), "0".repeat(64)) { })
        val ok = Update.download("http://127.0.0.1:${srv.port}/qbviewer.apk", File(dir, "good.apk"), Update.sha256Hex(apk)) { }
        assertNotNull("the matching hash must be accepted", ok)
        assertEquals(apk.length(), ok!!.length())
        srv.stop()
    }

    @Test fun same_or_older_version_says_you_are_current() {
        val srv = Srv()
        srv.route("/qbviewer-version.json", "application/json; charset=utf-8", """{"tag_name":"v0.0.1","assets":[{"name":"qbmobile-0.0.1.apk","browser_download_url":"http://127.0.0.1:1/x.apk","size":1}]}""".toByteArray())
        Update.URL_RELEASE = "http://127.0.0.1:${srv.port}/qbviewer-version.json"
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openAbout(); settle(); a.pressUpdate(); settle()
        assertTrue(texts(a).contains("انت على آخر إصدار"))
        shot(a, "73_about_latest")
        srv.stop()
    }
}
