package com.ahmed.qbviewer

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.net.Uri
import android.os.Bundle
import android.os.Process
import android.text.InputType
import android.view.*
import android.widget.*
import java.io.File
import kotlin.concurrent.thread

/** One line of the moving trial balance: what the account stood at before the period, what moved inside it, and
 *  what it stands at on the closing date. All three debit-positive. */
private data class TbRow(val name: String, val type: String, val open: Double, val dr: Double, val cr: Double, val close: Double)

class MainActivity : Activity() {
    private lateinit var ui: Ui
    private lateinit var root: FrameLayout
    private var repo: Repo? = null
    private var meta: Map<String, String> = emptyMap()
    private val stack = ArrayList<() -> View>()
    private var pendingBytes: ByteArray? = null
    private var cur = "ج.م"

    private var consentLang = Consent.AR

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        ui = Ui(this)
        root = FrameLayout(this).apply { layoutDirection = View.LAYOUT_DIRECTION_RTL; setBackgroundColor(C.BG) }
        setContentView(root)
        window.statusBarColor = C.GREEN
        // Nothing of his is touched before the first launch is answered: no settings, no last file, no picked
        // file, no network, no crash log. The consent screen is the only thing that runs.
        if (!Consent.accepted(this)) { push { consent() }; return }
        startApp()
    }

    /** Everything that reads or keeps anything starts here, and only after Agree. */
    private fun startApp() {
        File(cacheDir, "open.db").delete()
        val prevHandler = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { t, e ->
            logCrash("غير معالج", e)
            if (prevHandler != null) prevHandler.uncaughtException(t, e) else android.os.Process.killProcess(android.os.Process.myPid())
        }
        val uri = intent?.data ?: (intent?.getParcelableExtra<Uri>(Intent.EXTRA_STREAM))
        partySort = prefs.getString("party_sort", "balance") ?: "balance"
        push { welcome() }
        if (uri != null) thread {
            val b = try { readUri(uri) } catch (e: Throwable) { null }
            runOnUiThread { if (b != null) startOpen(b, displayName(uri), null) else Toast.makeText(this, "تعذّر قراءة الملف", Toast.LENGTH_LONG).show() }
        } else reopenLast()
    }

    // ---------- first launch: consent, then the policy ----------
    private fun langChips(current: Int, pick: (Int) -> Unit): View = HorizontalScrollView(this).apply {
        isHorizontalScrollBarEnabled = false
        addView(ui.row(*arrayOf(Consent.AR, Consent.ZH, Consent.EN).map { l ->
            ui.chip(Consent.languageName(l), l == current) { pick(l) }.apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 8, 0)) }
        }.toTypedArray()))
    }

    /** Chinese and English read left to right; the Arabic page keeps the app's own right-to-left layout. */
    private fun langPage(title: String, body: View): View {
        val p = page(title, body)
        if (consentLang != Consent.AR) p.layoutDirection = View.LAYOUT_DIRECTION_LTR
        return p
    }

    private fun consent(): View {
        val w = Consent.words(consentLang)
        val body = ui.col(
            ImageView(this).apply {
                setImageResource(R.drawable.logo); adjustViewBounds = true; scaleType = ImageView.ScaleType.FIT_CENTER
                contentDescription = null; layoutParams = ui.lp(ui.dp(150), -2).apply { gravity = Gravity.CENTER_HORIZONTAL }
            },
            langChips(consentLang) { consentLang = it; show() }.apply { layoutParams = ui.lp(m = intArrayOf(0, 14, 0, 12)) },
            ui.text(w.intro, 14f, C.TEXT).apply { setLineSpacing(0f, 1.25f) },
            ui.card(ui.col(*w.bullets.map { b ->
                ui.text("•  $b", 13.5f, C.TEXT).apply { setLineSpacing(0f, 1.25f); layoutParams = ui.lp(m = intArrayOf(0, 6, 0, 0)) }
            }.toTypedArray())).apply { layoutParams = ui.lp(m = intArrayOf(0, 14, 0, 0)) },
            ui.text(w.policyLink, 14f, C.GREEN, true).apply {
                layoutParams = ui.lp(m = intArrayOf(0, 16, 0, 0))
                setOnClickListener { push { policy() } }
            },
            ui.text(w.consentLine, 12.5f, C.MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 14, 0, 0)); setLineSpacing(0f, 1.2f) },
            ui.button(w.agree) {
                Consent.accept(this)
                stack.clear()
                startApp()
            }.apply { layoutParams = ui.lp(h = ui.dp(52), m = intArrayOf(0, 16, 0, 8)) },
            ui.button(w.disagree, false) { finish() }.apply { layoutParams = ui.lp(h = ui.dp(48)) },
            ui.text(w.disagreeNote, 12f, C.MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 10, 0, 0)); setLineSpacing(0f, 1.2f) }
        )
        // room for Android's own navigation bar, so the last line is never cut off
        return langPage(w.title, pad(body).apply { setPadding(ui.dp(14), ui.dp(12), ui.dp(14), ui.dp(56)) })
    }

    /** The full policy in the language the reader picked, reachable from the consent screen and from About. */
    private fun policy(): View {
        val v = versionName()
        val c = ui.col(
            langChips(consentLang) { consentLang = it; show() }.apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 12)) },
            ui.text("QB MOBILE · $v", 12f, C.MUTED, false, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 10)) }
        )
        Consent.policy(consentLang, v).forEach { s ->
            c.addView(ui.text(s.heading, 15f, C.GREEN, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 14, 0, 4)) })
            c.addView(ui.text(s.body, 13.5f, C.TEXT).apply { setLineSpacing(0f, 1.3f) })
        }
        val title = when (consentLang) { Consent.ZH -> "隐私政策"; Consent.EN -> "Privacy policy"; else -> "سياسة الخصوصية" }
        return langPage(title, pad(c))
    }

    // ---------- crash log ----------
    private var screenTitle = ""
    internal fun logCrash(where: String, e: Throwable) {
        try {
            val stamp = java.text.SimpleDateFormat("yyyy-MM-dd HH:mm:ss", java.util.Locale.US).format(java.util.Date())
            File(filesDir, "crash.log").appendText("$stamp | $where | ${e.javaClass.name}: ${e.message}\n${e.stackTraceToString()}\n\n")
        } catch (_: Throwable) { }
    }
    private fun shareLog() {
        try {
            val f = File(filesDir, "crash.log")
            val txt = if (f.exists()) f.readText().takeLast(20000) else "لا يوجد سجل أعطال"
            startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).apply { type = "text/plain"; putExtra(Intent.EXTRA_SUBJECT, "QBMobile crash log"); putExtra(Intent.EXTRA_TEXT, txt) }, "مشاركة السجل"))
        } catch (_: Throwable) { }
    }
    private fun errPage(where: String, e: Throwable): View {
        logCrash(where, e)
        val c = ui.col(
            ui.text("تعذّر عرض هذه الشاشة", 18f, C.RED, true),
            ui.text(where, 13f, C.MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 6, 0, 0)) },
            ui.text("${e.javaClass.simpleName}: ${e.message ?: ""}".take(400), 13f, C.TEXT).apply { layoutParams = ui.lp(m = intArrayOf(0, 8, 0, 0)) },
            ui.button("إرسال سجل الأعطال") { shareLog() }.apply { layoutParams = ui.lp(h = ui.dp(48), m = intArrayOf(0, 16, 0, 0)) },
            ui.text("باقي التطبيق يعمل. ارجع واستخدم أي شاشة أخرى.", 12f, C.MUTED, false, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 12, 0, 0)) }
        )
        return page("خطأ", pad(c))
    }

    // ---------- navigation ----------
    private fun push(f: () -> View) { stack.add(f); screenTitle = ""; show() }
    private fun show() {
        root.removeAllViews()
        val v = try { stack.last()() } catch (e: Throwable) { errPage(screenTitle.ifBlank { "شاشة" }, e) }
        root.addView(v)
    }
    override fun onBackPressed() { if (stack.size > 1) { stack.removeAt(stack.size - 1); show() } else super.onBackPressed() }
    override fun onDestroy() { repo?.close(); super.onDestroy() }

    private fun page(title: String, body: View, scroll: Boolean = true, barColor: Int = C.GREEN): View {
        if (screenTitle.isBlank()) screenTitle = title
        val bar = ui.row(
            ui.text(title, 18f, Color.WHITE, true).apply { layoutParams = ui.lp(0, -2, 1f) }
        ).apply { setBackgroundColor(barColor); setPadding(ui.dp(16), ui.dp(14), ui.dp(16), ui.dp(14)); if (stack.size > 1) addView(TextView(this@MainActivity).apply { text = "‹ رجوع"; setPadding(0, 0, ui.dp(12), 0); setTextColor(Color.WHITE); textSize = 15f; setOnClickListener { onBackPressed() } }, 0) }
        val content = if (scroll) ScrollView(this).apply { addView(body) } else body
        return ui.col(bar, content.apply { layoutParams = ui.lp(-1, 0, 1f) })
    }
    private fun pad(v: View) = v.apply { setPadding(ui.dp(14), ui.dp(12), ui.dp(14), ui.dp(24)) }

    // ---------- open file ----------
    private fun welcome(): View {
        val c = ui.col(
            ui.text("QB MOBILE", 26f, C.GREEN, true, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 40, 0, 6)) },
            ui.text("عرض فقط · بدون إنترنت · بدون تعديل", 14f, C.MUTED, false, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 30)) },
            ui.button("فتح ملف .TEFA أو .QBMOBILE") { pickFile() }.apply { layoutParams = ui.lp(h = ui.dp(54), m = intArrayOf(0, 0, 0, 12)) },
            ui.text("الملف يفتح مباشرة بدون كلمة مرور.", 12f, C.MUTED, false, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 14)) },
            ui.text("الملفات اللي بتجيلك من المحاسب على واتساب أو الإيميل: اضغط عليها واختار «QB MOBILE».", 13f, C.MUTED, false, true),
            ui.text("عن التطبيق", 14f, C.GREEN, true, true).apply { setPadding(0, ui.dp(30), 0, 0); setOnClickListener { push { about() } } }
        )
        return page("مرحباً", pad(c))
    }
    override fun onActivityResult(r: Int, res: Int, data: Intent?) {
        if (r != 1 || res != RESULT_OK || data?.data == null) return
        val u = data.data!!
        try { contentResolver.takePersistableUriPermission(u, Intent.FLAG_GRANT_READ_URI_PERMISSION) } catch (_: Throwable) { }
        val bytes = try { readUri(u) } catch (e: Throwable) { Toast.makeText(this, "تعذّر قراءة الملف", Toast.LENGTH_LONG).show(); return }
        startOpen(bytes, displayName(u), u.toString())
    }
    /**
     * Reads the picked file.
     *
     * Only a content:// URI is accepted: a file:// URI would let a caller point
     * the app at any path on the device. The path is normalized and refused if
     * it resolves inside /data, so a URI cannot be used to pull another app's
     * private files. The URI must also be one this app was actually granted
     * read access to — either by the picker (a persisted grant) or by the app
     * that shared the file with us — so a value planted in the settings cannot
     * be used to read someone else's data.
     */
    private fun readUri(u: Uri): ByteArray {
        if (u.scheme != "content") throw SecurityException("unsupported uri scheme")
        if (u.authority.isNullOrBlank()) throw SecurityException("uri has no authority")
        val rawPath = u.path ?: throw SecurityException("uri has no path")
        val safePath = try { File(rawPath).canonicalPath } catch (e: Throwable) { throw SecurityException("unreadable path") }
        if (safePath == "/data" || safePath.startsWith("/data/")) throw SecurityException("private path")
        val granted = contentResolver.persistedUriPermissions.any { it.uri == u && it.isReadPermission } ||
            checkUriPermission(u, Process.myPid(), Process.myUid(), Intent.FLAG_GRANT_READ_URI_PERMISSION) == PackageManager.PERMISSION_GRANTED
        if (!granted) throw SecurityException("no read permission for this uri")
        return contentResolver.openInputStream(u)!!.use { it.readBytes() }
    }

    private fun displayName(u: Uri): String = try {
        contentResolver.query(u, null, null, null, null)?.use { c ->
            val i = c.getColumnIndex(android.provider.OpenableColumns.DISPLAY_NAME)
            if (i >= 0 && c.moveToFirst()) c.getString(i) else ""
        } ?: ""
    } catch (e: Throwable) { "" }

    private fun pickFile() = startActivityForResult(Intent(Intent.ACTION_OPEN_DOCUMENT).apply {
        addCategory(Intent.CATEGORY_OPENABLE); type = "*/*"
        addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION)
    }, 1)

    private fun rememberFile(uri: String?, name: String) {
        if (uri == null) return
        prefs.edit().putString("last_uri", uri).putString("last_name", name).apply()
    }

    /** Opens the last file he used, so the app does not start at a picker. */
    private fun reopenLast() {
        val saved = prefs.getString("last_uri", null) ?: return
        val name = prefs.getString("last_name", "") ?: ""
        val u = try { Uri.parse(saved) } catch (e: Throwable) { null } ?: return
        val pd = android.app.ProgressDialog.show(this, null, "جاري فتح آخر ملف…", true, false)
        thread {
            val b = try { readUri(u) } catch (e: Throwable) { null }
            runOnUiThread {
                pd.dismiss()
                if (b == null) {
                    prefs.edit().remove("last_uri").remove("last_name").apply()
                    Toast.makeText(this, "لم يعد آخر ملف متاحاً على الجهاز، اختر الملف من جديد", Toast.LENGTH_LONG).show()
                } else startOpen(b, name, saved)
            }
        }
    }

    private fun startOpen(bytes: ByteArray, name: String, uri: String?) {
        val pd = android.app.ProgressDialog.show(this, null, "جاري فتح الملف…", true, false)
        thread {
            var db: ByteArray? = null; var legacy = false; var err: Throwable? = null
            try {
                if (Crypto.version(bytes) == Crypto.VERSION_PLAIN) db = Crypto.plain(bytes) else legacy = Crypto.version(bytes) == 1
            } catch (e: Throwable) { err = e }
            runOnUiThread {
                pd.dismiss()
                when {
                    db != null -> { rememberFile(uri, name); showDb(db) }
                    legacy -> askPassword(bytes, name, uri)
                    else -> Toast.makeText(this, if (err is NotQbMobile) "ده مش ملف TEFA / QBMOBILE صالح" else "تعذّر فتح الملف: " + (err?.message ?: ""), Toast.LENGTH_LONG).show()
                }
            }
        }
    }

    /** Old encrypted files still open, but only they ask for a password. */
    private fun askPassword(bytes: ByteArray, name: String = "", uri: String? = null) {
        val et = EditText(this).apply { hint = "كلمة المرور"; inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD; layoutDirection = View.LAYOUT_DIRECTION_LTR }
        val box = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; setPadding(ui.dp(20), ui.dp(8), ui.dp(20), 0)
            addView(TextView(context).apply { text = "هذا ملف من النسخة القديمة المشفّرة. اكتب كلمة مروره، أو أعد التصدير من الكمبيوتر لتحصل على ملف يفتح بدون كلمة مرور."; textSize = 12f; setTextColor(C.MUTED) })
            addView(et)
        }
        val dlg = AlertDialog.Builder(this).setTitle("كلمة مرور الملف القديم").setView(box)
            .setPositiveButton("فتح", null).setNegativeButton("إلغاء", null).create()
        dlg.setOnShowListener { dlg.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
            val pw = et.text.toString(); dlg.dismiss(); openLegacy(bytes, pw, name, uri) } }
        dlg.show()
    }
    private fun openLegacy(bytes: ByteArray, pw: String, name: String, uri: String?) {
        val pd = android.app.ProgressDialog.show(this, null, "جاري فك التشفير…", true, false)
        thread {
            val res = try { Result.success(Crypto.decrypt(bytes, pw)) } catch (e: Throwable) { Result.failure<ByteArray>(e) }
            runOnUiThread {
                pd.dismiss()
                res.onSuccess { rememberFile(uri, name); showDb(it) }
                    .onFailure { Toast.makeText(this, if (it is NotQbMobile) "ده مش ملف TEFA / QBMOBILE صالح" else "كلمة المرور غلط أو الملف تالف", Toast.LENGTH_LONG).show() }
            }
        }
    }

    internal fun showDb(db: ByteArray) {
        // close first: Repo.close() deletes the cache file, and writing before closing would delete the new one
        repo?.close()
        val f = File(cacheDir, "open.db"); f.writeBytes(db)
        repo = Repo(f); meta = repo!!.meta()
        if (Moj.looks(meta["company_name"] ?: "")) Toast.makeText(this, Moj.WARN, Toast.LENGTH_LONG).show()
        cur = meta["currency_symbol"] ?: meta["currency"] ?: ""
        // The period follows the file. Opening a file whose own period the current choice does not cover adopts that
        // file's period, so a 2024 file never opens on an empty 2026 screen; any choice he makes after that holds for
        // as long as the app is open, across every screen.
        val pf = (meta["period_from"] ?: "").take(10); val pt = (meta["period_to"] ?: "").take(10)
        if (pTo == "" || (pf != "" && pt != "" && (pFrom < pf || pTo > pt))) {
            pFrom = pf.ifBlank { todayIso().substring(0, 4) + "-01-01" }
            pTo = pt.ifBlank { todayIso() }
            pLabel = if (pf != "" && pt != "") "فترة الملف" else "هذا العام"
            asOf = pt.ifBlank { todayIso() }
        }
        stack.clear(); push { dashboard() }
    }
    /** The open file's repository and its meta, for the tests that check a figure against the file itself. */
    internal fun repoForTest(): Repo = repo!!

    internal fun openItems() { push { items() } }

    internal fun openReports() { push { reports() } }

    /** The period he picks, for the tests that check what a chosen month or range puts on screen. */
    internal fun periodForTest(a: String, b: String) { pFrom = a; pTo = b; pLabel = "فترة مخصصة" }

    internal fun openSync(bytes: ByteArray, pw: String) {
        showDb(if (Crypto.version(bytes) == Crypto.VERSION_PLAIN) Crypto.plain(bytes) else Crypto.decrypt(bytes, pw))
    }
    internal fun nav(i: Int) { when (i) { 0 -> push { parties("customers", "العملاء") }; 2 -> push { reports() }; 3 -> push { pnlScreen() }; 4 -> push { partyDetail("customers", repo!!.parties("customers", "", false).first()) } } }
    private var bsWarn = ""
    // ---------- dashboard ----------
    private fun dashboard(): View {
        val r = repo!!
        ensurePeriod()
        bsWarn = ""
        // One convention for every figure on this screen, the same one the reports use: revenue positive, expenses
        // positive, receivables and payables each in its own direction, cash positive while it is a debit balance.
        // All of it comes from the same posting lines the reports use, so the tiles, the monthly statement and the
        // report screens cannot disagree.
        val pnl = r.monthlyPnl()
        val head = ui.card(ui.col(ui.text(meta["company_name"] ?: "", 19f, C.GREEN, true), ui.text(listOfNotNull(meta["address"], meta["phone"]).joinToString(" · "), 12f, C.MUTED),
            ui.text("الفترة: ${meta["period_from"]} إلى ${meta["period_to"]}  ·  تاريخ التصدير: ${(meta["export_date"] ?: "").take(10)}" + ((meta["exporter"] ?: "").let { if (it.isBlank()) "" else "  ·  $it" }), 12f, C.MUTED))).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 8)) }

        // condensed monthly income statement: one row per month, most recent last, gaps shown as zero rows
        fun shift(ym: String, k: Int): String {
            var y = ym.substring(0, 4).toInt(); var m = ym.substring(5, 7).toInt() + k
            while (m > 12) { m -= 12; y++ }
            while (m < 1) { m += 12; y-- }
            return isoOf(y, m, 1).substring(0, 7)
        }
        val curYm = todayIso().substring(0, 7)
        // Every month, and the total row under it, comes from QuickBooks' own ledger: the exporter pulls one general
        // ledger report per calendar month, so the months add up to the total they sit under. A file whose export
        // predates that carries no month rows at all, only the period's single total.
        val glMon = r.glMonthlyPnl()
        val lastAct = glMon?.keys?.maxOrNull() ?: pnl.lastOrNull()?.first
        val end = if (lastAct != null && lastAct < shift(curYm, -1)) lastAct else curYm
        val rows = (11 downTo 0).map { k -> val ym = shift(end, -k); val t = glMon?.get(ym); Triple(ym, t?.first ?: 0.0, t?.second ?: 0.0) }
        val pfT = (meta["period_from"] ?: "").take(10); val ptT = (meta["period_to"] ?: "").take(10)
        val totRev = rows.sumOf { it.second }
        val totExp = rows.sumOf { it.third }
        val totNet = totRev - totExp
        // the bars are relative to the biggest month in the range, and the caption says so
        val scale = rows.maxOfOrNull { Math.abs(it.second - it.third) }?.coerceAtLeast(1.0) ?: 1.0
        val wMonth = 58; val wBar = 46; val wNum = 74
        fun num(v: Double, bold: Boolean = false, color: Int = C.TEXT) = cell(money(v), wNum, 9.5f, color, bold)
        val st = ui.col()
        st.addView(ui.row(
            cell("الشهر", wMonth, 9.5f, Color.WHITE, true, true), cell("صافي الشهر", wBar, 9f, Color.WHITE),
            cell("إيرادات", wNum, 9.5f, Color.WHITE, true), cell("المصروفات", wNum, 9.5f, Color.WHITE, true), cell("صافي الربح", wNum, 9.5f, Color.WHITE, true)
        ).apply { setBackgroundColor(C.GREEN); setPadding(ui.dp(2), ui.dp(6), ui.dp(2), ui.dp(6)) })
        rows.forEach { t ->
            val net = t.second - t.third
            st.addView(ui.row(
                cell(t.first.substring(5) + "/" + t.first.substring(0, 4), wMonth, 9.5f, C.TEXT),
                NetBar(this, net, scale).apply { layoutParams = LinearLayout.LayoutParams(ui.dp(wBar), ui.dp(15)) },
                num(t.second), num(t.third), num(net, true, if (net < 0) C.RED else C.GREEN)
            ).apply { setPadding(ui.dp(2), ui.dp(4), ui.dp(2), ui.dp(4)) })
            st.addView(ui.divider())
        }
        st.addView(ui.row(
            cell("الإجمالي", wMonth, 10f, C.TEXT, true, true), cell("", wBar, 9f),
            num(totRev, true), num(totExp, true), num(totNet, true, if (totNet < 0) C.RED else C.GREEN)
        ).apply { setPadding(ui.dp(2), ui.dp(7), ui.dp(2), ui.dp(7)); setBackgroundColor(C.GREEN_L) })
        fun totLine(k: String, v: Double, color: Int = C.TEXT) = ui.row(
            ui.text(k, 12.5f, C.TEXT).apply { layoutParams = ui.lp(0, -2, 1f) },
            ui.text(money(v), 13f, color, true).apply { textDirection = View.TEXT_DIRECTION_LTR; textAlignment = View.TEXT_ALIGNMENT_VIEW_END }
        ).apply { setPadding(0, ui.dp(5), 0, ui.dp(5)) }
        val stmt: View = if (glMon == null) {
            // No monthly ledger in this file: no month rows at all, so nothing on screen can contradict the total.
            val g = r.glPnlTotals()
            if (g == null) ui.card(ui.text("مفيش بيانات للفترة المختارة.", 13f, C.MUTED), 12).apply { layoutParams = ui.lp(m = intArrayOf(0, 4, 0, 8)) } else ui.card(ui.col(
                ui.row(ui.text("قائمة الدخل المختصرة", 14f, C.TEXT, true).apply { layoutParams = ui.lp(0, -2, 1f) }, ui.text("فترة الملف", 11f, C.MUTED)),
                totLine("الإيرادات", g.first), ui.divider(), totLine("المصروفات", g.second), ui.divider(),
                totLine("صافي الربح", g.first - g.second, if (g.first - g.second < 0) C.RED else C.GREEN)
            ), 10).apply { layoutParams = ui.lp(m = intArrayOf(0, 4, 0, 8)) }
        } else ui.card(ui.col(
            ui.row(ui.text("قائمة الدخل المختصرة", 14f, C.TEXT, true).apply { layoutParams = ui.lp(0, -2, 1f) }, ui.text("آخر 12 شهر", 11f, C.MUTED)),
            st,
        ), 10).apply { layoutParams = ui.lp(m = intArrayOf(0, 4, 0, 8)) }

        // ---- compact balance sheet: a real one, built from the account types in his own chart of accounts ----
        // Every account is read, including the ones with no movement, so assets = liabilities + equity can hold.
        val hasCp = r.hasCounterparts()
        val badTx = r.unbalanced()
        val bsAsOf = (meta["period_to"] ?: "").take(10).ifBlank { todayIso() }
        // Every account in his chart, with the balance QuickBooks' own ledger gives it at that date: an account with no
        // movement is still on the balance sheet, and no figure here is computed from the postings.
        val bsBal = r.glBalancesAsOf(bsAsOf)
        val allMv = if (bsBal != null) r.accounts("").map { a ->
            val v = bsBal[a.id] ?: 0.0
            if (isDebitNature(a.type)) AccMove(a.id, a.name, a.type, v, 0.0) else AccMove(a.id, a.name, a.type, 0.0, v)
        } else r.moves("0000-01-01", bsAsOf)
        val glBs = emptyMap<String, Double>()
        fun figOf(m: AccMove, debit: Boolean) = if (debit) m.debit - m.credit else m.credit - m.debit
        val pnlTypes = setOf("Income", "OtherIncome", "CostOfGoodsSold", "Expense", "OtherExpense")
        fun side(title: String, types: List<String>, sign: (AccMove) -> Double): Pair<LinearLayout, Double> {
            val col = ui.col()
            col.addView(ui.text(title, 11.5f, C.GREEN, true).apply { setPadding(0, 0, 0, ui.dp(3)) })
            var total = 0.0
            types.forEach { t ->
                val accs = allMv.filter { it.type == t && Math.abs(sign(it)) > 0.005 }
                if (accs.isNotEmpty()) {
                    col.addView(ui.text(accountTypeAr(t), 9f, C.MUTED, true).apply { setPadding(0, ui.dp(3), 0, ui.dp(1)) })
                    accs.forEach { m ->
                        val v = sign(m); total += v
                        col.addView(ui.row(
                            ui.text(m.name, 9f, C.TEXT).apply { layoutParams = ui.lp(0, -2, 1f) },
                            ui.text(money(v), 9f, if (v < 0) C.RED else C.TEXT).apply { layoutParams = ui.lp(ui.dp(66), -2); textDirection = View.TEXT_DIRECTION_LTR; maxLines = 1; textAlignment = View.TEXT_ALIGNMENT_VIEW_END }
                        ).apply { setPadding(0, ui.dp(1), 0, ui.dp(1)) })
                    }
                }
            }
            return col to total
        }
        val (aCol, assets) = side("الأصول", listOf("Bank", "AccountsReceivable", "OtherCurrentAsset", "FixedAsset", "OtherAsset")) { figOf(it, true) }
        val (lCol, liabEq) = side("الخصوم وحقوق الملكية", listOf("AccountsPayable", "CreditCard", "OtherCurrentLiability", "LongTermLiability", "Equity")) { figOf(it, false) }
        // the books are not closed, so the profit the income and expense accounts carry is what makes the two sides tie
        val profitCum = allMv.filter { it.type in pnlTypes }.sumOf {
            val g = glBs[it.id]
            if (g != null) (if (it.type == "Income" || it.type == "OtherIncome") g else -g) else it.credit - it.debit
        }
        lCol.addView(ui.divider().apply { layoutParams = ui.lp(m = intArrayOf(0, 4, 0, 3)) })
        lCol.addView(ui.row(
            ui.text("صافي الربح التراكمي", 9f, C.TEXT, true).apply { layoutParams = ui.lp(0, -2, 1f) },
            ui.text(money(profitCum), 9f, if (profitCum < 0) C.RED else C.TEXT, true).apply { layoutParams = ui.lp(ui.dp(66), -2); textDirection = View.TEXT_DIRECTION_LTR; textAlignment = View.TEXT_ALIGNMENT_VIEW_END }
        ))
        val right = liabEq + profitCum
        val diff = assets - right
        fun totalLine(t: String, v: Double) = ui.row(
            ui.text(t, 9.5f, C.TEXT, true).apply { layoutParams = ui.lp(0, -2, 1f) },
            ui.text(money(v), 10f, C.GREEN, true).apply { layoutParams = ui.lp(ui.dp(64), -2); textDirection = View.TEXT_DIRECTION_LTR; textAlignment = View.TEXT_ALIGNMENT_VIEW_END }
        ).apply { setPadding(0, ui.dp(4), 0, 0) }
        aCol.addView(ui.divider().apply { layoutParams = ui.lp(m = intArrayOf(0, 4, 0, 3)) })
        aCol.addView(totalLine("إجمالي الأصول", assets))
        lCol.addView(totalLine("إجمالي الخصوم وحقوق الملكية", right))
        val bsCard: View = if (bsBal == null && (!hasCp || badTx > 0)) ui.card(ui.col(
            ui.row(ui.text("الميزانية", 14f, C.TEXT, true).apply { layoutParams = ui.lp(0, -2, 1f) }, ui.text("مش متاحة", 11f, C.ORANGE, true)),
            ui.text(if (!hasCp) "الملف ده متصدّر بنسخة قديمة من برنامج التصدير (قبل نسخة 21). النسخ القديمة مش بتصدّر الطرف المقابل لقيود العملاء والموردين، فالميزانية من الملف ده مش ميزانية. أعد تصدير الملف من نسخة 21 أو أحدث وافتحه تاني."
                else "الملف ده فيه $badTx حركة مش متوازنة: مدينها مش قد دائنها، لأن طرفها المقابل اتسجل بصفر. ميزانية من ملف زي ده هتطلع غلط، فمش هنعرضها. أعد تصدير الملف بنسخة 1.14.0 أو أحدث من برنامج التصدير وافتحه تاني.", 11.5f, C.TEXT).apply { layoutParams = ui.lp(m = intArrayOf(0, 6, 0, 0)) }
        ), 10).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 8)) } else ui.card(ui.col(
            ui.row(ui.text("الميزانية", 14f, C.TEXT, true).apply { layoutParams = ui.lp(0, -2, 1f) }, ui.text("حتى ${dmy(bsAsOf)}", 11f, C.MUTED)),
            ui.row(
                aCol.apply { layoutParams = ui.lp(0, -2, 1f, intArrayOf(0, 6, 12, 0)) },
                View(this).apply { setBackgroundColor(0xFFE3E8E6.toInt()); layoutParams = LinearLayout.LayoutParams(ui.dp(1), LinearLayout.LayoutParams.MATCH_PARENT) },
                lCol.apply { layoutParams = ui.lp(0, -2, 1f, intArrayOf(12, 6, 0, 0)) }
            ),
            ui.divider().apply { layoutParams = ui.lp(m = intArrayOf(0, 6, 0, 6)) },
            ui.row(
                ui.text("الفرق (لازم يكون صفر)", 10.5f, C.MUTED, true).apply { layoutParams = ui.lp(0, -2, 1f) },
                ui.text(money(diff), 12f, if (Math.abs(diff) <= 1.0) C.GREEN else C.RED, true).apply { textDirection = View.TEXT_DIRECTION_LTR }
            )
        ), 10).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 8)) }
        if ((bsBal != null || (hasCp && badTx == 0)) && Math.abs(diff) > 1.0) {
            val inv = r.sum("SELECT COUNT(*) FROM items WHERE type='Inventory'") > 0
            val miss = r.glMissingTypes()
            val why = listOfNotNull(
                if (miss.isNotEmpty()) "دفتر الأستاذ فيه حركات مش في الملف: " + miss.joinToString("، ") { GlTypes.ar(it.first) } else null,
                if (inv) "تكلفة المخزون مش مقيدة على الفاتورة" else null
            )
            val known = if (why.isEmpty()) "ومفيش في الملف سبب معروف يفسر الفرق، فالفرق غير مفسر." else "الأسباب المعروفة الموجودة في الملف: ${why.joinToString("، ")}."
            bsWarn = "الملف مش متوازن: الأصول ${money(assets)} مقابل الخصوم وحقوق الملكية ${money(right)}، والفرق ${money(diff)}. $known"
        }

        fun tile(t: String, sub: String, go: () -> Unit) = ui.card(ui.col(ui.text(t, 16f, C.GREEN, true), ui.text(sub, 11f, C.MUTED)), 12).apply { setOnClickListener { go() }; layoutParams = ui.lp(0, -2, 1f, intArrayOf(4, 4, 4, 4)) }
        val c = ui.col(head,
            ui.row(
                ui.text("فترة التقارير: ${dmy(pFrom)} — ${dmy(pTo)}", 11.5f, C.MUTED).apply { layoutParams = ui.lp(0, -2, 1f) },
                ui.text("تغيير", 12.5f, C.GREEN, true).apply { setPadding(ui.dp(12), 0, 0, 0); setOnClickListener { showMonthPicker("فترة التقارير") { a, b -> pLabel = "فترة مخصصة"; pFrom = a; pTo = b; show() } } }
            ).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 8)) },
            stmt,
            bsCard,
            if (bsWarn.isBlank()) ui.text("", 1f, C.TEXT) else noteCard("الميزانية مش متوازنة", bsWarn, C.RED),
            ui.row(tile("العملاء", "الأرصدة وكشف الحساب") { push { parties("customers", "العملاء") } }, tile("الموردين", "الأرصدة وكشف الحساب") { push { parties("vendors", "الموردين") } }),
            ui.row(tile("دليل الحسابات", "الأرصدة") { push { accounts() } }),
            ui.row(tile("التقارير", "أرباح · ميزانية · أعمار") { push { reports() } }, tile("الأصناف", "المخزون والخدمات") { push { items() } }),
            ui.row(
                ui.button("تغيير الملف", false) { pickFile() }.apply { layoutParams = ui.lp(0, ui.dp(46), 1f, intArrayOf(0, 14, 5, 0)) },
                ui.button("عن التطبيق", false) { push { about() } }.apply { layoutParams = ui.lp(0, ui.dp(46), 1f, intArrayOf(5, 14, 0, 0)) }
            )
        )
        return page("لوحة المعلومات", pad(c))
    }


    // ---------- about ----------
    /** The version installed on the phone, read from the build itself so it can never go stale in the source. */
    private fun versionName(): String = try { packageManager.getPackageInfo(packageName, 0).versionName ?: "" } catch (e: Throwable) { "" }
    private fun versionCode(): Int = try {
        val pi = packageManager.getPackageInfo(packageName, 0)
        if (android.os.Build.VERSION.SDK_INT >= 28) pi.longVersionCode.toInt() else @Suppress("DEPRECATION") pi.versionCode
    } catch (e: Throwable) { 0 }

    /** Hands the downloaded update to Android's own installer. He still taps install; Android never installs silently. */
    internal fun installApk(f: File) {
        val uri = Uri.parse("content://$packageName.apk/${f.name}")
        val i = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, "application/vnd.android.package-archive")
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        try { startActivity(i) }
        catch (e: Throwable) { Toast.makeText(this, "تعذّر فتح مثبّت أندرويد. جرّب تاني.", Toast.LENGTH_LONG).show() }
    }

    /** Android only lets a source install after he allows it once, in Settings. Said plainly, not hidden. */
    private fun installAllowed(): Boolean =
        android.os.Build.VERSION.SDK_INT < 26 || packageManager.canRequestPackageInstalls()

    private fun askInstallPermission(onAllowed: () -> Unit) {
        if (installAllowed()) { onAllowed(); return }
        AlertDialog.Builder(this)
            .setTitle("محتاج إذن مرة واحدة")
            .setMessage("أندرويد مش بيسيب أي تطبيق ينزّل تحديث لنفسه. هتفتح الإعدادات، اختار «السماح من هذا المصدر» لـ QB MOBILE، وبعدين اضغط «ابحث عن تحديث» تاني. الإذن ده بيتطلب مرة واحدة بس.")
            .setPositiveButton("افتح الإعدادات") { _, _ ->
                try { startActivity(Intent(android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:$packageName"))) }
                catch (e: Throwable) { Toast.makeText(this, "افتح الإعدادات › التطبيقات › QB MOBILE › تنزيل تطبيقات أخرى", Toast.LENGTH_LONG).show() }
            }
            .setNegativeButton("بعدين", null)
            .show()
    }

    /** The About screen in QuickBooks' own palette, and in his order: the mark, the name, the version, then the
     * rows, with the designer as the first row rather than a line under the mark. */
    private fun about(): View {
        val v = versionName()
        fun gap(h: Int = 12) = View(this).apply { layoutParams = ui.lp(-1, ui.dp(h)) }
        fun card(inner: View, pad: Int = 16) = FrameLayout(this).apply {
            background = ui.bg(Color.WHITE, 10, C.QB_LINE)
            setPadding(ui.dp(pad), ui.dp(pad), ui.dp(pad), ui.dp(pad))
            addView(inner)
        }
        fun hair() = View(this).apply { setBackgroundColor(0xFFE2ECEF.toInt()); layoutParams = ui.lp(-1, 1) }
        fun line(k: String, value: String, ltr: Boolean = false, onTap: (() -> Unit)? = null) = ui.row(
            ui.text(k, 12f, C.QB_MUTED).apply { layoutParams = ui.lp(ui.dp(76), -2) },
            ui.text(value, 13.5f, if (onTap != null) C.QB_TEAL else C.QB_INK, true).apply {
                layoutParams = ui.lp(0, -2, 1f)
                if (ltr) textDirection = View.TEXT_DIRECTION_LTR
                if (onTap != null) setOnClickListener { onTap() }
            }
        ).apply { setPadding(0, ui.dp(9), 0, ui.dp(9)) }
        fun open(i: Intent, fail: String) { try { startActivity(i) } catch (e: Throwable) { Toast.makeText(this, fail, Toast.LENGTH_LONG).show() } }

        val logo = ImageView(this).apply {
            setImageResource(R.drawable.logo)
            adjustViewBounds = true
            scaleType = ImageView.ScaleType.FIT_CENTER
            contentDescription = null
            layoutParams = ui.lp(ui.dp(196), -2).apply { gravity = Gravity.CENTER_HORIZONTAL }
        }
        val head = card(ui.col(
            logo,
            ui.text("QB MOBILE", 24f, C.QB_TEAL, true, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 10, 0, 0)) },
            ui.text("الإصدار $v", 12.5f, C.QB_MUTED, false, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 3, 0, 0)) },
            ui.text("QB = QuickBooks. تطبيق مستقل، مش تابع لأي بنك.", 11.5f, C.QB_MUTED, false, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 8, 0, 0)) }
        ), 18)

        val details = card(ui.col(
            line("تصميم", "المحاسب القانوني أحمد توفيق"),
            hair(),
            line("المكان", "الإسكندرية"),
            hair(),
            line("موبايل", "01270180195", ltr = true) { open(Intent(Intent.ACTION_DIAL, Uri.parse("tel:01270180195")), "مفيش تطبيق تليفون على الجهاز") },
            hair(),
            line("الإيميل", "ebnalex@gmail.com", ltr = true) { open(Intent(Intent.ACTION_SENDTO, Uri.parse("mailto:ebnalex@gmail.com")), "مفيش تطبيق إيميل على الجهاز") },
            hair(),
            line("GitHub", "github.com/tefaalexandria", ltr = true) { open(Intent(Intent.ACTION_VIEW, Uri.parse("https://github.com/tefaalexandria")), "مفيش متصفح على الجهاز") },
            hair(),
            line("الخصوصية", "سياسة الخصوصية / 隐私政策") { push { policy() } }
        ), 14)

        val status = ui.text("", 13f, C.QB_MUTED, false, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 10, 0, 0)) }
        var busy = false
        val btn = ui.button("ابحث عن تحديث", false) {
            if (busy) return@button
            busy = true
            status.setTextColor(C.QB_MUTED); status.text = "بجرب أتصل…"
            thread {
                val r = Update.check(v, versionCode())
                runOnUiThread {
                    when (r) {
                        is Update.Result.Newer -> {
                            status.setTextColor(C.QB_TEAL)
                            status.text = "فيه إصدار أحدث: ${r.info.version}"
                            askInstallPermission {
                                status.text = "بنزّل التحديث… 0%"
                                thread {
                                    val dir = cacheDir
                                    dir.listFiles()?.filter { it.name.endsWith(".apk") }?.forEach { it.delete() }
                                    val f = Update.download(r.info.url, File(dir, "qbviewer-${r.info.version.ifBlank { "update" }}.apk"), r.info.sha256) { p ->
                                        runOnUiThread { status.text = "بنزّل التحديث… $p%" }
                                    }
                                    runOnUiThread {
                                        busy = false
                                        if (f != null) {
                                            status.setTextColor(C.QB_TEAL)
                                            status.text = "التنزيل خلص (${r.info.version}) والملف مطابق للبصمة. هيفتح مُثبّت أندرويد، اضغط «تثبيت»."
                                            installApk(f)
                                        } else {
                                            status.setTextColor(C.ORANGE)
                                            status.text = "مش قادر أنزّل التحديث دلوقتي، أو الملف مش مطابق للبصمة. جرّب تاني بعدين."
                                        }
                                    }
                                }
                            }
                            if (!installAllowed()) { busy = false; status.text = "فيه إصدار أحدث: ${r.info.version} — محتاج إذن مرة واحدة عشان ينزّل التحديث." }
                        }
                        Update.Result.Latest -> { busy = false; status.setTextColor(C.QB_TEAL); status.text = "انت على آخر إصدار." }
                        else -> { busy = false; status.setTextColor(C.ORANGE); status.text = "مش قادر أتأكد من التحديث دلوقتي. جرّب تاني بعدين." }
                    }
                }
            }
        }.apply {
            layoutParams = ui.lp(h = ui.dp(46))
            background = ui.bg(C.QB_RAIL, 8, C.QB_RAIL_D)
            setTextColor(Color.WHITE)
        }

        val upd = card(ui.col(
            ui.text("التحديث", 14f, C.QB_INK, true),
            ui.text("التطبيق مش بيتصل بالإنترنت غير لما تضغط الزرار ده. باقي الشاشات بتشتغل بدون إنترنت خالص.", 11.5f, C.QB_MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 5, 0, 4)) },
            ui.text("التحديث بيتقرا من صفحة الريبو على جيت هاب، والملف بيتأكد بالبصمة قبل التثبيت.", 11.5f, C.QB_MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 10)) },
            btn, status
        ), 14)

        val c = ui.col(head, gap(), details, gap(), upd)
        val body = pad(c).apply { setBackgroundColor(C.QB_TITLE) }
        return page("عن التطبيق", body, barColor = C.QB_RAIL)
    }

    // ---------- generic searchable list ----------
    private fun listPage(title: String, hint: String, filters: List<Pair<String, () -> Unit>>? = null, selected: Int = -1, filters2: List<Pair<String, () -> Unit>>? = null, selected2: Int = -1, build: (String, LinearLayout) -> Unit): View {
        val box = ui.col(); box.layoutParams = ui.lp()
        val list = ui.col()
        val s = ui.search(hint) { q -> list.removeAllViews(); build(q, list) }
        box.addView(s, ui.lp(m = intArrayOf(0, 0, 0, 8)))
        if (filters != null) box.addView(HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(ui.row(*filters.mapIndexed { i, f -> ui.chip(f.first, i == selected, f.second).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 8, 0)) } }.toTypedArray())) }, ui.lp(m = intArrayOf(0, 0, 0, 8)))
        if (filters2 != null) box.addView(HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(ui.row(*filters2.mapIndexed { i, f -> ui.chip(f.first, i == selected2, f.second).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 8, 0)) } }.toTypedArray())) }, ui.lp(m = intArrayOf(0, 0, 0, 8)))
        box.addView(list); build("", list)
        return page(title, pad(box))
    }
    private fun rowItem(title: String, sub: String, amount: Double?, tag: String? = null, onClick: (() -> Unit)? = null): View {
        val left = ui.col(ui.text(title, 15f, C.TEXT, true), ui.text(sub, 12f, C.MUTED)).apply { layoutParams = ui.lp(0, -2, 1f) }
        val right = ui.col(*listOfNotNull(amount?.let { ui.text(money(it), 15f, if (it < 0) C.RED else C.TEXT, true) }, tag?.let { ui.text(it, 11f, C.MUTED) }).toTypedArray())
        return ui.card(ui.row(left, right), 12).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 6)); onClick?.let { setOnClickListener { it() } } }
    }

    private var onlyBal = false
    private var partySort = "balance"
    private val prefs by lazy { getSharedPreferences("ui", MODE_PRIVATE) }
    private fun setSort(v: String) { partySort = v; prefs.edit().putString("party_sort", v).apply(); show() }
    private fun parties(kind: String, title: String): View {
        val sortChips = listOf("Sort: الأعلى رصيداً" to { setSort("balance") }, "Sort: الاسم" to { setSort("name") })
        return listPage(title, "بحث بالاسم", listOf("الكل" to { onlyBal = false; show() }, "عليه رصيد" to { onlyBal = true; show() }), if (onlyBal) 1 else 0, sortChips, if (partySort == "balance") 0 else 1) { q, l ->
            val ps = repo!!.parties(kind, q, onlyBal, partySort)
            l.addView(ui.text("${ps.size} · إجمالي الأرصدة: ${money(ps.sumOf { it.balance })} $cur", 12f, C.MUTED), ui.lp(m = intArrayOf(0, 0, 0, 6)))
            ps.forEach { p -> l.addView(rowItem(p.name, p.phone, p.balance, "الرصيد") { push { partyDetail(kind, p) } }) }
        }
    }
    private fun shortDate(d: String) =
        if (d.length >= 10) d.substring(8, 10) + "/" + d.substring(5, 7) + "/" + d.substring(2, 4) else d

    /** One table cell. w > 0 is a fixed width in dp, w == 0 takes the remaining space. */
    private fun cell(s: String, w: Int, size: Float = 11f, color: Int = C.TEXT, bold: Boolean = false, start: Boolean = false, lines: Int = 1): TextView {
        val tv = ui.text(s, size, color, bold)
        tv.textAlignment = if (start) View.TEXT_ALIGNMENT_VIEW_START else View.TEXT_ALIGNMENT_CENTER
        // keep a minus sign and the digit order where an Arabic reader expects them
        if (!start) tv.textDirection = View.TEXT_DIRECTION_LTR
        if (lines > 0) tv.maxLines = lines
        tv.setPadding(if (start) ui.dp(4) else ui.dp(1), 0, ui.dp(1), 0)
        tv.layoutParams = LinearLayout.LayoutParams(if (w > 0) ui.dp(w) else 0, -2, if (w > 0) 0f else 1f)
        return tv
    }
    private fun stmtHead(bal: Boolean = true) = ui.row(*listOfNotNull(
        cell("التاريخ", 48, 10.5f, C.MUTED, true), cell("البيان", 0, 11f, C.MUTED, true, true, 0),
        cell("مدين", 62, 10.5f, C.MUTED, true), cell("دائن", 62, 10.5f, C.MUTED, true),
        if (bal) cell("الرصيد", 72, 10.5f, C.MUTED, true) else null
    ).toTypedArray()).apply { setPadding(ui.dp(6), ui.dp(6), ui.dp(6), ui.dp(6)) }
    private fun stmtRow(r: Ledger, run: Double, bal: Boolean = true, onClick: () -> Unit): View {
        val main = typeAr(r.txn.type) + (if (r.txn.ref.isNotBlank()) " · " + r.txn.ref else "")
        val grid = ui.row(*listOfNotNull(
            cell(shortDate(r.txn.date), 48, 10.5f),
            cell(main, 0, 11f, C.TEXT, false, true, 0),
            cell(if (r.debit != 0.0) money(r.debit) else "", 62, 10.5f),
            cell(if (r.credit != 0.0) money(r.credit) else "", 62, 10.5f),
            if (bal) cell(money(run), 72, 10.5f, C.TEXT, true) else null
        ).toTypedArray())
        val box = ui.col(grid)
        // the memo reads across the row so a real note is not cut down to a few letters
        if (r.txn.memo.isNotBlank()) {
            val m = ui.text("MEMO: ${r.txn.memo}", 9.5f, C.MUTED)
            m.textAlignment = View.TEXT_ALIGNMENT_VIEW_START
            m.layoutParams = LinearLayout.LayoutParams(-1, -2)
            m.setPadding(ui.dp(52), ui.dp(2), ui.dp(4), 0)
            box.addView(m)
        }
        box.setPadding(ui.dp(6), ui.dp(7), ui.dp(6), ui.dp(7))
        box.setOnClickListener { onClick() }
        return box
    }

    /** The balance brought forward: the first row of the statement, and the point the running balance starts from. */
    private fun stmtOpening(open: Double, date: String) = ui.row(
        cell(if (date == "") "" else shortDate(date), 48, 10.5f, C.MUTED),
        cell("رصيد افتتاحي", 0, 11.5f, C.TEXT, true, true),
        cell("", 62), cell("", 62), cell(money(open), 72, 10.5f, C.TEXT, true)
    ).apply { setPadding(ui.dp(6), ui.dp(7), ui.dp(6), ui.dp(7)) }

    private fun dayBefore(iso: String): String = try {
        val f = java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.US)
        val c = java.util.Calendar.getInstance(); c.time = f.parse(iso)!!; c.add(java.util.Calendar.DAY_OF_MONTH, -1); f.format(c.time)
    } catch (e: Throwable) { iso }

    private fun stmtTotal(td: Double, tc: Double, run: Double) = ui.row(
        cell("", 48), cell("الإجمالي", 0, 11.5f, C.TEXT, true, true),
        cell(money(td), 62, 10.5f, C.TEXT, true), cell(money(tc), 62, 10.5f, C.TEXT, true), cell(money(run), 72, 10.5f, C.GREEN, true)
    ).apply { setPadding(ui.dp(6), ui.dp(8), ui.dp(6), ui.dp(8)) }

    private fun partyDetail(kind: String, p: Party): View {
        ensurePeriod()
        val isCust = kind == "customers"
        val head = ui.card(ui.col(ui.text(p.name, 19f, C.GREEN, true), ui.text(p.phone, 13f, C.MUTED), ui.text(p.address, 13f, C.MUTED), ui.text("الرصيد المستحق: ${money(p.balance)} $cur", 16f, C.TEXT, true))).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 10)) }
        val all = repo!!.ledger(kind, p.id)
        fun signed(r: Ledger) = if (isCust) r.debit - r.credit else r.credit - r.debit
        // the statement answers for the period on screen, and opens with what the party owed on the day before it
        val rows = all.filter { it.txn.date >= pFrom && it.txn.date <= pTo }
        var net = 0.0; var td = 0.0; var tc = 0.0
        rows.forEach { r ->
            td += r.debit; tc += r.credit
            net += if (isCust) r.debit - r.credit else r.credit - r.debit
        }
        // The balance QuickBooks reports is cumulative from the start of the company file, while the statement only
        // has the movements in this export. The difference is the balance brought forward, so the statement opens with
        // it and runs from there: the last running balance is then the outstanding balance, to the piaster.
        val opening = p.balance - all.filter { it.txn.date >= pFrom }.sumOf { signed(it) }
        var run = opening
        val body = ui.col(stmtHead(), ui.divider())
        if (Math.abs(opening) > 0.004) {
            body.addView(stmtOpening(opening, if (rows.isEmpty()) "" else dayBefore(rows.first().txn.date)))
            body.addView(ui.divider())
        }
        rows.forEach { r ->
            run += if (isCust) r.debit - r.credit else r.credit - r.debit
            body.addView(stmtRow(r, run) { push { txnDetail(r.txn) } })
            body.addView(ui.divider())
        }
        body.addView(stmtTotal(td, tc, run))
        val l = ui.col(head, rangeBar(),
            ui.text("كشف الحساب", 15f, C.TEXT, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 6)) },
            ui.card(body, 0))
        return page(p.name, pad(l))
    }

    private var typeFilter: String? = null
    /** One name for the income statement across every screen and every file: قائمة الدخل. */
    private fun reportName(t: String) = t.replace("الأرباح والخسائر", "قائمة الدخل")

    private fun typeAr(t: String) = mapOf("Invoice" to "فاتورة مبيعات", "Payment" to "سند قبض", "CreditMemo" to "إشعار دائن",
        "SalesReceipt" to "سند بيع نقدي", "RefundReceipt" to "إشعار استرداد", "Bill" to "فاتورة مشتريات", "BillPayment" to "سداد مورد",
        "VendorCredit" to "إشعار دائن مورد", "Check" to "شيك / مصروف", "CreditCardCharge" to "مصروف بطاقة", "CreditCardCredit" to "دائن بطاقة",
        "Deposit" to "إيداع", "Transfer" to "تحويل بين حسابين", "JournalEntry" to "قيد يومية",
        "InventoryAdjustment" to "تسوية مخزون")[t] ?: t
    private fun txnDetail(t: Txn): View {
        val head = ui.col(ui.text("${typeAr(t.type)} ${t.ref}", 18f, C.GREEN, true), ui.text("التاريخ: ${t.date}", 13f, C.MUTED), ui.text(t.party, 14f))
        if (t.memo.isNotBlank()) head.addView(ui.text("MEMO", 10f, C.MUTED, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 10, 0, 0)) })
        if (t.memo.isNotBlank()) head.addView(ui.text(t.memo, 14f, C.TEXT))
        head.addView(ui.text("الإجمالي: ${money(t.amount)} $cur", 16f, C.TEXT, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 8, 0, 0)) })
        val l = ui.col(ui.card(head).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 10)) },
            ui.text("القيد المحاسبي", 15f, C.TEXT, true))
        repo!!.lines(t.id).forEach { ln ->
            val sub = listOfNotNull(ln.item.takeIf { it.isNotBlank() }?.let { "الصنف: $it" }, ln.desc.takeIf { it.isNotBlank() }).joinToString(" · ")
            val tag = if (ln.counterpart) "طرف مقابل · " + (if (ln.debit != 0.0) "مدين" else "دائن") else (if (ln.debit != 0.0) "مدين" else "دائن")
            // the tag says which side it is; the amount itself stays positive so a credit is not read as a minus
            l.addView(rowItem(ln.account.ifBlank { "(حساب غير معروف)" }, sub, if (ln.debit != 0.0) ln.debit else ln.credit, tag))
        }
        return page("تفاصيل الحركة", pad(l))
    }
    /** Chart of accounts as an as-of report: the balance is computed from the file's postings up to the chosen date. */
    private fun accounts() = listPage("دليل الحسابات", "بحث بالاسم أو الرقم") { q, l ->
        l.addView(asOfBar())
        val r = repo!!
        val periodTo = (meta["period_to"] ?: "").take(10)
        // the GL closing balance is stated as of the file's period end, so it is only the answer while the as-of date
        // has not been moved before it; past that the postings are the only thing that can answer
        val gl = if (periodTo == "" || asOf >= periodTo) r.glBalances() else emptyMap()
        val rich = r.hasRichLines()
        val mv = if (gl.isEmpty()) r.moves("0000-01-01", asOf).associateBy { it.id } else emptyMap()
        val list = r.accounts(q)
        l.addView(ui.text("${list.size} حساب · " + (if (gl.isNotEmpty()) "الأرصدة من كويك بوكس" else "الأرصدة محسوبة من حركات الملف"), 12f, C.MUTED), ui.lp(m = intArrayOf(0, 6, 0, 6)))
        list.forEach { a ->
            val m = mv[a.id]
            val bal = gl[a.id]?.second ?: if (rich && m != null) (if (isDebitNature(a.type)) m.debit - m.credit else m.credit - m.debit) else a.balance
            l.addView(rowItem(accountTitle(a), accountSub(a), bal) { push { accountLedger(a) } })
        }
    }

    /** QuickBooks holds no account number for most of his accounts, and the exporter then carries the account's own
     *  full name in that column. Printing both put the name on screen twice, so a number is only shown when it is a
     *  number and not the name over again. */
    private fun accountTitle(a: Account): String {
        val n = a.number.trim()
        return if (n.isEmpty() || n == a.name.trim()) a.name else "$n  ${a.name}"
    }

    /** The account type in his language, with the bank marker only when the type has not already said it. */
    private fun accountSub(a: Account): String {
        val t = accountTypeAr(a.type)
        return if (a.isBank && t != "نقدية/بنك") "$t · نقدية/بنك" else t
    }

    private fun accountTypeAr(t: String) = mapOf(
        "Bank" to "نقدية/بنك", "AccountsReceivable" to "مدينون (عملاء)", "AccountsPayable" to "دائنون (موردين)",
        "Income" to "إيرادات", "OtherIncome" to "إيرادات أخرى", "Expense" to "مصروفات", "OtherExpense" to "مصروفات أخرى",
        "CostOfGoodsSold" to "تكلفة المبيعات", "Equity" to "حقوق ملكية", "FixedAsset" to "أصول ثابتة",
        "OtherCurrentAsset" to "أصول متداولة أخرى", "OtherAsset" to "أصول أخرى", "CreditCard" to "بطاقات ائتمان",
        "OtherCurrentLiability" to "خصوم متداولة أخرى", "LongTermLiability" to "خصوم طويلة الأجل",
        "NonPosting" to "غير مرحّل"
    )[t] ?: t

    /** Accounts that grow on the debit side. Everything else (liabilities, equity, income) grows on the credit side. */
    private fun debitNature(type: String) = isDebitNature(type)

    /** مدين when the balance sits in the account's natural direction, دائن when it is the other way round. */
    private fun sideName(v: Double, debitNat: Boolean) = if ((v >= 0) == debitNat) "مدين" else "دائن"

    /** The account ledger as a T: debits in one column, credits in the other, running balance beside each entry. */
    // ---------- account ledger ----------
    // Building the ledger for a big account (1860 lines for الخزينة in his file) touches the database and lays out a
    // view per line. Done on the UI thread that froze the app and then closed it, so the postings are read once per
    // account and period on a worker thread, with a loading state, and the rows are paged on screen.
    private var tKey = ""
    private var tPosts: List<Posting>? = null
    private var tOpeningNat = 0.0
    private var tLoading = false
    private var tErr: Throwable? = null
    private var tPage = 0
    private val tPageSize = 150

    /** طبيعة القيد in his language, short enough for a column. */
    private fun natureAr(t: String) = mapOf("Invoice" to "فاتورة", "Payment" to "سند قبض", "CreditMemo" to "إشعار دائن",
        "Bill" to "فاتورة شراء", "BillPayment" to "سداد", "Check" to "شيك", "JournalEntry" to "قيد",
        "InventoryAdjustment" to "تسوية مخزون").getOrElse(t) { t }

    /** الوصف أو الميمو: the memo text; where a line has no memo, the document number and the other party, so the
     *  row is never blank. */
    private fun memoText(p: Posting): String {
        if (p.memo.isNotBlank()) return p.memo
        val alt = listOfNotNull(p.ref.takeIf { it.isNotBlank() }, p.party.takeIf { it.isNotBlank() })
        if (alt.isNotEmpty()) return alt.joinToString(" · ")
        return listOfNotNull(p.item.takeIf { it.isNotBlank() }, p.desc.takeIf { it.isNotBlank() }).joinToString(" · ")
    }

    /** The account ledger in the shape QuickBooks shows it: التاريخ, طبيعة القيد, مدين, دائن, الرصيد, الوصف أو الميمو.
     *  One balance column at the end, the previous balance plus debit minus credit, running down the account in date
     *  order, with the totals row and the closing balance at the bottom. */
    private fun accountLedger(a: Account): View {
        ensurePeriod()
        val key = a.id + "|" + a.name + "|" + pFrom + "|" + pTo
        if (tKey != key) { tKey = key; tPosts = null; tErr = null; tLoading = false; tOpeningNat = 0.0; tPage = 0 }
        val debitNat = isDebitNature(a.type)
        val sign = if (debitNat) 1.0 else -1.0
        val head = ui.card(ui.col(
            ui.text(a.name, 19f, C.GREEN, true),
            ui.text(if (a.number.trim().isEmpty() || a.number.trim() == a.name.trim()) accountTypeAr(a.type) else "${a.number}  ·  ${accountTypeAr(a.type)}", 12f, C.MUTED),
            ui.text("الفترة: ${dmy(pFrom)} — ${dmy(pTo)}", 12f, C.MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 6, 0, 0)) }
        )).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 10)) }
        val e = tErr
        if (e != null) return errPage("دفتر الأستاذ: ${a.name}", e)
        val posts = tPosts
        if (posts == null) {
            if (!tLoading) {
                tLoading = true
                val depth = stack.size
                thread {
                    val res = try {
                        val ps = repo!!.accountPostings(a.id, a.name, pFrom, pTo)
                        // QuickBooks reports the balance as it stands today; what happened on or after the from-date is
                        // subtracted to get the balance the period opens with.
                        // رصيد أول المدة: everything dated before the from-date, stated at the closing date of the
                        // period before it. The running balance starts from it, so nothing is computed from zero.
                        Result.success(ps to (repo!!.accountNetBefore(a.id, a.name, pFrom) * sign))
                    } catch (t: Throwable) { Result.failure<Pair<List<Posting>, Double>>(t) }
                    runOnUiThread {
                        tLoading = false
                        res.onSuccess { tPosts = it.first; tOpeningNat = it.second }.onFailure { tErr = it }
                        if (stack.size == depth) show()
                    }
                }
            }
            return page(a.name, pad(ui.col(head, rangeBar(), ui.card(ui.col(
                ui.text("جارٍ تحميل دفتر الأستاذ…", 15f, C.MUTED, true, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 20, 0, 20)) },
                ui.text("الحساب ده فيه حركات كتير، والشاشة بتتحسب في الخلفية عشان التطبيق ما يعلّقش.", 11.5f, C.MUTED, false, true)
            ), 12))))
        }
        val td = posts.sumOf { it.debit }
        val tc = posts.sumOf { it.credit }
        val net = td - tc
        val openingNat = tOpeningNat
        val closingNat = openingNat + net * sign
        // one balance on this screen, and it is QuickBooks': the GL closing when the file carries it
        val periodTo = (meta["period_to"] ?: "").take(10)
        val glClose = if (periodTo == "" || pTo >= periodTo) repo!!.glBalance(a.id)?.second else null
        val shownClosing = glClose ?: closingNat
        val gap = shownClosing - closingNat
        val pages = maxOf(1, (posts.size + tPageSize - 1) / tPageSize)
        if (tPage >= pages) tPage = pages - 1
        val from = tPage * tPageSize
        val to = minOf(from + tPageSize, posts.size)

        // التاريخ, طبيعة القيد, مدين, دائن, الرصيد, الوصف أو الميمو — in that order, nothing else
        val wDate = 42; val wNat = 56; val wDr = 52; val wCr = 52; val wBal = 58
        fun hc(s: String, w: Int) = ui.text(s, 9.5f, Color.WHITE, true).apply {
            textAlignment = if (w == 0) View.TEXT_ALIGNMENT_VIEW_START else View.TEXT_ALIGNMENT_CENTER
            if (w > 0) textDirection = View.TEXT_DIRECTION_LTR
            layoutParams = LinearLayout.LayoutParams(if (w > 0) ui.dp(w) else 0, -2, if (w > 0) 0f else 1f)
            setPadding(ui.dp(2), ui.dp(7), ui.dp(2), ui.dp(7))
        }
        val tbl = ui.col()
        tbl.addView(ui.row(hc("التاريخ", wDate), hc("طبيعة القيد", wNat), hc("مدين", wDr), hc("دائن", wCr), hc("الرصيد", wBal), hc("الوصف أو الميمو", 0)).apply { setBackgroundColor(C.GREEN) })
        tbl.addView(ui.row(
            cell("", wDate, 10f), cell("", wNat, 10f), cell("", wDr, 10f), cell("", wCr, 10f),
            cell("${money(Math.abs(openingNat))} ${sideName(openingNat, debitNat)}", wBal, 9.5f, C.MUTED, true),
            cell("رصيد أول المدة في ${dmy(prevDay(pFrom))}", 0, 10f, C.MUTED, false, true)
        ).apply { setBackgroundColor(C.GREEN_L); setPadding(ui.dp(2), ui.dp(7), ui.dp(2), ui.dp(7)) })
        var runNat = openingNat
        for (i in 0 until to) {
            val p = posts[i]
            runNat += (p.debit - p.credit) * sign
            if (i < from) continue
            tbl.addView(ui.row(
                cell(shortDate(p.date), wDate, 9.5f),
                cell(natureAr(p.type), wNat, 9.5f),
                cell(if (p.debit != 0.0) money(p.debit) else "", wDr, 10f),
                cell(if (p.credit != 0.0) money(p.credit) else "", wCr, 10f),
                cell(money(Math.abs(runNat)), wBal, 9.5f, C.TEXT, true),
                cell(memoText(p), 0, 10f, C.TEXT, false, true)
            ).apply { setPadding(ui.dp(2), ui.dp(6), ui.dp(2), ui.dp(6)) })
            tbl.addView(ui.divider())
        }
        if (posts.isEmpty()) tbl.addView(ui.text("لا توجد حركات على هذا الحساب في الفترة المختارة", 12f, C.MUTED).apply { setPadding(ui.dp(8), ui.dp(10), ui.dp(8), ui.dp(10)) })
        tbl.addView(ui.row(
            cell("", wDate, 10f), cell("الإجمالي", wNat, 10f, C.TEXT, true), cell(money(td), wDr, 10f, C.TEXT, true),
            cell(money(tc), wCr, 10f, C.TEXT, true), cell(money(Math.abs(shownClosing)), wBal, 9.5f, C.GREEN, true), cell("", 0, 10f)
        ).apply { setPadding(ui.dp(2), ui.dp(8), ui.dp(2), ui.dp(8)); setBackgroundColor(C.GREEN_L) })

        val l = ui.col(head, rangeBar(), ui.text("دفتر الأستاذ — من الأقدم إلى الأحدث", 14f, C.TEXT, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 6)) })
        l.addView(ui.text(if (posts.size > tPageSize) "${from + 1}–$to من ${posts.size} سطر" else "${posts.size} سطر", 11.5f, C.MUTED))
        val minW = resources.displayMetrics.widthPixels - ui.dp(28)
        l.addView(HorizontalScrollView(this).apply { isFillViewport = true; addView(tbl, FrameLayout.LayoutParams(maxOf(minW, ui.dp(wDate + wNat + wDr + wCr + wBal + 130)), -2)) }, ui.lp())
        if (pages > 1) {
            val prev = ui.button("السابق", false) { if (tPage > 0) { tPage--; show() } }.apply { isEnabled = tPage > 0; alpha = if (tPage > 0) 1f else 0.4f; layoutParams = ui.lp(0, ui.dp(44), 1f, intArrayOf(0, 10, 4, 0)) }
            val next = ui.button("التالي", false) { if (tPage < pages - 1) { tPage++; show() } }.apply { isEnabled = tPage < pages - 1; alpha = if (tPage < pages - 1) 1f else 0.4f; layoutParams = ui.lp(0, ui.dp(44), 1f, intArrayOf(4, 10, 0, 0)) }
            l.addView(ui.row(prev, ui.text("صفحة ${tPage + 1} من $pages", 11.5f, C.MUTED, false, true).apply { layoutParams = ui.lp(0, -2, 1.4f) }, next))
        }
        l.addView(ui.card(ui.col(
            ui.text("رصيد آخر المدة حتى ${dmy(pTo)}", 12f, C.MUTED),
            ui.text("${money(Math.abs(shownClosing))} $cur  ·  ${sideName(shownClosing, debitNat)}", 21f, C.GREEN, true),
            ui.text(if (Math.abs(gap) < 0.5)
                "رصيد أول المدة ${money(Math.abs(openingNat))} ${sideName(openingNat, debitNat)} في ${dmy(prevDay(pFrom))} + مدين ${money(td)} − دائن ${money(tc)} = رصيد آخر المدة."
            else
                "رصيد أول المدة ${money(Math.abs(openingNat))} ${sideName(openingNat, debitNat)} + مدين ${money(td)} − دائن ${money(tc)} = ${money(Math.abs(closingNat))} من حركات الملف، ورصيد كويك بوكس ${money(Math.abs(shownClosing))} ${sideName(shownClosing, debitNat)}. الفرق ${money(Math.abs(gap))} حركات مش في الملف.",
                10.5f, C.MUTED)
        )).apply { layoutParams = ui.lp(m = intArrayOf(0, 10, 0, 0)) })
        return page(a.name, pad(l))
    }

    /** Opens the newest transaction's detail (used by the screenshot test). */
    internal fun pushTxnDetailFirst() {
        val t = repo?.txns("", null)?.firstOrNull() ?: return
        push { txnDetail(t) }
    }

    /** Opens one account's ledger by name (used by the screenshot test). */
    internal fun openParty(name: String) {
        val p = repo!!.parties("customers", name, false).firstOrNull { it.name.contains(name) } ?: return
        push { partyDetail("customers", p) }
    }
    /** Opens the chart of accounts (used by the screenshot test). */
    internal fun openAccounts() { push { accounts() } }
    internal fun openBs() { push { bsScreen() } }
    internal fun openAbout() { push { about() } }
    /** The update button as the screen builds it, so a test presses the same button he presses. */
    internal fun pressUpdate() {
        fun find(v: View): Button? {
            if (v is Button && v.text?.toString() == "ابحث عن تحديث") return v
            if (v is android.view.ViewGroup) for (i in 0 until v.childCount) find(v.getChildAt(i))?.let { return it }
            return null
        }
        find(root)?.performClick()
    }
    internal fun openAccount(name: String) {
        val a = repo?.accounts("")?.firstOrNull { it.name == name } ?: return
        push { accountLedger(a) }
    }

    // ---------- period selection ----------
    private var pFrom = ""
    private var pTo = ""
    private var pLabel = ""
    private var asOf = ""

    private fun todayIso() = java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.US).format(java.util.Date())
    /** The closing date of the period before this one: the date the opening balance is stated at. */
    private fun prevDay(iso: String): String {
        val f = java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.US)
        val d = try { f.parse(iso) } catch (e: Throwable) { null } ?: return iso
        val c = java.util.Calendar.getInstance(); c.time = d; c.add(java.util.Calendar.DAY_OF_MONTH, -1)
        return f.format(c.time)
    }
    private fun dmy(iso: String) = if (iso.length >= 10) iso.substring(8, 10) + "/" + iso.substring(5, 7) + "/" + iso.substring(0, 4) else iso
    private fun isoOf(y: Int, m: Int, d: Int) = "${y.toString().padStart(4, '0')}-${m.toString().padStart(2, '0')}-${d.toString().padStart(2, '0')}"
    private fun lastDayOf(y: Int, m: Int) = when (m) { 1, 3, 5, 7, 8, 10, 12 -> 31; 4, 6, 9, 11 -> 30; else -> if ((y % 4 == 0 && y % 100 != 0) || y % 400 == 0) 29 else 28 }
    private fun prevMonth(iso: String): Pair<String, String> {
        val y = iso.substring(0, 4).toInt(); val m = iso.substring(5, 7).toInt()
        val py = if (m == 1) y - 1 else y; val pm = if (m == 1) 12 else m - 1
        return isoOf(py, pm, 1) to isoOf(py, pm, lastDayOf(py, pm))
    }
    private fun quarterStart(iso: String): String { val y = iso.substring(0, 4).toInt(); val m = iso.substring(5, 7).toInt(); return isoOf(y, (m - 1) / 3 * 3 + 1, 1) }
    private fun quarterEnd(iso: String): String { val y = iso.substring(0, 4).toInt(); val m = iso.substring(5, 7).toInt(); val e = (m - 1) / 3 * 3 + 3; return isoOf(y, e, lastDayOf(y, e)) }
    /** The name a picked period goes by on the screen, so a printed sheet says which month, quarter or year it is. */
    private fun periodLabel(kind: String, from: String): String = when (kind) {
        "M" -> "شهر ${from.substring(5, 7).toInt()}/${from.substring(0, 4)}"
        "Q" -> "الربع ${(from.substring(5, 7).toInt() - 1) / 3 + 1} من ${from.substring(0, 4)}"
        else -> "عام ${from.substring(0, 4)}"
    }
    private fun monthStartOf(iso: String) = iso.substring(0, 7) + "-01"
    private fun monthEndOf(iso: String): String { val y = iso.substring(0, 4).toInt(); val m = iso.substring(5, 7).toInt(); return isoOf(y, m, lastDayOf(y, m)) }
    /** A preset chip asks for the whole period the export stores a copy for: the whole month, the whole quarter, the
     *  whole year. Ending it at today would ask for a range no copy carries, and the screen would say there is no data
     *  while the copy sits in the file. */
    private fun presetRange(label: String): Pair<String, String> {
        val tm = todayIso(); val pm = prevMonth(tm)
        return when (label) {
            "هذا الشهر" -> monthStartOf(tm) to monthEndOf(tm)
            "الشهر الماضي" -> pm
            "هذا الربع" -> quarterStart(tm) to quarterEnd(tm)
            "هذا العام" -> tm.substring(0, 4) + "-01-01" to tm.substring(0, 4) + "-12-31"
            else -> pFrom to pTo
        }
    }
    /** What every preset chip does, on every statement: the same call the chips make. */
    internal fun applyPreset(label: String) { val (a, b) = presetRange(label); pLabel = label; pFrom = a; pTo = b; show() }
    private fun ensurePeriod() {
        if (pTo == "") { val t = todayIso(); pFrom = t.substring(0, 4) + "-01-01"; pTo = t; pLabel = "هذا العام" }
        if (asOf == "") asOf = todayIso()
    }
    internal fun setPeriod(label: String, from: String, to: String) { pLabel = label; pFrom = from; pTo = to; show() }

    private fun dateField(v: String): EditText = EditText(this).apply {
        setText(v); textSize = 14f; setSingleLine()
        inputType = InputType.TYPE_CLASS_DATETIME or InputType.TYPE_DATETIME_VARIATION_DATE
        layoutDirection = View.LAYOUT_DIRECTION_LTR; textDirection = View.TEXT_DIRECTION_LTR
        background = ui.bg(Color.WHITE, 10, 0xFFD5DCDA.toInt()); setPadding(ui.dp(10), ui.dp(8), ui.dp(10), ui.dp(8))
        setTextColor(C.TEXT)
    }
    private fun normDate(s: String): String? {
        val t = s.trim()
        val a = Regex("^(\\d{4})-(\\d{1,2})-(\\d{1,2})$").find(t)
        if (a != null) return isoOf(a.groupValues[1].toInt(), a.groupValues[2].toInt(), a.groupValues[3].toInt())
        val b = Regex("^(\\d{1,2})[/.](\\d{1,2})[/.](\\d{4})$").find(t)
        if (b != null) return isoOf(b.groupValues[3].toInt(), b.groupValues[2].toInt(), b.groupValues[1].toInt())
        return null
    }
    private fun noteCard(title: String, body: String, color: Int = C.ORANGE) = ui.card(ui.col(
        ui.text(title, 13f, color, true),
        ui.text(body, 11.5f, C.MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 4, 0, 0)) }
    ), 12).apply { layoutParams = ui.lp(m = intArrayOf(0, 6, 0, 0)) }

    private val monthNames = arrayOf("يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر")

    /** The years he can reach: everything the file covers, and the current year, so no year he owns is out of reach. */
    private fun years(): List<Int> {
        val pf = (meta["period_from"] ?: "").take(4).toIntOrNull()
        val pt = (meta["period_to"] ?: "").take(4).toIntOrNull()
        val now = todayIso().substring(0, 4).toInt()
        val lo = listOfNotNull(pf, pt, now - 5).min()
        val hi = listOfNotNull(pf, pt, now).max()
        return (lo..hi).toList()
    }

    /** Tapping the calendar button opens a real day picker; the field itself still takes typing. */
    private fun showDayPicker(initial: String, onPick: (String) -> Unit) {
        val c = java.util.Calendar.getInstance()
        val p = initial.split("-")
        if (p.size == 3) p[0].toIntOrNull()?.let { y -> p[1].toIntOrNull()?.let { m -> p[2].toIntOrNull()?.let { d -> c.set(y, m - 1, d) } } }
        android.app.DatePickerDialog(this, { _, y, m, d -> onPick(isoOf(y, m + 1, d)) },
            c.get(java.util.Calendar.YEAR), c.get(java.util.Calendar.MONTH), c.get(java.util.Calendar.DAY_OF_MONTH)).show()
    }

    /** Any month of any year, in two taps: the year and the month, then the whole month is the period. */
    private fun showMonthPicker(title: String, onPick: (String, String) -> Unit) {
        val ys = years()
        val cur = todayIso()
        val yS = Spinner(this).apply {
            adapter = ArrayAdapter(this@MainActivity, android.R.layout.simple_spinner_dropdown_item, ys.map { it.toString() })
            setSelection(ys.indexOf(cur.substring(0, 4).toInt()).coerceAtLeast(0))
        }
        val mS = Spinner(this).apply {
            adapter = ArrayAdapter(this@MainActivity, android.R.layout.simple_spinner_dropdown_item, monthNames.toList())
            setSelection(cur.substring(5, 7).toInt() - 1)
        }
        fun labelled(t: String, v: View) = ui.col(ui.text(t, 12f, C.MUTED), v.apply { layoutParams = ui.lp(m = intArrayOf(0, 4, 0, 10)) })
        val box = ui.col(labelled("السنة", yS), labelled("الشهر", mS)).apply { setPadding(ui.dp(20), ui.dp(8), ui.dp(20), 0) }
        AlertDialog.Builder(this).setTitle(title).setView(box)
            .setPositiveButton("تم") { _, _ ->
                val y = ys[yS.selectedItemPosition]; val m = mS.selectedItemPosition + 1
                onPick(isoOf(y, m, 1), isoOf(y, m, lastDayOf(y, m)))
            }
            .setNegativeButton("إلغاء", null).show()
    }

    /** Any year, and the period becomes the whole of it. */
    private fun showYearPicker(title: String, onPick: (String, String) -> Unit) {
        val ys = years()
        val yS = Spinner(this).apply {
            adapter = ArrayAdapter(this@MainActivity, android.R.layout.simple_spinner_dropdown_item, ys.map { it.toString() })
            setSelection(ys.indexOf(todayIso().substring(0, 4).toInt()).coerceAtLeast(0))
        }
        val box = ui.col(ui.text("السنة", 12f, C.MUTED), yS.apply { layoutParams = ui.lp(m = intArrayOf(0, 4, 0, 10)) }).apply { setPadding(ui.dp(20), ui.dp(8), ui.dp(20), 0) }
        AlertDialog.Builder(this).setTitle(title).setView(box)
            .setPositiveButton("تم") { _, _ -> val y = ys[yS.selectedItemPosition]; onPick(isoOf(y, 1, 1), isoOf(y, 12, 31)) }
            .setNegativeButton("إلغاء", null).show()
    }

    /** Any quarter of any year, in two taps: the whole quarter becomes the period. */
    private fun showQuarterPicker(title: String, onPick: (String, String) -> Unit) {
        val ys = years()
        val cur = todayIso()
        val qNames = arrayOf("الربع الأول", "الربع الثاني", "الربع الثالث", "الربع الرابع")
        val yS = Spinner(this).apply {
            adapter = ArrayAdapter(this@MainActivity, android.R.layout.simple_spinner_dropdown_item, ys.map { it.toString() })
            setSelection(ys.indexOf(cur.substring(0, 4).toInt()).coerceAtLeast(0))
        }
        val qS = Spinner(this).apply {
            adapter = ArrayAdapter(this@MainActivity, android.R.layout.simple_spinner_dropdown_item, qNames.toList())
            setSelection((cur.substring(5, 7).toInt() - 1) / 3)
        }
        fun labelled(t: String, v: View) = ui.col(ui.text(t, 12f, C.MUTED), v.apply { layoutParams = ui.lp(m = intArrayOf(0, 4, 0, 10)) })
        val box = ui.col(labelled("السنة", yS), labelled("الربع", qS)).apply { setPadding(ui.dp(20), ui.dp(8), ui.dp(20), 0) }
        AlertDialog.Builder(this).setTitle(title).setView(box)
            .setPositiveButton("تم") { _, _ ->
                val y = ys[yS.selectedItemPosition]; val q = qS.selectedItemPosition + 1
                onPick(isoOf(y, (q - 1) * 3 + 1, 1), isoOf(y, q * 3, lastDayOf(y, q * 3)))
            }
            .setNegativeButton("إلغاء", null).show()
    }

    /** One date row. Tapping the date itself opens the calendar and picking a day applies it at once; a long press
     *  puts the cursor in the field for anyone who would rather type. The calendar is the first thing a tap gives. */
    private fun dateRow(label: String, field: EditText, onPick: (String) -> Unit): View {
        field.layoutParams = ui.lp(0, ui.dp(44), 1f)
        field.isFocusable = false
        field.isCursorVisible = false
        field.isClickable = true
        field.setOnClickListener { showDayPicker(normDate(field.text.toString()) ?: todayIso(), onPick) }
        field.setOnLongClickListener {
            field.isFocusableInTouchMode = true; field.isFocusable = true; field.isCursorVisible = true
            field.requestFocus(); field.setSelection(field.text.length); true
        }
        return ui.row(ui.text(label, 12f, C.MUTED).apply { layoutParams = ui.lp(ui.dp(52), -2) }, field)
    }

    /** The two date fields are the control he types in; the presets only fill them. The chosen range stays on the
     *  screen and goes into the report header, so a screenshot or a print says which period it covers. */
    private fun rangeBar(): View {
        ensurePeriod()
        val f = dateField(pFrom); val t = dateField(pTo)
        fun applyRange(a: String, b: String) { pLabel = "فترة مخصصة"; pFrom = a; pTo = b; show() }
        // The calendar is the way in, so there is no apply button: the typed path applies on the keyboard's done key
        // and when the field loses focus. One control fewer for the same result.
        fun applyTyped(loud: Boolean) {
            val a = normDate(f.text.toString()); val b = normDate(t.text.toString())
            when {
                a == null || b == null -> if (loud) Toast.makeText(this, "اكتب التاريخ بصيغة 2026-11-01 أو 01/11/2026، أو اضغط على التاريخ يفتح التقويم", Toast.LENGTH_LONG).show()
                a > b -> if (loud) Toast.makeText(this, "تاريخ البداية بعد تاريخ النهاية", Toast.LENGTH_LONG).show()
                a != pFrom || b != pTo -> applyRange(a, b)
            }
        }
        for (e in listOf(f, t)) {
            e.imeOptions = android.view.inputmethod.EditorInfo.IME_ACTION_DONE
            e.setOnEditorActionListener { _, actionId, _ ->
                if (actionId == android.view.inputmethod.EditorInfo.IME_ACTION_DONE) { applyTyped(true); true } else false
            }
            e.setOnFocusChangeListener { _, has -> if (!has) applyTyped(false) }
        }
        fun preset(label: String) = ui.chip(label, pLabel == label) { applyPreset(label) }.apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 6, 0)) }
        val presets = HorizontalScrollView(this).apply {
            isHorizontalScrollBarEnabled = false
            addView(ui.row(preset("هذا الشهر"), preset("الشهر الماضي"), preset("هذا الربع"), preset("هذا العام")))
        }
        fun pick(kind: String): (String, String) -> Unit = { a, b -> pLabel = periodLabel(kind, a); pFrom = a; pTo = b; show() }
        val monthBtn = ui.button("اختار شهر", false) { showMonthPicker("اختار شهر", pick("M")) }.apply { layoutParams = ui.lp(0, ui.dp(42), 1f, intArrayOf(4, 8, 4, 0)) }
        val qBtn = ui.button("اختار ربع", false) { showQuarterPicker("اختار ربع", pick("Q")) }.apply { layoutParams = ui.lp(0, ui.dp(42), 1f, intArrayOf(4, 8, 4, 0)) }
        val yearBtn = ui.button("اختار سنة", false) { showYearPicker("اختار سنة", pick("Y")) }.apply { layoutParams = ui.lp(0, ui.dp(42), 1f, intArrayOf(4, 8, 4, 0)) }
        return ui.card(ui.col(
            ui.text("الفترة: ${dmy(pFrom)} — ${dmy(pTo)}", 14f, C.TEXT, true),
            ui.text(pLabel, 11.5f, C.MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 2, 0, 8)) },
            dateRow("من تاريخ", f) { d -> f.setText(d); applyRange(d, if (d > pTo) d else pTo) },
            dateRow("إلى تاريخ", t) { d -> t.setText(d); applyRange(if (d < pFrom) d else pFrom, d) }.apply { layoutParams = ui.lp(m = intArrayOf(0, 6, 0, 0)) },
            ui.row(monthBtn, qBtn, yearBtn),
            presets.apply { layoutParams = ui.lp(m = intArrayOf(0, 8, 0, 0)) }
        ), 12).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 10)) }
    }

    /** The balance sheet answers at one date, so its picker fills that date instead of a range: a month, a quarter or a
     *  year, and the screen states the date it stands at. The figures behind it are the cumulative trial balance that
     *  ends on that date, the only copy that carries everything earned up to it. */
    private fun bsBar(): View {
        ensurePeriod()
        fun pick(kind: String): (String, String) -> Unit = { a, b -> pLabel = periodLabel(kind, a); pFrom = a; pTo = b; show() }
        val monthBtn = ui.button("اختار شهر", false) { showMonthPicker("اختار شهر — الميزانية في آخر يوم فيه", pick("M")) }.apply { layoutParams = ui.lp(0, ui.dp(42), 1f, intArrayOf(4, 8, 4, 0)) }
        val qBtn = ui.button("اختار ربع", false) { showQuarterPicker("اختار ربع — الميزانية في آخر يوم فيه", pick("Q")) }.apply { layoutParams = ui.lp(0, ui.dp(42), 1f, intArrayOf(4, 8, 4, 0)) }
        val yearBtn = ui.button("اختار سنة", false) { showYearPicker("اختار سنة — الميزانية في آخر يوم فيها", pick("Y")) }.apply { layoutParams = ui.lp(0, ui.dp(42), 1f, intArrayOf(4, 8, 4, 0)) }
        fun preset(label: String) = ui.chip(label, pLabel == label) { applyPreset(label) }.apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 6, 0)) }
        val presets = HorizontalScrollView(this).apply {
            isHorizontalScrollBarEnabled = false
            addView(ui.row(preset("هذا الشهر"), preset("الشهر الماضي"), preset("هذا الربع"), preset("هذا العام")))
        }
        return ui.card(ui.col(
            ui.text("الميزانية حتى ${dmy(pTo)}", 14f, C.TEXT, true),
            ui.text(pLabel, 11.5f, C.MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 2, 0, 8)) },
            ui.row(monthBtn, qBtn, yearBtn),
            presets.apply { layoutParams = ui.lp(m = intArrayOf(0, 8, 0, 0)) }
        ), 12).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 10)) }
    }

    /** As-of reports take one point-in-time date, and say so. */
    private fun asOfBar(): View {
        ensurePeriod()
        val f = dateField(asOf)
        fun setAsOf(v: String) { asOf = v; show() }
        fun applyTyped(loud: Boolean) {
            val a = normDate(f.text.toString())
            when {
                a == null -> if (loud) Toast.makeText(this, "اكتب التاريخ بصيغة 2026-11-30 أو 30/11/2026، أو اضغط على التاريخ يفتح التقويم", Toast.LENGTH_LONG).show()
                a != asOf -> setAsOf(a)
            }
        }
        f.imeOptions = android.view.inputmethod.EditorInfo.IME_ACTION_DONE
        f.setOnEditorActionListener { _, actionId, _ ->
            if (actionId == android.view.inputmethod.EditorInfo.IME_ACTION_DONE) { applyTyped(true); true } else false
        }
        f.setOnFocusChangeListener { _, has -> if (!has) applyTyped(false) }
        val tm = todayIso(); val pm = prevMonth(tm)
        fun preset(label: String, v: String) = ui.chip(label, asOf == v) { asOf = v; show() }.apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 6, 0)) }
        val monthBtn = ui.button("اختار شهر", false) { showMonthPicker("اختار شهر — الرصيد حتى آخر يوم فيه", { _, to -> setAsOf(to) }) }.apply { layoutParams = ui.lp(0, ui.dp(42), 1f, intArrayOf(4, 8, 4, 0)) }
        val yearBtn = ui.button("اختار سنة", false) { showYearPicker("اختار سنة — الرصيد حتى آخر يوم فيها", { _, to -> setAsOf(to) }) }.apply { layoutParams = ui.lp(0, ui.dp(42), 1f, intArrayOf(4, 8, 4, 0)) }
        return ui.card(ui.col(
            ui.text("الرصيد حتى تاريخ ${dmy(asOf)}", 14f, C.TEXT, true),
            dateRow("حتى تاريخ", f) { d -> f.setText(d); setAsOf(d) },
            ui.row(monthBtn, yearBtn),
            HorizontalScrollView(this).apply { isHorizontalScrollBarEnabled = false; addView(ui.row(preset("اليوم", tm), preset("آخر الشهر الماضي", pm.second), preset("آخر العام الماضي", (tm.substring(0, 4).toInt() - 1).toString() + "-12-31"))) }.apply { layoutParams = ui.lp(m = intArrayOf(0, 6, 0, 0)) }
        ), 12).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 10)) }
    }

    // ---------- recomputed reports ----------
    /** QuickBooks' own report for the full export period. Those figures are exact by definition, so when he is looking
     *  at exactly that period they lead, and the figures derived from the posting lines sit underneath and say what
     *  they are. The stored report is never re-periodised: QuickBooks computed it for the export period only. */
    /**
     * When QuickBooks' own copy of this report is dated, and when this file pulled it. Two stored reports pulled at
     * different moments can legitimately disagree on a balance, and these two lines are the evidence of that.
     */
    private fun pullLine(key: String): String {
        val asof = (meta["report_" + key + "_asof"] ?: "").trim()
        val pulled = (meta["report_" + key + "_pulled_at"] ?: "").trim()
        val parts = ArrayList<String>()
        if (asof != "") parts.add("الكشف بتاريخ " + qbDate(asof))
        if (pulled != "") parts.add("مسحوب من كويك بوكس " + stampDate(pulled))
        return if (parts.isEmpty()) "" else parts.joinToString(" · ")
    }

    /** QuickBooks may answer the as-of date as 2026-12-10 or as 12/10/2026; show either as dd/MM/yyyy. */
    private fun qbDate(v: String): String {
        if (v.length >= 10 && v[4] == '-' && v[7] == '-') return dmy(v)
        val m = Regex("^(\\d{1,2})/(\\d{1,2})/(\\d{4})$").find(v.trim())
        if (m != null) {
            val a = m.groupValues[1].padStart(2, '0'); val b = m.groupValues[2].padStart(2, '0')
            return if (a.toInt() > 12) a + "/" + b + "/" + m.groupValues[3] else b + "/" + a + "/" + m.groupValues[3]
        }
        return v
    }

    /** 2026-12-10T01:12:33 -> 10/12/2026 الساعة 1:12 ص */
    private fun stampDate(s: String): String {
        val d = s.take(10); val hm = if (s.length >= 16) s.substring(11, 16) else ""
        if (hm == "") return qbDate(d)
        val h = hm.substring(0, 2).toIntOrNull() ?: return qbDate(d)
        val mi = hm.substring(3, 5)
        val h12 = if (h % 12 == 0) 12 else h % 12
        return qbDate(d) + " الساعة " + h12 + ":" + mi + (if (h < 12) " ص" else " م")
    }

    private fun storedAuthority(key: String, title: String, byAsOf: Boolean = false): View? {
        val pf = (meta["period_from"] ?: "").take(10); val pt = (meta["period_to"] ?: "").take(10)
        // the stored report is QuickBooks' own for the export range; it applies when the range he picked covers it,
        // because nothing in the file can fall outside it
        if (pf == "" || pt == "" || (if (byAsOf) asOf < pt else (pFrom > pf || pTo < pt))) return null
        val st = repo!!.reports().firstOrNull { it.key == key && it.status == "ok" } ?: return null
        val rows = try { repo!!.reportRows(key) } catch (e: Throwable) { emptyList() }
        if (rows.isEmpty()) return null
        val tbl = ui.col()
        rows.forEach { r ->
            val name = r.getOrNull(0) ?: ""
            val vals = r.drop(1).filter { it.isNotBlank() }
            val bold = name == "TOTAL" || name.startsWith("Total") || name == "Net Income" || name == "ASSETS" ||
                name == "LIABILITIES & EQUITY" || name.startsWith("TOTAL ")
            if (vals.isEmpty()) {
                tbl.addView(ui.text(name, 10.5f, C.GREEN, true).apply { setPadding(ui.dp(2), ui.dp(5), ui.dp(2), ui.dp(1)) })
            } else {
                tbl.addView(ui.row(
                    ui.text(name, 10f, if (bold) C.GREEN else C.TEXT, bold).apply { layoutParams = ui.lp(0, -2, 1f) },
                    ui.text(vals.joinToString("  ·  "), 10f, if (bold) C.GREEN else C.TEXT, bold).apply { textDirection = View.TEXT_DIRECTION_LTR; maxLines = 1 }
                ).apply { setPadding(ui.dp(2), ui.dp(3), ui.dp(2), ui.dp(3)) })
            }
        }
        return ui.card(ui.col(
            ui.row(ui.text(title, 13.5f, C.GREEN, true).apply { layoutParams = ui.lp(0, -2, 1f) }, ui.text("من كويك بوكس", 11f, C.MUTED)),
            ui.text(st.title, 11f, C.TEXT, true),
            tbl
        ), 10).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 8)) }
        if (key == "bs") {
            // the tie, on the QuickBooks figures themselves, to the piastre
            fun amount(name: String, src: List<List<String>>) = src.firstOrNull { it.getOrNull(0) == name }?.getOrNull(1)?.replace(",", "")?.toDoubleOrNull()
            val ta = amount("TOTAL ASSETS", rows); val tl = amount("TOTAL LIABILITIES & EQUITY", rows)
            if (ta != null && tl != null) {
                val d = ta - tl
                val tie = ui.col(
                    ui.row(
                        ui.text("الأصول − الخصوم وحقوق الملكية", 11f, C.TEXT, true).apply { layoutParams = ui.lp(0, -2, 1f) },
                        ui.text(money(d), 13f, if (Math.abs(d) <= 0.5) C.GREEN else C.RED, true).apply { textDirection = View.TEXT_DIRECTION_LTR }
                    ),
                    ui.text(if (Math.abs(d) <= 0.5) "الميزانية متوازنة بالقرش على أرقام كويك بوكس." else "الميزانية مش متوازنة على أرقام كويك بوكس نفسها، والفرق ${money(d)}.", 10.5f, if (Math.abs(d) <= 0.5) C.GREEN else C.RED)
                )
                if (Math.abs(d) > 0.5) {
                    val tbRows = try { repo!!.reportRows("tb") } catch (e: Throwable) { emptyList() }
                    val invBs = amount("المخزون", rows); val invTb = amount("المخزون", tbRows)
                    if (invBs != null && invTb != null && Math.abs(invBs - invTb) > 0.5)
                        tie.addView(ui.text("الفرق كله في المخزون: تقرير الميزانية يقول ${money(invBs)} وتقرير ميزان المراجعة يقول ${money(invTb)}، بفرق ${money(invBs - invTb)}.", 10.5f, C.MUTED))
                }
                (tbl.parent as? android.view.ViewGroup)?.let { }
                (tbl as android.view.ViewGroup).addView(ui.divider())
                (tbl as android.view.ViewGroup).addView(tie)
            }
        }
    }

    private fun pnlScreen(): View {
        ensurePeriod()
        // The statement is built from ميزان المراجعة and from nothing else. QuickBooks answers the trial balance as a
        // snapshot at one date, so a period's figures are the snapshot at its end minus the snapshot the day before it
        // starts: two figures QuickBooks wrote, one taken from the other, and nothing rebuilt out of postings. A period
        // whose end or whose day before has no snapshot in the file has no figures, and the screen says so.
        // A copy printed for exactly this period is used as it stands. When the file carries none (QuickBooks answers
        // its trial balance as a snapshot, so the exporter withdraws period copies that cannot add up), the period is
        // the difference between the two snapshots that bracket it.
        val periodCopy = tbLines(tbKeyFor(pFrom, pTo))
        val tbNow: List<TbLine>? = if (periodCopy != null) periodCopy else {
            val e = tbLines(bsKeyFor(pTo)); val b = if (e == null) null else baselineLines(pFrom)
            if (e == null || b == null) null else periodLines(e, b)
        }
        if (tbNow == null) return page("قائمة الدخل",
            pad(ui.col(rangeBar(), ui.card(ui.text("لا توجد بيانات", 15f, C.MUTED), 12))))
        val inc = tbNow.filter { it.type == "Income" || it.type == "OtherIncome" }.map { it.label to -it.amount }.filter { Math.abs(it.second) > 0.004 }.sortedByDescending { it.second }
        val cogs = tbNow.filter { it.type == "CostOfGoodsSold" }.map { it.label to it.amount }.filter { Math.abs(it.second) > 0.004 }
        val exp = tbNow.filter { it.type == "Expense" || it.type == "OtherExpense" }.map { it.label to it.amount }.filter { Math.abs(it.second) > 0.004 }.sortedByDescending { it.second }
        val ti = inc.sumOf { it.second }; val tc = cogs.sumOf { it.second }; val te = exp.sumOf { it.second }; val net = ti - tc - te
        fun line(name: String, v: Double, bold: Boolean = false, color: Int = C.TEXT) = ui.row(
            ui.text(name, if (bold) 14f else 13f, color, bold).apply { layoutParams = ui.lp(0, -2, 1f) },
            ui.text(money(v), if (bold) 14f else 13f, color, bold).apply { textDirection = View.TEXT_DIRECTION_LTR }
        ).apply { setPadding(ui.dp(10), ui.dp(8), ui.dp(10), ui.dp(8)) }
        fun head(t: String) = ui.text(t, 12f, C.MUTED, true).apply { setPadding(ui.dp(10), ui.dp(10), ui.dp(10), ui.dp(2)) }
        val tbl = ui.col()
        tbl.addView(ui.text("الفترة: ${dmy(pFrom)} — ${dmy(pTo)}", 12f, C.MUTED).apply { setPadding(ui.dp(10), ui.dp(10), ui.dp(10), 0) })
        tbl.addView(head("الإيرادات")); inc.forEach { tbl.addView(line(it.first, it.second)) }; tbl.addView(line("إجمالي الإيرادات", ti, true))
        if (cogs.isNotEmpty()) {
            tbl.addView(head("تكلفة المبيعات")); cogs.forEach { tbl.addView(line(it.first, it.second)) }; tbl.addView(line("إجمالي تكلفة المبيعات", tc, true))
        }
        tbl.addView(ui.divider()); tbl.addView(line("مجمل الربح", ti - tc, true, C.GREEN))
        tbl.addView(head("المصروفات")); exp.forEach { tbl.addView(line(it.first, it.second)) }; tbl.addView(line("إجمالي المصروفات", te, true))
        tbl.addView(ui.divider()); tbl.addView(line("صافي الربح", net, true, if (net < 0) C.RED else C.GREEN))
        if (inc.isEmpty() && cogs.isEmpty() && exp.isEmpty()) tbl.addView(ui.text("لا توجد حركات في هذه الفترة", 13f, C.MUTED).apply { setPadding(ui.dp(10), ui.dp(12), ui.dp(10), ui.dp(12)) })
        val l = ui.col(rangeBar(), ui.card(tbl, 0))
        return page("قائمة الدخل", pad(l))
    }

    // ميزان المراجعة as QuickBooks printed it. The screen used to build the columns itself out of the ledger moves,
    // which is a figure of ours next to figures of QuickBooks'; the report in the file is the one he can check
    // against QuickBooks, so this prints it and nothing else.
    private fun tbScreen(): View {
        val r = repo!!
        // A copy printed for exactly this period is shown as it stands; when the file carries none, the snapshot that
        // ends on the period's last day is the one that answers it, dated in the title.
        val periodKey = tbKeyFor(pFrom, pTo)
        val key = periodKey ?: bsKeyFor(pTo)
        if (key == null) return page("ميزان المراجعة", pad(ui.col(rangeBar(), ui.card(ui.text("لا توجد بيانات", 15f, C.MUTED), 12))))
        val stored = try { r.reports().firstOrNull { it.key == key } } catch (e: Throwable) { null }
        if (stored == null || stored.status != "ok") return page("ميزان المراجعة", pad(ui.col(rangeBar(), ui.card(ui.text("لا توجد بيانات", 15f, C.MUTED), 12))))
        val rows = try { r.reportRows(key) } catch (e: Throwable) { return errPage("ميزان المراجعة", e) }
        if (rKey != stored.key) { rKey = stored.key; rPage = 0 }
        rRows = rows
        val title = if (periodKey != null) "ميزان المراجعة" else "ميزان المراجعة حتى " + dmy(pTo)
        return reportBody(stored.copy(title = title), rows, rangeBar())
    }

    // الميزانية العمومية as QuickBooks printed it. The computed sheet this screen used to build always tied, because
    // it folded a cumulative profit into equity, and that is exactly why it must not be the visible screen: it hid a
    // real difference in his books. One short note names that difference when QuickBooks' own two sides do not match.
    private fun bsScreen(): View {
        ensurePeriod()
        val all = try { repo!!.reports() } catch (e: Throwable) { emptyList() }
        // an export from 1.39.10 on carries a cumulative copy per period end; a file from before it carries only its own
        // trial balance, which runs from the fiscal year start and is a balance sheet at the file's period end
        val hasCum = all.any { it.key == "tby" || it.key.startsWith("tby@") }
        val lines = tbLines(bsKeyFor(pTo)) ?: if (!hasCum) tbLines(tbKeyFor(pFrom, pTo)) else null
        if (lines == null) {
            if (!hasCum && all.none { it.key == "tb" || it.key.startsWith("tb@") })
                return storedNotice("الميزانية العمومية", "ميزان المراجعة مش في الملف",
                    "الملف المصدَّر مفيهوش ميزان المراجعة، فالميزانية مش بتتحسب.")
            if (rKey != "bs_none") { rKey = "bs_none"; rPage = 0 }
            return page("الميزانية العمومية", pad(ui.col(bsBar(), ui.card(ui.text("لا توجد بيانات", 15f, C.MUTED), 12))))
        }
        if (rKey != "bs_tb") { rKey = "bs_tb"; rPage = 0 }
        val built = bsRows(lines)
        if (Math.abs(built.second) > 0.005) return page("الميزانية العمومية",
            pad(ui.col(bsBar(), ui.card(ui.text("لا توجد بيانات", 15f, C.MUTED), 12))))
        rRows = built.first
        return reportBody(Report("bs_tb", "الميزانية العمومية", "ok", "", stmtCols(), emptyList()), built.first, bsBar())
    }

    /** The balance sheet, built from ميزان المراجعة: every account placed by its type, carrying the balance QuickBooks
     *  printed for it there, and the two sides ending equal. An account whose type is unknown is not dropped: it goes
     *  under أخرى on the side its balance falls, so the totals still carry it. */
    private fun bsRows(lines: List<TbLine>): Pair<List<List<String>>, Double> {
        fun sum(t: String) = lines.filter { it.type == t }.sumOf { it.amount }
        val inv = lines.filter { it.type == "OtherCurrentAsset" && it.label.substringAfterLast(':').trim() == "المخزون" }.sumOf { it.amount }
        val known = setOf("Bank", "AccountsReceivable", "OtherCurrentAsset", "FixedAsset", "OtherAsset", "AccountsPayable",
            "OtherCurrentLiability", "LongTermLiability", "CreditCard", "Equity", "Income", "OtherIncome", "CostOfGoodsSold", "Expense", "OtherExpense")
        val unknown = lines.filter { it.type !in known }
        val otherAssets = unknown.filter { it.amount > 0 }.sumOf { it.amount }
        val otherLiabs = -unknown.filter { it.amount < 0 }.sumOf { it.amount }
        val cash = sum("Bank"); val ar = sum("AccountsReceivable")
        val oca = sum("OtherCurrentAsset") - inv
        val fixed = sum("FixedAsset") + sum("OtherAsset")
        val current = cash + ar + inv + oca
        val assets = current + fixed + otherAssets
        val ap = -sum("AccountsPayable")
        val ocl = -(sum("OtherCurrentLiability") + sum("LongTermLiability") + sum("CreditCard")) + otherLiabs
        val liab = ap + ocl
        val capital = -sum("Equity")
        val net = pnlNet(lines)
        val equity = capital + net
        val rows = ArrayList<List<String>>()
        fun head(t: String) { rows.add(listOf(t, "")) }
        fun line(t: String, v: Double) { rows.add(listOf(t, r2(v))) }
        head("الأصول")
        line("النقدية والبنك", cash)
        line("العملاء", ar)
        line("المخزون", inv)
        line("أصول متداولة أخرى", oca)
        line("إجمالي الأصول المتداولة", current)
        line("أصول ثابتة", fixed)
        if (Math.abs(otherAssets) > 0.004) line("أخرى", otherAssets)
        line("إجمالي الأصول", assets)
        head("الخصوم وحقوق الملكية")
        head("الخصوم")
        line("الموردين", ap)
        line("خصوم أخرى", ocl)
        line("إجمالي الخصوم", liab)
        head("حقوق الملكية")
        line("رأس المال", capital)
        line("صافي الربح", net)
        line("إجمالي حقوق الملكية", equity)
        line("إجمالي الخصوم وحقوق الملكية", liab + equity)
        return rows to (assets - (liab + equity))
    }

    /** The snapshot the day before a period starts: the previous month end, which the export carries one of. Null when
     *  there is none and the period does not begin the fiscal year, because then the period's figures cannot be stated. */
    private fun baselineLines(from: String): List<TbLine>? =
        if (isFiscalYearStart(from)) emptyList() else tbLines(bsKeyFor(prevDay(from)))

    /** Whether a date is the first day of the company's fiscal year, read from the file's own first month. */
    private fun isFiscalYearStart(iso: String): Boolean {
        if (iso.length < 10 || iso.substring(8, 10) != "01") return false
        val m = iso.substring(5, 7).toIntOrNull() ?: return false
        return m == fiscalFirstMonth()
    }
    private fun fiscalFirstMonth(): Int {
        val v = (meta["fiscal_year_first_month"] ?: "").trim()
        if (v == "") return 1
        v.toIntOrNull()?.let { if (it in 1..12) return it }
        val names = listOf("january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december")
        val i = names.indexOfFirst { v.lowercase().startsWith(it) }
        return if (i >= 0) i + 1 else 1
    }

    /** One period's figures as the difference between two snapshots: every account the end snapshot carries, less what
     *  it already carried the day before the period started, and an account only the earlier one carries taken away. */
    private fun periodLines(end: List<TbLine>, base: List<TbLine>): List<TbLine> {
        val b = base.associate { it.label to it.amount }
        val seen = HashSet<String>()
        val out = ArrayList<TbLine>()
        for (l in end) { seen.add(l.label); out.add(TbLine(l.label, l.type, l.amount - (b[l.label] ?: 0.0))) }
        for (l in base) if (l.label !in seen) out.add(TbLine(l.label, l.type, -l.amount))
        return out
    }

    /** The income statement's figures, from the trial balance: revenue is what the income accounts carry, cost is what
     *  the cost-of-sales accounts carry, expenses are the expense accounts, and the profit is what is left. */
    private fun pnlParts(lines: List<TbLine>): Pair<Double, Double> {
        val inc = -lines.filter { it.type == "Income" || it.type == "OtherIncome" }.sumOf { it.amount }
        val cogs = lines.filter { it.type == "CostOfGoodsSold" }.sumOf { it.amount }
        val exp = lines.filter { it.type == "Expense" || it.type == "OtherExpense" }.sumOf { it.amount }
        return inc - cogs - exp to exp
    }
    private fun pnlNet(lines: List<TbLine>): Double = pnlParts(lines).first

    /** The trial balance as figures: each row's label, the account type behind it, and the signed balance QuickBooks
     *  printed there (debit minus credit). Null when the file carries no trial balance. */
    /** The trial balance copy whose own from and to are the period he picked. Every period the export carries its own
     *  copy; a period with no copy has no figures at all. */
    private fun tbKeyFor(from: String, to: String): String? {
        val r = repo ?: return null
        val all = try { r.reports() } catch (e: Throwable) { return null }
        fun note(k: Report, tag: String) = Regex("(?:^|;)\\s*" + tag + "=([0-9]{4}-[0-9]{2}-[0-9]{2})").find(k.note)?.groupValues?.get(1) ?: ""
        val hit = all.filter { it.key == "tb" || it.key.startsWith("tb@") }
            .firstOrNull { it.status == "ok" && note(it, "from") == from && note(it, "to") == to }?.key
        if (hit != null) return hit
        // a file exported before the per-period copies existed carries only the whole-range trial balance, and its note
        // has no from and to: that one answers for the file's own period and for nothing else
        if (from == (meta["period_from"] ?: "") && to == (meta["period_to"] ?: ""))
            return all.firstOrNull { it.key == "tb" && it.status == "ok" }?.key
        return null
    }

    /** The trial balance copy that runs from the fiscal year start to this date: the one a balance sheet at that date is
     *  built from, because its profit line is everything earned up to the date. */
    private fun bsKeyFor(to: String): String? {
        val r = repo ?: return null
        val all = try { r.reports() } catch (e: Throwable) { return null }
        fun note(k: Report, tag: String) = Regex("(?:^|;)\\s*" + tag + "=([0-9]{4}-[0-9]{2}-[0-9]{2})").find(k.note)?.groupValues?.get(1) ?: ""
        return all.filter { it.key == "tby" || it.key.startsWith("tby@") }
            .firstOrNull { it.status == "ok" && note(it, "to") == to }?.key
    }

    private fun tbLines(key: String?): List<TbLine>? {
        val r = repo ?: return null
        if (key == null) return null
        val rows = try { r.reportRows(key) } catch (e: Throwable) { return null }
        if (rows.isEmpty()) return null
        val types = try { r.accountTypes() } catch (e: Throwable) { emptyMap() }
        val out = ArrayList<TbLine>()
        for (row in rows) {
            val label = row.firstOrNull { it.trim().isNotEmpty() }?.trim() ?: continue
            if (label.equals("TOTAL", true) || label == "الإجمالي") continue
            val d = row.getOrNull(1)?.trim()?.replace(",", "")?.toDoubleOrNull() ?: 0.0
            val c = row.getOrNull(2)?.trim()?.replace(",", "")?.toDoubleOrNull() ?: 0.0
            val t = types[label] ?: types[label.substringAfterLast(':').trim()] ?: ""
            out.add(TbLine(label, t, d - c))
        }
        return out
    }

    private data class TbLine(val label: String, val type: String, val amount: Double)
    private fun stmtCols() = listOf("البند", "المبلغ")
    private fun r2(v: Double) = String.format(java.util.Locale.US, "%.2f", if (Math.abs(v) < 0.005) 0.0 else v)

    /** A report the file should carry and does not: one sentence, and no number in its place. */
    private fun storedNotice(screen: String, head: String, body: String): View {
        screenTitle = screen
        return page(screen, pad(ui.col(ui.card(ui.col(
            ui.text(head, 16f, C.ORANGE, true),
            ui.text(body, 13.5f, C.TEXT).apply { layoutParams = ui.lp(m = intArrayOf(0, 6, 0, 0)) }
        )))))
    }

    /** Why QuickBooks' own balance sheet does not tie, read out of the file: the one account whose printed figure and
     *  ledger balance differ by exactly the gap, and the voucher in that account for that amount. Nothing is recomputed
     *  and nothing is advised; the entry is his to judge. Null when the two sides agree. */
    private fun bsGapNote(rows: List<List<String>>, note: String): View? {
        val r = repo ?: return null
        fun labelOf(row: List<String>) = row.firstOrNull { it.trim().isNotEmpty() }?.trim() ?: ""
        fun amountOf(row: List<String>) = row.mapNotNull { it.trim().replace(",", "").toDoubleOrNull() }.lastOrNull()
        fun totalOf(vararg keys: String): Double? {
            for (row in rows) { val l = labelOf(row).lowercase(); if (keys.any { l.contains(it) }) amountOf(row)?.let { return it } }
            return null
        }
        val assets = totalOf("total assets", "إجمالي الأصول") ?: return null
        val other = totalOf("total liabilities & equity", "total liabilities and equity", "إجمالي الخصوم وحقوق الملكية") ?: return null
        val gap = assets - other
        if (Math.abs(gap) < 0.005) return null
        val asOf = Regex("asof=([0-9]{4}-[0-9]{2}-[0-9]{2})").find(note)?.groupValues?.get(1) ?: ""
        val bal = if (asOf != "") r.glBalancesAsOf(asOf) else null
        var line = ""
        if (bal != null) {
            for (a in r.accounts("")) {
                val g = bal[a.id] ?: continue
                val shown = rows.firstOrNull { labelOf(it).equals(a.name.trim(), ignoreCase = true) }?.let { amountOf(it) } ?: continue
                val ledger = if (isDebitNature(a.type)) g else -g
                if (Math.abs((shown - ledger) - gap) >= 0.005) continue
                val voucher = try {
                    val p = r.glVoucher(a.id, gap)
                    if (p == null || (p.ref.isBlank() && p.party.isBlank())) ""
                    else {
                        val what = when (p.type) {
                            "Invoice" -> "فاتورة"; "Bill" -> "فاتورة مورد"; "Check" -> "شيك"
                            "General Journal", "JournalEntry" -> "قيد يومية"; "Bill Pmt -Check" -> "سداد مورد"
                            else -> p.type
                        }
                        " الفرق جاي من " + listOf(what, p.ref, if (p.date.isNotBlank()) dmy(p.date) else "", p.party)
                            .filter { it.isNotBlank() }.joinToString(" ") + "."
                    }
                } catch (e: Throwable) { "" }
                line = "«${a.name}» في الميزانية ${money(shown)} ورصيده في دفتر الأستاذ ${money(ledger)}، والفرق ${money(Math.abs(gap))}." + voucher
                break
            }
        }
        if (line == "") line = "الطرفين مش متساويين بفرق ${money(Math.abs(gap))}، والفرق بين حساب في الميزانية ورصيده في دفتر الأستاذ."
        return noteCard("الميزانية مش متوازنة في كويك بوكس نفسه", line, C.ORANGE)
    }

    /** The derived balances against QuickBooks' own, on screen: this is what lets him judge the recomputed reports. */
    /** The items screen is QuickBooks' Inventory Valuation Summary: the item, its average cost, its on-hand quantity
     *  and its asset value, all four read from the report. Nothing here multiplies anything. */
    private fun items(): View {
        val r = repo!!
        val rep = try { r.reports().firstOrNull { it.key == "inv_val" } } catch (e: Throwable) { null }
        val rows = if (rep != null && rep.status == "ok") try { r.reportRows("inv_val") } catch (e: Throwable) { emptyList() } else emptyList()
        val cols = rep?.cols ?: emptyList()
        val l = ui.col()
        if (rows.isEmpty()) {
            l.addView(ui.card(ui.col(
                ui.text("الأصناف", 14f, C.TEXT, true),
                ui.text("تقييم المخزون مش في الملف ده. أعد تصدير الملف من نسخة 1.29.0 أو أحدث من برنامج التصدير وافتحه تاني.", 12f, C.MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 6, 0, 0)) }
            ), 12))
            return page("الأصناف", pad(l))
        }
        fun colIndex(vararg keys: String, fallback: Int): Int {
            for (k in keys) { val i = cols.indexOfFirst { it.contains(k, true) }; if (i >= 0) return i }
            return fallback
        }
        val n = cols.size
        val iQty = colIndex("On Hand", "الكمية", "العدد", fallback = n - 3)
        val iCost = colIndex("Avg Cost", "Average Cost", "متوسط", fallback = n - 2)
        val iVal = colIndex("Asset Value", "Total Value", "القيمة", fallback = n - 1)
        fun num(row: List<String>, i: Int): Double = row.getOrNull(i)?.replace(",", "")?.trim()?.toDoubleOrNull() ?: 0.0
        val body = ui.col()
        body.addView(ui.row(
            cell("الصنف", 150, 10f, Color.WHITE, true, true), cell("التكلفة", 78, 10f, Color.WHITE, true),
            cell("العدد", 60, 10f, Color.WHITE, true), cell("القيمة", 84, 10f, Color.WHITE, true)
        ).apply { setBackgroundColor(C.GREEN); setPadding(ui.dp(2), ui.dp(6), ui.dp(2), ui.dp(6)) })
        var tq = 0.0; var tv = 0.0; var shown = 0
        for (row in rows) {
            val name = row.getOrNull(0)?.trim() ?: ""
            val kind = row.getOrNull(1)?.trim() ?: ""
            // an internal row: no name, or QuickBooks' own total; a subtotal item is a printing rule, not a thing
            if (name.isEmpty() || kind.equals("Subtotal", true)) continue
            if (name.startsWith("Total") || name.startsWith("الإجمالي")) continue
            val q = num(row, iQty); val c = num(row, iCost); val v = num(row, iVal)
            // an item with nothing on hand and nothing worth is not in the list at all: a zero balance is left out of
            // the list, not merely out of the totals
            if (Math.abs(q) < 0.005 && Math.abs(v) < 0.005) continue
            shown++; tq += q; tv += v
            body.addView(ui.row(
                ui.text(name, 10f, C.TEXT).apply { layoutParams = ui.lp(0, -2, 1f) },
                ui.text(money(c), 10f, C.TEXT).apply { layoutParams = ui.lp(ui.dp(78), -2); textDirection = View.TEXT_DIRECTION_LTR; textAlignment = View.TEXT_ALIGNMENT_VIEW_END },
                ui.text(fmtQty(q), 10f, C.TEXT).apply { layoutParams = ui.lp(ui.dp(60), -2); textDirection = View.TEXT_DIRECTION_LTR; textAlignment = View.TEXT_ALIGNMENT_VIEW_END },
                ui.text(money(v), 10f, C.TEXT, true).apply { layoutParams = ui.lp(ui.dp(84), -2); textDirection = View.TEXT_DIRECTION_LTR; textAlignment = View.TEXT_ALIGNMENT_VIEW_END }
            ).apply { setPadding(ui.dp(2), ui.dp(6), ui.dp(2), ui.dp(6)) })
            body.addView(ui.divider())
        }
        body.addView(ui.row(
            cell("الإجمالي", 0, 10.5f, C.TEXT, true, true, 0), cell("", 78, 10f),
            cell(fmtQty(tq), 60, 10.5f, C.TEXT, true), cell(money(tv), 84, 10.5f, C.GREEN, true)
        ).apply { setPadding(ui.dp(2), ui.dp(8), ui.dp(2), ui.dp(8)); setBackgroundColor(C.GREEN_L) })
        l.addView(ui.card(body, 0))
        if (shown == 0) l.addView(ui.text("مفيش أصناف في التقييم.", 13f, C.MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 10, 0, 0)) })
        return page("الأصناف", pad(l))
    }

    /** A quantity as QuickBooks prints it: whole numbers without a decimal tail, fractions with them. */
    private fun fmtQty(v: Double): String =
        if (Math.abs(v - Math.rint(v)) < 0.0005) v.toLong().toString() else String.format(java.util.Locale.US, "%.2f", v)

    /** Opens a report by key without going through the list (used by the screenshot test). */
    internal fun openReportByKey(key: String) {
        when (key) {
            "pnl" -> { push { pnlScreen() }; return }
            "tb" -> { push { tbScreen() }; return }
            "bs" -> { push { bsScreen() }; return }
        }
        val r = repo?.reports()?.firstOrNull { it.key == key } ?: return
        push { report(r) }
    }

    private fun reports(): View {
        screenTitle = "التقارير"
        val l = ui.col()
        val rp = repo ?: return errPage("التقارير", IllegalStateException("لا يوجد ملف مفتوح"))
        ensurePeriod()
        val pf = meta["period_from"] ?: ""; val pt = meta["period_to"] ?: ""
        // computed from the posting lines in the file, for whatever period he picks
        l.addView(rowItem("قائمة الدخل", "بالفترة المختارة (من/إلى)", null) { push { pnlScreen() } })
        l.addView(rowItem("ميزان المراجعة", "بالفترة المختارة (من/إلى)", null) { push { tbScreen() } })
        l.addView(rowItem("الميزانية العمومية", "حتى تاريخ واحد", null) { push { bsScreen() } })
        l.addView(ui.text("لفترة التصدير ${dmy(pf)} إلى ${dmy(pt)}", 12f, C.MUTED, true).apply { layoutParams = ui.lp(m = intArrayOf(0, 16, 0, 6)) })
        // When the period he picked is one calendar month inside the file, QuickBooks' own report for that month is
        // shown: the exporter asks for every report once per month and stores it under key@yyyy-MM. Otherwise the
        // period's reports are shown, which is what the file was exported for.
        val month = if (pFrom.length >= 7 && pTo.length >= 7 && pFrom.take(7) == pTo.take(7)) pFrom.take(7) else ""
        val all = try { rp.reports() } catch (e: Throwable) { return errPage("قائمة التقارير", e) }
        // Every report QuickBooks returned sits in this one list, in the order the file carries them. The cash
        // registers are among them under their own account names, exactly as QuickBooks printed them: nothing is
        // lifted above the others and nothing is assembled here.
        // دفتر الأستاذ العام is not offered: the app is a read-only viewer for his clients, and he does not want that
        // screen. Its data stays in the file untouched, and each account's own ledger is still one tap from the chart of
        // accounts.
        val base = all.filter { !it.key.contains('@') && it.key !in setOf("pnl", "bs", "tb") && it.key != "gl" }
        // A month shows that month's own copy of each report. When the file has no copy for that month the row falls
        // back to the copy the file carries for its whole export period, and it says which period that copy was
        // printed for: a figure never sits under a period other than its copy's own. Only a report the file does not
        // carry at all is shown as missing.
        val pairs = base.map { b -> b to (if (month == "") b else all.firstOrNull { it.key == b.key + "@" + month } ?: b) }
        if (pairs.isEmpty()) l.addView(ui.text("لا توجد تقارير محفوظة أخرى في هذا الملف.", 12f, C.MUTED))
        pairs.forEach { (b, rr) ->
            val r = rr
            l.addView(try {
                if (r == null) rowItem(b.title, "مش في الملف لهذه الفترة", null) {}
                else {
                    val mk = r.key.substringAfter('@', "")
                    // the dates this copy was printed for, taken from the period the exporter asked QuickBooks for
                    val nf = Regex("from=(\\d{4}-\\d{2}-\\d{2})").find(r.note)?.groupValues?.get(1) ?: ""
                    val nt = Regex("to=(\\d{4}-\\d{2}-\\d{2})").find(r.note)?.groupValues?.get(1) ?: ""
                    val sub = if (r.status != "ok") "غير متاح في هذا الملف"
                              else if (mk != "") "شهر $mk" + (if (nf != "" && nt != "") " · ${shortDate(nf)}–${shortDate(nt)}" else "")
                              else "فترة " + (if (nf != "" && nt != "") "${dmy(nf)} إلى ${dmy(nt)}" else "${dmy(pf)} إلى ${dmy(pt)}")
                    rowItem(reportName(r.title), sub, null) { push { report(r) } }
                }
            } catch (e: Throwable) { logCrash("سطر تقرير: ${b.key}", e); ui.text(reportName(b.title), 14f, C.MUTED) })
        }
        return page("التقارير", pad(l))
    }
    private var rPage = 0
    private var rKey = ""
    private var rRows: List<List<String>>? = null
    private var rErr: Throwable? = null
    private var rLoading = false
    private val rPageSize = 120

    private fun report(r0: Report): View {
        // the income statement goes by the name he calls it, whichever name the file's own copy was written with
        val r = if (r0.title.contains("الأرباح والخسائر")) r0.copy(title = reportName(r0.title)) else r0
        screenTitle = "التقرير: ${r.title}"
        if (rKey != r.key) { rKey = r.key; rPage = 0; rRows = null; rErr = null; rLoading = false; fFrom = ""; fTo = "" }
        return try {
            if (r.status != "ok") {
                val l = ui.col(ui.card(ui.col(ui.text("هذا التقرير غير متاح", 16f, C.ORANGE, true), ui.text(r.note, 14f, C.TEXT))))
                return page(r.title, pad(l))
            }
            val e0 = rErr
            if (e0 != null) return errPage("التقرير: ${r.title}", e0)
            val rows = rRows
            if (rows == null) {
                if (!rLoading) {
                    rLoading = true
                    val depth = stack.size
                    thread {
                        val res = try { Result.success(repo!!.reportRows(r.key)) } catch (e: Throwable) { Result.failure<List<List<String>>>(e) }
                        runOnUiThread {
                            rLoading = false; res.onSuccess { rRows = it }.onFailure { rErr = it }
                            if (stack.size == depth) show() else rLoading = false
                        }
                    }
                }
                page(r.title, pad(ui.col(ui.text("جارٍ تحضير التقرير…", 15f, C.MUTED, false, true))))
            } else reportBody(r, rows)
        } catch (e: Throwable) { errPage("التقرير: ${r.title}", e) }
    }

    // The date filter on a report: two dates, and the rows whose printed date falls between them. It shows and
    // hides QuickBooks' own rows; it never totals, groups or recomputes anything, and the balances and totals
    // QuickBooks printed stay exactly as printed even when the rows under them are hidden.
    private var fFrom = ""; private var fTo = ""
    // the same filter on a party statement, where the balance is ours and not QuickBooks': while it is set the
    // balance column, the opening balance and the total are hidden, because a running balance over a filtered set
    // is a figure we would be computing
    private var sFrom = ""; private var sTo = ""; private var sKey = ""
    private var fHidden = 0; private var fUndated = 0; private var fDated = 0

    /** The column QuickBooks printed the date in, by its own header, or -1 when the report has no date column. */
    private fun dateColIdx(cols: List<String>): Int {
        for ((i, c) in cols.withIndex()) {
            val t = c.trim().lowercase()
            if (t.contains("تاريخ") || t.contains("date")) return i
        }
        return -1
    }

    /** A date as QuickBooks printed it in that column, or null when it cannot be read: an unreadable date keeps its
     *  row visible and is counted, because hiding a row on a guess is worse than showing one. */
    private fun parseQbDate(s0: String): String? {
        val t = s0.trim()
        Regex("^(\\d{4})-(\\d{1,2})-(\\d{1,2})").find(t)?.let {
            return "%04d-%02d-%02d".format(it.groupValues[1].toInt(), it.groupValues[2].toInt(), it.groupValues[3].toInt())
        }
        Regex("^(\\d{1,2})[/.](\\d{1,2})[/.](\\d{4})").find(t)?.let {
            return "%04d-%02d-%02d".format(it.groupValues[3].toInt(), it.groupValues[2].toInt(), it.groupValues[1].toInt())
        }
        return null
    }

    /** The first and last date the report actually carries, so an empty result can name the range it does have. */
    private fun dateSpan(all: List<List<String>>, dcol: Int): Pair<String, String>? {
        var lo: String? = null; var hi: String? = null
        for (row in all) {
            val d = parseQbDate(row.getOrElse(dcol) { "" }) ?: continue
            if (lo == null || d < lo) lo = d
            if (hi == null || d > hi) hi = d
        }
        return if (lo == null || hi == null) null else lo to hi
    }

    /** Rows inside the range, with a section header kept only when something under it survives. */
    private fun filterRows(all: List<List<String>>, dcol: Int): List<List<String>> {
        fHidden = 0; fUndated = 0; fDated = 0
        val out = ArrayList<List<String>>(all.size)
        var header: List<String>? = null
        var emitted = false
        for (row in all) {
            if (row.count { it.isNotBlank() } == 1) { header = row; emitted = false; continue }
            val firstTxt = row.firstOrNull { it.isNotBlank() } ?: ""
            if (firstTxt.startsWith("Total") || firstTxt.startsWith("الإجمالي") || firstTxt.startsWith("إجمالي")) {
                // QuickBooks' own total line: kept as printed, never counted as a row with an unreadable date
                if (header != null && !emitted) { out.add(header); emitted = true }
                out.add(row); continue
            }
            val d = parseQbDate(row.getOrElse(dcol) { "" })
            val keep = when {
                d == null -> { fUndated++; true }
                (fFrom == "" || d >= fFrom) && (fTo == "" || d <= fTo) -> true
                else -> false
            }
            if (keep) {
                if (d != null) fDated++
                if (header != null && !emitted) { out.add(header); emitted = true }
                out.add(row)
            } else fHidden++
        }
        return out
    }


    /** Newest first inside each run of dated rows, the way he reads a register. Display order only: every row keeps
     *  the figures QuickBooks printed on it, and a header or a total row keeps the place QuickBooks gave it. */
    private fun newestFirst(all: List<List<String>>, dcol: Int): List<List<String>> {
        if (dcol < 0) return all
        val out = ArrayList<List<String>>(all.size)
        var i = 0
        while (i < all.size) {
            if (parseQbDate(all[i].getOrElse(dcol) { "" }) == null) { out.add(all[i]); i++; continue }
            val block = ArrayList<Pair<String, List<String>>>()
            var j = i
            while (j < all.size) {
                val d = parseQbDate(all[j].getOrElse(dcol) { "" }) ?: break
                block.add(d to all[j]); j++
            }
            block.sortedByDescending { it.first }.forEach { out.add(it.second) }
            i = j
        }
        return out
    }

    private fun reportBody(r: Report, all: List<List<String>>, head: View? = null): View {
        val l = ui.col()
        if (head != null) l.addView(head)
        val ncol = maxOf(r.cols.size, 1)
        fun norm(row: List<String>) = (0 until ncol).map { row.getOrElse(it) { "" } }
        fun fmt(row: List<String>) = row.map { it.toDoubleOrNull()?.let { v -> money(v) } ?: it }
        val shown = newestFirst(all, dateColIdx(r.cols))
        val total = shown.size
        val pages = maxOf(1, (total + rPageSize - 1) / rPageSize)
        if (rPage >= pages) rPage = pages - 1
        val from = rPage * rPageSize
        val to = minOf(from + rPageSize, total)
        // only one page of rows becomes views: the general ledger has ~19k rows and building them all killed the app
        // each column is as wide as the widest text in it, so a figure is never drawn over the column beside it
        val head = norm(r.cols)
        val body = (from until to).map { norm(shown[it]) }
        // a figure or a Latin header keeps its own direction inside the Arabic row, so -2,400.00 and 1 - 30 read as written
        fun iso(s0: String) = if (s0.isEmpty() || s0.any { it in '\u0600'..'\u06FF' }) s0 else "\u2066" + s0 + "\u2069"
        fun mw(s0: String, bold: Boolean, size: Float): Int {
            val t = ui.text(iso(s0), size, C.TEXT, bold)
            t.measure(View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED), View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED))
            return t.measuredWidth
        }
        val avail = resources.displayMetrics.widthPixels - ui.dp(28)
        fun widths(size: Float): IntArray = IntArray(ncol) { i ->
            var w = mw(head.getOrElse(i) { "" }, true, size)
            for (row in body) {
                val c = row.getOrElse(i) { "" }
                w = maxOf(w, mw(c.toDoubleOrNull()?.let { v -> money(v) } ?: c, false, size))
            }
            if (i == 0) minOf(w + ui.dp(18), ui.dp(230)) else w + ui.dp(18)
        }
        // a wide report is shrunk a step or two before it is allowed to run off the side of the screen
        var fs = 13f
        var cw = widths(fs)
        if (cw.sum() + ui.dp(12) > avail) { fs = 11.5f; cw = widths(fs) }
        if (cw.sum() + ui.dp(12) > avail) { fs = 10.5f; cw = widths(fs) }
        fun tr(cells: List<String>, header: Boolean, total0: Boolean): View {
            val bold = header || total0
            val row = ui.row(*cells.mapIndexed { i, s0 ->
                ui.text(iso(s0), fs, if (header) Color.WHITE else C.TEXT, bold, i > 0).apply {
                    layoutParams = ui.lp(cw.getOrElse(i) { ui.dp(60) }, -2)
                    if (i > 0) { textAlignment = View.TEXT_ALIGNMENT_VIEW_END; setSingleLine() }
                }
            }.toTypedArray())
            row.setPadding(ui.dp(6), ui.dp(9), ui.dp(6), ui.dp(9)); row.setBackgroundColor(if (header) C.GREEN else if (total0) C.GREEN_L else Color.WHITE); return row
        }
        l.addView(ui.text(if (total > rPageSize) "${from + 1}–$to من $total سطر" else "$total سطر", 12f, C.MUTED).apply { layoutParams = ui.lp(m = intArrayOf(0, 0, 0, 6)) })
        val tbl = ui.col(); tbl.addView(tr(head, true, false))
        for (row in body) {
            val num = row.drop(1).all { it.isEmpty() }
            val h0 = row.firstOrNull() ?: ""
            tbl.addView(tr(fmt(row), false, num || h0.startsWith("إجمالي") || h0.startsWith("صافي") || h0.startsWith("مجمل") || h0 == "الإجمالي"))
            tbl.addView(ui.divider())
        }
        l.addView(HorizontalScrollView(this).apply { isFillViewport = true; addView(tbl, FrameLayout.LayoutParams(maxOf(cw.sum() + ui.dp(12), avail), -2)) }, ui.lp())
        if (pages > 1) {
            val prev = ui.button("السابق", false) { if (rPage > 0) { rPage--; show() } }.apply { isEnabled = rPage > 0; alpha = if (rPage > 0) 1f else 0.4f; layoutParams = ui.lp(0, ui.dp(46), 1f, intArrayOf(0, 10, 4, 0)) }
            val next = ui.button("التالي", false) { if (rPage < pages - 1) { rPage++; show() } }.apply { isEnabled = rPage < pages - 1; alpha = if (rPage < pages - 1) 1f else 0.4f; layoutParams = ui.lp(0, ui.dp(46), 1f, intArrayOf(4, 10, 0, 0)) }
            l.addView(ui.row(prev, ui.text("صفحة ${rPage + 1} من $pages", 12f, C.MUTED, false, true).apply { layoutParams = ui.lp(0, -2, 1.4f) }, next))
        }
        if (cur.isNotEmpty()) l.addView(ui.text("العملة: $cur", 12f, C.MUTED), ui.lp(m = intArrayOf(0, 8, 0, 0)))
        return page(r.title, pad(l))
    }
}
