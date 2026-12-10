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

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = "w411dp-h1100dp-xhdpi")
class ShotTest {
    private fun settle() { Thread.sleep(400); org.robolectric.Shadows.shadowOf(android.os.Looper.getMainLooper()).idle(); Thread.sleep(100); org.robolectric.Shadows.shadowOf(android.os.Looper.getMainLooper()).idle() }
    private fun shot(a: android.app.Activity, name: String) {
        val v = a.window.decorView; v.measure(View.MeasureSpec.makeMeasureSpec(1080, View.MeasureSpec.EXACTLY), View.MeasureSpec.makeMeasureSpec(2200, View.MeasureSpec.EXACTLY)); v.layout(0, 0, 1080, 2200)
        val bmp = Bitmap.createBitmap(1080, 2200, Bitmap.Config.ARGB_8888); v.draw(Canvas(bmp))
        File("/tmp/shots").mkdirs(); File("/tmp/shots/$name.png").outputStream().use { bmp.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }
    /** The closing balance sits at the bottom of a long ledger, so the shot is taken with the page scrolled down. */
    private fun shotBottom(a: android.app.Activity, name: String) {
        fun find(v: View): android.widget.ScrollView? {
            if (v is android.widget.ScrollView) return v
            if (v is android.view.ViewGroup) for (i in 0 until v.childCount) find(v.getChildAt(i))?.let { return it }
            return null
        }
        find(a.window.decorView)?.fullScroll(View.FOCUS_DOWN)
        settle(); shot(a, name)
    }

    /** Every piece of text on the screen, so a figure can be asserted instead of eyeballed. */
    private fun texts(a: android.app.Activity): String {
        val sb = StringBuilder()
        fun walk(v: View) {
            if (v is android.widget.TextView && v.visibility == View.VISIBLE) sb.append(v.text).append("\n")
            if (v is android.view.ViewGroup) for (i in 0 until v.childCount) walk(v.getChildAt(i))
        }
        walk(a.window.decorView)
        return sb.toString()
    }

    @Test fun gl() {
        val real = File("src/test/resources/real_inv.TEFA").readBytes()
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(real, "")
        a.openAccounts(); settle()
        val list = texts(a)
        assertTrue("chart of accounts should say where the balances come from", list.contains("الأرصدة من كويك بوكس"))
        assertTrue("الخزينة should read QuickBooks' 266,458.60 on the account list, got:\n" + list.take(2000), list.contains("266,458.60"))
        a.openAccount("الخزينة"); settle()
        val led = texts(a)
        assertTrue("the ledger's closing balance must be QuickBooks' 266,458.60", led.contains("266,458.60"))
        assertTrue("the ledger must name the gap as postings the file does not have", led.contains("حركات مش في الملف"))
        assertTrue("the gap must be stated as 262,475.00", led.contains("262,475.00"))
        a.onBackPressed(); a.onBackPressed()
        a.openReportByKey("recon"); settle()
        val rec = texts(a)
        assertTrue("reconciliation must name the gap as missing postings", rec.contains("حركات مش في الملف"))
    }

    @Test fun flow() {
        val bytes = File("src/test/resources/demo.qbmobile").readBytes()
        assertThrows(WrongPasswordOrCorrupt::class.java) { Crypto.decrypt(bytes, "wrong") }
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        shot(a, "0_welcome")
        a.openSync(bytes, "demo1234"); shot(a, "1_dashboard")
        a.nav(0); shot(a, "2_customers"); a.onBackPressed()
        a.nav(1); shot(a, "3_txns"); a.onBackPressed()
        a.nav(3); shot(a, "4_pnl"); a.onBackPressed()
        a.nav(4); shot(a, "5_statement")
        a.onBackPressed()
        a.nav(2); shot(a, "6_reports")
        a.openReportByKey("gl"); settle(); shot(a, "7_gl")
        a.onBackPressed()
        a.openReportByKey("pnl"); settle(); shot(a, "8_pnl")
        a.onBackPressed()
        // format v2: no password, opens straight to the dashboard
        val plain = File("src/test/resources/demo_plain.TEFA").readBytes()
        assertEquals(2, Crypto.version(plain))
        a.openSync(plain, ""); shot(a, "9_plain_dashboard")
        a.nav(4); shot(a, "10_plain_statement")
        a.onBackPressed()
        a.openAccount("العملاء"); settle(); shot(a, "11_t_account_ar")
        a.onBackPressed()
        a.openAccount("المبيعات"); settle(); shot(a, "12_t_account_income")
        a.onBackPressed()
        a.nav(1); settle(); shot(a, "13_txns_list")
        a.onBackPressed()
        a.pushTxnDetailFirst(); settle(); shot(a, "14_txn_detail_lines")
        a.onBackPressed()
        a.openAccount("رأس المال"); settle(); shot(a, "15_t_account_closing")
        a.onBackPressed()
        a.openReportByKey("pnl"); settle(); shot(a, "20_pnl_year")
        a.setPeriod("الشهر الماضي", "2026-11-01", "2026-11-30"); settle(); shot(a, "21_pnl_last_month")
        a.onBackPressed()
        a.openReportByKey("tb"); settle(); shot(a, "22_tb")
        a.onBackPressed()
        a.openReportByKey("bs"); settle(); shot(a, "23_bs")
        a.onBackPressed()
        a.openReportByKey("recon"); settle(); shot(a, "24_recon")
        a.onBackPressed()
        a.openAccount("العملاء"); settle(); shot(a, "25_t_account_period")
        a.onBackPressed()
        a.openReportByKey("pnl"); settle()
        a.setPeriod("هذا العام", "2026-01-01", "2026-12-31"); settle(); shot(a, "30_pnl_stored")
    }

    @Test fun inv() {
        val real = File("src/test/resources/real_inv.TEFA").readBytes()
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(real, "")
        a.nav(3); settle(); shot(a, "40_inv_pnl")
        a.onBackPressed()
        a.nav(2); settle(); shot(a, "41_inv_reports")
        a.openReportByKey("bs"); settle(); shot(a, "42_inv_bs")
        a.onBackPressed()
        a.openReportByKey("tb"); settle(); shot(a, "43_inv_tb")
        a.onBackPressed()
        a.onBackPressed()
        a.openReportByKey("recon"); settle(); shot(a, "44_inv_recon")
        a.onBackPressed()
        a.openParty("فريد امين"); settle(); shot(a, "50_stmt_customer")
        a.onBackPressed()
        a.openAccounts(); settle(); shot(a, "60_inv_accounts")
        a.openAccount("الخزينة"); settle(); shot(a, "61_inv_t_account_bank"); shotBottom(a, "62_inv_t_account_bank_bottom")
        a.onBackPressed()
    }

    /** The company he is watching: the two figures he is checking, read off the screens he is looking at. */
    @Test fun wood() {
        val bytes = File("src/test/resources/wood.TEFA").readBytes()
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(bytes, "")
        settle()
        shot(a, "w1_dashboard_top")
        shotBottom(a, "w2_dashboard_bottom")
        val dash = texts(a)
        File("/tmp/shots/wood_dashboard.txt").writeText(dash)
        a.nav(3); settle(); shot(a, "w3_pnl")
        val pnl = texts(a)
        File("/tmp/shots/wood_pnl.txt").writeText(pnl)
        a.onBackPressed(); settle()
        a.openBs(); settle(); shot(a, "w4_bs")
        val bs = texts(a)
        File("/tmp/shots/wood_bs.txt").writeText(bs)
        val rr = a.repoForTest()
        val asof0 = rr.metaForTest()["period_to"] ?: ""
        val b0 = rr.glBalancesAsOf(asof0)
        println("DIAG asof=$asof0 lines=${rr.hasLedgerLines()} balSize=${b0?.size} inv=${b0?.get("80000008-1651872228")} glClose=${rr.glClosing()["80000008-1651872228"]}")
        println("DIAG accounts=${rr.accounts("").size} moves=${rr.moves("0000-01-01", asof0).size} glMov=${rr.glMoves("2026-01-01", asof0).size}")
        assertTrue("dashboard total row must read the ledger's 930,449.78, got:\n" + dash.take(4000), dash.contains("930,449.78"))
        assertTrue("dashboard balance sheet must read the ledger's inventory 2,556,839.60, got:\n" + dash.take(4000), dash.contains("2,556,839.60"))
        assertTrue("income statement must show the ledger's cost of sales 23,093,222.93, got:\n" + pnl.take(4000), pnl.contains("23,093,222.93"))
        assertTrue("income statement net must be 930,449.78, got:\n" + pnl.take(4000), pnl.contains("930,449.78"))
        assertTrue("balance sheet inventory must be 2,556,839.60, got:\n" + bs.take(4000), bs.contains("2,556,839.60"))
        // the monthly rows are sums of QuickBooks' own dated ledger lines, and they must add up to the total under them
        assertTrue("January's revenue from the ledger is 265,928.25, got:\n" + dash.take(6000), dash.contains("265,928.25"))
        assertTrue("the monthly total must be the ledger's 24,756,057.71, got:\n" + dash.take(6000), dash.contains("24,756,057.71"))
        // a balance read from the ledger's lines at the period end must equal the balance the ledger states there
        val r = a.repoForTest()
        val asOf = r.metaForTest()["period_to"] ?: ""
        val gl = r.glClosing()
        val built = r.glBalancesAsOf(asOf) ?: emptyMap()
        var worst = 0.0; var worstName = ""
        for ((id, v) in gl) {
            val d = Math.abs((built[id] ?: 0.0) - v)
            if (d > worst) { worst = d; worstName = id }
        }
        assertTrue("ledger lines must reproduce the ledger's closing balances (worst gap $worst on $worstName)", worst <= 1.0)
    }

    /** The items screen is QuickBooks' own valuation summary, so a file without that report says so and shows nothing. */
    @Test fun itemsNoValuation() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood.TEFA").readBytes(), ""); settle()
        a.openItems(); settle()
        val t = texts(a); File("/tmp/shots/items_none.txt").writeText(t); shot(a, "i0_items_none")
        assertTrue("no valuation report in this file, so the screen must say so:\n" + t.take(2000), t.contains("تقييم المخزون مش في الملف ده"))
    }

    /** With the valuation report present, the four columns are QuickBooks' own. */
    @Test fun itemsValuation() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood_val.TEFA").readBytes(), ""); settle()
        a.openItems(); settle()
        val t = texts(a); File("/tmp/shots/items_val.txt").writeText(t); shot(a, "i1_items_val")
        assertTrue("four columns expected:\n" + t.take(2000), t.contains("التكلفة") && t.contains("العدد") && t.contains("القيمة"))
        assertTrue("rows expected:\n" + t.take(2000), t.contains("الإجمالي"))
        assertFalse("the empty internal row must be left out", t.contains("Subtotal"))
    }
}
