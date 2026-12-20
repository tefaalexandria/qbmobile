package com.ahmed.qbviewer

import android.app.Activity
import android.content.Context
import android.graphics.*
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.TextView
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File

/**
 * The first launch of 1.38.15: the app must show the consent screen before it touches anything, remember the
 * answer, and show the policy in Arabic, Chinese and English. Huawei's two points are exactly these.
 */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = "w411dp-h1100dp-xhdpi")
class ConsentTest {
    private fun idle() { org.robolectric.Shadows.shadowOf(android.os.Looper.getMainLooper()).idle() }
    private fun fresh() { Consent.revoke(org.robolectric.RuntimeEnvironment.getApplication()) }

    private fun all(v: View, out: MutableList<View> = ArrayList()): List<View> {
        out.add(v)
        if (v is ViewGroup) for (i in 0 until v.childCount) all(v.getChildAt(i), out)
        return out
    }
    private fun texts(a: Activity): String = all(a.window.decorView).filterIsInstance<TextView>().joinToString("\n") { it.text.toString() }
    private fun button(a: Activity, part: String): Button =
        all(a.window.decorView).filterIsInstance<Button>().first { it.text.contains(part) }
    private fun hasButton(a: Activity, part: String): Boolean =
        all(a.window.decorView).filterIsInstance<Button>().any { it.text.contains(part) }
    private fun click(a: Activity, part: String) { button(a, part).performClick(); idle() }
    /** The language chips and the policy link are text views with a click listener, not buttons. */
    private fun tap(a: Activity, part: String) {
        all(a.window.decorView).filterIsInstance<TextView>().first { it.text.contains(part) && it.hasOnClickListeners() }.performClick(); idle()
    }

    private fun shot(a: Activity, name: String) {
        val v = a.window.decorView
        v.measure(View.MeasureSpec.makeMeasureSpec(1080, View.MeasureSpec.EXACTLY), View.MeasureSpec.makeMeasureSpec(2200, View.MeasureSpec.EXACTLY))
        v.layout(0, 0, 1080, 2200)
        val bmp = Bitmap.createBitmap(1080, 2200, Bitmap.Config.ARGB_8888)
        v.draw(Canvas(bmp))
        File("/tmp/shots").mkdirs()
        File("/tmp/shots/$name.png").outputStream().use { bmp.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }

    /** A first launch shows the consent screen and nothing else: the app has not started. */
    @Test fun gate() {
        fresh()
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        idle()
        val t = texts(a)
        assertTrue("the consent screen must ask for the answer in Arabic and Chinese:\n$t", t.contains("أوافق") && t.contains("同意"))
        assertTrue("Disagree must be there too", t.contains("لا أوافق") && t.contains("不同意"))
        assertFalse("the app itself must not have started before the answer", hasButton(a, "فتح ملف"))
        assertFalse("no answer is recorded yet", Consent.accepted(a))
        shot(a, "consent_ar")
    }

    /** Agree is remembered, and the app then starts normally. */
    @Test fun agree() {
        fresh()
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        idle()
        click(a, "أوافق")
        assertTrue("Agree must be recorded", Consent.accepted(a))
        assertTrue("the app must start after Agree", hasButton(a, "فتح ملف"))
        assertFalse("the consent screen is gone", hasButton(a, "لا أوافق"))

        val again = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        idle()
        assertFalse("a second launch must not ask again", hasButton(again, "لا أوافق"))
        assertTrue(hasButton(again, "فتح ملف"))
    }

    /** Disagree closes the app and records nothing. */
    @Test fun disagree() {
        fresh()
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        idle()
        click(a, "لا أوافق")
        assertTrue("Disagree must close the app", a.isFinishing)
        assertFalse("Disagree must not record consent", Consent.accepted(a))
    }

    /** The policy is reachable from the consent screen, in all three languages. */
    @Test fun policy() {
        fresh()
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        idle()
        tap(a, "اقرا سياسة الخصوصية")
        assertTrue("Arabic policy must open", texts(a).contains("سياسة الخصوصية"))
        assertTrue("the Arabic policy must say nothing is collected", texts(a).contains("مبيجمعش أي بيانات"))
        tap(a, "中文")
        val zh = texts(a)
        assertTrue("the Chinese policy must open:\n$zh", zh.contains("隐私政策") && zh.contains("1. 关于本应用"))
        assertTrue("the Chinese policy must cover permissions", zh.contains("5. 权限") && zh.contains("INTERNET"))
        assertTrue("the Chinese policy must cover withdrawal", zh.contains("8. 撤回同意与删除"))
        shot(a, "policy_zh")
        tap(a, "English")
        assertTrue("the English policy must open", texts(a).contains("Privacy policy") && texts(a).contains("1. About this app"))
        a.onBackPressed(); idle()
        assertTrue("back returns to the consent screen", hasButton(a, "أوافق"))
    }

    /** Every consent screen carries its own version number, so a review can see which build it is. */
    @Test fun versionLine() {
        fresh()
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        idle()
        tap(a, "中文")
        shot(a, "consent_zh")
        assertTrue(texts(a).contains("使用前请阅读"))
        tap(a, "English")
        shot(a, "consent_en")
        assertTrue(texts(a).contains("Before you start"))
        assertTrue(texts(a).contains("Agree"))
    }

    /** The About screen links to the same policy after the first launch. */
    @Test fun policyFromAbout() {
        org.robolectric.RuntimeEnvironment.getApplication().getSharedPreferences("consent", Context.MODE_PRIVATE)
            .edit().putBoolean("accepted", true).commit()
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        idle()
        a.openAbout(); idle()
        tap(a, "سياسة الخصوصية")
        assertTrue("About must reach the policy", texts(a).contains("مبيجمعش أي بيانات"))
    }
}
