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

/** دليل الحسابات as it draws on the phone, straight from his own .TEFA. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = "w411dp-h1100dp-xhdpi")
class AccountsShotTest {

    /** These screens are reached after the first launch has been answered; the gate itself is ConsentTest's job. */
    @org.junit.Before fun consented() {
        org.robolectric.RuntimeEnvironment.getApplication()
            .getSharedPreferences("consent", android.content.Context.MODE_PRIVATE)
            .edit().putBoolean("accepted", true).commit()
    }

    private fun settle() {
        Thread.sleep(400)
        org.robolectric.Shadows.shadowOf(android.os.Looper.getMainLooper()).idle()
        Thread.sleep(100)
        org.robolectric.Shadows.shadowOf(android.os.Looper.getMainLooper()).idle()
    }

    private fun shot(a: android.app.Activity, name: String, w: Int = 1080, h: Int = 2200) {
        val v = a.window.decorView
        v.measure(View.MeasureSpec.makeMeasureSpec(w, View.MeasureSpec.EXACTLY), View.MeasureSpec.makeMeasureSpec(h, View.MeasureSpec.EXACTLY))
        v.layout(0, 0, w, h)
        val bmp = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
        v.draw(Canvas(bmp))
        File("/tmp/shots").mkdirs()
        File("/tmp/shots/$name.png").outputStream().use { bmp.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }

    /** The whole page measured at its natural height, so one image carries every account. */
    private fun shotWhole(a: android.app.Activity, name: String) {
        val v = a.window.decorView
        v.measure(View.MeasureSpec.makeMeasureSpec(1080, View.MeasureSpec.EXACTLY), View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED))
        val h = v.measuredHeight
        println("WHOLE measured height = $h")
        v.layout(0, 0, 1080, h)
        val bmp = Bitmap.createBitmap(1080, h, Bitmap.Config.ARGB_8888)
        v.draw(Canvas(bmp))
        File("/tmp/shots").mkdirs()
        File("/tmp/shots/$name.png").outputStream().use { bmp.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }

    private fun scrollTo(a: android.app.Activity, y: Int) {
        fun find(v: View): android.widget.ScrollView? {
            if (v is android.widget.ScrollView) return v
            if (v is android.view.ViewGroup) for (i in 0 until v.childCount) find(v.getChildAt(i))?.let { return it }
            return null
        }
        find(a.window.decorView)?.scrollTo(0, y)
        settle()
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

    @Test fun hisAccounts() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood_13910.TEFA").readBytes(), ""); settle()
        a.openAccounts(); settle()
        val t = texts(a)
        File("/tmp/shots/his_accounts.txt").writeText(t)
        val all = a.repoForTest().accounts("")
        println("ACCOUNTS count=" + all.size)
        println("ACCOUNTS numbered=" + all.count { it.number.isNotBlank() } + " unnumbered=" + all.count { it.number.isBlank() })
        println("ACCOUNTS withParentColon=" + all.count { it.name.contains(":") })
        for (x in all.take(6)) println("ACCT " + x.number + " | " + x.name + " | " + x.type + " | " + x.balance)
        assertTrue("the caption must carry the count:\n" + t.take(1500), t.contains("${all.size} حساب"))
        // 1. a name must not print twice: QuickBooks holds no number for 55 of his 64 accounts, and the exporter carries
        //    the name in that column, so the row shows the number only when it is a number
        assertFalse("no account name may print twice:\n" + t.take(3000), t.contains("مياه  مياه") || t.contains("الخزينة  الخزينة") || t.contains("اتعاب مهنية  اتعاب مهنية"))
        assertTrue("a real number still shows:\n" + t.take(1500), t.contains("11000  العملاء"))
        assertTrue("and so does a real number next to a sub-account:\n" + t.take(1500), t.contains("12100  المخزون"))
        // 2. the bank marker must not repeat the type it already spells out
        assertFalse("نقدية/بنك must not print twice:\n" + t.take(3000), t.contains("نقدية/بنك · نقدية/بنك"))
        assertTrue("the bank row still says it is cash:\n" + t.take(3000), t.contains("نقدية/بنك"))
        // 3. no account type may reach the screen in English
        assertFalse("NonPosting must be in Arabic on screen:\n" + t.take(4000), t.contains("NonPosting"))
        assertTrue("and Purchase Orders must carry its Arabic type:\n" + t.take(4000), t.contains("غير مرحّل"))
        // 4. the caption states the count and the source, and tells the reader nothing
        assertFalse("no instruction on screen:\n" + t.take(1500), t.contains("اضغط"))
        assertFalse("and no leftover marker:\n" + t.take(1500), t.contains("(T)"))
        assertTrue("the source must stay stated:\n" + t.take(1500), t.contains("الأرصدة من كويك بوكس"))
        // the balances and the as-of bar are untouched
        assertTrue("balances unchanged:\n" + t.take(6000), t.contains("266,458.60") && t.contains("2,556,839.60") && t.contains("889,355.28"))
        assertTrue("the as-of bar stays:\n" + t.take(1500), t.contains("الرصيد حتى تاريخ 10/12/2026"))
        shot(a, "ac1_his_accounts_top")
        shotWhole(a, "ac0_his_accounts_whole")
        scrollTo(a, 2100); shot(a, "ac2_his_accounts_2")
        scrollTo(a, 4200); shot(a, "ac3_his_accounts_3")
        scrollTo(a, 999999); shot(a, "ac4_his_accounts_end")
        val end = texts(a)
        File("/tmp/shots/his_accounts_end.txt").writeText(end)
    }
}
