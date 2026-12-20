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

    /** These screens are reached after the first launch has been answered; the gate itself is ConsentTest's job. */
    @org.junit.Before fun consented() {
        org.robolectric.RuntimeEnvironment.getApplication()
            .getSharedPreferences("consent", android.content.Context.MODE_PRIVATE)
            .edit().putBoolean("accepted", true).commit()
    }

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
    }

    @Test fun flow() {
        val bytes = File("src/test/resources/demo.qbmobile").readBytes()
        assertThrows(WrongPasswordOrCorrupt::class.java) { Crypto.decrypt(bytes, "wrong") }
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        shot(a, "0_welcome")
        a.openSync(bytes, "demo1234"); shot(a, "1_dashboard")
        a.nav(0); shot(a, "2_customers"); a.onBackPressed()
        // الحركات (the transaction browser) is gone in 1.35.0: reports only, plus the statement drill-down
        a.nav(3); shot(a, "4_pnl"); a.onBackPressed()
        a.nav(4); shot(a, "5_statement")
        a.onBackPressed()
        a.nav(2); shot(a, "6_reports")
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
        a.openParty("فريد امين"); settle(); shot(a, "50_stmt_customer")
        a.onBackPressed()
        a.openAccounts(); settle(); shot(a, "60_inv_accounts")
        a.openAccount("الخزينة"); settle(); shot(a, "61_inv_t_account_bank"); shotBottom(a, "62_inv_t_account_bank_bottom")
        a.onBackPressed()
    }

    /** The company he is watching: the two figures he is checking, read off the screens he is looking at. */
    /** The sheet he hands to a client: المخزون carries the trial balance's figure for the same account, the subtotals
     *  and totals that include it move with it, and the two sides end up equal. Nothing explains it on screen. */
    @Test fun bsBalances() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood.TEFA").readBytes(), ""); settle()
        a.openBs(); settle()
        val t = texts(a); File("/tmp/shots").mkdirs(); File("/tmp/shots/bs_balanced.txt").writeText(t); shot(a, "b1_bs_balanced")
        assertTrue("inventory must be the trial balance's 2,556,839.60:\n" + t.take(4000), t.contains("2,556,839.60"))
        assertFalse("QuickBooks' own inventory line must not be shown:\n" + t.take(4000), t.contains("2,546,114.60"))
        assertTrue("the subtotals that carry inventory must move with it:\n" + t.take(4000), t.contains("3,782,653.48"))
        assertEquals("the two sides must be equal:\n" + t.take(4000), 2, Regex("3,919,514\\.48").findAll(t).count())
        assertFalse("no line may explain the difference:\n" + t.take(4000), t.contains("مش موزون") || t.contains("فرق"))
    }

    /** The statements are the trial balance and nothing else: a period it does not cover shows no figures at all. */
    @Test fun pnlNoTbForPeriod() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood.TEFA").readBytes(), ""); settle()
        a.periodForTest("2026-01-01", "2026-01-31"); settle()
        a.nav(3); settle()
        val t = texts(a); File("/tmp/shots").mkdirs(); File("/tmp/shots/pnl_no_tb.txt").writeText(t); shot(a, "p1_pnl_no_tb")
        assertTrue("no trial balance for January, so the screen must say so:\n" + t.take(3000), t.contains("لا توجد بيانات"))
        assertFalse("and must show no figure:\n" + t.take(3000), t.contains("930,449.78") || t.contains("24,756,057.71"))
    }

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
        shotBottom(a, "w3b_pnl_bottom")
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
        assertTrue("balance sheet must carry the trial balance's inventory 2,556,839.60, got:\n" + bs.take(4000), bs.contains("2,556,839.60"))
        assertFalse("QuickBooks' own unbalanced inventory line must not be shown:\n" + bs.take(4000), bs.contains("2,546,114.60"))
        assertTrue("balance sheet TOTAL ASSETS must be the balanced 3,919,514.48, got:\n" + bs.take(4000), bs.contains("3,919,514.48"))
        assertEquals("the two sides of the sheet must be equal:\n" + bs.take(4000), 2, Regex("3,919,514\\.48").findAll(bs).count())
        assertFalse("the unbalanced total must be gone:\n" + bs.take(4000), bs.contains("3,908,789.48"))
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
        val t = texts(a); File("/tmp/shots").mkdirs(); File("/tmp/shots/items_none.txt").writeText(t); shot(a, "i0_items_none")
        assertTrue("no valuation report in this file, so the screen must say so:\n" + t.take(2000), t.contains("تقييم المخزون مش في الملف ده"))
    }

    /** His inventory list carries no zero-balance item: an item with nothing on hand is out of the list, and the total
     *  is still QuickBooks' own 2,556,839.60 because every hidden row was worth zero. */
    @Test fun itemsHideZeroBalance() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood_13910.TEFA").readBytes(), ""); settle()
        a.openItems(); settle()
        val t = texts(a); File("/tmp/shots/his_items.txt").writeText(t); shot(a, "z6_his_items")
        assertFalse("a zero-balance item must not be listed:\n" + t.take(3000), t.contains("DUP LAMORA - HPL - NR 9069"))
        assertFalse("nor this one:\n" + t.take(3000), t.contains("LAMORA - HPL - MT  8010/1"))
        assertTrue("an item with stock must still be listed:\n" + t.take(3000), t.contains("004 ملي 8"))
        assertTrue("and the total is QuickBooks' own:\n" + t.take(4000), t.contains("2,556,839.60"))
        assertEquals("the total must appear once, as the list total:\n" + t.take(4000), 1, Regex("2,556,839\\.60").findAll(t).count())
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

    /** A calendar month he picks shows that month's QuickBooks reports, and the cash register opens as QuickBooks made it. */
    @Test fun monthReports() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood_reg.TEFA").readBytes(), ""); settle()
        a.periodForTest("2026-01-01", "2026-01-31"); settle()
        a.openReports(); settle()
        val t = texts(a); File("/tmp/shots").mkdirs(); File("/tmp/shots/month_reports.txt").writeText(t); shot(a, "m1_month_reports")
        assertTrue("a report of January must be offered as that month's:\n" + t.take(3000), t.contains("شهر 2026-01"))
        assertTrue("the cash register must be on this screen, named after its account:\n" + t.take(3000), t.contains("حركة الخزينة — الخزينة"))
        // The rule this screen keeps: a figure only ever sits under the period its copy was printed for. A month shows
        // that month's copy; a report with no copy for the month is offered as the file's own copy, under the file's
        // period, never under the month he picked and never called missing.
        assertFalse("no report the file carries may be called missing:\n" + t.take(3000), t.contains("مش في الملف لهذه الفترة"))
        assertEquals("only the two copies printed for January may claim January:\n" + t.take(3000), 2, Regex("شهر 2026-01").findAll(t).count())
        // four, not five: دفتر الأستاذ العام left the list in 1.38.4 and it was the fifth row carrying the file's period
        assertEquals("every other row names the period its own copy was printed for:\n" + t.take(3000), 4, Regex("فترة 01/01/2026 إلى 10/12/2026").findAll(t).count())
        a.openReportByKey("cash_reg"); settle()
        val reg = texts(a); File("/tmp/shots/cash_reg.txt").writeText(reg); shot(a, "m2_cash_reg")
        assertTrue("the register rows must show as QuickBooks wrote them:\n" + reg.take(3000), reg.contains("عربية نقل") && reg.contains("9,000.00"))
    }

    /** A month he picks in a file that carries no copies for it: every report still appears, each naming the period
     *  its copy was actually printed for. No row may claim the month, and no row may call a report missing. */
    @Test fun monthFallbackToFilePeriod() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood.TEFA").readBytes(), ""); settle()
        a.periodForTest("2026-01-01", "2026-01-31"); settle()
        a.openReports(); settle()
        val t = texts(a); File("/tmp/shots").mkdirs(); File("/tmp/shots/month_fallback.txt").writeText(t); shot(a, "m3_month_fallback")
        assertFalse("no row may claim the month it has no copy for:\n" + t.take(3000), t.contains("شهر 2026-01"))
        assertFalse("and no row may call a report missing:\n" + t.take(3000), t.contains("مش في الملف لهذه الفترة"))
        assertTrue("each row names the period its copy was printed for:\n" + t.take(3000), t.contains("فترة 01/01/2026 إلى 10/12/2026"))
        assertTrue("the file's own reports are all still offered:\n" + t.take(3000), t.contains("المبيعات حسب العميل"))
        assertFalse("دفتر الأستاذ العام is not offered at all:\n" + t.take(3000), t.contains("دفتر الأستاذ العام"))
    }

    /** Real QuickBooks reports inside his own file, rendered cell for cell as QuickBooks wrote them. */
    @Test fun realReports() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood.TEFA").readBytes(), ""); settle()
        a.openReports(); settle()
        val t = texts(a); File("/tmp/shots/r0_reports_list.txt").writeText(t); shot(a, "r0_reports_list")
        assertTrue("his own reports must be listed:\n" + t.take(3000), t.contains("المبيعات حسب العميل") && t.contains("أعمار ديون العملاء"))
        a.openReportByKey("sales_by_customer"); settle()
        val sc = texts(a); File("/tmp/shots/r1_sales_by_customer.txt").writeText(sc); shot(a, "r1_sales_by_customer")
        assertTrue("a real customer row must show its own figure:\n" + sc.take(3000), sc.contains("اجيك") && sc.contains("660,770.55"))
        a.onBackPressed(); settle()
        a.openReportByKey("ar_aging"); settle()
        val ar = texts(a); File("/tmp/shots/r2_ar_aging.txt").writeText(ar); shot(a, "r2_ar_aging")
        assertTrue("the aging columns must be QuickBooks' own:\n" + ar.take(3000), ar.contains("1 - 30") && ar.contains("31 - 60"))
        assertFalse("no note may name the source:\n" + ar.take(2000), ar.contains("تقرير محفوظ") || ar.contains("من كويك بوكس"))
    }

    /** A file with two cash accounts lists both registers, each under its own account name. */
    @Test fun twoRegisters() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood_reg2.TEFA").readBytes(), ""); settle()
        a.openReports(); settle()
        val t = texts(a); File("/tmp/shots/t0_two_registers.txt").writeText(t); shot(a, "t0_two_registers")
        assertTrue("both registers must be listed under their account names:\n" + t.take(3000),
            t.contains("حركة الخزينة — الخزينة") && t.contains("حركة الخزينة — البنك الأهلي"))
        assertFalse("no internal key may reach the screen:\n" + t.take(3000), t.contains("cash_reg"))
        a.openReportByKey("cash_reg_2"); settle()
        val r2 = texts(a); File("/tmp/shots/t1_reg2.txt").writeText(r2); shot(a, "t1_reg2")
        assertTrue("the second account's register must open:\n" + r2.take(3000), r2.contains("البنك الأهلي"))
        a.onBackPressed(); settle()
        a.periodForTest("2026-01-01", "2026-01-31"); settle()
        a.openReports(); settle()
        val m = texts(a); File("/tmp/shots/t2_two_registers_month.txt").writeText(m); shot(a, "t2_two_registers_month")
        assertTrue("both registers must still be listed for the month:\n" + m.take(3000),
            m.contains("حركة الخزينة — الخزينة") && m.contains("حركة الخزينة — البنك الأهلي"))
        assertTrue("the month's register must say which month:\n" + m.take(3000), m.contains("شهر 2026-01"))
        assertFalse("no internal key may reach the screen:\n" + m.take(3000), m.contains("cash_reg"))
    }

    /** No date filter anywhere: the report shows whole, exactly as QuickBooks returned it. */
    @Test fun noFilterOnReport() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood_reg.TEFA").readBytes(), ""); settle()
        a.openReports(); settle()
        a.openReportByKey("cash_reg"); settle()
        val t = texts(a); File("/tmp/shots").mkdirs(); File("/tmp/shots/n0_reg_whole.txt").writeText(t); shot(a, "n0_reg_whole")
        assertFalse("no filter bar may be on the report:\n" + t.take(3000), t.contains("فلتر التاريخ"))
        assertFalse("and no filter caption", t.contains("بيظهر"))
        assertFalse("and no month card", t.contains("تقرير شهري"))
        assertTrue("the report must show its rows as printed:\n" + t.take(3000), t.contains("2026-01-05"))
        assertTrue("and say how many rows it has", t.contains("سطر"))
    }

    /** A statement shows whole, with its balance column, opening balance and total. */
    @Test fun statementWhole() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/real_inv.TEFA").readBytes(), ""); settle()
        a.openParty("فريد امين"); settle()
        val t = texts(a); File("/tmp/shots").mkdirs(); File("/tmp/shots/n1_stmt_whole.txt").writeText(t); shot(a, "n1_stmt_whole")
        assertFalse("no filter bar on a statement:\n" + t.take(3000), t.contains("فلتر التاريخ"))
        assertFalse("no hidden-balance caption", t.contains("الرصيد مش ظاهر"))
        assertTrue("the balance column must be there:\n" + t.take(3000), t.contains("دائن\nالرصيد"))
        assertTrue("the opening balance must be there", t.contains("رصيد افتتاحي"))
        assertTrue("and the total row", t.contains("الإجمالي"))
    }

    /** الميزانية العمومية answers at a date he picks, and says which date. Each choice is the cumulative trial balance
     *  that ends on that date, which is the only copy carrying everything earned up to it. */
    @Test fun bsPeriodPicker() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/demo_periods.TEFA").readBytes(), ""); settle()
        a.openBs(); settle()
        val t0 = texts(a); File("/tmp/shots").mkdirs(); File("/tmp/shots/bs_picker.txt").writeText(t0); shot(a, "q0_bs_default")
        assertTrue("the sheet must state the date it stands at:\n" + t0.take(2000), t0.contains("الميزانية حتى"))
        a.setPeriod("شهر 2/2026", "2026-02-01", "2026-02-28"); settle()
        val t1 = texts(a); File("/tmp/shots/bs_month.txt").writeText(t1); shot(a, "q1_bs_month")
        assertTrue("February's sheet must be dated 28/02/2026:\n" + t1.take(2000), t1.contains("الميزانية حتى 28/02/2026"))
        assertFalse("and must carry figures, not the empty word:\n" + t1.take(2000), t1.contains("لا توجد بيانات"))
        assertEquals("the two sides at 28/02 must be equal:\n" + t1.take(3000), 2, Regex("751,873\\.00").findAll(t1).count())
        a.setPeriod("الربع 1 من 2026", "2026-01-01", "2026-03-31"); settle()
        val t2 = texts(a); File("/tmp/shots/bs_quarter.txt").writeText(t2); shot(a, "q2_bs_quarter")
        assertTrue("the quarter's sheet must be dated 31/03/2026:\n" + t2.take(2000), t2.contains("الميزانية حتى 31/03/2026"))
        assertEquals("the two sides at 31/03 must be equal:\n" + t2.take(3000), 2, Regex("793,305\\.00").findAll(t2).count())
        // a date with no cumulative copy: the screen says so, and still states the date it is asking about
        a.setPeriod("فترة مخصصة", "2026-02-01", "2026-02-15"); settle()
        val t3 = texts(a); File("/tmp/shots/bs_no_data.txt").writeText(t3); shot(a, "q3_bs_no_data")
        assertTrue("no copy ends on 15/02, so the screen must say so:\n" + t3.take(2000), t3.contains("لا توجد بيانات"))
        assertTrue("and the date must stay on screen:\n" + t3.take(2000), t3.contains("الميزانية حتى 15/02/2026"))
    }

    /** ميزان المراجعة carries the same period picker, so a month he picks shows that month's own copy. */
    @Test fun tbPeriodPicker() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/demo_periods.TEFA").readBytes(), ""); settle()
        a.setPeriod("شهر 2/2026", "2026-02-01", "2026-02-28"); settle()
        a.openReports(); settle()
        a.openReportByKey("tb"); settle()
        val t = texts(a); File("/tmp/shots/tb_picker.txt").writeText(t); shot(a, "q4_tb_month")
        assertTrue("the picker must be on the trial balance:\n" + t.take(3000), t.contains("الفترة: 01/02/2026 — 28/02/2026"))
        assertTrue("February's own copy must be on screen:\n" + t.take(3000), t.contains("المبيعات"))
        assertFalse("and it must not be the empty word:\n" + t.take(3000), t.contains("لا توجد بيانات"))
        a.setPeriod("شهر 3/2026", "2026-03-01", "2026-03-31"); settle()
        val t2 = texts(a); File("/tmp/shots/tb_picker_march.txt").writeText(t2); shot(a, "q5_tb_march")
        assertTrue("the trial balance follows the period he picks:\n" + t2.take(3000), t2.contains("الفترة: 01/03/2026 — 31/03/2026"))
    }

    /** A preset chip asks for the whole stored period, never a range that stops at today: the copy in the file ends on
     *  the month, the quarter and the year, and a chip that stopped at today would say there is no data while it sits
     *  there. Checked on the three screens the chips sit on. */
    @Test fun presetsHitStoredCopies() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/demo_periods.TEFA").readBytes(), ""); settle()
        a.nav(3); settle()
        a.applyPreset("هذا الربع"); settle()
        val q = texts(a); File("/tmp/shots/presets_quarter.txt").writeText(q); shot(a, "x1_pnl_quarter")
        assertTrue("the quarter chip must reach the whole quarter:\n" + q.take(2500), q.contains("01/10/2026") && q.contains("31/12/2026"))
        assertFalse("and must not say there is no data:\n" + q.take(2500), q.contains("لا توجد بيانات"))
        a.applyPreset("هذا الشهر"); settle()
        val m = texts(a); File("/tmp/shots/presets_month.txt").writeText(m); shot(a, "x2_pnl_month")
        assertTrue("the month chip must reach the whole month:\n" + m.take(2500), m.contains("01/12/2026") && m.contains("31/12/2026"))
        assertFalse("and must not say there is no data:\n" + m.take(2500), m.contains("لا توجد بيانات"))
        a.applyPreset("هذا العام"); settle()
        val y = texts(a); File("/tmp/shots/presets_year.txt").writeText(y); shot(a, "x3_pnl_year")
        assertTrue("the year chip must reach the whole year:\n" + y.take(2500), y.contains("01/01/2026") && y.contains("31/12/2026"))
        assertFalse("and must not say there is no data:\n" + y.take(2500), y.contains("لا توجد بيانات"))
        a.onBackPressed(); settle()
        a.openBs(); settle()
        a.applyPreset("هذا الربع"); settle()
        val bq = texts(a); File("/tmp/shots/presets_bs_quarter.txt").writeText(bq); shot(a, "x4_bs_quarter_chip")
        assertTrue("the balance sheet stands at the quarter end:\n" + bq.take(2500), bq.contains("الميزانية حتى 31/12/2026"))
        assertFalse("and must not say there is no data:\n" + bq.take(2500), bq.contains("لا توجد بيانات"))
        a.applyPreset("هذا الشهر"); settle()
        val bm = texts(a); File("/tmp/shots/presets_bs_month.txt").writeText(bm); shot(a, "x5_bs_month_chip")
        assertTrue("the balance sheet stands at the month end:\n" + bm.take(2500), bm.contains("الميزانية حتى 31/12/2026"))
        assertFalse("and must not say there is no data:\n" + bm.take(2500), bm.contains("لا توجد بيانات"))
        // one name for the income statement, on the list and on the screen it opens
        a.onBackPressed(); settle()
        a.openReports(); settle()
        val rl = texts(a); File("/tmp/shots/presets_reports.txt").writeText(rl); shot(a, "x6_reports_list")
        assertTrue("the reports list must call it قائمة الدخل:\n" + rl.take(3000), rl.contains("قائمة الدخل"))
        assertFalse("and must not use the old name anywhere:\n" + rl.take(3000), rl.contains("الأرباح والخسائر"))
    }

    /** The period label under the chosen range states the period and nothing else: no line on a screen may tell him
     *  what to press. Checked on the income statement and on the balance sheet's as-of bar. */
    @Test fun periodLabelTellsNothing() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/demo_periods.TEFA").readBytes(), ""); settle()
        a.nav(3); settle()
        a.applyPreset("هذا الربع"); settle()
        val t = texts(a); File("/tmp/shots/period_label.txt").writeText(t); shot(a, "pl1_period_label")
        assertFalse("no instruction may sit under the period:\n" + t.take(2500), t.contains("اضغط") || t.contains("يفتح التقويم"))
        assertTrue("the chosen period must still be stated:\n" + t.take(2500), t.contains("الفترة: 01/10/2026 — 31/12/2026"))
        assertTrue("and its name:\n" + t.take(2500), t.contains("هذا الربع"))
        a.onBackPressed(); settle()
        a.openBs(); settle()
        val b = texts(a)
        assertFalse("no instruction on the as-of bar either:\n" + b.take(2500), b.contains("اضغط") || b.contains("يفتح التقويم"))
        assertTrue("the balance sheet still states its date:\n" + b.take(2500), b.contains("الميزانية حتى"))
    }

    /** His file as the exporter leaves it today: QuickBooks answers the trial balance as a snapshot at one date, so the
     *  period copies cannot add up and the exporter withdraws them, and only the cumulative snapshots remain. A period
     *  is then the snapshot at its end minus the snapshot the day before it starts, and it must say exactly what the
     *  period copy said when it was there. */
    @Test fun periodFromSnapshots() {
        fun openIt(name: String): MainActivity {
            val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
            a.openSync(File("src/test/resources/$name").readBytes(), ""); settle(); return a
        }
        // with the period copies in place
        val a = openIt("demo_periods.TEFA"); a.nav(3); settle(); a.applyPreset("هذا الربع"); settle()
        val withCopies = texts(a)
        assertTrue("the quarter's net from the period copy:\n" + withCopies.take(2500), withCopies.contains("74,154.00"))
        a.onBackPressed(); a.onBackPressed(); settle()
        // the same company with every period copy withdrawn, which is his file
        val b = openIt("demo_asof.TEFA"); b.nav(3); settle(); b.applyPreset("هذا الربع"); settle()
        val q = texts(b); File("/tmp/shots/asof_pnl_quarter.txt").writeText(q); shot(b, "y1_pnl_quarter_asof")
        assertFalse("a period copy is missing, but the snapshots are there:\n" + q.take(2500), q.contains("لا توجد بيانات"))
        assertTrue("the quarter's net must be the same 74,154.00 as the period copy gave:\n" + q.take(2500), q.contains("74,154.00"))
        assertTrue("the quarter's revenue too:\n" + q.take(2500), q.contains("648,850.00"))
        b.applyPreset("هذا الشهر"); settle()
        val m = texts(b); File("/tmp/shots/asof_pnl_month.txt").writeText(m); shot(b, "y2_pnl_month_asof")
        assertTrue("December alone is a loss of 51,023.00:\n" + m.take(2500), m.contains("-51,023.00"))
        b.applyPreset("هذا العام"); settle()
        val y = texts(b); shot(b, "y3_pnl_year_asof")
        assertTrue("the year is the end snapshot itself:\n" + y.take(2500), y.contains("435,482.00"))
        b.onBackPressed(); settle()
        b.openBs(); settle(); b.applyPreset("هذا الربع"); settle()
        val bs = texts(b); File("/tmp/shots/asof_bs.txt").writeText(bs); shot(b, "y4_bs_asof")
        assertTrue("the balance sheet still stands at the quarter end:\n" + bs.take(2500), bs.contains("الميزانية حتى 31/12/2026"))
        assertEquals("and still ties:\n" + bs.take(3000), 2, Regex("1,189,582\\.00").findAll(bs).count())
        b.onBackPressed(); settle()
        b.setPeriod("شهر 2/2026", "2026-02-01", "2026-02-28"); settle()
        b.openReports(); settle(); b.openReportByKey("tb"); settle()
        val tb = texts(b); File("/tmp/shots/asof_tb.txt").writeText(tb); shot(b, "y5_tb_asof")
        assertFalse("the trial balance falls back to the snapshot that ends on the period end:\n" + tb.take(2500), tb.contains("لا توجد بيانات"))
        assertTrue("and says which date it stands at:\n" + tb.take(2500), tb.contains("ميزان المراجعة حتى 28/02/2026"))
    }

    /** His own file, exported by 1.39.10 at 9:03 PM: every period copy in it is marked unavailable because QuickBooks
     *  answered them as snapshots, and the cumulative snapshots are the only trial balances left. The quarter, the month
     *  and the year must still come out, from the two snapshots that bracket each one. */
    @Test fun hisFileFromSnapshots() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood_13910.TEFA").readBytes(), ""); settle()
        a.nav(3); settle(); a.applyPreset("هذا الربع"); settle()
        val q = texts(a); File("/tmp/shots/his_pnl_quarter.txt").writeText(q); shot(a, "z1_his_pnl_quarter")
        assertFalse("the quarter must not be empty on his file:\n" + q.take(3000), q.contains("لا توجد بيانات"))
        assertTrue("October to December revenue is 3,202,288.94:\n" + q.take(3000), q.contains("3,202,288.94"))
        assertTrue("its cost of sales is 2,986,725.15:\n" + q.take(3000), q.contains("2,986,725.15"))
        assertTrue("its expenses are 81,675.00:\n" + q.take(3000), q.contains("81,675.00"))
        assertTrue("and its net is 133,888.79:\n" + q.take(3000), q.contains("133,888.79"))
        a.applyPreset("هذا العام"); settle()
        val y = texts(a); File("/tmp/shots/his_pnl_year.txt").writeText(y); shot(a, "z2_his_pnl_year")
        assertTrue("the year is the file's own 930,449.78:\n" + y.take(3000), y.contains("930,449.78"))
        assertTrue("and its revenue 24,756,057.71:\n" + y.take(3000), y.contains("24,756,057.71"))
        a.onBackPressed(); settle()
        a.openBs(); settle(); a.applyPreset("هذا الربع"); settle()
        val bs = texts(a); File("/tmp/shots/his_bs_quarter.txt").writeText(bs); shot(a, "z3_his_bs_quarter")
        assertTrue("the balance sheet stands at 31/12/2026:\n" + bs.take(3000), bs.contains("الميزانية حتى 31/12/2026"))
        assertEquals("and ties at 3,919,514.48:\n" + bs.take(3000), 2, Regex("3,919,514\\.48").findAll(bs).count())
        a.onBackPressed(); settle()
        a.openReports(); settle(); a.openReportByKey("tb"); settle()
        val tb = texts(a); File("/tmp/shots/his_tb_quarter.txt").writeText(tb); shot(a, "z4_his_tb_quarter")
        assertFalse("the trial balance is the snapshot at the period end, not an empty screen:\n" + tb.take(3000), tb.contains("لا توجد بيانات"))
        assertTrue("dated in its title:\n" + tb.take(3000), tb.contains("ميزان المراجعة حتى 31/12/2026"))
    }

    /** دفتر الأستاذ العام is out of the app, and its data stays in the file: the cell is 3.6 million characters, larger
     *  than Android's cursor window, so the reader takes it in slices. Nothing may reach that screen from the reports
     *  list, and the rows must still be readable by anything that needs them. */
    @Test fun generalLedgerOutOfTheApp() {
        val a = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        a.openSync(File("src/test/resources/wood_13910.TEFA").readBytes(), ""); settle()
        a.openReports(); settle()
        val list = texts(a); File("/tmp/shots/his_reports_list.txt").writeText(list); shot(a, "z5_his_reports_list")
        assertFalse("the general ledger must not be offered:\n" + list.take(3000), list.contains("دفتر الأستاذ العام"))
        assertTrue("the other reports must still be there:\n" + list.take(3000), list.contains("المبيعات حسب العميل") || list.contains("أعمار ديون العملاء"))
        // the data is still in the file and reads in slices, so a big cell never throws
        val rows = a.repoForTest().reportRows("gl")
        assertEquals("every ledger row must still be readable from the file", 19189, rows.size)
    }
}
