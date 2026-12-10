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
    int badTxns = 0;
    int subtotalSkipped = 0, costPosted = 0, costSkipped = 0;

    public void Run()
    {
        var tx = db.BeginTransaction();
        log("الفترة: " + Ymd(from) + " — " + Ymd(to) + " (" + basis + ")");
        void Safe(string name, Action a) { try { a(); } catch (Exception ex) { log(name + " فشل: " + ex.Message); } }
        long Cnt(string sql, params (string, object)[] p) { using var c = db.CreateCommand(); c.CommandText = sql; foreach (var (k, v) in p) c.Parameters.AddWithValue(k, v); return (long)c.ExecuteScalar(); }
        void Rows(string label, string table) => log("  → " + label + ": " + Cnt("SELECT COUNT(*) FROM " + table) + " سجل");
        Safe("بيانات الشركة", Company); Safe("الحسابات", Accounts); Rows("الحسابات", "accounts"); Safe("العملاء", () => Parties("Customer", "customers")); Rows("العملاء", "customers"); Safe("الموردين", () => Parties("Vendor", "vendors")); Rows("الموردين", "vendors"); Safe("الأصناف", Items); Rows("الأصناف", "items");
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
        log("  → سطور القيود (مدين/دائن): " + Cnt("SELECT COUNT(*) FROM txn_lines") + " سطر" + (noAccount > 0 ? "، منها " + noAccount + " سطر من غير حساب معروف" : "") + (skipped > 0 ? "، واستُبعد " + skipped + " سطر مش قابل للترحيل (زي سطور الإجمالي)" : ""));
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
                        // An item line with no account behind it is still a real posting: QuickBooks put it somewhere and
                        // the GL shows it. Dropping it shrank the transaction and left the other side short, so it is kept
                        // and named after its item instead.
                        acctName = "بدون حساب — " + (iname != "" ? iname : desc0);
                        if (namedNoAccount.Add(type)) log("⚠ " + type + ": فيه سطور بنود مالهاش حساب في الرد، اتسجلت باسم البند بدل ما تتشال (عشان الحركة تفضل بكاملها). أول بند: " + acctName);
                    }
                    post.Add((lineSide, amt, acctId, acctName, iid, iname, iaid, ianame, desc0, 0));
                    // An inventory item sold relieves its cost: QuickBooks debits cost of sales and credits the
                    // inventory asset at the item's own average cost. Without this pair the inventory accounts carry
                    // every purchase and none of the sales. The cost is the one on the item record, and where the
                    // record carries none the line is counted and left alone rather than given a made-up figure.
                    if (!purchase && iid != "" && itemKind.TryGetValue(iid, out var kSold) && kSold == "Inventory"
                        && itemAsset.TryGetValue(iid, out var assetSold) && itemExpense.TryGetValue(iid, out var cogsSold))
                    {
                        var qty = D(l, "Quantity");
                        if (itemCost.TryGetValue(iid, out var unitCost) && unitCost > 0 && qty > 0)
                        {
                            var cost = Math.Round(qty * unitCost, 2);
                            if (cost > 0.004)
                            {
                                var cogsSide = lineSide == "credit" ? "debit" : "credit";
                                post.Add((cogsSide, cost, cogsSold.id, cogsSold.name, iid, iname, cogsSold.id, cogsSold.name, "تكلفة المبيعات — " + iname, 2));
                                post.Add((lineSide, cost, assetSold.id, assetSold.name, iid, iname, assetSold.id, assetSold.name, "تكلفة المبيعات — " + iname, 2));
                                costPosted++;
                            }
                        }
                        else if (qty > 0) { costSkipped++; if (toldCost.Add(type)) log("  → " + type + ": فيه بنود مخزون من غير تكلفة في رد الأصناف (زي بند أب)، فتكلفتها مش هتتسجل — مش هخترع رقم."); }
                    }
                }
                // QuickBooks does not always return the header total: on this company's qbXML 11.0 response TotalAmount and
                // Amount are both empty on every InvoiceRet and BillRet, which left every invoice and bill with a zero
                // counterpart line and an unbalanced book. The transaction total is therefore taken from the lines
                // themselves when the header has none.
                if (Math.Abs(amount) < 0.005)
                {
                    var fromLines = post.Where(x => x.cp == 0 && x.side == lineSide).Sum(x => x.amt);
                    if (fromLines > 0.005)
                    {
                        if (taxSide == "credit" || type == "CreditMemo" || type == "RefundReceipt") fromLines += D(t, "*[local-name()='SalesTaxTotal']");
                        amount = fromLines;
                        // qbXML simply has no total on these: BillRet carries AmountDue and OpenAmount only, and
                        // InvoiceRet carries Subtotal, SalesTaxTotal and BalanceRemaining. The lines are the total.
                        if (toldNoTotal.Add(type)) log("  → إجمالي " + type + " محسوب من سطوره (رد qbXML مش بيرجّع إجمالي للحركة دي): " + amount.ToString("N2"));
                    }
                }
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
                var ownTotal = post.Where(x => x.cp == 0).Sum(x => x.side == lineSide ? x.amt : -x.amt);
                if (ownTotal > 0.005 && Math.Abs(ownTotal - amount) > 0.05)
                {
                    if (toldNoTotal.Add("own:" + type)) log("  → إجمالي " + type + " اتظبط على سطوره: " + amount.ToString("N2") + " ← " + ownTotal.ToString("N2"));
                    amount = ownTotal;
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
                var total = lines.Sum(x => x.dr);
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
                    if (diffs.Count < 8) diffs.Add(name + " (" + (target - nat).ToString("0.00", CultureInfo.InvariantCulture) + ")");
                }
            }
            log("مطابقة الأرصدة: " + same + " من " + total + " حساب رصيده من الحركات اللي في الملف يطابق رصيد كويك بوكس");
            if (diffs.Count > 0)
                log("  → حركات مش في الملف: " + string.Join("، ", diffs) + (total - same > diffs.Count ? "، وغيرها" : "") + " — إجمالي الفرق " + gapTotal.ToString("0.00", CultureInfo.InvariantCulture) + ".");
        }
        catch (Exception e) { log("تعذّرت مطابقة الأرصدة: " + e.Message); }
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

    string Summary(string type, DateTime a, DateTime b, bool withBasis) =>
        "<GeneralSummaryReportType>" + type + "</GeneralSummaryReportType><ReportPeriod><FromReportDate>" + Ymd(a) + "</FromReportDate><ToReportDate>" + Ymd(b) + "</ToReportDate></ReportPeriod><SummarizeColumnsBy>TotalOnly</SummarizeColumnsBy>" + (withBasis ? "<ReportBasis>" + basis + "</ReportBasis>" : "");

    static string AsOf(string type, DateTime b) =>
        "<GeneralSummaryReportType>" + type + "</GeneralSummaryReportType><ReportPeriod><ToReportDate>" + Ymd(b) + "</ToReportDate></ReportPeriod><SummarizeColumnsBy>Total</SummarizeColumnsBy>";

    /// <summary>Every bank/cash account in his chart: the cash register is one report per account, so حركة الخزينة is
    /// the register QuickBooks prints for that account and not a list the app assembles from postings.</summary>
    List<string> CashAccounts()
    {
        var list = new List<string>();
        try
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT name FROM accounts WHERE is_bank=1 ORDER BY number, name";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
        }
        catch (Exception e) { log("  → حركة الخزينة: تعذّر قراءة حسابات الخزينة (" + e.Message + ")."); }
        return list;
    }

    /// <summary>QuickBooks' Transaction Detail by Account for one account, over a range: the register, row by row.</summary>
    string Register(string account, DateTime a, DateTime b) =>
        "<GeneralDetailReportType>TransactionDetailByAccount</GeneralDetailReportType><ReportPeriod><FromReportDate>" + Ymd(a) +
        "</FromReportDate><ToReportDate>" + Ymd(b) + "</ToReportDate></ReportPeriod><ReportAccountFilter><FullName>" +
        System.Security.SecurityElement.Escape(account) + "</FullName></ReportAccountFilter>";

    /// <summary>Every report this export asks QuickBooks for, for one range: the twelve reports and a register per cash
    /// account. One list, so the period run and the monthly run can never ask for different things.</summary>
    List<(string key, string title, string rq, string inner)> Jobs(DateTime a, DateTime b)
    {
        var list = ReportDefs().Select(d => (d.key, d.title, d.rq, d.inner(a, b))).ToList();
        var i = 0;
        foreach (var name in CashAccounts())
        {
            list.Add((i == 0 ? "cash_reg" : "cash_reg_" + (i + 1), "حركة الخزينة — " + name, "GeneralDetailReportQueryRq", Register(name, a, b)));
            i++;
        }
        return list;
    }

    void Reports()
    {
        foreach (var d in Jobs(from, to)) Report(d.key, d.title, d.rq, d.inner);
        // cash and bank balances come straight from the account list (no separate report needed)
        var rows = new List<List<string>>(); double sum = 0;
        using (var cmd = db.CreateCommand()) { cmd.CommandText = "SELECT name,balance FROM accounts WHERE is_bank=1 ORDER BY name"; using var r = cmd.ExecuteReader(); while (r.Read()) { rows.Add(new() { r.GetString(0), r.GetDouble(1).ToString("0.00", CultureInfo.InvariantCulture) }); sum += r.GetDouble(1); } }
        rows.Add(new() { "الإجمالي", sum.ToString("0.00", CultureInfo.InvariantCulture) });
        Ins("INSERT OR REPLACE INTO reports VALUES('cash','أرصدة النقدية والبنوك','ok','',$c,$r)", ("$c", JsonSerializer.Serialize(new[] { "الحساب", "الرصيد" })), ("$r", JsonSerializer.Serialize(rows)));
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
            foreach (var d in Jobs(a, b)) Report(d.key + "@" + ym, d.title + " — " + ym, d.rq, d.inner);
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

    void Report(string key, string title, string rq, string inner)
    {
        // timed: what the report phase costs on his own PC, so the twelve-reports-times-thirteen-periods estimate is
        // replaced by his measurement instead of my guess
        var sw = System.Diagnostics.Stopwatch.StartNew();
        log(title + "…");
        try
        {
            var doc = qb.Send("<" + rq + ">" + inner + "</" + rq + ">");
            if (key == "bs" && RawBsPath != "")
            {
                try { File.WriteAllText(RawBsPath, doc.OuterXml); log("  → رد الميزانية الخام محفوظ في: " + RawBsPath); } catch (Exception de) { log("  → تعذّر حفظ رد الميزانية الخام: " + de.Message); }
            }
            var rep = doc.SelectSingleNode("//ReportRet") ?? throw new Exception("لم يرجع QuickBooks بيانات التقرير");
            var cols2 = rep.SelectNodes("ColDesc").Cast<XmlNode>().Select(cd => cd.SelectNodes("ColTitle").Cast<XmlNode>().Select(x => Enc.Fix(x.Attributes["value"]?.Value ?? "")).LastOrDefault(s => s != "") ?? "").ToList();
            var rows = new List<List<string>>();
            foreach (XmlNode r in rep.SelectNodes("ReportData/*"))
            {
                var cells = new SortedDictionary<int, string>();
                foreach (XmlNode cd in r.SelectNodes("ColData")) cells[int.Parse(cd.Attributes["colID"].Value)] = Enc.Fix(cd.Attributes["value"]?.Value ?? "");
                var line = new List<string>(); for (int i = 1; i <= cols2.Count; i++) line.Add(cells.TryGetValue(i, out var v) ? v : "");
                if (r.Name == "TextRow") { line = new List<string> { Enc.Fix(r.Attributes["value"]?.Value ?? "") }; while (line.Count < cols2.Count) line.Add(""); }
                if (line.Any(x => x != "")) rows.Add(line);
            }
            if (cols2.Count > 0 && cols2[0] == "") cols2[0] = "البند";
            log("  → تقرير " + title + ": " + rows.Count + " سطر، في " + sw.Elapsed.TotalSeconds.ToString("0.0") + " ثانية");
            // the as-of date and the moment QuickBooks answered, per report: two reports pulled at different times can
            // legitimately disagree, and this is what proves it instead of guessing
            // QuickBooks does not echo the report period back in ReportRet, so the as-of date is the end date we asked
            // for; a ToReportDate element is used when the response does carry one.
            var asofNode = rep.SelectSingleNode(".//*[local-name()='ToReportDate']");
            string asof, asofSrc;
            if (asofNode != null && asofNode.InnerText.Trim() != "") { asof = NormDate(asofNode.InnerText.Trim()); asofSrc = "من رد كويك بوكس"; }
            else { asof = Ymd(to); asofSrc = "تاريخ نهاية الفترة المطلوبة (كويك بوكس مش بيرجّع الفترة في الرد)"; }
            var sub = (rep.SelectSingleNode("*[local-name()='ReportSubtitle']")?.InnerText ?? "").Trim();
            var stamp = DateTime.Now.ToString("s");
            log("  → تاريخ التقرير " + asof + " (" + asofSrc + ")" + (sub == "" ? "" : " · " + sub));
            Ins("INSERT OR REPLACE INTO reports VALUES($k,$t,'ok',$n,$c,$r)", ("$k", key), ("$t", title), ("$n", "asof=" + asof + "; pulled=" + stamp + (sub == "" ? "" : "; subtitle=" + sub)), ("$c", JsonSerializer.Serialize(cols2)), ("$r", JsonSerializer.Serialize(rows)));
            Ins("INSERT OR REPLACE INTO meta VALUES($k,$v)", ("$k", "report_" + key + "_asof"), ("$v", asof));
            Ins("INSERT OR REPLACE INTO meta VALUES($k,$v)", ("$k", "report_" + key + "_asof_src"), ("$v", asofSrc));
            Ins("INSERT OR REPLACE INTO meta VALUES($k,$v)", ("$k", "report_" + key + "_pulled_at"), ("$v", stamp));
        }
        catch (Exception e)
        {
            log(title + " غير متاح: " + e.Message);
            Ins("INSERT OR REPLACE INTO reports VALUES($k,$t,'unavailable',$n,'[]','[]')", ("$k", key), ("$t", title), ("$n", "لم يتمكن QuickBooks 2012 من تصدير هذا التقرير: " + Enc.Fix(e.Message)));
        }
    }
}
