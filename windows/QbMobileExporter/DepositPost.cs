using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;

/// <summary>
/// Builds the two sides of a Deposit from its DepositLineRet / CashBackInfoRet elements. Kept free of the database and of
/// QuickBooks so the shapes can be tested on their own: a deposit line either points at a payment that was already booked
/// (PaymentTxnID) or names an account directly (AccountRef), which is the equity or income side of a deposit made
/// straight into an account. The bank side is always DepositToAccountRef for DepositTotal.
/// </summary>
public static class DepositPost
{
    public class Line
    {
        public string Side = "credit"; public double Amount; public string AccountId = ""; public string AccountName = "";
        public string Desc = ""; public int Counterpart;
    }

    public class Result
    {
        public List<Line> Lines = new();
        public double Total; public string BankId = ""; public string BankName = ""; public string BankDesc = "";
        public List<string> Warnings = new();
        public double Debit => Lines.Where(x => x.Side == "debit").Sum(x => x.Amount);
        public double Credit => Lines.Where(x => x.Side == "credit").Sum(x => x.Amount);
        public bool Balanced => Math.Abs(Debit - Credit) < 0.005;
    }

    public static Result Build(XmlNode deposit, Func<string, (string id, string name)> paymentAccount, Func<string, string> fix = null)
    {
        fix ??= x => x;
        var r = new Result();
        var bank = Ref(deposit, "DepositToAccountRef", fix);
        r.BankId = bank.id; r.BankName = bank.name;

        var credits = new List<(string id, string name, double amt, string memo)>();
        foreach (XmlNode l in deposit.SelectNodes("*[local-name()='DepositLineRet']"))
        {
            var acct = Ref(l, "AccountRef", fix);
            var payTxn = Text(l, "PaymentTxnID", fix);
            if (payTxn != "")
            {
                // the money came out of the account that payment was received into (Undeposited Funds or a bank)
                var p = paymentAccount(payTxn);
                if (p.id != "" || p.name != "") acct = p;
            }
            var amt = Num(l, "Amount", fix);
            if (acct.id == "" && acct.name == "")
            {
                r.Warnings.Add("سطر إيداع من غير حساب — " + amt.ToString("N2", CultureInfo.InvariantCulture));
                continue;
            }
            credits.Add((acct.id, acct.name, amt, Text(l, "Memo", fix)));
        }

        var cashBack = 0.0;
        foreach (XmlNode cb in deposit.SelectNodes("*[local-name()='CashBackInfoRet']"))
        {
            var a = Num(cb, "Amount", fix); var acc = Ref(cb, "AccountRef", fix);
            if (Math.Abs(a) < 0.005 || (acc.id == "" && acc.name == "")) continue;
            r.Lines.Add(new Line { Side = "debit", Amount = a, AccountId = acc.id, AccountName = acc.name, Desc = "كاش باك" });
            cashBack += a;
        }

        var total = Num(deposit, "DepositTotal", fix);
        var known = credits.Sum(x => x.amt);
        if (Math.Abs(total) < 0.005) total = known - cashBack;   // no total returned: the lines are what we have
        var gap = total + cashBack - known;
        var blank = credits.Where(x => Math.Abs(x.amt) < 0.005).ToList();
        if (Math.Abs(gap) > 0.005 && blank.Count == 1)
        {
            // one line with an account and no amount: the deposit total is the authority, so give that line the rest
            var i = credits.IndexOf(blank[0]);
            credits[i] = (credits[i].id, credits[i].name, gap, credits[i].memo);
            known += gap;
        }
        else if (Math.Abs(gap) > 0.005)
            r.Warnings.Add("إيداع مش متوازن: الإجمالي " + total.ToString("N2", CultureInfo.InvariantCulture) + " والسطور " + known.ToString("N2", CultureInfo.InvariantCulture) + " — الفرق " + gap.ToString("N2", CultureInfo.InvariantCulture));

        foreach (var c in credits)
            if (Math.Abs(c.amt) > 0.005)
                r.Lines.Add(new Line { Side = "credit", Amount = c.amt, AccountId = c.id, AccountName = c.name, Desc = c.memo });

        if (credits.Count == 0 && r.Lines.Count == 0)
            r.Warnings.Add("الإيداع رجع من غير أي سطر (DepositLineRet) — الإجمالي " + total.ToString("N2", CultureInfo.InvariantCulture));
        r.Total = total;
        var others = credits.Where(c => Math.Abs(c.amt) > 0.005).Select(c => c.name).Where(n => n != "").ToList();
        r.BankDesc = others.Count == 0 ? "" : others.Count == 1 ? others[0] : "عدة حسابات (" + others.Count + ")";
        r.Lines.Add(new Line { Side = "debit", Amount = r.Total, AccountId = r.BankId, AccountName = r.BankName, Desc = r.BankDesc, Counterpart = 1 });
        return r;
    }

    static string Text(XmlNode n, string path) { var x = n?.SelectSingleNode(path); return x == null ? "" : (x.InnerText ?? "").Trim(); }
    static string Text(XmlNode n, string path, Func<string, string> fix) { var x = n?.SelectSingleNode(path); return x == null ? "" : fix(x.InnerText ?? "").Trim(); }
    static double Num(XmlNode n, string path, Func<string, string> fix) => double.TryParse(Text(n, path, fix), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
    static (string id, string name) Ref(XmlNode n, string path, Func<string, string> fix)
    {
        var node = n?.SelectSingleNode(path);
        if (node == null) return ("", "");
        return (Text(node, "ListID", fix), Text(node, "FullName", fix));
    }
}
