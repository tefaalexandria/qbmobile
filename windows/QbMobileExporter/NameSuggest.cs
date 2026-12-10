using System;
using System.IO;

/// <summary>
/// Pure helpers for the suggested export file name. Kept free of QuickBooks and of Windows so the parsing can be
/// tested on its own: the open company is what the file must be named after, and its window title is the only live
/// statement of which company that is.
/// </summary>
public static class NameSuggest
{
    public static string Sanitize(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        foreach (var ch in Path.GetInvalidFileNameChars()) s = s.Replace(ch, '_');
        return s.Trim().Trim('.');
    }

    /// <summary>Company name out of a QuickBooks window title, or "" when no company is open in that window.</summary>
    public static string CompanyFromTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        if (title.IndexOf("No Company Open", StringComparison.OrdinalIgnoreCase) >= 0) return "";
        // "(Secondary)" is QuickBooks having opened a second instance instead of joining the running one
        if (title.IndexOf("(Secondary)", StringComparison.OrdinalIgnoreCase) >= 0) return "";
        var t = title.Trim();
        var cut = t.IndexOf(" - QuickBooks", StringComparison.OrdinalIgnoreCase);
        if (cut < 0) cut = t.IndexOf(" - Intuit QuickBooks", StringComparison.OrdinalIgnoreCase);
        if (cut > 0) t = t.Substring(0, cut);
        else if (t.Contains(" - ")) t = t.Substring(0, t.IndexOf(" - "));
        return Sanitize(t);
    }
}
