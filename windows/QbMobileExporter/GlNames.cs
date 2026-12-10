using System;

/// <summary>
/// How an account is named in the two places it arrives from. The chart of accounts gives a full path
/// ("العملاء:عملاء محلي جنيه"); the general ledger prints the block header by the account's own leaf name, and prints
/// postings made straight to a parent as "&lt;parent&gt; - Other". Comparing the two by the raw string is what left the
/// document index empty on a company whose receivables account sits under a parent, so both sides are reduced to the
/// name the ledger prints before they are compared.
/// </summary>
public static class GlNames
{
    /// <summary>The last segment of a full account path.</summary>
    public static string Leaf(string full)
    {
        var s = (full ?? "").Trim();
        if (s == "") return "";
        var i = s.LastIndexOf(':');
        if (i >= 0 && i < s.Length - 1) s = s.Substring(i + 1).Trim();
        // a few charts are built with a middle dot or a slash instead of the colon
        foreach (var sep in new[] { " · ", " / " })
        {
            var j = s.LastIndexOf(sep, StringComparison.Ordinal);
            if (j >= 0 && j < s.Length - sep.Length) s = s.Substring(j + sep.Length).Trim();
        }
        return s;
    }

    /// <summary>The name a ledger block header stands for: the printed name without the "- Other" tail.</summary>
    public static string Block(string header)
    {
        var s = (header ?? "").Trim();
        if (s == "") return "";
        foreach (var tail in new[] { " - Other", " – Other", " — Other", "- Other" })
        {
            if (s.EndsWith(tail, StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - tail.Length).Trim();
                break;
            }
        }
        return s;
    }

    /// <summary>The name a block header stands for once every decoration QuickBooks prints around it is gone: a leading
    /// total word, an account number in front of the name ("1201 · الخزائن"), and the " - Other" tail. Charts that carry
    /// account numbers print them in the ledger header, which is why a plain name join found nothing on such a company.</summary>
    public static string Plain(string header)
    {
        var s = (header ?? "").Trim();
        if (s == "") return "";
        // the balance path's own reduction first, so a printed header is read the same way on both paths: it drops the
        // account number in front of the middle dot, the word for total in front of that number, and the " - Other" tail
        s = GlMatch.Norm(s);
        s = StripTotal(s);
        s = StripNumber(s);
        return s;
    }

    /// <summary>True for the line QuickBooks prints as an account's total ("Total 12031 · عملاء محلي جنيه"). A total
    /// closes a block; it never opens one.</summary>
    public static bool IsTotal(string header)
    {
        var s = (header ?? "").Trim();
        if (s == "") return false;
        foreach (var w in new[] { "Total", "TOTAL", "الإجمالي", "إجمالي", "اجمالي", "المجموع" })
            if (s.StartsWith(w, StringComparison.OrdinalIgnoreCase) &&
                (s.Length == w.Length || s[w.Length] == ' ' || s[w.Length] == '\u00A0' || s[w.Length] == '\u00B7')) return true;
        return false;
    }

    static string StripTotal(string s)
    {
        foreach (var w in new[] { "Total ", "TOTAL ", "الإجمالي ", "إجمالي ", "اجمالي ", "المجموع " })
            if (s.Length > w.Length && s.StartsWith(w, StringComparison.OrdinalIgnoreCase)) return s.Substring(w.Length).Trim();
        return s;
    }

    static string StripNumber(string s)
    {
        foreach (var sep in new[] { " · ", " | ", " — " })
        {
            var i = s.IndexOf(sep, StringComparison.Ordinal);
            if (i > 0 && IsNumberPrefix(s.Substring(0, i))) return s.Substring(i + sep.Length).Trim();
        }
        return s;
    }

    /// <summary>True when the text in front of the separator is an account number and nothing else.</summary>
    static bool IsNumberPrefix(string p)
    {
        p = (p ?? "").Trim();
        if (p == "") return false;
        var digit = false;
        foreach (var ch in p)
        {
            if (char.IsDigit(ch)) { digit = true; continue; }
            if (ch == '-' || ch == '/' || ch == '.' || ch == ' ' || ch == '#') continue;
            return false;
        }
        return digit;
    }
}
