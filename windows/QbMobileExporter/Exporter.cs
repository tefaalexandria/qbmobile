using System.Globalization;
using System.Text.Json;
using System.Xml;
using Microsoft.Data.Sqlite;
using Post = System.Collections.Generic.List<(string side, double amt, string aid, string aname, string iid, string iname, string iaid, string ianame, string desc, int cp)>;
namespace QbMobileExporter;

/// <summary>Reads data through qbXML and writes it to the .QBMOBILE database. Nothing is invented:
/// a report or list that QuickBooks refuses is stored with status 'unavailable' and the QuickBooks error text.</summary>
public class Exporter
{
    readonly QbSession qb; readonly SqliteConnection db; readonly Action<string> log;
    readonly DateTime from, to; readonly string basis; readonly HashSet<string> toldNoTotal = new(); int skipped;
    /// <summary>The build's own version, read from the assembly, so the string a file carries can never drift from the
    /// program that wrote it.</summary>
    static readonly string Version = typeof(Exporter).Assembly.GetName().Version is { } v ? v.ToString(3) : "0.0.0";

    public Exporter(QbSession qb, SqliteConnection db, DateTime from, DateTime to, bool cash, Action<string> log) { this.qb = qb; this.db = db; this.from = from; this.to = to; basis = cash ? "Cash" : "Accrual"; this.log = log; }

    static string T(XmlNode n, string path) => Enc.Fix(n?.SelectSingleNode(path)?.InnerText ?? "");
    static double D(XmlNode n, string path) => double.TryParse(T(n, path), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    static string Ymd(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    string Range => "<TxnDateRangeFilter><FromTxnDate>" + Ymd(from) + "</FromTxnDate><ToTxnDate>" + Ymd(to) + "</ToTxnDate></TxnDateRangeFilter>";
    void Ins(string sql, params (string, object)[] p) => QbmWriter.Exec(db, sql, p);
    static (string id, string name) Ref(XmlNode n, string path) => (T(n, path + "/ListID"), T(n, path + "/FullName"));
    readonly Dictionary<string, (string id, string name)> itemIncome = new(), itemExpense = new(), itemAsset = new();
    readonly Dictionary<string, string> itemKind = new();
    /// <summary>Each item's own average cost, as QuickBooks returned it on the item record. Empty when the company
    /// does not return one: a parent item carries no cost, and that is no cost, not zero.</summary>
    readonly Dictionary<string, double> itemCost = new();
    readonly HashSet<string> toldCost = new();
    readonly List<(string id, string name)> allAccounts = new();
    bool warnedTax, warnedTaxAcct;
    readonly HashSet<string> warnedNoCp = new();
    readonly HashSet<string> namedNoAccount = new();
    int noAccountLogged;
    string arId = "", arName = "", apId = "", apName = "";
    // The account QuickBooks itself uses for sales tax, found by its special type; never invented.
    string taxId = "", taxName = "";
    int noAccount = 0;
    // one probe per export, only if a register is refused: it separates "the report type is not accepted" from
    // "the account filter's value is not accepted", so the next build is not another guess
    bool probedRegister;
    int badTxns = 0;
    int subtotalSkipped = 0, costPosted = 0, costSkipped = 0;
    // Every document's receivables or payables amount, taken from QuickBooks' own general ledger rows instead of
    // summed from the item lines. Key: ledger type | ref number | date | party. The value is the signed movement on
    // the receivables or payables account, which is the figure QuickBooks posted for that document.
    readonly Dictionary<string, double> glDoc = new(StringComparer.Ordinal);
    bool glReady;
    int glUsed, glMissed, glChanged, repeatSkipped, glEmpty; double glMaxChange;

    public void Run()
    {
        var tx = db.BeginTransaction();
        log("الفترة: " + Ymd(from) + " — " + Ymd(to) + " (" + basis + ")");
        void Safe(string name, Action a) { try { a(); } catch (Exception ex) { log(name + " فشل: " + ex.Message); } }
        long Cnt(string sql, params (string, object)[] p) { using var c = db.CreateCommand(); c.CommandText = sql; foreach (var (k, v) in p) c.Parameters.AddWithValue(k, v); return (long)c.ExecuteScalar(); }
        void Rows(string label, string table) => log("  → " + label + ": " + Cnt("SELECT COUNT(*) FROM " + table) + " سجل");
        Safe("بيانات الشركة", Company); Safe("الحسابات", Accounts); Rows("الحسابات", "accounts"); Safe("العملاء", () => Parties("Customer", "customers")); Rows("العملاء", "customers"); Safe("الموردين", () => Parties("Vendor", "vendors")); Rows("الموردين", "vendors"); Safe("الأصناف", Items); Rows("الأصناف", "items");
        // The ledger comes first now: each document's own amount is read from QuickBooks' posted row rather than
        // summed from the lines it carries. If it cannot be pulled the export carries on and the lines are the total.
        PullGl();
        Txns("Invoice", "InvoiceQueryRq", "InvoiceRet", "customer", "<IncludeLineItems>true</IncludeLineItems>", "CustomerRef", "BalanceRemaining", 1, "credit", "AR");
        log("  → Invoice: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type=$t", ("$t", "Invoice")) + " حركة");
        Txns("Payment", "ReceivePaymentQueryRq", "ReceivePaymentRet", "customer", "", "CustomerRef", null, 0, "credit", "AR");
        log("  → Payment: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type=$t", ("$t", "Payment")) + " حركة");
        Txns("CreditMemo", "CreditMemoQueryRq", "CreditMemoRet", "customer", "<IncludeLineItems>true</IncludeLineItems>", "CustomerRef", "CreditRemaining", -1, "debit", "AR");
        log("  → CreditMemo: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type=$t", ("$t", "CreditMemo")) + " حركة");
        Txns("SalesReceipt", "SalesReceiptQueryRq", "SalesReceiptRet", "customer", "<IncludeLineItems>true</IncludeLineItems>", "CustomerRef", null, 0, "credit", "DEPOSIT");
        log("  → SalesReceipt: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type=$t", ("$t", "SalesReceipt")) + " حركة");
        if (QbAtLeast(qb, 12.0)) Txns("RefundReceipt", "RefundReceiptQueryRq", "RefundReceiptRet", "customer", "<IncludeLineItems>true</IncludeLineItems>", "CustomerRef", null, 0, "debit", "REFUND");
        else log("إشعار الاسترداد محتاج qbXML 12.0 والجلسة شغالة على " + qb.Version + " — اتخطّى.");
        log("  → RefundReceipt: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type=$t", ("$t", "RefundReceipt")) + " حركة");
        Txns("Bill", "BillQueryRq", "BillRet", "vendor", "<IncludeLineItems>true</IncludeLineItems>", "VendorRef", "OpenAmount", 1, "debit", "AP", true);
        log("  → Bill: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type=$t", ("$t", "Bill")) + " حركة");
        Txns("VendorCredit", "VendorCreditQueryRq", "VendorCreditRet", "vendor", "<IncludeLineItems>true</IncludeLineItems>", "VendorRef", "OpenAmount", 1, "credit", "AP", true);
        log("  → VendorCredit: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type=$t", ("$t", "VendorCredit")) + " حركة");
        Txns("BillPayment", "BillPaymentCheckQueryRq", "BillPaymentCheckRet", "vendor", "", "PayeeEntityRef", null, 0, "debit", "AP");
        log("  → BillPayment: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type=$t", ("$t", "BillPayment")) + " حركة");
        Txns("Check", "CheckQueryRq", "CheckRet", "", "<IncludeLineItems>true</IncludeLineItems>", "PayeeEntityRef", null, 0, "debit", "ACCOUNT", true);
        log("  → Check: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type=$t", ("$t", "Check")) + " حركة");
        Txns("CreditCardCharge", "CreditCardChargeQueryRq", "CreditCardChargeRet", "", "<IncludeLineItems>true</IncludeLineItems>", "PayeeEntityRef", null, 0, "debit", "ACCOUNT", true);
        log("  → CreditCardCharge: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type=$t", ("$t", "CreditCardCharge")) + " حركة");
        Txns("CreditCardCredit", "CreditCardCreditQueryRq", "CreditCardCreditRet", "", "<IncludeLineItems>true</IncludeLineItems>", "PayeeEntityRef", null, 0, "credit", "ACCOUNT", true);
        log("  → CreditCardCredit: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type=$t", ("$t", "CreditCardCredit")) + " حركة");
        Deposits(); Transfers(); InventoryAdjustments();
        Journals(); log("  → JournalEntry: " + Cnt("SELECT COUNT(*) FROM transactions WHERE type='JournalEntry'") + " قيد");
        log(badTxns == 0
            ? "  → كل حركة سطورها متوازنة مع إجماليها."
            : "⚠ " + badTxns + " حركة سطورها مش متوازنة مع إجماليها (اللي فوق بالاسم) — دي مشكلة في قراءة سطور الحركة، مش في كويك بوكس.");
        log("  → سطور الحركات المحفوظة في الملف (كل الأنواع): " + Cnt("SELECT COUNT(*) FROM txn_lines") + " سطر" + (noAccount > 0 ? "، منها " + noAccount + " سطر من غير حساب معروف" : "") + (skipped > 0 ? "، واستُبعد " + skipped + " سطر مش قابل للترحيل (زي سطور الإجمالي)" : ""));
        log("  → أرقام المستندات: من دفتر الأستاذ " + glUsed + "، من غير مطابقة " + glMissed + "، اتغير رقمها عن النسخة اللي فاتت " + glChanged +
            (glMaxChange > 0 ? " (أكبر تغيير " + glMaxChange.ToString("N2", CultureInfo.InvariantCulture) + ")" : "") +
            "، وسطور إجمالي مكررة اتشالت: " + repeatSkipped + "، وحركات من غير رقم (مفيش سطر مطابق) سايبة فاضية: " + glEmpty);
        Reports();
        ReportsMonthly();
        GlBalances();
        Reconcile();
        if (Cnt("SELECT COUNT(*) FROM accounts") == 0) log("⚠ تحذير: لا توجد حسابات في الملف — التصدير غير مكتمل.");
        tx.Commit();
    }

    void Company()
    {
        log("بيانات الشركة…");
        var meta = new Dictionary<string, string> { ["format_version"] = "1", ["source"] = "QuickBooks Desktop (qbXML " + qb.Version + ")", ["company_file"] = Path.GetFileName(qb.CompanyFile),
            ["export_date"] = DateTime.Now.ToString("s"), ["period_from"] = Ymd(from), ["period_to"] = Ymd(to), ["basis"] = basis, ["currency"] = "", ["currency_symbol"] = "", ["exporter"] = "QB MOBILE " + Version };
        try
        {
            var c = qb.QuerySimple("CompanyQueryRq", "CompanyRet").First();
            meta["company_name"] = T(c, "CompanyName"); meta["phone"] = T(c, "Phone");
            meta["address"] = string.Join("، ", new[] { "Addr1", "Addr2", "City", "State", "Country" }.Select(k => T(c, "Address/" + k)).Where(s => s != ""));
            var fy = T(c, "FirstMonthFiscalYear"); if (fy != "") meta["fiscal_year_first_month"] = fy;
        }
        catch (Exception e) { meta["company_name"] = Path.GetFileNameWithoutExtension(qb.CompanyFile); log("تعذّر قراءة بيانات الشركة: " + e.Message); }
        try { var p = qb.QuerySimple("PreferencesQueryRq", "PreferencesRet").First(); var h = T(p, "MultiCurrencyPreferences/HomeCurrencyRef/FullName"); if (h != "") meta["currency"] = h; } catch { }
        foreach (var kv in meta) Ins("INSERT INTO meta VALUES($k,$v)", ("$k", kv.Key), ("$v", kv.Value));
    }

    void Accounts()
    {
        log("دليل الحسابات…");
        foreach (var a in qb.QuerySimple("AccountQueryRq", "AccountRet", "<ActiveStatus>All</ActiveStatus>")) // no iterator: AccountQuery rejects it
        {
            var type = T(a, "AccountType"); var name = T(a, "FullName");
            Ins("INSERT OR REPLACE INTO accounts VALUES($i,$n,$nm,$t,$b,$bk)", ("$i", T(a, "ListID")), ("$n", T(a, "AccountNumber") is { Length: > 0 } s ? s : name), ("$nm", name), ("$t", type), ("$b", D(a, "Balance")), ("$bk", type == "Bank" ? 1 : 0));
            if (type == "AccountsReceivable") { arId = T(a, "ListID"); arName = name; }
            if (type == "AccountsPayable") { apId = T(a, "ListID"); apName = name; }
            if (T(a, "*[local-name()='SpecialAccountType']") == "SalesTaxPayable") { taxId = T(a, "ListID"); taxName = name; }
            allAccounts.Add((T(a, "ListID"), name));
        }
    }

    void Parties(string kind, string table)
    {
        log(kind == "Customer" ? "العملاء…" : "الموردين…");
        foreach (var c in qb.Query(kind + "QueryRq", kind + "Ret", "<ActiveStatus>All</ActiveStatus>"))
        {
            var addr = string.Join("، ", new[] { "Addr1", "Addr2", "City" }.Select(k => T(c, "BillAddress/" + k)).Where(x => x != ""));
            if (addr == "") addr = string.Join("، ", new[] { "Addr1", "Addr2", "City" }.Select(k => T(c, "VendorAddress/" + k)).Where(x => x != ""));
            Ins("INSERT OR REPLACE INTO " + table + " VALUES($i,$n,$p,$a,$b)", ("$i", T(c, "ListID")), ("$n", T(c, "FullName") is { Length: > 0 } f ? f : T(c, "Name")), ("$p", T(c, "Phone")), ("$a", addr), ("$b", D(c, "Balance")));
        }
    }

    void Items()
    {
        log("الأصناف…");
        var diag = new List<string>();
        try
        {
            foreach (var it in qb.Query("ItemQueryRq", "*[starts-with(local-name(),'Item') and ListID]", "<ActiveStatus>All</ActiveStatus>"))
            {
                var kind = it.Name.Replace("Item", "").Replace("Ret", "");
                // three inventory items are enough to answer whether this company returns a cost, and nothing here
                // reaches the database or the file: it is written to the diagnostic text beside the export
                if (kind == "Inventory" && diag.Count < 3) diag.Add(DiagItem(it));
                var id = T(it, "ListID");
                // The account a line falls back to when the line itself has no AccountRef. The element name differs by
                // item type: service/non-inventory/other-charge use SalesOrPurchase or SalesAndPurchase, inventory
                // items carry IncomeAccountRef/COGSAccountRef/AssetAccountRef directly, discounts carry AccountRef.
                var income = Ref(it, "SalesOrPurchase/AccountRef");
                if (income.id == "" && income.name == "") income = Ref(it, "SalesAndPurchase/IncomeAccountRef");
                if (income.id == "" && income.name == "") income = Ref(it, "IncomeAccountRef");
                var expense = Ref(it, "SalesAndPurchase/ExpenseAccountRef");
                if (expense.id == "" && expense.name == "") expense = Ref(it, "COGSAccountRef");
                if (income.id == "" && income.name == "" && kind == "Discount") income = Ref(it, "AccountRef");
                var asset = Ref(it, "AssetAccountRef");
                var vendor = Ref(it, "PrefVendorRef");
                var avgCost = D(it, "AverageCost");
                Ins("INSERT OR REPLACE INTO items VALUES($i,$n,$t,$p,$q,$ii,$in,$ei,$en,$ai,$an,$vi,$vn,$c)", ("$i", id), ("$n", T(it, "FullName")), ("$t", kind == "Service" ? "Service" : kind == "Inventory" ? "Inventory" : kind),
                    ("$p", D(it, "SalesPrice") != 0 ? D(it, "SalesPrice") : D(it, "SalesOrPurchase/Price")), ("$q", D(it, "QuantityOnHand")),
                    ("$ii", income.id), ("$in", income.name), ("$ei", expense.id), ("$en", expense.name), ("$ai", asset.id), ("$an", asset.name), ("$vi", vendor.id), ("$vn", vendor.name), ("$c", avgCost));
                if (id != "")
                {
                    if (income.id != "" || income.name != "") itemIncome[id] = income;
                    if (expense.id != "" || expense.name != "") itemExpense[id] = expense;
                    if (asset.id != "" || asset.name != "") itemAsset[id] = asset;
                    if (id != "") itemKind[id] = kind;
                    if (id != "" && avgCost > 0) itemCost[id] = avgCost;
                }
            }
        }
        catch (Exception e) { log("الأصناف غير متاحة: " + e.Message); }
        WriteItemDiag(diag);
    }

    /// <summary>The field paths of one item, as the response actually carried them.</summary>
    static IEnumerable<string> FieldPaths(XmlNode n, string prefix = "")
    {
        foreach (XmlNode c in n.ChildNodes)
        {
            if (c.NodeType != XmlNodeType.Element) continue;
            var p = prefix == "" ? c.LocalName : prefix + "/" + c.LocalName;
            yield return p;
            foreach (var q in FieldPaths(c, p)) yield return q;
        }
    }

    static string DiagItem(XmlNode it)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("==== " + it.LocalName + "  ListID=" + T(it, "ListID") + "  FullName=" + T(it, "FullName") + " ====");
        var paths = FieldPaths(it).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        sb.AppendLine("-- field names returned (" + paths.Count + ") --");
        foreach (var p in paths) sb.AppendLine("  " + p);
        foreach (var probe in new[] { "AverageCost", "PurchaseCost", "QuantityOnHand", "SalesPrice", "AssetAccountRef", "COGSAccountRef", "IncomeAccountRef" })
        {
            var hit = it.SelectSingleNode(".//*[local-name()='" + probe + "']");
            sb.AppendLine("-- " + probe + ": " + (hit == null ? "NOT RETURNED" : "returned [" + Enc.Fix(hit.InnerText) + "]"));
        }
        sb.AppendLine("-- raw XML --");
        sb.AppendLine(it.OuterXml);
        sb.AppendLine();
        return sb.ToString();
    }

    /// <summary>Writes the diagnostic beside the export and says in the log what it found. Never throws into the run.</summary>
    void WriteItemDiag(List<string> diag)
    {
        if (ItemDiagPath == "") return;
        try
        {
            var head = new System.Text.StringBuilder();
            head.AppendLine("QB MOBILE — تشخيص حقول الأصناف (للإرسال فقط، مش بيأثر على الملف المصدَّر)");
            head.AppendLine("qbXML المستخدم: " + qb.Version);
            head.AppendLine("الشركة: " + (qb.CompanyFile ?? ""));
            head.AppendLine("التاريخ: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            head.AppendLine("أصناف المخزون اللي اتفحصت: " + diag.Count);
            head.AppendLine();
            if (diag.Count == 0) head.AppendLine("مفيش أي صنف نوعه Inventory في الشركة دي، فمفيش حاجة تتفحص.");
            foreach (var d in diag) head.Append(d);
            File.WriteAllText(ItemDiagPath, head.ToString());
            var avg = diag.Count > 0 && diag.Any(d => d.Contains("-- AverageCost: returned"));
            var pur = diag.Count > 0 && diag.Any(d => d.Contains("-- PurchaseCost: returned"));
            log("  → تشخيص الأصناف: " + (diag.Count == 0 ? "مفيش أصناف مخزون" :
                (avg || pur ? "كويك بوكس بيرجّع تكلفة للصنف (" + (avg ? "AverageCost" : "") + (avg && pur ? " و" : "") + (pur ? "PurchaseCost" : "") + ")" :
                 "كويك بوكس مش بيرجّع أي تكلفة للصنف")) + " — التفاصيل في: " + ItemDiagPath);
        }
        catch (Exception e) { log("  → تعذّر حفظ تشخيص الأصناف: " + e.Message); }
    }

    /// <summary>Writes one transaction and its lines, and counts it if its own lines do not add up.</summary>
    void WriteTxn(string id, string type, string date, string refNo, string pk, string pid, string party, string memo, double amount, double open,
        string arApId, string arApName, string bankId, string bankName, Post post, string label)
    {
        Ins("INSERT OR REPLACE INTO transactions VALUES($i,$d,$t,$r,$pk,$pi,$pn,$m,$a,$o,$oi,$on,$bi,$bn)",
            ("$i", id), ("$d", date), ("$t", type), ("$r", refNo), ("$pk", pk), ("$pi", pid), ("$pn", party), ("$m", memo), ("$a", amount), ("$o", open),
            ("$oi", arApId), ("$on", arApName), ("$bi", bankId), ("$bn", bankName));
        var dr = post.Sum(x => x.side == "debit" ? x.amt : 0.0);
        var cr = post.Sum(x => x.side == "credit" ? x.amt : 0.0);
        if (Math.Abs(dr - cr) > 0.01)
        {
            badTxns++;
            if (badTxns <= 15)
                log("⚠ حركة مش متوازنة: " + type + " " + refNo + " " + party + " — مدين " + dr.ToString("N2") + " ودائن " + cr.ToString("N2") + "، الفرق " + (dr - cr).ToString("N2"));
        }
        int n = 0;
        foreach (var q in post)
        {
            if (q.aid == "" && q.aname == "" && q.cp == 0) noAccount++;
            Ins("INSERT INTO txn_lines VALUES($i,$n,$a,$d,$dr,$cr,$s,$am,$ai,$an,$ii,$in,$iii,$ian,$cp)",
                ("$i", id), ("$n", ++n), ("$a", q.aname), ("$d", q.desc), ("$dr", q.side == "debit" ? q.amt : 0.0), ("$cr", q.side == "credit" ? q.amt : 0.0),
                ("$s", q.side), ("$am", q.amt), ("$ai", q.aid), ("$an", q.aname), ("$ii", q.iid), ("$in", q.iname), ("$iii", q.iaid), ("$ian", q.ianame), ("$cp", q.cp));
        }
        _ = label;
    }

    /// <param name="openSign">+1: open balance as is; -1: negated (credit memo); 0: no open balance (payments, checks)</param>
    /// <param name="lineSide">The side the transaction's own item/expense lines are posted on.</param>
    /// <param name="cpKind">Which account is on the other side: AR, AP, DEPOSIT (money in), REFUND (money out), ACCOUNT (bank or card).</param>
    void Txns(string type, string rq, string ret, string partyKind, string extra, string partyRef, string openField, int openSign, string lineSide, string cpKind, bool purchase = false)
    {
        log(type + "…");
        try
        {
            foreach (var t in qb.Query(rq, ret, Range + extra))
            {
                var id = T(t, "TxnID");
                var amount = D(t, "TotalAmount"); if (amount == 0) amount = D(t, "Amount"); if (amount == 0) amount = D(t, "CreditAmount");
                var party = T(t, partyRef + "/FullName"); var pid = T(t, partyRef + "/ListID");
                var kind = partyKind;
                if (kind == "") { kind = party == "" ? "" : "vendor"; }
                var open = openField == null ? 0 : D(t, openField) * openSign;
                // The account on the other side of the posting. Only the refs this qbXML version actually carries are
                // read; where one is missing the single AR/AP account of the chart is used, and otherwise it stays
                // empty (never invented).
                var cp = cpKind switch
                {
                    "AR" => Ref(t, "ARAccountRef"),
                    "AP" => Ref(t, "APAccountRef"),
                    "DEPOSIT" => Ref(t, "DepositToAccountRef"),
                    "REFUND" => Ref(t, "RefundFromAccountRef"),
                    "ACCOUNT" => Ref(t, "AccountRef"),
                    _ => ("", "")
                };
                if (cp.Item1 == "" && cp.Item2 == "")
                {
                    if (cpKind == "AR") cp = (arId, arName);
                    else if (cpKind == "AP") cp = (apId, apName);
                    else if (!warnedNoCp.Contains(cpKind + type)) { warnedNoCp.Add(cpKind + type); log("⚠ " + type + ": مفيش حساب مقابل في الرد (" + cpKind + ")، فسطور الحركة هتتسجل من غير حساب مقابل."); }
                }
                var bank = type == "Payment" ? Ref(t, "DepositToAccountRef")
                    : type == "BillPayment" ? Ref(t, "BankAccountRef") : ("", "");
                var post = new Post();
                var taxSide = type == "Invoice" || type == "SalesReceipt" ? "credit" : "debit";
                var saleDoc = !purchase;
                // Only the item and expense lines of a transaction. Named explicitly, because the applied-to and
                // payment lines (ReceivePaymentLineRet, PaymentLineRet, AppliedCreditLineRet) also carry an Amount and
                // would otherwise post a second time.
                foreach (XmlNode l in t.SelectNodes(".//*[local-name()='InvoiceLineRet' or local-name()='CreditMemoLineRet' or local-name()='SalesReceiptLineRet' or local-name()='RefundReceiptLineRet' or local-name()='ExpenseLineRet' or local-name()='ItemLineRet']"))
                {
                    var amt = D(l, "Amount"); if (amt == 0) continue;
                    var iid = T(l, "ItemRef/ListID"); var iname = T(l, "ItemRef/FullName");
                    // a subtotal line repeats the lines above it: it is a display total, never a posting
                    if (iid != "" && itemKind.TryGetValue(iid, out var kLine) && kLine == "Subtotal") { subtotalSkipped++; continue; }
                    var (aid, aname) = Ref(l, "AccountRef");
                    var iaid = ""; var ianame = "";
                    // The account a line posts to depends on which family the document belongs to, not on which side it
                    // sits: a sale takes the item's income account (an invoice credits it, a credit memo debits it as a
                    // return) and a purchase takes the item's expense account. Reading it off the side put every credit
                    // memo line on the item's cost account and left the sales account of the return unposted.
                    var map = saleDoc ? itemIncome : itemExpense;
                    var other = saleDoc ? itemExpense : itemIncome;
                    if (iid != "" && map.TryGetValue(iid, out var ia)) { iaid = ia.id; ianame = ia.name; }
                    // A Service or Discount item carries only one of the two accounts. QuickBooks posts the line to the
                    // account the item does have, so the other one is tried before the line is called nameless.
                    else if (iid != "" && other.TryGetValue(iid, out var ib)) { iaid = ib.id; ianame = ib.name; }
                    var acctId = aid != "" ? aid : iaid; var acctName = aname != "" ? aname : ianame;
                    // An inventory item bought is an asset, not an expense: QuickBooks debits the item's asset account on
                    // a Bill and only hits the COGS account when the item sells. Using the expense account here left every
                    // inventory account at zero in the export while the balance sheet still carried the stock.
                    if (purchase && iid != "" && itemKind.TryGetValue(iid, out var ik) && ik == "Inventory" && itemAsset.TryGetValue(iid, out var asst))
                    {
                        acctId = asst.id; acctName = asst.name;
                    }
                    var desc0 = T(l, "Desc") is { Length: > 0 } d0 ? d0 : T(l, "Memo");
                    if (acctId == "" && acctName == "")
                    {
                        if (iid == "" && iname == "")
                        {
                            // No item and no account: on this company's invoices these are the "الاجمالي" subtotal lines,
                            // which repeat the invoice total. Posting them would double every invoice.
                            noAccount++; skipped++;
                            if (noAccountLogged < 10) { noAccountLogged++; log("⚠ سطر من غير حساب: " + type + " " + T(t, "RefNumber") + " " + party + " — " + amt.ToString("N2") + (desc0 == "" ? "" : " · " + desc0)); }
                            continue;
                        }
                        // A line with no account whose amount is exactly the running sum of the accounted lines above
                        // it is a subtotal QuickBooks prints inside the document, not a posting. Posting it doubled
                        // every invoice it appears on. The count is logged so the next export can show it at zero.
                        var runSum = post.Where(x => x.cp == 0 && x.side == lineSide).Sum(x => x.amt);
                        if (runSum > 0.005 && Math.Abs(amt - runSum) <= 0.005) { repeatSkipped++; continue; }
                        // An item line with no account behind it is still a real posting: QuickBooks put it somewhere and
                        // the GL shows it. Dropping it shrank the transaction and left the other side short, so it is kept
                        // and named after its item instead.
                        acctName = "بدون حساب — " + (iname != "" ? iname : desc0);
                        if (namedNoAccount.Add(type)) log("⚠ " + type + ": فيه سطور بنود مالهاش حساب في الرد، اتسجلت باسم البند بدل ما تتشال (عشان الحركة تفضل بكاملها). أول بند: " + acctName);
                    }
                    post.Add((lineSide, amt, acctId, acctName, iid, iname, iaid, ianame, desc0, 0));
                    // The cost side of an inventory sale is NOT written here. It used to be, as quantity times the
                    // item's average cost, and that is a figure the exporter computed rather than one QuickBooks
                    // posted. His rule: no computed figure anywhere in the file. What the invoice carries is what
                    // QuickBooks returned for it; the cost of sales is in the general ledger report, which is where
                    // every statement figure comes from.
                }
                // QuickBooks does not always return the header total: on this company's qbXML 11.0 response TotalAmount and
                // Amount are both empty on every InvoiceRet and BillRet, which left every invoice and bill with a zero
                // counterpart line and an unbalanced book. The transaction total is therefore taken from the lines
                // themselves when the header has none.
                // No total on the response: the amount is NOT summed from the lines any more. It comes from the
                // ledger row for this document, and if the ledger has no row that identifies it the amount stays
                // empty and the document is counted. A figure the exporter computed is a figure he did not ask for.
                // Sales tax is not a line of the transaction in qbXML: InvoiceRet, CreditMemoRet, SalesReceiptRet and
                // RefundReceiptRet carry it as a header SalesTaxTotal with the tax item. Without this line the
                // transaction's own lines do not add up to its total (a 427,140 credit memo against 374,220 of income).
                var taxAmt = D(t, "*[local-name()='SalesTaxTotal']");
                if (taxAmt > 0.004)
                {
                    var netLines = post.Where(x => x.cp == 0).Sum(x => lineSide == "credit" ? (x.side == "credit" ? x.amt : -x.amt) : (x.side == "debit" ? x.amt : -x.amt));
                    var missing = amount - netLines;
                    if (Math.Abs(missing - taxAmt) > 0.05)
                    {
                        if (!warnedTax)
                        {
                            warnedTax = true;
                            log("⚠ حركة فيها ضريبة مبيعات " + taxAmt.ToString("N2") + " والفرق بين إجماليها وسطورها " + missing.ToString("N2") + " — مش هتتسجل كسطر، والحركة هتظهر في سطورها مش متوازنة.");
                        }
                        taxAmt = 0;
                    }
                    if (taxAmt > 0.004)
                    {
                        var taxItem = T(t, "*[local-name()='ItemSalesTaxRef']/*[local-name()='FullName']");
                        var tid = taxId; var tname = taxName;
                        if (tid == "" && taxItem != "")
                        {
                            var byName = allAccounts.FirstOrDefault(x => x.name == taxItem || x.name.EndsWith(":" + taxItem));
                            if (byName.id != null) { tid = byName.id; tname = byName.name; }
                        }
                        if (tid == "" && taxItem != "" && !warnedTaxAcct)
                        {
                            warnedTaxAcct = true;
                            log("⚠ كويك بوكس مرجّعش حساب ضريبة المبيعات في دليل الحسابات؛ سطور الضريبة هتتسجل باسم بند الضريبة (" + taxItem + ") من غير حساب، والبرنامج في التطبيق هيعدّها سطور من غير حساب.");
                        }
                        if (tid == "" && taxItem == "" && !warnedTaxAcct) { warnedTaxAcct = true; log("⚠ حركة فيها ضريبة مبيعات ومفيش بند ضريبة في الرد؛ الضريبة هتتسجل باسم «ضريبة مبيعات» من غير حساب."); }
                        if (tname == "") tname = taxItem != "" ? taxItem : "ضريبة مبيعات";
                        post.Add((taxSide, taxAmt, tid, tname, "", "", "", "", "ضريبة مبيعات", 0));
                    }
                }
                // The other side must equal what this transaction actually posts. A header total that leaves the tax out,
                // or a remaining balance on a partly applied credit memo, made the two sides differ by exactly the part
                // it left out. The lines are the truth here, so the counterpart follows them.
                // The amount on the voucher is QuickBooks' own posted figure, read from the ledger row for this
                // document, and not a sum of the lines we happened to read: a document can carry a subtotal line, and
                // summing it overstated the invoice. Only a row that identifies this document uniquely is used; where
                // the ledger carries two documents under the same number and date, the lines are what is left.
                var glKey = LedgerType(type) + "|" + T(t, "RefNumber").Trim() + "|" + D10(T(t, "TxnDate")) + "|" + party.Trim();
                var fromGl = false;
                if (glReady && glDoc.TryGetValue(glKey, out var glAmt) && Math.Abs(glAmt) > 0.005)
                {
                    var was = amount;
                    amount = Math.Abs(glAmt);
                    fromGl = true; glUsed++;
                    if (Math.Abs(was - amount) > 0.005) { glChanged++; glMaxChange = Math.Max(glMaxChange, Math.Abs(was - amount)); }
                }
                else glMissed++;
                if (Math.Abs(amount) < 0.005)
                {
                    // no header total and no ledger row: left empty rather than computed, and counted
                    amount = 0; glEmpty++;
                    if (toldNoTotal.Add(type)) log("  → " + type + ": حركة من غير إجمالي في رد qbXML ومن غير سطر في دفتر الأستاذ — رقمها سايب فاضي مش محسوب (زي " + T(t, "RefNumber") + ").");
                }
                // The other side of the posting: always the opposite side of the transaction's own lines.
                var cpSide = lineSide == "credit" ? "debit" : "credit";
                var cpLabel = cpKind == "AR" ? "مدينون" : cpKind == "AP" ? "دائنون" : "النقدية/البنك";
                switch (type)
                {
                    case "Payment":
                        post.Add(("debit", amount, bank.Item1, bank.Item2, "", "", "", "", "الطرف المقابل — النقدية/البنك", 1));
                        post.Add(("credit", amount, cp.Item1, cp.Item2, "", "", "", "", "الطرف المقابل — مدينون", 1));
                        break;
                    case "BillPayment":
                        post.Add(("debit", amount, cp.Item1, cp.Item2, "", "", "", "", "الطرف المقابل — دائنون", 1));
                        post.Add(("credit", amount, bank.Item1, bank.Item2, "", "", "", "", "الطرف المقابل — النقدية/البنك", 1));
                        break;
                    default:
                        post.Add((cpSide, amount, cp.Item1, cp.Item2, "", "", "", "", "الطرف المقابل — " + cpLabel, 1));
                        break;
                }
                WriteTxn(id, type, T(t, "TxnDate"), T(t, "RefNumber"), kind, pid, party, T(t, "Memo"), amount, open,
                    cp.Item1, cp.Item2, bank.Item1, bank.Item2, post, type);
            }
        }
        catch (Exception e) { log(type + " غير متاح: " + e.Message); }
    }

    /// <summary>A deposit moves money into the bank: one debit to the bank, and a credit for every line it carries
    /// (a customer payment taken out of the account it was received into, or an account such as interest).</summary>
    void Deposits()
    {
        log("الإيداعات…");
        try
        {
            foreach (var t in qb.Query("DepositQueryRq", "DepositRet", Range + "<IncludeLineItems>true</IncludeLineItems>"))
            {
                var id = T(t, "TxnID");
                var res = DepositPost.Build(t, pay =>
                {
                    using var cmd = db.CreateCommand();
                    cmd.CommandText = "SELECT bank_id,bank_name FROM transactions WHERE id=$i";
                    cmd.Parameters.AddWithValue("$i", pay);
                    using var r = cmd.ExecuteReader();
                    if (r.Read())
                    {
                        var bid = r.IsDBNull(0) ? "" : r.GetString(0); var bnm = r.IsDBNull(1) ? "" : r.GetString(1);
                        if (bid != "" || bnm != "") return (bid, bnm);
                    }
                    return ("", "");
                }, Enc.Fix);
                foreach (var w in res.Warnings) log("⚠ إيداع " + id + ": " + w);
                var post = new Post();
                foreach (var l in res.Lines) post.Add((l.Side, l.Amount, l.AccountId, l.AccountName, "", "", "", "", l.Desc, l.Counterpart));
                WriteTxn(id, "Deposit", T(t, "TxnDate"), "", "", "", "", T(t, "Memo"), res.Total, 0, "", "", res.BankId, res.BankName, post, "Deposit");
            }
        }
        catch (Exception e) { log("الإيداعات غير متاحة: " + e.Message); }
    }

    /// <summary>A transfer has two sides and no lines: debit the account the money went to, credit the one it left.</summary>
    void Transfers()
    {
        log("التحويلات بين الحسابات…");
        if (!QbAtLeast(qb, 12.0))
        { log("التحويلات محتاجة qbXML 12.0 والجلسة شغالة على " + qb.Version + " — اتخطّت."); return; }
        try
        {
            foreach (var t in qb.Query("TransferQueryRq", "TransferRet", Range))
            {
                var amt = D(t, "Amount");
                var from = Ref(t, "FromAccountRef"); var to = Ref(t, "ToAccountRef");
                var post = new Post
                {
                    ("debit", amt, to.Item1, to.Item2, "", "", "", "", "الطرف المقابل — " + to.Item2, 1),
                    ("credit", amt, from.Item1, from.Item2, "", "", "", "", "الطرف المقابل — " + from.Item2, 1)
                };
                WriteTxn(T(t, "TxnID"), "Transfer", T(t, "TxnDate"), "", "", "", "", T(t, "Memo"), amt, 0, "", "", to.Item1, to.Item2, post, "Transfer");
            }
        }
        catch (Exception e) { log("التحويلات غير متاحة: " + e.Message); }
    }

    void Journals()
    {
        log("قيود اليومية…");
        try
        {
            foreach (var j in qb.Query("JournalEntryQueryRq", "JournalEntryRet", Range + "<IncludeLineItems>true</IncludeLineItems>"))
            {
                var id = T(j, "TxnID"); int n = 0;
                var lines = new List<(string aid, string aname, string d, double dr, double cr)>();
                foreach (XmlNode l in j.SelectNodes("JournalDebitLine")) lines.Add((T(l, "AccountRef/ListID"), T(l, "AccountRef/FullName"), T(l, "Memo"), D(l, "Amount"), 0));
                foreach (XmlNode l in j.SelectNodes("JournalCreditLine")) lines.Add((T(l, "AccountRef/ListID"), T(l, "AccountRef/FullName"), T(l, "Memo"), 0, D(l, "Amount")));
                // A journal entry has no total on the response. Its amount is the ledger's own figure for it, and
                // when the ledger has no row the amount stays empty instead of being summed from the lines.
                var jkey = "General Journal|" + T(j, "RefNumber").Trim() + "|" + D10(T(j, "TxnDate")) + "|";
                var total = 0.0;
                if (glReady && glDoc.TryGetValue(jkey, out var jgl) && Math.Abs(jgl) > 0.005) { total = Math.Abs(jgl); glUsed++; }
                else { glEmpty++; if (toldNoTotal.Add("JournalEntry")) log("  → قيد يومية من غير سطر مطابق في دفتر الأستاذ — رقمه سايب فاضي مش محسوب."); }
                Ins("INSERT OR REPLACE INTO transactions VALUES($i,$d,'JournalEntry',$r,'','','',$m,$a,0,'','','','')", ("$i", id), ("$d", T(j, "TxnDate")), ("$r", T(j, "RefNumber")), ("$m", T(j, "Memo")), ("$a", total));
                foreach (var l in lines)
                {
                    var aid = l.aid; var aname = l.aname;
                    if (aid == "" && aname != "")
                    {
                        var hit = allAccounts.FirstOrDefault(x => string.Equals(x.name.Trim(), aname.Trim(), StringComparison.OrdinalIgnoreCase));
                        if (hit.id != null) aid = hit.id;
                    }
                    if (aid == "" && aname == "")
                    {
                        noAccount++;
                        if (noAccountLogged < 10) { noAccountLogged++; log("⚠ سطر قيد من غير حساب: " + T(j, "RefNumber") + " — " + (l.dr != 0 ? l.dr : l.cr).ToString("N2") + (l.d == "" ? "" : " · " + l.d)); }
                    }
                    Ins("INSERT INTO txn_lines VALUES($i,$n,$a,$d,$dr,$cr,$s,$am,$ai,$an,'','','','',0)", ("$i", id), ("$n", ++n), ("$a", l.aname), ("$d", l.d), ("$dr", l.dr), ("$cr", l.cr),
                        ("$s", l.dr != 0 ? "debit" : "credit"), ("$am", l.dr != 0 ? l.dr : l.cr), ("$ai", aid), ("$an", aname));
                }
            }
        }
        catch (Exception e) { log("قيود اليومية غير متاحة: " + e.Message); }
    }

    /// <summary>Debit-normal account types: for these QuickBooks' balance carries the same sign as debit minus credit.
    /// Every other type (liabilities, equity, income) is credit-normal and must be flipped before comparing.</summary>
    static bool IsDebitNature(string type) => type is "Bank" or "AccountsReceivable" or "OtherCurrentAsset" or "FixedAsset"
        or "OtherAsset" or "CostOfGoodsSold" or "Expense" or "OtherExpense";

    static bool QbAtLeast(QbSession qb, double v) => double.TryParse(qb.Version, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && x >= v;

    /// <summary>Compares each account's derived balance (debit minus credit over the exported lines) with the balance
    /// QuickBooks reports for that account. It only logs; a difference means a line could not be resolved, or a
    /// transaction type is not exported, and it is better to see the count than to trust a silent number.</summary>
    void Reconcile()
    {
        try
        {
            var diffs = new List<string>(); int same = 0, total = 0; double gapTotal = 0;
            var off = new List<(string id, string name, string type, double gap)>();
            // the GL closing balance is what a client is shown, so that is what the derived figure is compared with
            var gl = new Dictionary<string, double>(StringComparer.Ordinal);   // by account id, natural direction
            try
            {
                using var g = db.CreateCommand();
                g.CommandText = "SELECT account_id, closing FROM gl_balances";
                using var gr = g.ExecuteReader();
                while (gr.Read()) gl[gr.GetString(0)] = gr.GetDouble(1);
            }
            catch { }
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT a.id, a.name, a.type, a.balance, COALESCE(SUM(l.debit),0)-COALESCE(SUM(l.credit),0) FROM accounts a LEFT JOIN txn_lines l ON (l.account_id=a.id OR (l.account_id IS NULL AND l.account_name=a.name)) GROUP BY a.id, a.name, a.type, a.balance";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                total++;
                var aid = r.GetString(0); var name = r.GetString(1); var atype = r.GetString(2); var bal = r.GetDouble(3); var calc = r.GetDouble(4);
                // QuickBooks states a credit-normal account as positive when it is in credit, so the derived
                // debit-minus-credit has to be flipped before the two are compared
                var nat = IsDebitNature(atype) ? calc : -calc;
                var target = gl.TryGetValue(aid, out var gc) ? gc : bal;   // GL first, then the account's own balance
                if (Math.Abs(target - nat) <= 1.0) same++;
                else
                {
                    gapTotal += target - nat;
                    diffs.Add(name + " (" + (target - nat).ToString("0.00", CultureInfo.InvariantCulture) + ")");
                    off.Add((aid, name, atype, target - nat));
                }
            }
            log("مطابقة الأرصدة: " + same + " من " + total + " حساب رصيده من الحركات اللي في الملف يطابق رصيد كويك بوكس");
            if (diffs.Count > 0)
                log("  → حركات مش في الملف: " + string.Join("، ", diffs) + (total - same > diffs.Count ? "، وغيرها" : "") + " — إجمالي الفرق " + gapTotal.ToString("0.00", CultureInfo.InvariantCulture) + ".");
            // two diagnostics, log only: rows per voucher type against the ledger's own census, and for each account
            // that does not tie, which kind of voucher the difference came from. Nothing here changes a figure.
            try { RowsByType(); } catch (Exception e) { log("  → تعذّر تقسيم السطور على أنواع الحركات: " + e.Message); }
            foreach (var o in off) { try { SplitByType(o.id, o.name, o.type, o.gap); } catch (Exception e) { log("  → تعذّر تفصيل " + o.name + ": " + e.Message); } }
        }
        catch (Exception e) { log("تعذّرت مطابقة الأرصدة: " + e.Message); }
    }

    /// <summary>The voucher type QuickBooks prints in the ledger, for a type this file stores under its own name.</summary>
    static string LedgerType(string stored) => stored switch
    {
        "JournalEntry" => "General Journal",
        "VendorCredit" => "Credit",
        "BillPayment" => "Bill Pmt -Check",
        "CreditMemo" => "Credit Memo",
        "InventoryAdjustment" => "Inventory Adjust",
        "SalesReceipt" => "Sales Receipt",
        "RefundReceipt" => "Refund",
        "CreditCardCharge" => "CCard Charge",
        "CreditCardCredit" => "CCard Credit",
        _ => stored
    };

    /// <summary>Stored lines per voucher type against the ledger's own row census, so a type that is losing rows names
    /// itself in the log instead of being inferred from a balance that does not tie.</summary>
    void RowsByType()
    {
        var gl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using (var c = db.CreateCommand())
        {
            c.CommandText = "SELECT type, rows FROM gl_types";
            try { using var r = c.ExecuteReader(); while (r.Read()) gl[r.GetString(0)] = r.GetInt32(1); } catch { }
        }
        if (gl.Count == 0) return;
        var stored = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using (var c = db.CreateCommand())
        {
            c.CommandText = "SELECT t.type, COUNT(*) FROM txn_lines l JOIN transactions t ON t.id=l.txn_id GROUP BY t.type";
            using var r = c.ExecuteReader();
            while (r.Read()) stored[r.GetString(0)] = r.GetInt32(1);
        }
        var keys = new List<string>(gl.Keys);
        foreach (var kv in stored) { var g = LedgerType(kv.Key); if (!keys.Any(k => string.Equals(k, g, StringComparison.OrdinalIgnoreCase))) keys.Add(g); }
        var parts = new List<string>(); var exact = 0;
        foreach (var g in keys)
        {
            gl.TryGetValue(g, out var gr);
            var st = 0;
            foreach (var kv in stored) if (string.Equals(LedgerType(kv.Key), g, StringComparison.OrdinalIgnoreCase)) st += kv.Value;
            if (gr == st) { exact++; continue; }
            parts.Add(g + ": الملف " + st + " سطر، الدفتر " + gr + " سطر (" + (st - gr).ToString("+0;-0;0") + ")");
        }
        log("  → سطور الحركات مقابل دفتر الأستاذ لكل نوع: " + (parts.Count == 0 ? "كل الأنواع متطابقة (" + exact + " نوع)" : string.Join("، ", parts) + (exact > 0 ? " · ومتطابق: " + exact + " نوع" : "")));
    }

    /// <summary>For one account that does not tie: its movement split by voucher type, the ledger's side against the
    /// file's side, biggest difference first. QuickBooks' own rows on both sides; nothing is recomputed or adjusted.</summary>
    void SplitByType(string accId, string accName, string accType, double gap)
    {
        var sign = IsDebitNature(accType) ? 1.0 : -1.0;
        var gl = new Dictionary<string, (double net, int rows)>(StringComparer.OrdinalIgnoreCase);
        var rowsJson = "";
        using (var c = db.CreateCommand()) { c.CommandText = "SELECT rows FROM reports WHERE key='gl'"; var o = c.ExecuteScalar(); if (o != null && o != DBNull.Value) rowsJson = o.ToString(); }
        if (rowsJson != "")
        {
            var leaf = accName.Contains(':') ? accName.Substring(accName.LastIndexOf(':') + 1) : accName;
            foreach (var kv in GlParse.ByAccountType(rowsJson))
            {
                var b = kv.Key;
                if (!(string.Equals(b, accName, StringComparison.OrdinalIgnoreCase) || string.Equals(b, leaf, StringComparison.OrdinalIgnoreCase) || b.StartsWith(leaf + " - ", StringComparison.OrdinalIgnoreCase))) continue;
                foreach (var t in kv.Value)
                {
                    gl.TryGetValue(t.Key, out var e);
                    gl[t.Key] = (e.net + t.Value.net, e.rows + t.Value.rows);
                }
            }
        }
        var file = new Dictionary<string, (double net, int rows)>(StringComparer.OrdinalIgnoreCase);
        using (var c = db.CreateCommand())
        {
            c.CommandText = "SELECT t.type, COALESCE(SUM(l.debit),0)-COALESCE(SUM(l.credit),0), COUNT(*) FROM txn_lines l JOIN transactions t ON t.id=l.txn_id " +
                            "WHERE (l.account_id=$a AND l.account_id<>'') OR (COALESCE(l.account_id,'')='' AND l.account_name=$n) GROUP BY t.type";
            c.Parameters.AddWithValue("$a", accId); c.Parameters.AddWithValue("$n", accName);
            using var r = c.ExecuteReader();
            while (r.Read()) file[r.GetString(0)] = (r.GetDouble(1) * sign, r.GetInt32(2));
        }
        var all = new List<string>(gl.Keys);
        foreach (var kv in file) { var g = LedgerType(kv.Key); if (!all.Any(k => string.Equals(k, g, StringComparison.OrdinalIgnoreCase))) all.Add(g); }
        var lines = new List<(double d, string txt)>();
        foreach (var g in all)
        {
            gl.TryGetValue(g, out var ge);
            var fe = (net: 0.0, rows: 0);
            foreach (var kv in file) if (string.Equals(LedgerType(kv.Key), g, StringComparison.OrdinalIgnoreCase)) fe = (fe.net + kv.Value.net, fe.rows + kv.Value.rows);
            var glNet = ge.net * sign;
            var d = glNet - fe.net;
            if (Math.Abs(d) <= 1.0) continue;
            lines.Add((d, g + " " + d.ToString("N2", CultureInfo.InvariantCulture) + " (الدفتر " + glNet.ToString("N2", CultureInfo.InvariantCulture) + " في " + ge.rows + " سطر، الملف " + fe.net.ToString("N2", CultureInfo.InvariantCulture) + " في " + fe.rows + " سطر)"));
        }
        if (lines.Count == 0) return;
        lines.Sort((a, b) => Math.Abs(b.d).CompareTo(Math.Abs(a.d)));
        var top = lines.Take(4).Select(x => x.txt);
        log("  → تفصيل " + accName + " (الفرق " + gap.ToString("N2", CultureInfo.InvariantCulture) + "): " + string.Join("، ", top) + (lines.Count > 4 ? "، و" + (lines.Count - 4) + " نوع كمان" : ""));
    }

    /// <summary>Inventory adjustments: the one voucher type whose lines this qbXML version returns with a money figure
    /// of their own. Each line carries ValueDifference, which is what QuickBooks itself posted, so the pair is written
    /// from that number and never from a quantity times a cost. The other side is the account the adjustment names.
    /// This is not a guess: without it the inventory account carries every purchase and none of the stock corrections.</summary>
    void InventoryAdjustments()
    {
        log("تسويات المخزون…");
        try
        {
            int n = 0, wrote = 0, noValue = 0, noAsset = 0, noAccount = 0, unbalanced = 0;
            foreach (var t in qb.Query("InventoryAdjustmentQueryRq", "InventoryAdjustmentRet", Range + "<IncludeLineItems>true</IncludeLineItems>"))
            {
                n++;
                var id = T(t, "TxnID");
                var date = T(t, "TxnDate");
                var refNo = T(t, "RefNumber");
                var memo = T(t, "Memo");
                var (adId, adName) = Ref(t, "AccountRef");
                if (adId == "" && adName == "")
                {
                    noAccount++;
                    if (noAccount == 1) log("⚠ تسوية مخزون من غير حساب تسوية في الرد (" + refNo + " " + date + ") — مش هتترحّل، عشان الطرف التاني مالوش حساب.");
                    continue;
                }
                var post = new List<(string side, double amt, string aid, string aname, string iid, string iname, string iaid, string ianame, string desc, int cp)>();
                var moved = 0.0;
                foreach (XmlNode l in t.SelectNodes(".//*[local-name()='InventoryAdjustmentLineRet']"))
                {
                    var iid = T(l, "ItemRef/ListID"); var iname = T(l, "ItemRef/FullName");
                    var val = D(l, "ValueDifference");
                    if (Math.Abs(val) < 0.005) { noValue++; continue; }
                    if (!itemAsset.TryGetValue(iid, out var asst))
                    {
                        noAsset++;
                        if (noAsset == 1) log("⚠ تسوية مخزون فيها بند من غير حساب أصول (" + (iname == "" ? "بند من غير اسم" : iname) + ") — السطر ده مش هيترحّل.");
                        continue;
                    }
                    var amt = Math.Abs(val);
                    var invSide = val > 0 ? "debit" : "credit";   // stock up debits the asset, stock down credits it
                    var otherSide = val > 0 ? "credit" : "debit";
                    var desc = "تسوية مخزون" + (iname == "" ? "" : " — " + iname);
                    post.Add((invSide, amt, asst.id, asst.name, iid, iname, asst.id, asst.name, desc, 0));
                    post.Add((otherSide, amt, adId, adName, iid, iname, asst.id, asst.name, desc, 0));
                    moved += amt;
                }
                if (post.Count == 0) continue;
                if (Math.Abs(post.Sum(x => x.side == "debit" ? x.amt : -x.amt)) > 0.01) unbalanced++;
                Ins("INSERT OR REPLACE INTO transactions VALUES($i,$d,$t,$r,'','','',$m,$a,0,'','','','')",
                    ("$i", id), ("$d", date), ("$t", "InventoryAdjustment"), ("$r", refNo), ("$m", memo), ("$a", moved));
                int ln = 0;
                foreach (var q in post)
                    Ins("INSERT INTO txn_lines VALUES($i,$n,$a,$d,$dr,$cr,$s,$am,$ai,$an,$ii,$in,$iii,$ian,$cp)",
                        ("$i", id), ("$n", ++ln), ("$a", q.aname), ("$d", q.desc), ("$dr", q.side == "debit" ? q.amt : 0.0), ("$cr", q.side == "credit" ? q.amt : 0.0),
                        ("$s", q.side), ("$am", q.amt), ("$ai", q.aid), ("$an", q.aname), ("$ii", q.iid), ("$in", q.iname), ("$iii", q.iaid), ("$ian", q.ianame), ("$cp", q.cp));
                wrote++;
            }
            log("  → تسويات المخزون: كويك بوكس رجّع " + n + " حركة، اترحّل منهم " + wrote
                + (noValue > 0 ? "، و" + noValue + " سطر فرق قيمته صفر" : "")
                + (noAsset > 0 ? "، و" + noAsset + " سطر مفيش له حساب أصول" : "")
                + (noAccount > 0 ? "، و" + noAccount + " حركة من غير حساب تسوية" : "")
                + (unbalanced > 0 ? "، و" + unbalanced + " حركة سطورها مش متوازنة" : "") + ".");
        }
        catch (Exception e) { log("  → تسويات المخزون: كويك بوكس رفض الاستعلام (" + e.Message + ") — النوع ده مش هيبقى في الملف، والتطبيق هيسميه في التنبيه."); }
    }

    /// <summary>One balance per account out of the GL report. The GL is a report, so it is available at qbXML 11.0 even
    /// for the transaction types that cannot be queried there, and its closing balance is what the app shows next to
    /// QuickBooks' own reports. Values are stored in the account's natural direction, so nothing downstream has to
    /// remember which way the GL column points.</summary>
    void GlBalances()
    {
        try
        {
            string json = null;
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT rows FROM reports WHERE key='gl'";
                var o = cmd.ExecuteScalar();
                if (o != null && o != DBNull.Value) json = o.ToString();
            }
            if (string.IsNullOrWhiteSpace(json)) { log("  → دفتر الأستاذ: مفيش تقرير محفوظ، والأرصدة هتتجاب من قائمة الحسابات."); return; }
            var blocks = GlParse.Ordered(json);
            if (blocks.Count == 0) { log("  → دفتر الأستاذ: التقرير مفيهوش حسابات، والأرصدة هتتجاب من قائمة الحسابات."); return; }
            var chart = new List<(string id, string name, string type)>();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT id,name,type FROM accounts ORDER BY number, name";
                using var r = cmd.ExecuteReader();
                while (r.Read()) chart.Add((r.GetString(0), r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2)));
            }
            var rows = GlMatch.Match(chart, blocks, out var unmatched, out var missed);
            Ins("CREATE TABLE IF NOT EXISTS gl_balances(account_id TEXT PRIMARY KEY, name TEXT, opening REAL, closing REAL, rows INTEGER)");
            foreach (var m in rows)
            {
                Ins("INSERT OR REPLACE INTO gl_balances VALUES($i,$n,$o,$c,$r)", ("$i", m.Id), ("$n", m.Name),
                    ("$o", m.Opening), ("$c", m.Closing), ("$r", m.Rows));
            }
            // the voucher types the ledger carries, so the app can name a type the file has no rows for instead of
            // carrying a standing warning about types this company may never use
            try
            {
                var types = GlParse.Types(json);
                Ins("CREATE TABLE IF NOT EXISTS gl_types(type TEXT PRIMARY KEY, rows INTEGER)");
                foreach (var (t, n) in types) Ins("INSERT OR REPLACE INTO gl_types VALUES($t,$n)", ("$t", t), ("$n", n));
                log("  → أنواع الحركات في دفتر الأستاذ: " + string.Join("، ", types.Select(x => x.type + " (" + x.rows + ")")));
            }
            catch (Exception te) { log("  → تعذّر تسجيل أنواع حركات دفتر الأستاذ: " + te.Message); }
            log("  → أرصدة دفتر الأستاذ: " + rows.Count + " حساب اتطابق من " + blocks.Count + " بلوك في التقرير" +
                (unmatched > 0 ? "، و" + unmatched + " بلوك مش معروف في دليل الحسابات (" + string.Join("، ", missed) + ")" : "") + ".");
        }
        catch (Exception e) { log("  → أرصدة دفتر الأستاذ غير متاحة: " + e.Message); }
    }

    /// <summary>Every report he asked for, each defined once and asked for the period and then for each calendar month
    /// inside it, so a month is a report QuickBooks wrote, not a figure the app computes. Two rules hold across all of
    /// them: an as-of report (valuation, aging, party balances) takes a single ToReportDate and no report basis, because
    /// QuickBooks faults on a basis for those; the rest take the range and the basis the export was run with.</summary>
    (string key, string title, string rq, Func<DateTime, DateTime, string> inner)[] ReportDefs() => new (string, string, string, Func<DateTime, DateTime, string>)[]
    {
        ("pnl", "الأرباح والخسائر", "GeneralSummaryReportQueryRq", (a, b) => Summary("ProfitAndLossStandard", a, b, true)),
        ("bs", "الميزانية العمومية", "GeneralSummaryReportQueryRq", (a, b) => Summary("BalanceSheetStandard", a, b, true)),
        ("tb", "ميزان المراجعة", "GeneralSummaryReportQueryRq", (a, b) => Summary("TrialBalance", a, b, true)),
        ("sales_by_customer", "المبيعات حسب العميل", "GeneralSummaryReportQueryRq", (a, b) => Summary("SalesByCustomerSummary", a, b, true)),
        ("exp_by_vendor", "المشتريات حسب المورد", "GeneralSummaryReportQueryRq", (a, b) => Summary("ExpenseByVendorSummary", a, b, true)),
        ("ar_aging", "أعمار ديون العملاء", "AgingReportQueryRq", (a, b) => "<AgingReportType>ARAgingSummary</AgingReportType><ReportPeriod><ToReportDate>" + Ymd(b) + "</ToReportDate></ReportPeriod>"),
        ("ap_aging", "أعمار ديون الموردين", "AgingReportQueryRq", (a, b) => "<AgingReportType>APAgingSummary</AgingReportType><ReportPeriod><ToReportDate>" + Ymd(b) + "</ToReportDate></ReportPeriod>"),
        // the report he named: as-of, no basis, and its rows carry the item, its on-hand quantity, its average cost and
        // its asset value, which is what the items screen shows
        ("inv_val", "تقييم المخزون", "GeneralSummaryReportQueryRq", (a, b) => AsOf("InventoryValuationSummary", b)),
        // QuickBooks' own party balances, so a customer's balance is his document's figure and not a recomputation
        ("cust_bal", "رصيد العملاء", "GeneralSummaryReportQueryRq", (a, b) => AsOf("CustomerBalanceSummary", b)),
        ("vend_bal", "رصيد الموردين", "GeneralSummaryReportQueryRq", (a, b) => AsOf("VendorBalanceSummary", b)),
        ("gl", "دفتر الأستاذ العام", "GeneralDetailReportQueryRq", (a, b) => "<GeneralDetailReportType>GeneralLedger</GeneralDetailReportType><ReportPeriod><FromReportDate>" + Ymd(a) + "</FromReportDate><ToReportDate>" + Ymd(b) + "</ToReportDate></ReportPeriod><ReportBasis>" + basis + "</ReportBasis>"),
    };

    // Report types that refused SummarizeColumnsBy once are not sent it again: the retry told us the answer, so
    // asking thirteen more times is thirteen wasted round-trips on his machine.
    readonly HashSet<string> noSummarize = new(StringComparer.OrdinalIgnoreCase);

    string Summary(string type, DateTime a, DateTime b, bool withBasis) =>
        "<GeneralSummaryReportType>" + type + "</GeneralSummaryReportType><ReportPeriod><FromReportDate>" + Ymd(a) + "</FromReportDate><ToReportDate>" + Ymd(b) + "</ToReportDate></ReportPeriod>" +
        (noSummarize.Contains(type) ? "" : "<SummarizeColumnsBy>TotalOnly</SummarizeColumnsBy>") + (withBasis ? "<ReportBasis>" + basis + "</ReportBasis>" : "");

    /// <summary>A number as QuickBooks printed it in a report cell: thousands separators, a trailing minus, or
    /// parentheses for a negative.</summary>
    static double Num(string s)
    {
        var t = (s ?? "").Trim();
        if (t == "") return 0;
        var neg = t.StartsWith("(") && t.EndsWith(")");
        t = t.Trim('(', ')').Replace(",", "").Replace("\u00A0", "").Trim();
        if (!double.TryParse(t, NumberStyles.Any, CultureInfo.InvariantCulture, out var v)) return 0;
        return neg ? -v : v;
    }

    /// <summary>A date as QuickBooks printed it, in the one shape the ledger rows and the documents share.</summary>
    static string D10(string s)
    {
        var t = (s ?? "").Trim();
        if (t.Length >= 10 && t[4] == '-' && t[7] == '-') return t.Substring(0, 10);
        var n = NormDate(t);
        return n ?? t;
    }

    /// <summary>The report grid exactly as QuickBooks printed it: one title per column, one entry per ReportData row,
    /// cells placed by their colID. The ledger pull and every stored report read it through this one method.</summary>
    static (List<string> cols, List<List<string>> rows) Grid(XmlNode rep)
    {
        var cols = rep.SelectNodes("ColDesc").Cast<XmlNode>().Select(cd => cd.SelectNodes("ColTitle").Cast<XmlNode>().Select(x => Enc.Fix(x.Attributes["value"]?.Value ?? "")).LastOrDefault(s => s != "") ?? "").ToList();
        var rows = new List<List<string>>();
        foreach (XmlNode r in rep.SelectNodes("ReportData/*"))
        {
            var cells = new SortedDictionary<int, string>();
            foreach (XmlNode cd in r.SelectNodes("ColData")) cells[int.Parse(cd.Attributes["colID"].Value)] = Enc.Fix(cd.Attributes["value"]?.Value ?? "");
            var line = new List<string>(); for (int i = 1; i <= cols.Count; i++) line.Add(cells.TryGetValue(i, out var v) ? v : "");
            if (r.Name == "TextRow") { line = new List<string> { Enc.Fix(r.Attributes["value"]?.Value ?? "") }; while (line.Count < cols.Count) line.Add(""); }
            if (line.Any(x => x != "")) rows.Add(line);
        }
        if (cols.Count > 0 && cols[0] == "") cols[0] = "البند";
        return (cols, rows);
    }

    /// <summary>The general ledger, pulled before the documents: every document's own amount is read from QuickBooks'
    /// posted row on the receivables or payables account, so nothing on a voucher is a figure we computed.</summary>
    void PullGl()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        log("دفتر الأستاذ (قبل الحركات، لأرقام المستندات)…");
        try
        {
            var inner = "<GeneralDetailReportType>GeneralLedger</GeneralDetailReportType><ReportPeriod><FromReportDate>" + Ymd(from) +
                        "</FromReportDate><ToReportDate>" + Ymd(to) + "</ToReportDate></ReportPeriod><ReportBasis>" + basis + "</ReportBasis>";
            var doc = qb.Send("<GeneralDetailReportQueryRq>" + inner + "</GeneralDetailReportQueryRq>");
            var rep = doc.SelectSingleNode("//ReportRet") ?? throw new Exception("لم يرجع QuickBooks بيانات التقرير");
            var (cols, rows) = Grid(rep);
            log("  → تقرير دفتر الأستاذ العام: " + rows.Count + " سطر، في " + sw.Elapsed.TotalSeconds.ToString("0.0") + " ثانية");
            var sub = (rep.SelectSingleNode("*[local-name()='ReportSubtitle']")?.InnerText ?? "").Trim();
            var stamp = DateTime.Now.ToString("s");
            Ins("INSERT OR REPLACE INTO reports VALUES($k,$t,'ok',$n,$c,$r)", ("$k", "gl"), ("$t", "دفتر الأستاذ العام"),
                ("$n", "asof=" + Ymd(to) + "; pulled=" + stamp + (sub == "" ? "" : "; subtitle=" + sub)),
                ("$c", JsonSerializer.Serialize(cols)), ("$r", JsonSerializer.Serialize(rows)));
            Ins("INSERT OR REPLACE INTO meta VALUES($k,$v)", ("$k", "report_gl_asof"), ("$v", Ymd(to)));
            Ins("INSERT OR REPLACE INTO meta VALUES($k,$v)", ("$k", "report_gl_asof_src"), ("$v", "تاريخ نهاية الفترة المطلوبة (كويك بوكس مش بيرجّع الفترة في الرد)"));
            Ins("INSERT OR REPLACE INTO meta VALUES($k,$v)", ("$k", "report_gl_pulled_at"), ("$v", stamp));
            var arNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var apNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var c = db.CreateCommand())
            {
                c.CommandText = "SELECT name,type FROM accounts WHERE type IN ('AccountsReceivable','AccountsPayable')";
                using var r = c.ExecuteReader();
                while (r.Read()) (r.GetString(1) == "AccountsReceivable" ? arNames : apNames).Add(r.GetString(0));
            }
            // QuickBooks prints the account once, as the block's header row, and leaves the column empty on the rows
            // under it: the account in force is carried down the block.
            var cur = "";
            foreach (var row in rows)
            {
                var a0 = row[0].Trim();
                if (a0 != "") cur = a0;
                if (row.Count < 10) continue;
                if (row[1].Trim() == "" || row[2].Trim() == "") continue;
                if (!arNames.Contains(cur) && !apNames.Contains(cur)) continue;
                var key = row[1].Trim() + "|" + row[3].Trim() + "|" + D10(row[2]) + "|" + (row.Count > 5 ? row[5].Trim() : "");
                var mv = Num(row[8]) - Num(row[9]);
                glDoc[key] = glDoc.TryGetValue(key, out var prev) ? prev + mv : mv;
            }
            glReady = glDoc.Count > 0;
            log("  → أرقام المستندات من دفتر الأستاذ: " + glDoc.Count + " مفتاح (نوع|رقم|تاريخ|طرف)");
        }
        catch (Exception e)
        {
            log("  → دفتر الأستاذ مش متاح قبل الحركات: " + Enc.Fix(e.Message) + " — إجمالي كل مستند هيتجمع من سطوره.");
        }
    }

    string AsOf(string type, DateTime b) =>
        "<GeneralSummaryReportType>" + type + "</GeneralSummaryReportType><ReportPeriod><ToReportDate>" + Ymd(b) + "</ToReportDate></ReportPeriod>" +
        (noSummarize.Contains(type) ? "" : "<SummarizeColumnsBy>TotalOnly</SummarizeColumnsBy>");

    /// <summary>Every bank/cash account in his chart: the cash register is one report per account, so حركة الخزينة is
    /// the register QuickBooks prints for that account and not a list the app assembles from postings.</summary>
    List<(string id, string name)> CashAccounts()
    {
        var list = new List<(string, string)>();
        try
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT id, name FROM accounts WHERE is_bank=1 ORDER BY number, name";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add((r.GetString(0), r.GetString(1)));
        }
        catch (Exception e) { log("  → حركة الخزينة: تعذّر قراءة حسابات الخزينة (" + e.Message + ")."); }
        return list;
    }

    /// <summary>QuickBooks' Transaction Detail by Account for one account, over a range: the register, row by row.</summary>
    /// <summary>The register for one account. The filter names the account by its ListID: the account name is Arabic,
    /// and every other request this program sends is plain ASCII, so the name is the one thing in a request that could
    /// arrive at QuickBooks in the wrong encoding. A ListID is ASCII and identifies the account exactly.</summary>
    string Register(string id, string account, DateTime a, DateTime b) =>
        "<GeneralDetailReportType>TxnDetailByAccount</GeneralDetailReportType><ReportPeriod><FromReportDate>" + Ymd(a) +
        "</FromReportDate><ToReportDate>" + Ymd(b) + "</ToReportDate></ReportPeriod><ReportAccountFilter>" +
        (id != "" ? "<ListID>" + System.Security.SecurityElement.Escape(id) + "</ListID>"
                  : "<FullName>" + System.Security.SecurityElement.Escape(account) + "</FullName>") + "</ReportAccountFilter>";

    /// <summary>When a register is refused, ask the same report type once with a pure-ASCII account filter
    /// (AccountTypeFilter=Bank) over the last week of the range. If that answer comes back, the report type and the
    /// filter element are both accepted at this version and only the filter's value is the problem. If it is refused
    /// too, the report type itself is what 11.0 will not run, and the filter is innocent. Log only: nothing stored.</summary>
    void RegisterProbe()
    {
        probedRegister = true;
        var pa = to.AddDays(-6); if (pa < from) pa = from;
        try
        {
            var doc = qb.Send("<GeneralDetailReportQueryRq><GeneralDetailReportType>TxnDetailByAccount</GeneralDetailReportType>" +
                "<ReportPeriod><FromReportDate>" + Ymd(pa) + "</FromReportDate><ToReportDate>" + Ymd(to) + "</ToReportDate></ReportPeriod>" +
                "<ReportAccountFilter><AccountTypeFilter>Bank</AccountTypeFilter></ReportAccountFilter></GeneralDetailReportQueryRq>");
            var ret = doc.SelectSingleNode("//ReportRet");
            var n = ret?.SelectNodes("ReportData/*")?.Count ?? 0;
            log("  → بروفة السبب: نفس التقرير بفلتر نوع الحساب Bank (كله إنجليزي) نجح، " + n + " سطر. يعني نوع التقرير والفلتر مقبولين في نسخته، والمشكلة في قيمة الفلتر وحدها.");
        }
        catch (Exception e2)
        {
            log("  → بروفة السبب: نفس التقرير بفلتر نوع الحساب Bank (كله إنجليزي) فشل كذلك: " + Enc.Fix(e2.Message) + ". يعني نوع التقرير TxnDetailByAccount نفسه هو المرفوض في 11.0، والفلتر بريء.");
        }
    }

    /// <summary>Every report this export asks QuickBooks for, for one range: the twelve reports and a register per cash
    /// account. One list, so the period run and the monthly run can never ask for different things.</summary>
    List<(string key, string title, string rq, string inner)> Jobs(DateTime a, DateTime b)
    {
        var list = ReportDefs().Select(d => (d.key, d.title, d.rq, d.inner(a, b))).ToList();
        var i = 0;
        foreach (var (id, name) in CashAccounts())
        {
            list.Add((i == 0 ? "cash_reg" : "cash_reg_" + (i + 1), "حركة الخزينة — " + name, "GeneralDetailReportQueryRq", Register(id, name, a, b)));
            i++;
        }
        return list;
    }

    void Reports()
    {
        foreach (var d in Jobs(from, to)) { if (glReady && d.key == "gl") continue; Report(d.key, d.title, d.rq, d.inner); }
    }

    /// <summary>The same reports, one calendar month at a time, stored under the period's key plus the month
    /// ("pnl@2026-01"), so any month he picks is QuickBooks' own report for that month.</summary>
    void ReportsMonthly()
    {
        var defs = Jobs(from, to).Count;
        var months = 0;
        for (var m = new DateTime(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1))
        {
            var a = m < from ? from : m;
            var b = m.AddMonths(1).AddDays(-1); if (b > to) b = to;
            var ym = m.ToString("yyyy-MM");
            foreach (var d in Jobs(a, b)) Report(d.key + "@" + ym, d.title + " — " + ym, d.rq, d.inner, a, b);
            months++;
        }
        log("  → التقارير الشهرية: " + months + " شهر × " + defs + " تقرير");
    }

    /// <summary>yyyy-MM-dd, or dd/MM/yyyy or d/M/yyyy (as QuickBooks may answer) turned into yyyy-MM-dd.</summary>
    static string NormDate(string v)
    {
        if (v.Length >= 10 && v[4] == '-' && v[7] == '-') return v.Substring(0, 10);
        var m = System.Text.RegularExpressions.Regex.Match(v, @"^(\d{1,2})[/.](\d{1,2})[/.](\d{4})$");
        if (!m.Success) return v;
        int a = int.Parse(m.Groups[1].Value), b = int.Parse(m.Groups[2].Value), y = int.Parse(m.Groups[3].Value);
        int day = a > 12 ? a : b, mon = a > 12 ? b : a;
        return y.ToString("0000") + "-" + mon.ToString("00") + "-" + day.ToString("00");
    }

    /// <summary>Set to a file path to dump the raw balance-sheet response for diagnosis.</summary>
    public static string RawBsPath = "";
    /// <summary>Where the item-field diagnostic is written. Log only: it changes nothing that is exported. It answers
    /// one question QuickBooks alone can answer — whether this company at this qbXML version returns a cost on an
    /// inventory item, which is the only thing that can post the sale side of an inventory sale.</summary>
    public static string ItemDiagPath = "";

    void Report(string key, string title, string rq, string inner, DateTime? pf = null, DateTime? pt = null)
    {
        // the period this report was actually asked for: a monthly copy carries its own dates, not the export's
        var pa = pf ?? from; var pb = pt ?? to;
        // timed: what the report phase costs on his own PC, so the twelve-reports-times-thirteen-periods estimate is
        // replaced by his measurement instead of my guess
        var sw = System.Diagnostics.Stopwatch.StartNew();
        log(title + "…");
        try
        {
            XmlDocument doc;
            try { doc = qb.Send("<" + rq + ">" + inner + "</" + rq + ">"); }
            catch (Exception e0) when (inner.Contains("<SummarizeColumnsBy>") && !inner.Contains("<FromReportDate>"))
            {
                // a report type may refuse the column setting even though the value is legal for the query: ask again
                // with the element left out, and let the log say which shape QuickBooks answered
                var inner2 = System.Text.RegularExpressions.Regex.Replace(inner, "<SummarizeColumnsBy>[^<]*</SummarizeColumnsBy>", "");
                var tm = System.Text.RegularExpressions.Regex.Match(inner, "<GeneralSummaryReportType>([^<]+)<");
                if (tm.Success) noSummarize.Add(tm.Groups[1].Value);
                log("  → رفض SummarizeColumnsBy: " + e0.Message + " — " + (tm.Success ? tm.Groups[1].Value : "التقرير") + " مش هيتبعتله تاني.");
                log("  → إعادة المحاولة من غير SummarizeColumnsBy…");
                doc = qb.Send("<" + rq + ">" + inner2 + "</" + rq + ">");
                log("  → نجحت من غير SummarizeColumnsBy.");
            }
            if (key == "bs" && RawBsPath != "")
            {
                try { File.WriteAllText(RawBsPath, doc.OuterXml); log("  → رد الميزانية الخام محفوظ في: " + RawBsPath); } catch (Exception de) { log("  → تعذّر حفظ رد الميزانية الخام: " + de.Message); }
            }
            var rep = doc.SelectSingleNode("//ReportRet") ?? throw new Exception("لم يرجع QuickBooks بيانات التقرير");
            var (cols2, rows) = Grid(rep);
            log("  → تقرير " + title + ": " + rows.Count + " سطر، في " + sw.Elapsed.TotalSeconds.ToString("0.0") + " ثانية");
            // the as-of date and the moment QuickBooks answered, per report: two reports pulled at different times can
            // legitimately disagree, and this is what proves it instead of guessing
            // QuickBooks does not echo the report period back in ReportRet, so the as-of date is the end date we asked
            // for; a ToReportDate element is used when the response does carry one.
            var asofNode = rep.SelectSingleNode(".//*[local-name()='ToReportDate']");
            string asof, asofSrc;
            if (asofNode != null && asofNode.InnerText.Trim() != "") { asof = NormDate(asofNode.InnerText.Trim()); asofSrc = "من رد كويك بوكس"; }
            else { asof = Ymd(pb); asofSrc = "تاريخ نهاية الفترة المطلوبة (كويك بوكس مش بيرجّع الفترة في الرد)"; }
            var sub = (rep.SelectSingleNode("*[local-name()='ReportSubtitle']")?.InnerText ?? "").Trim();
            var stamp = DateTime.Now.ToString("s");
            log("  → تاريخ التقرير " + asof + " (" + asofSrc + ")" + (sub == "" ? "" : " · " + sub));
            Ins("INSERT OR REPLACE INTO reports VALUES($k,$t,'ok',$n,$c,$r)", ("$k", key), ("$t", title), ("$n", "asof=" + asof + "; from=" + Ymd(pa) + "; to=" + Ymd(pb) + "; pulled=" + stamp + (sub == "" ? "" : "; subtitle=" + sub)), ("$c", JsonSerializer.Serialize(cols2)), ("$r", JsonSerializer.Serialize(rows)));
            Ins("INSERT OR REPLACE INTO meta VALUES($k,$v)", ("$k", "report_" + key + "_asof"), ("$v", asof));
            Ins("INSERT OR REPLACE INTO meta VALUES($k,$v)", ("$k", "report_" + key + "_asof_src"), ("$v", asofSrc));
            Ins("INSERT OR REPLACE INTO meta VALUES($k,$v)", ("$k", "report_" + key + "_pulled_at"), ("$v", stamp));
        }
        catch (Exception e)
        {
            log(title + " غير متاح: " + e.Message);
            if (key.StartsWith("cash_reg") && !probedRegister) RegisterProbe();
            Ins("INSERT OR REPLACE INTO reports VALUES($k,$t,'unavailable',$n,'[]','[]')", ("$k", key), ("$t", title), ("$n", "لم يتمكن QuickBooks 2012 من تصدير هذا التقرير: " + Enc.Fix(e.Message)));
        }
    }
}
