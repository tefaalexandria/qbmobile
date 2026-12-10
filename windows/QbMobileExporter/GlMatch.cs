using System;
using System.Collections.Generic;

/// <summary>
/// Maps the account blocks of the General Ledger report onto the chart of accounts. QuickBooks prints a sub-account by
/// its leaf name and prints postings made straight to a parent account under "&lt;parent&gt; - Other", so a plain name
/// join loses accounts and, worse, can put one account's balance on another. Two sub-accounts that share a leaf name
/// are separated by the order both lists are in.
/// </summary>
public static class GlMatch
{
    public class Row
    {
        public string Id = ""; public string Name = ""; public string Type = "";
        public double Opening; public double Closing; public long Rows;
    }

    /// <param name="chart">The chart of accounts in its own order.</param>
    /// <param name="blocks">The GL report's account blocks in the order QuickBooks printed them.</param>
    public static List<Row> Match(IEnumerable<(string id, string name, string type)> chart, IReadOnlyList<GlParse.Acc> blocks,
        out int unmatched, out List<string> missed)
    {
        unmatched = 0; missed = new List<string>();
        var list = new List<(string id, string name, string type)>(chart);
        var byFull = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var byLeaf = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < list.Count; i++)
        {
            if (!byFull.ContainsKey(list[i].name)) byFull[list[i].name] = i;
            var leaf = Norm(Leaf(list[i].name));
            if (!byLeaf.TryGetValue(leaf, out var l)) { l = new List<int>(); byLeaf[leaf] = l; }
            l.Add(i);
        }
        // per chart account: the opening it was carried in with (first block), the closing as of the last block, and
        // the number of posting rows across its blocks. Postings made straight to a parent arrive in a second block
        // ("<parent> - Other"), so rows add while the two balances do not.
        var agg = new Dictionary<int, (double open, bool hasOpen, double close, bool hasClose, long rows)>();
        int last = -1;
        foreach (var b in blocks)
        {
            var raw = (b.Name ?? "").Trim();
            var n = Norm(raw);
            var idx = -1;
            if (byFull.TryGetValue(n, out var i0)) idx = i0;
            else if (byLeaf.TryGetValue(n, out var cands))
            {
                foreach (var c in cands) if (c >= last) { idx = c; break; }
                if (idx < 0) idx = cands[0];
            }
            if (idx < 0)
            {
                // an account with no movement in the period can appear only as its total row ("Total <account>", or the
                // localised word for total). The word is not translated here: the account name is the tail.
                var bestLen = 0;
                for (var i = 0; i < list.Count; i++)
                {
                    var cn = Norm(list[i].name);
                    if (cn.Length < bestLen) continue;
                    var tail = (raw.Length > cn.Length && raw.EndsWith(cn, StringComparison.OrdinalIgnoreCase)) ||
                               (n.Length > cn.Length && n.EndsWith(cn, StringComparison.OrdinalIgnoreCase));
                    if (tail) { idx = i; bestLen = cn.Length; }
                }
                if (idx >= 0 && b.Rows > 0) idx = -1;   // a total row carries no postings; a movement block must match by name
            }
            if (idx < 0) { unmatched++; if (missed.Count < 5) missed.Add(raw); continue; }
            if (idx > last) last = idx;
            agg.TryGetValue(idx, out var cur);
            agg[idx] = (cur.hasOpen ? cur.open : b.Opening, cur.hasOpen || b.HasOpening, b.Closing, true, cur.rows + b.Rows);
        }
        var rows = new List<Row>();
        foreach (var kv in agg)
        {
            var (id, name, type) = list[kv.Key];
            // the GL balance column is signed debit-minus-credit; the account's own direction is what everything else
            // in the file and in QuickBooks' reports uses, so the sign is settled here and nowhere else
            var sign = IsDebitNature(type) ? 1.0 : -1.0;
            rows.Add(new Row { Id = id, Name = name, Type = type, Opening = kv.Value.open * sign, Closing = kv.Value.close * sign, Rows = kv.Value.rows });
        }
        return rows;
    }

    /// <summary>Debit-normal account types: for these the GL balance already points the way the account grows.</summary>
    public static bool IsDebitNature(string type) => type is "Bank" or "AccountsReceivable" or "OtherCurrentAsset" or "FixedAsset"
        or "OtherAsset" or "CostOfGoodsSold" or "Expense" or "OtherExpense";

    /// <summary>
    /// The name a GL block has to be compared by. QuickBooks prints the account number in front of the name, with a
    /// middle dot between them ("12218 · مخزون بضاعه"), and prints the localised word for "total" in front of that on a
    /// total row ("Total 12218 · ..."). The number and the total word are dropped here, so a block name and the chart
    /// of accounts meet on the name itself. A name with no such prefix is returned unchanged.
    /// </summary>
    public static string Norm(string name)
    {
        var t = (name ?? "").Trim();
        var dot = t.IndexOf('\u00B7');                 // · the separator QuickBooks prints
        if (dot < 0) dot = t.IndexOf('\u2022');        // • the same separator, other builds
        if (dot > 0)
        {
            var head = t.Substring(0, dot).Trim();
            var tail = t.Substring(dot + 1).Trim();
            var lastNum = -1;
            var toks = head.Split(new[] { ' ', '\u00A0' }, StringSplitOptions.RemoveEmptyEntries);
            for (var k = 0; k < toks.Length; k++) if (IsNumberToken(toks[k])) lastNum = k;
            if (lastNum >= 0 && tail != "") t = tail;    // "12218" and "Total 12218" both go
        }
        return StripOther(t);
    }

    static bool IsNumberToken(string s)
    {
        var digits = false;
        foreach (var ch in s)
        {
            if (char.IsDigit(ch)) { digits = true; continue; }
            if (ch == '.' || ch == ',') continue;
            return false;
        }
        return digits;
    }

    /// <summary>True when the row is a block total rather than the start of a block: QuickBooks prints the localised
    /// word for "total" in front of the account number there.</summary>
    public static bool IsTotalName(string raw, string blockName)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var t = raw.Trim();
        var dot = t.IndexOf('\u00B7');
        if (dot < 0) dot = t.IndexOf('\u2022');
        var head = dot > 0 ? t.Substring(0, dot).Trim() : t;
        var toks = head.Split(new[] { ' ', '\u00A0' }, StringSplitOptions.RemoveEmptyEntries);
        var hasWord = false;
        foreach (var tok in toks) if (!IsNumberToken(tok)) { hasWord = true; break; }
        return hasWord && Norm(raw) == Norm(blockName);
    }

    /// <summary>QuickBooks prints postings made straight to a parent account under "&lt;parent&gt; - Other".</summary>
    public static string StripOther(string name)
    {
        var t = (name ?? "").Trim();
        const string suffix = " - Other";
        return t.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? t.Substring(0, t.Length - suffix.Length).Trim() : t;
    }

    public static string Leaf(string name)
    {
        var t = name ?? "";
        var i = t.LastIndexOf(':');
        return i >= 0 && i + 1 < t.Length ? t.Substring(i + 1).Trim() : t.Trim();
    }
}
