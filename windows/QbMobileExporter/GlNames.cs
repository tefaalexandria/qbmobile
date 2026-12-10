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
}
