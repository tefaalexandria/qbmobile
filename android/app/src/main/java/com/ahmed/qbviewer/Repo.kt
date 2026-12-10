package com.ahmed.qbviewer

import android.database.sqlite.SQLiteDatabase
import java.io.File
import org.json.JSONArray

data class Party(val id: String, val name: String, val phone: String, val address: String, val balance: Double)
data class Txn(val id: String, val date: String, val type: String, val ref: String, val party: String, val memo: String, val amount: Double, val open: Double)
data class Line(val account: String, val desc: String, val debit: Double, val credit: Double, val item: String = "", val counterpart: Boolean = false)
data class Account(val id: String, val number: String, val name: String, val type: String, val balance: Double, val isBank: Boolean)
/** One side of one posting in an account's ledger. */
/** An account with its debit and credit totals over one range: the raw material of every period report. */
data class AccMove(val id: String, val name: String, val type: String, val debit: Double, val credit: Double)
/** Accounts whose balance sits on the debit side. Everything else grows on the credit side. */
val DEBIT_TYPES = setOf("Bank", "AccountsReceivable", "OtherCurrentAsset", "FixedAsset", "OtherAsset", "CostOfGoodsSold", "Expense", "OtherExpense")
fun isDebitNature(t: String) = t in DEBIT_TYPES
data class Recon(val match: Int, val total: Int, val diffs: List<Triple<String, Double, Double>>, val openings: List<Pair<String, Double>> = emptyList(), val openingTotal: Double = 0.0, val fromGl: Boolean = false)
data class Posting(val date: String, val type: String, val ref: String, val party: String, val desc: String, val item: String, val debit: Double, val credit: Double, val memo: String = "")
data class Item(val name: String, val type: String, val price: Double, val qty: Double)
data class Ledger(val txn: Txn, val debit: Double, val credit: Double)
data class Report(val key: String, val title: String, val status: String, val note: String, val cols: List<String>, val rows: List<List<String>>)

/** Read-only access: the database is opened OPEN_READONLY and no write API exists in this class. */
class Repo(private val file: File) {
    private val db = SQLiteDatabase.openDatabase(file.path, null, SQLiteDatabase.OPEN_READONLY)
    fun close() { db.close(); file.delete() }

    fun meta(): Map<String, String> = q("SELECT key,value FROM meta") { it.getString(0) to (it.getString(1) ?: "") }.toMap()
    fun parties(kind: String, query: String, onlyBalance: Boolean, sort: String = "balance"): List<Party> {
        val where = StringBuilder("WHERE name LIKE ?"); if (onlyBalance) where.append(" AND ABS(balance)>0.004")
        // balance order: what is owed comes first, largest first; credits next, largest credit first; zeros last.
        val order = if (sort == "name") "name"
        else "CASE WHEN balance>0 THEN 0 WHEN balance<0 THEN 1 ELSE 2 END, CASE WHEN balance>0 THEN -balance ELSE balance END, name"
        return q("SELECT id,name,phone,address,balance FROM $kind $where ORDER BY $order", "%$query%") { Party(it.getString(0), it.getString(1), it.getString(2) ?: "", it.getString(3) ?: "", it.getDouble(4)) }
    }
    fun accounts(query: String) = q("SELECT id,number,name,type,balance,is_bank FROM accounts WHERE name LIKE ? OR number LIKE ? ORDER BY number", "%$query%", "%$query%") { Account(it.getString(0), it.getString(1), it.getString(2), it.getString(3), it.getDouble(4), it.getInt(5) == 1) }
    /** Account type by name, for the trial balance's own labels: the full path first, then the leaf after the colon. */
    fun accountTypes(): Map<String, String> {
        val m = HashMap<String, String>()
        q("SELECT name,type FROM accounts") {
            val n = it.getString(0).trim(); val t = it.getString(1) ?: ""
            if (n != "" && t != "") {
                m[n] = t
                val leaf = n.substringAfterLast(':').trim()
                if (leaf != "" && leaf != n && !m.containsKey(leaf)) m[leaf] = t
            }
        }
        return m
    }
    /** Files from the exporter before the four-field build have no account_id/item columns; both must open. */
    private fun hasCol(t: String, c: String): Boolean = db.rawQuery("PRAGMA table_info($t)", null).use { cur ->
        var f = false; while (cur.moveToNext()) if (cur.getString(1) == c) f = true; f }
    private val richLines: Boolean by lazy { hasCol("txn_lines", "account_id") }
    private fun hasTable(t: String): Boolean = db.rawQuery("SELECT name FROM sqlite_master WHERE type='table' AND name=?", arrayOf(t)).use { it.moveToFirst() }
    /** Files exported before the General Ledger was read have no gl_balances table; everything falls back cleanly. */
    private val hasGl: Boolean by lazy { hasTable("gl_balances") }

    /** Per account, from the General Ledger report the exporter stored: the balance it opened the period with and the
     *  balance it closed at, both in the account's own direction, as QuickBooks states them. The GL is the only place
     *  the file carries the transaction types this qbXML version cannot query, so its closing balance is the figure
     *  that can stand next to QuickBooks' reports. */
    fun glBalances(): Map<String, Pair<Double, Double>> =
        if (!hasGl) emptyMap()
        else q("SELECT account_id, opening, closing FROM gl_balances WHERE COALESCE(account_id,'')<>''") { it.getString(0) to (it.getDouble(1) to it.getDouble(2)) }.toMap()

    fun glBalance(accountId: String): Pair<Double, Double>? =
        if (!hasGl) null
        else q("SELECT opening, closing FROM gl_balances WHERE account_id=?", accountId) { it.getDouble(0) to it.getDouble(1) }.firstOrNull()

    fun hasGlBalances(): Boolean = hasGl

    /** QuickBooks' own balance per account, in the account's own direction, for the period the file covers. */
    fun glClosing(): Map<String, Double> = glBalances().mapValues { it.value.second }

    /** QuickBooks' own movement inside the file's period, per account, in the account's own direction. A revenue or
     *  cost account opens the year at zero, so this is the figure its income statement line carries. */
    fun glMovement(): Map<String, Double> = glBalances().mapValues { it.value.second - it.value.first }

    /** QuickBooks' own revenue, cost-and-expense, and net for the period the file covers, from the ledger alone:
     *  revenue, total expense (cost of sales included), and the difference. Null when the file carries no ledger. */
    fun glPnlTotals(): Triple<Double, Double, Double>? {
        if (!hasGl) return null
        var rev = 0.0; var exp = 0.0; var any = false
        for (r in q("SELECT a.type, g.opening, g.closing FROM gl_balances g JOIN accounts a ON a.id=g.account_id") { Triple(it.getString(0), it.getDouble(1), it.getDouble(2)) }) {
            any = true
            val mv = r.third - r.second
            when (r.first) {
                "Income", "OtherIncome" -> rev += mv
                "CostOfGoodsSold", "Expense", "OtherExpense" -> exp += mv
            }
        }
        return if (any) Triple(rev, exp, rev - exp) else null
    }

    /** A report's stored rows as text, read in slices: the ledger report is several megabytes and Android refuses to
     *  put a cell that large into a cursor window, so it is taken a piece at a time and joined. */
    private fun reportText(key: String): String {
        val sb = StringBuilder()
        val chunk = 250_000
        var off = 1
        while (true) {
            val piece = q("SELECT substr(rows, ?, ?) FROM reports WHERE key=?", off.toString(), chunk.toString(), key) { it.getString(0) }.firstOrNull() ?: ""
            if (piece.isEmpty()) break
            sb.append(piece)
            if (piece.length < chunk) break
            off += chunk
        }
        return sb.toString()
    }

    /** One dated posting line out of the general ledger report the file carries, already matched to the chart of
     *  accounts. QuickBooks wrote every one of these lines, so every figure a statement shows is a sum of them. */
    class GlLine(val date: String, val accountId: String, val type: String, val debit: Double, val credit: Double,
                 val ref: String = "", val party: String = "")

    private fun glNorm(n: String): String {
        val t = n.trim()
        val dot = t.indexOf('\u00B7')
        return if (dot >= 0) t.substring(dot + 1).trim() else t
    }

    /** The ledger's dated lines, matched to the chart the way the exporter matches its blocks: the full name first,
     *  then the leaf name QuickBooks prints a sub-account by, and a " - Other" block belongs to the account it names. */
    private val glLineCache: List<GlLine> by lazy {
        val out = ArrayList<GlLine>()
        if (!hasTable("reports")) return@lazy out
        val rows = try { parseRows(reportText("gl")) } catch (e: Throwable) { emptyList() }
        if (rows.isEmpty()) return@lazy out
        val byFull = HashMap<String, Account>(); val byLeaf = HashMap<String, Account>()
        for (a in accounts("")) {
            val full = glNorm(a.name); byFull[full] = a
            val leaf = full.substringAfterLast(':').trim(); if (!byLeaf.containsKey(leaf)) byLeaf[leaf] = a
        }
        fun resolve(base: String): Account? = byFull[base] ?: byLeaf[base.substringAfterLast(':').trim()]
        var cur: Account? = null
        for (r in rows) {
            val nm = r.getOrNull(0)?.trim() ?: ""
            if (nm.isNotEmpty()) {
                if (nm.startsWith("Total ") || nm.startsWith("الإجمالي ")) { cur = null; continue }
                val base = glNorm(if (nm.endsWith(" - Other")) nm.dropLast(8).trim() else nm)
                cur = resolve(base); continue
            }
            val d = r.getOrNull(2)?.trim() ?: ""
            if (d.length < 7 || cur == null) continue
            val dr = r.getOrNull(8)?.replace(",", "")?.trim()?.toDoubleOrNull() ?: 0.0
            val cr = r.getOrNull(9)?.replace(",", "")?.trim()?.toDoubleOrNull() ?: 0.0
            if (dr == 0.0 && cr == 0.0) continue
            out.add(GlLine(d.take(10), cur.id, cur.type, dr, cr,
                r.getOrNull(3)?.trim() ?: "", r.getOrNull(5)?.trim() ?: ""))
        }
        out
    }

    fun hasLedgerLines(): Boolean = glLineCache.isNotEmpty()

    /** The ledger line that carries this amount on this account, so a report's own discrepancy can be named by the
     *  voucher behind it. Null when the ledger has no such line: then the difference is stated without a voucher. */
    fun glVoucher(accountId: String, amount: Double): GlLine? = glLineCache.firstOrNull {
        it.accountId == accountId && (Math.abs(Math.abs(it.debit) - Math.abs(amount)) < 0.005 ||
            Math.abs(Math.abs(it.credit) - Math.abs(amount)) < 0.005)
    }

    internal fun metaForTest(): Map<String, String> = meta()

    /** QuickBooks' own revenue and expense for each calendar month, summed from the ledger's dated lines: what
     *  QuickBooks shows when the same month is run as a report. Null when the file carries no dated ledger lines. */
    fun glMonthlyPnl(): Map<String, Pair<Double, Double>>? {
        if (glLineCache.isEmpty()) return null
        val out = LinkedHashMap<String, Pair<Double, Double>>()
        for (l in glLineCache) {
            val ym = l.date.take(7); if (ym.length < 7) continue
            val cur = out[ym] ?: (0.0 to 0.0)
            out[ym] = when (l.type) {
                "Income", "OtherIncome" -> (cur.first + l.credit - l.debit) to cur.second
                "CostOfGoodsSold", "Expense", "OtherExpense" -> cur.first to (cur.second + l.debit - l.credit)
                else -> cur
            }
        }
        return if (out.isEmpty()) null else out
    }

    /** QuickBooks' own revenue, cost-and-expense and net for any range inside the ledger: the ledger's dated lines in
     *  that range, which is what QuickBooks itself sums when the same range is run as a report. */
    fun glPnlRange(from: String, to: String): Triple<Double, Double, Double>? {
        if (glLineCache.isEmpty()) return null
        var rev = 0.0; var exp = 0.0
        for (l in glLineCache) {
            if (l.date < from || l.date > to) continue
            when (l.type) {
                "Income", "OtherIncome" -> rev += l.credit - l.debit
                "CostOfGoodsSold", "Expense", "OtherExpense" -> exp += l.debit - l.credit
            }
        }
        return Triple(rev, exp, rev - exp)
    }

    /** Per account, the ledger's dated lines inside a range as debit and credit, in the shape the screens already
     *  read. Accounts with no line in the range are absent, so nothing is invented for them. */
    fun glMoves(from: String, to: String): List<AccMove> {
        if (glLineCache.isEmpty()) return emptyList()
        val dr = HashMap<String, Double>(); val cr = HashMap<String, Double>()
        val info = HashMap<String, Account>()
        for (l in glLineCache) {
            if (l.date < from || l.date > to) continue
            dr[l.accountId] = (dr[l.accountId] ?: 0.0) + l.debit
            cr[l.accountId] = (cr[l.accountId] ?: 0.0) + l.credit
        }
        for (a in accounts("")) info[a.id] = a
        return dr.keys.union(cr.keys).mapNotNull { id ->
            val a = info[id] ?: return@mapNotNull null
            AccMove(a.id, a.name, a.type, dr[id] ?: 0.0, cr[id] ?: 0.0)
        }
    }

    /** Per account, QuickBooks' own balance as of a date in the account's own direction: the ledger's opening balance
     *  plus the dated lines up to that date. Every account in the chart is present, so one with no movement at all
     *  still shows on the balance sheet. Null when the file carries no ledger. */
    fun glBalancesAsOf(date: String): Map<String, Double>? {
        val open = glBalances(); if (open.isEmpty()) return null
        val out = HashMap<String, Double>()
        for ((id, o) in open) out[id] = o.first
        for (a in accounts("")) if (!out.containsKey(a.id)) out[a.id] = 0.0
        for (l in glLineCache) if (l.date <= date) {
            val sign = if (isDebitNature(l.type)) 1.0 else -1.0
            out[l.accountId] = (out[l.accountId] ?: 0.0) + (l.debit - l.credit) * sign
        }
        return out
    }

    /** Voucher types QuickBooks' own ledger carries that this export has no rows for, with the ledger's row count.
     *  Empty when the file covers everything the ledger shows, and then nothing is said on screen at all: a standing
     *  warning about a voucher type the company does not use is noise. */
    fun glMissingTypes(): List<Pair<String, Int>> {
        // written by the exporter from the ledger it already parsed; an older export has no such table and then
        // nothing is claimed, which is the safe direction for a warning
        val counts = LinkedHashMap<String, Int>()
        try { q("SELECT type, rows FROM gl_types ORDER BY rows DESC") { counts[it.getString(0)] = it.getInt(1) } }
        catch (e: Throwable) { return emptyList() }
        if (counts.isEmpty()) return emptyList()
        val have = HashSet<String>()
        q("SELECT DISTINCT type FROM transactions") { have.add(it.getString(0)) }
        return counts.entries.mapNotNull { (glType, n) ->
            val mapped = GlTypes.exportType(glType)
            if (mapped != null && have.contains(mapped)) null else glType to n
        }
    }



    /** Every posting on one account, oldest first: the debit column, the credit column and the description
     *  of each line, which is what the T-account screen shows. */
    fun accountPostings(accId: String, accName: String, from: String = "0000-01-01", to: String = "9999-12-31"): List<Posting> {
        val sql = if (richLines)
            "SELECT t.date,t.type,t.ref_no,t.party_name,COALESCE(l.description,''),COALESCE(l.item_name,''),l.debit,l.credit,COALESCE(t.memo,'') " +
            "FROM txn_lines l JOIN transactions t ON t.id=l.txn_id " +
            "WHERE ((l.account_id=? AND l.account_id<>'') OR (COALESCE(l.account_id,'')='' AND l.account_name=?)) AND t.date>=? AND t.date<=? ORDER BY t.date, t.id, l.line_no"
        else
            "SELECT t.date,t.type,t.ref_no,t.party_name,COALESCE(l.description,''),'',l.debit,l.credit,COALESCE(t.memo,'') " +
            "FROM txn_lines l JOIN transactions t ON t.id=l.txn_id WHERE l.account=? AND t.date>=? AND t.date<=? ORDER BY t.date, t.id, l.line_no"
        val args = if (richLines) arrayOf(accId, accName, from, to) else arrayOf(accName, from, to)
        return q(sql, *args) { Posting(it.getString(0), it.getString(1), it.getString(2) ?: "", it.getString(3) ?: "", it.getString(4) ?: "", it.getString(5) ?: "", it.getDouble(6), it.getDouble(7), it.getString(8) ?: "") }
    }
    fun items(query: String) = q("SELECT name,type,price,qty_on_hand FROM items WHERE name LIKE ? ORDER BY name", "%$query%") { Item(it.getString(0), it.getString(1), it.getDouble(2), it.getDouble(3)) }
    fun txnTypes() = q("SELECT DISTINCT type FROM transactions ORDER BY type") { it.getString(0) }
    fun txns(query: String, type: String?, partyKind: String? = null, partyId: String? = null, onlyOpen: Boolean = false, from: String? = null, to: String? = null): List<Txn> {
        val sb = StringBuilder("SELECT id,date,type,ref_no,party_name,memo,amount,open_balance FROM transactions WHERE (ref_no LIKE ? OR party_name LIKE ? OR memo LIKE ?)")
        val args = arrayListOf("%$query%", "%$query%", "%$query%")
        if (type != null) { sb.append(" AND type=?"); args.add(type) }
        if (partyKind != null) { sb.append(" AND party_kind=? AND party_id=?"); args.add(partyKind); args.add(partyId ?: "") }
        if (onlyOpen) sb.append(" AND ABS(open_balance)>0.004")
        if (from != null) { sb.append(" AND date>=?"); args.add(from) }
        if (to != null) { sb.append(" AND date<=?"); args.add(to) }
        sb.append(" ORDER BY date DESC, id DESC LIMIT 500")
        return q(sb.toString(), *args.toTypedArray()) { Txn(it.getString(0), it.getString(1), it.getString(2), it.getString(3) ?: "", it.getString(4) ?: "", it.getString(5) ?: "", it.getDouble(6), it.getDouble(7)) }
    }
    /** One party's transactions oldest first, with the accounting side each one falls on.
     *  A customer is debited by what he takes and credited by what he pays; a vendor is the mirror image. */
    fun ledger(kind: String, partyId: String): List<Ledger> {
        val pk = if (kind == "customers") "customer" else "vendor"
        val cust = kind == "customers"
        return q("SELECT id,date,type,ref_no,party_name,memo,amount,open_balance FROM transactions WHERE party_kind=? AND party_id=? ORDER BY date, id", pk, partyId) {
            val t = Txn(it.getString(0), it.getString(1), it.getString(2), it.getString(3) ?: "", it.getString(4) ?: "", it.getString(5) ?: "", it.getDouble(6), it.getDouble(7))
            val debit = when {
                cust && t.type == "Invoice" -> t.amount
                !cust && (t.type == "BillPayment" || t.type == "Check" || t.type == "VendorCredit") -> t.amount
                else -> 0.0
            }
            val credit = when {
                cust && (t.type == "Payment" || t.type == "CreditMemo" || t.type == "RefundReceipt") -> t.amount
                !cust && t.type == "Bill" -> t.amount
                else -> 0.0
            }
            Ledger(t, debit, credit)
        }
    }

    fun lines(txnId: String): List<Line> = if (richLines)
        q("SELECT COALESCE(NULLIF(l.account_name,''),l.account),COALESCE(l.description,''),l.debit,l.credit,COALESCE(l.item_name,''),COALESCE(l.counterpart,0) FROM txn_lines l WHERE l.txn_id=? ORDER BY l.line_no", txnId) {
            Line(it.getString(0) ?: "", it.getString(1) ?: "", it.getDouble(2), it.getDouble(3), it.getString(4) ?: "", it.getInt(5) == 1) }
    else
        q("SELECT COALESCE(a.name,l.account),l.description,l.debit,l.credit FROM txn_lines l LEFT JOIN accounts a ON a.number=l.account WHERE l.txn_id=? ORDER BY l.line_no", txnId) {
            Line(it.getString(0) ?: "", it.getString(1) ?: "", it.getDouble(2), it.getDouble(3)) }
    /** Titles and status only. Rows are parsed per report on demand: the general ledger alone is ~19k rows
     *  and parsing every report while opening the tab was killing the app. */
    fun reports() = q("SELECT key,title,status,note,columns FROM reports ORDER BY rowid") {
        Report(it.getString(0), it.getString(1), it.getString(2), it.getString(3) ?: "", jlist(it.getString(4)).map { r -> r.toString() }, emptyList())
    }

    /** A report's rows are one text cell in the file, and Android cannot load a cell larger than its cursor window into
     *  a row: the general ledger alone is over 3.6 million characters, and reading it in one go threw
     *  SQLiteBlobTooBigException. The cell is read in slices and joined, so every report opens. */
    fun reportRows(key: String): List<List<String>> {
        val sb = StringBuilder()
        var at = 0
        while (true) {
            val part = q("SELECT substr(rows, ?, 131072) FROM reports WHERE key=?", (at + 1).toString(), key) { c ->
                if (c.isNull(0)) null else c.getString(0)
            }.firstOrNull()
            if (part == null || part.isEmpty()) break
            sb.append(part)
            at += part.length
            if (part.length < 131072) break
        }
        return parseRows(sb.toString())
    }
    /** A file exported before the counterpart lines existed has no AR or AP side at all, so a balance sheet built
     *  from it would be incomplete. The app says so instead of showing a number. */
    fun hasCounterparts(): Boolean = try {
        (q("SELECT COUNT(*) FROM txn_lines WHERE counterpart=1") { it.getInt(0) }.firstOrNull() ?: 0) > 0
    } catch (e: Throwable) { true }

    /** Transactions whose posting lines do not balance. A file with any of these cannot support a balance sheet, and
     *  the app says so instead of showing a number that looks authoritative. */
    fun unbalanced(): Int = try {
        q("SELECT COUNT(*) FROM (SELECT t.id FROM transactions t JOIN txn_lines l ON l.txn_id=t.id GROUP BY t.id HAVING ABS(COALESCE(SUM(l.debit),0)-COALESCE(SUM(l.credit),0))>0.004)") { it.getInt(0) }.firstOrNull() ?: 0
    } catch (e: Throwable) { 0 }

    fun hasRichLines(): Boolean = richLines

    /** Net (debit minus credit) of everything dated from `from` onwards: the opening balance of a period is the
     *  account balance QuickBooks reports minus this. */
    fun accountNetAfter(accId: String, accName: String, from: String): Double {
        val join = if (richLines) "((l.account_id=? AND l.account_id<>'') OR (COALESCE(l.account_id,'')='' AND l.account_name=?))" else "l.account=?"
        val args = if (richLines) arrayOf(accId, accName, from) else arrayOf(accName, from)
        return q("SELECT COALESCE(SUM(l.debit),0)-COALESCE(SUM(l.credit),0) FROM txn_lines l JOIN transactions t ON t.id=l.txn_id WHERE $join AND t.date>=?", *args) { it.getDouble(0) }.firstOrNull() ?: 0.0
    }

    /** Net (debit minus credit) of everything dated before `before`: the opening balance of a period. */
    fun accountNetBefore(accId: String, accName: String, before: String): Double {
        val join = if (richLines) "((l.account_id=? AND l.account_id<>'') OR (COALESCE(l.account_id,'')='' AND l.account_name=?))" else "l.account=?"
        val args = if (richLines) arrayOf(accId, accName, before) else arrayOf(accName, before)
        return q("SELECT COALESCE(SUM(l.debit),0)-COALESCE(SUM(l.credit),0) FROM txn_lines l JOIN transactions t ON t.id=l.txn_id WHERE $join AND t.date<?", *args) { it.getDouble(0) }.firstOrNull() ?: 0.0
    }

    /** A posting line belongs to exactly one account: by id when the line has one, and by name only when it has no
     *  id. Matching on the name as well would let a line whose id and name disagree, or a name that is not unique in
     *  the chart, land in two accounts and be counted twice. */
    private val lineJoin: String get() = if (richLines) "((l.account_id=a.id AND l.account_id<>'') OR (COALESCE(l.account_id,'')='' AND l.account_name=a.name))" else "l.account=a.name"

    /** Per-account debit and credit totals for the movements dated between from and to (inclusive).
     *  This is a recomputation from the posting lines in the file, not a filter over a stored report:
     *  a stored report was computed by QuickBooks for the export period and cannot be re-periodised. */
    fun moves(from: String, to: String): List<AccMove> {
        val sums = "COALESCE(SUM(CASE WHEN t.date>=? AND t.date<=? THEN l.debit ELSE 0 END),0),COALESCE(SUM(CASE WHEN t.date>=? AND t.date<=? THEN l.credit ELSE 0 END),0)"
        return q("SELECT a.id,a.name,a.type,$sums FROM accounts a LEFT JOIN txn_lines l ON $lineJoin LEFT JOIN transactions t ON t.id=l.txn_id GROUP BY a.id,a.name,a.type ORDER BY a.number", from, to, from, to) {
            AccMove(it.getString(0), it.getString(1), it.getString(2), it.getDouble(3), it.getDouble(4)) }
    }

    /** Per-account debit and credit totals for everything dated before `before`: the opening balance of a period.
     *  Built from the same posting lines as the movements, so opening plus the period's movement always equals the
     *  closing balance, and a month report adds up into the year report. */
    fun opens(before: String): List<AccMove> {
        val sums = "COALESCE(SUM(CASE WHEN t.date<? THEN l.debit ELSE 0 END),0),COALESCE(SUM(CASE WHEN t.date<? THEN l.credit ELSE 0 END),0)"
        return q("SELECT a.id,a.name,a.type,$sums FROM accounts a LEFT JOIN txn_lines l ON $lineJoin LEFT JOIN transactions t ON t.id=l.txn_id GROUP BY a.id,a.name,a.type ORDER BY a.number", before, before) {
            AccMove(it.getString(0), it.getString(1), it.getString(2), it.getDouble(3), it.getDouble(4)) }
    }

    /** Postings in the range that could not be tied to any account: a recomputed report is short by them. */
    fun unresolved(from: String, to: String): Int = if (!richLines) 0 else
        q("SELECT COUNT(*) FROM txn_lines l JOIN transactions t ON t.id=l.txn_id WHERE (l.account_id IS NULL OR l.account_id='') AND (l.account_name IS NULL OR l.account_name='') AND t.date>=? AND t.date<=?", from, to) { it.getInt(0) }.firstOrNull() ?: 0

    /** Where an account's debit and credit totals come from: the counterpart lines or the item lines. This is what
     *  tells a control account that reads at the size of total sales, with the wrong sign, which lines did it. */
    fun lineSplit(accId: String, accName: String): List<List<Double>> {
        val join = if (richLines) "((l.account_id=? AND l.account_id<>'') OR (COALESCE(l.account_id,'')='' AND l.account_name=?))" else "l.account=?"
        val args = if (richLines) arrayOf(accId, accName) else arrayOf(accName)
        return q("SELECT COALESCE(l.counterpart,0), COALESCE(SUM(l.debit),0), COALESCE(SUM(l.credit),0), COUNT(*) FROM txn_lines l WHERE $join GROUP BY 1", *args) {
            listOf(it.getDouble(0), it.getDouble(1), it.getDouble(2), it.getDouble(3)) }
    }

    /** The derived balance of every account (all movements in the file) against the balance QuickBooks itself
     *  reports. This is what tells an accountant whether the recomputed reports can be trusted. */
    fun reconcile(): Recon {
        val gl = glBalances()
        val rows = q("SELECT a.id,a.name,a.type,a.balance,COALESCE(SUM(l.debit),0)-COALESCE(SUM(l.credit),0),COUNT(l.rowid) FROM accounts a LEFT JOIN txn_lines l ON $lineJoin GROUP BY a.id,a.name,a.type,a.balance") {
            Rec(it.getString(0), it.getString(1), it.getString(2), it.getDouble(3), it.getDouble(4), it.getInt(5)) }
        // QuickBooks' own figure per account: the GL closing balance when the file has it, otherwise the balance from the
        // account list. Both are QuickBooks' numbers; only the derived figure comes from the file's own postings, so a
        // difference means postings the file does not contain, not an opening balance.
        fun target(r: Rec) = gl[r.id]?.second ?: r.balance
        fun natural(r: Rec) = if (isDebitNature(r.type)) r.net else -r.net
        val diffs = rows.filter { Math.abs(target(it) - natural(it)) > 1.0 }
            .map { Triple(it.name, target(it), natural(it)) }
        val openings = rows.map { it.name to (gl[it.id]?.first ?: (it.balance - natural(it))) }
            .filter { Math.abs(it.second) > 0.5 }.sortedByDescending { Math.abs(it.second) }
        return Recon(rows.size - diffs.size, rows.size, diffs, openings, openings.sumOf { it.second }, gl.isNotEmpty())
    }
    private class Rec(val id: String, val name: String, val type: String, val balance: Double, val net: Double, val n: Int)

    /** Revenue and expenses per month, each in its natural sign: revenue positive when credits exceed debits,
     *  expenses positive when debits exceed credits. Built from the same posting lines the profit and loss uses, so
     *  the dashboard and the report screens cannot disagree. */
    fun monthlyPnl(): List<Triple<String, Double, Double>> =
        q("SELECT substr(t.date,1,7), COALESCE(SUM(CASE WHEN a.type IN ('Income','OtherIncome') THEN l.credit-l.debit ELSE 0 END),0), COALESCE(SUM(CASE WHEN a.type IN ('CostOfGoodsSold','Expense','OtherExpense') THEN l.debit-l.credit ELSE 0 END),0) FROM txn_lines l JOIN transactions t ON t.id=l.txn_id JOIN accounts a ON $lineJoin WHERE substr(t.date,1,7)<>'' GROUP BY 1 ORDER BY 1") { Triple(it.getString(0), it.getDouble(1), it.getDouble(2)) }

    fun sum(sql: String): Double = db.rawQuery(sql, null).use { if (it.moveToFirst()) it.getDouble(0) else 0.0 }
    /** per month: sales (invoices minus credit memos) and costs (bills + checks/expenses), from the transactions table. */
    fun monthly(): List<Triple<String, Double, Double>> =
        q("SELECT substr(date,1,7), SUM(CASE type WHEN 'Invoice' THEN amount WHEN 'CreditMemo' THEN -amount ELSE 0 END), SUM(CASE WHEN type IN ('Bill','Check') THEN amount ELSE 0 END) FROM transactions GROUP BY 1 ORDER BY 1") { Triple(it.getString(0), it.getDouble(1), it.getDouble(2)) }
    private fun jlist(s: String?): List<Any> { val a = try { JSONArray(s ?: "[]") } catch (e: org.json.JSONException) { JSONArray() }; return (0 until a.length()).map { a.get(it) } }
    private fun parseRows(s: String?) = jlist(s).map { r -> val a = r as JSONArray; (0 until a.length()).map { i -> a.get(i).toString() } }
    private fun <T> q(sql: String, vararg args: String, f: (android.database.Cursor) -> T): List<T> =
        db.rawQuery(sql, args.map { it }.toTypedArray().ifEmpty { null }).use { c -> val out = ArrayList<T>(); while (c.moveToNext()) out.add(f(c)); out }
}
