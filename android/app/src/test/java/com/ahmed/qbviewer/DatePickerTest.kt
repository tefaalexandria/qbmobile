package com.ahmed.qbviewer

import android.app.Activity
import android.app.DatePickerDialog
import android.view.View
import android.widget.EditText
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import java.io.File

@RunWith(RobolectricTestRunner::class)
@org.robolectric.annotation.GraphicsMode(org.robolectric.annotation.GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = "w411dp-h1100dp-xhdpi")
class DatePickerTest {

    /** These screens are reached after the first launch has been answered; the gate itself is ConsentTest's job. */
    @org.junit.Before fun consented() {
        org.robolectric.RuntimeEnvironment.getApplication()
            .getSharedPreferences("consent", android.content.Context.MODE_PRIVATE)
            .edit().putBoolean("accepted", true).commit()
    }

    private fun settle() {
        Thread.sleep(200)
        org.robolectric.Shadows.shadowOf(android.os.Looper.getMainLooper()).idle()
    }
    /** The date field, not the search box: the one whose text reads as a date. */
    private fun dateField(a: Activity): EditText? {
        val hits = ArrayList<EditText>()
        fun find(v: View) {
            if (v is EditText && v.visibility == View.VISIBLE &&
                Regex("^\\d{4}-\\d{2}-\\d{2}$").matches(v.text.toString().trim())) hits.add(v)
            if (v is android.view.ViewGroup) for (i in 0 until v.childCount) find(v.getChildAt(i))
        }
        find(a.window.decorView)
        return hits.firstOrNull()
    }
    private fun texts(a: Activity): String {
        val sb = StringBuilder()
        fun walk(v: View) {
            if (v is android.widget.TextView && v.visibility == View.VISIBLE) sb.append(v.text).append("\n")
            if (v is android.view.ViewGroup) for (i in 0 until v.childCount) walk(v.getChildAt(i))
        }
        walk(a.window.decorView)
        return sb.toString()
    }

    /** Every screen that shows a date must open a calendar when that date is tapped — his words: أي ريبورت وأي تقرير وأي أرصدة. */
    @Test fun every_screen_opens_a_calendar_on_the_date() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/real_inv.TEFA").readBytes(), ""); settle()

        fun check(name: String, back: Int, open: () -> Unit) {
            open(); settle()
            val f = dateField(a)
            assertNotNull("$name: no date field on the screen. Screen says:\n" + texts(a), f)
            org.robolectric.shadows.ShadowDialog.reset()
            f!!.performClick(); settle()
            val d = org.robolectric.shadows.ShadowDialog.getLatestDialog()
            assertTrue("$name: tapping the date must open a calendar, got ${d?.javaClass?.simpleName}", d is DatePickerDialog)
            d.dismiss()
            repeat(back) { a.onBackPressed(); settle() }
        }
        check("دليل الحسابات", 1) { a.openAccounts() }
        check("دفتر الأستاذ", 2) { a.openAccounts(); a.openAccount("الخزينة") }
        check("كشف حساب عميل", 2) { a.nav(0); a.nav(4) }
        check("قائمة الدخل", 1) { a.openReportByKey("pnl") }
        // الميزانية and ميزان المراجعة are now QuickBooks' own reports as exported, one dated snapshot each: there is
        // no range to choose on them, so there is no date field to tap. The date they carry is QuickBooks' own as-of.
    }

    /** The period card as he sees it on a balances screen. */
    @Test fun period_card_shot() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/real_inv.TEFA").readBytes(), ""); settle()
        a.openAccounts(); settle()
        val v = a.window.decorView
        v.measure(View.MeasureSpec.makeMeasureSpec(1080, View.MeasureSpec.EXACTLY), View.MeasureSpec.makeMeasureSpec(2200, View.MeasureSpec.EXACTLY))
        v.layout(0, 0, 1080, 2200)
        val bmp = android.graphics.Bitmap.createBitmap(1080, 2200, android.graphics.Bitmap.Config.ARGB_8888)
        v.draw(android.graphics.Canvas(bmp))
        File("/tmp/shots").mkdirs()
        File("/tmp/shots/74_period_card.png").outputStream().use { bmp.compress(android.graphics.Bitmap.CompressFormat.PNG, 100, it) }
    }

    /** Picking a day in the calendar must re-run the screen for that date at once, with no apply button in between. */
    @Test fun picking_a_day_re_runs_the_screen() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/real_inv.TEFA").readBytes(), ""); settle()
        a.openAccounts(); settle()
        org.robolectric.shadows.ShadowDialog.reset()
        dateField(a)!!.performClick(); settle()
        val d = org.robolectric.shadows.ShadowDialog.getLatestDialog() as DatePickerDialog
        d.datePicker.updateDate(2025, 2, 15)          // 15 March 2025
        d.getButton(android.app.AlertDialog.BUTTON_POSITIVE).performClick(); settle()
        val t = texts(a)
        assertTrue("the screen must re-run for the chosen date:\n$t", t.contains("15/03/2025"))
    }
}
