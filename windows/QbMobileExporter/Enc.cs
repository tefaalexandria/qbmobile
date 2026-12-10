using System.Text;
namespace QbMobileExporter;

/// <summary>QuickBooks Desktop answers in the machine's ANSI codepage (Windows-1256 on an Arabic Windows), and that
/// answer can reach us in three broken shapes. All three are recognised here and repaired, and every repair is
/// logged with the code points before and after, so one export proves which shape QuickBooks sent.
///   1. ANSI-1256 bytes read as Latin-1:  "Çáí ÇáãÎÇÒä"  (Latin letters, no Arabic at all)
///   2. UTF-8 bytes read as Latin-1:      "Ø£ØÙØ¯"
///   3. UTF-8 bytes read as 1256:         Arabic letters, but the wrong ones (double encoded)</summary>
public static class Enc
{
    static bool init; static Encoding cp1256, cp1256Strict; static int fixedCount;
    static bool toldSample, toldReject;
    public static Action<string> Log;

    public static void Init()
    {
        if (init) return; init = true;
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            cp1256 = Encoding.GetEncoding(1256);
            cp1256Strict = Encoding.GetEncoding(1256, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch (Exception e) { cp1256 = null; cp1256Strict = null; Log?.Invoke("⚠ تعذّر تجهيز ترميز النصوص العربية."); Diag.Say("تعذّر تجهيز ترميز 1256: " + e); }
    }

    static int Arabic(string s) { int n = 0; foreach (var c in s) if (c >= '\u0600' && c <= '\u06FF') n++; return n; }
    static int High(string s) { int n = 0; foreach (var c in s) if (c >= '\u0080' && c <= '\u00FF') n++; return n; }
    static bool OnlyLatin1(string s) { foreach (var c in s) if (c > '\u00FF') return false; return true; }
    static readonly UTF8Encoding StrictUtf8 = new(false, true);

    static string TryUtf8(byte[] b) { try { return StrictUtf8.GetString(b); } catch { return null; } }
    static byte[] Cp1256Bytes(string s) { if (cp1256Strict == null) return null; try { return cp1256Strict.GetBytes(s); } catch { return null; } }

    enum Kind { None, Fixed, Rejected }

    static Kind Core(string s, out string r)
    {
        r = s;
        if (string.IsNullOrEmpty(s) || cp1256 == null) return Kind.None;

        if (Arabic(s) > 0)
        {
            // Already Arabic: only a double-encoded string gets touched, and only when its 1256 byte image is
            // valid UTF-8 that decodes to different Arabic. Correct Arabic round-trips to itself and is left alone.
            var b = Cp1256Bytes(s);
            if (b != null) { var u = TryUtf8(b); if (u != null && u != s && Arabic(u) >= 2) { r = u; return Kind.Fixed; } }
            return Kind.None;
        }

        if (High(s) < 2 || !OnlyLatin1(s)) return Kind.None;
        var raw = Encoding.Latin1.GetBytes(s);

        // UTF-8 bytes that were read as Latin-1
        var u8 = TryUtf8(raw);
        if (u8 != null && Arabic(u8) >= 2) { r = u8; return Kind.Fixed; }

        // ANSI-1256 bytes that were read as Latin-1. The test counts the non-ASCII characters, not the letters,
        // so a name with a long Latin tail ("...:LAMORA - HPL - NR 9069") is still repaired.
        var t = cp1256.GetString(raw);
        int a = Arabic(t);
        if (a >= 2 && a * 2 >= High(s)) { r = t; return Kind.Fixed; }
        if (a >= 2) return Kind.Rejected;
        return Kind.None;
    }

    /// <summary>One text value.</summary>
    public static string Fix(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        Init();
        var k = Core(s, out var r);
        if (k == Kind.Fixed)
        {
            fixedCount++;
            if (!toldSample)
            {
                toldSample = true;
                Diag.Say("↺ صحّحت ترميز: أكواد قبل " + HexProbe(s) + " | بعد " + HexProbe(r) + " | النص قبل [" + Cut(s) + "] بعد [" + Cut(r) + "]");
            }
        }
        else if (k == Kind.Rejected && !toldReject)
        {
            toldReject = true;
            Diag.Say("• نص غير لاتيني لم أُصلحه (التحقق رفضه): أكواد " + HexProbe(s) + " | النص [" + Cut(s) + "]");
        }
        return r;
    }

    /// <summary>A whole response document, as a last net for anything the per-value path does not see.</summary>
    public static string FixDoc(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        Init();
        Core(s, out var r);
        return r;
    }

    /// <summary>The first run of non-ASCII characters, as UTF-16 code points. U+00C7 U+00CE U+00D1 means the text
    /// arrived as ANSI read as Latin-1; U+0625 style means it arrived as real Arabic.</summary>
    public static string HexProbe(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        int i = 0; while (i < s.Length && s[i] < 0x80) i++;
        if (i >= s.Length) return "";
        var sb = new StringBuilder();
        for (int n = 0; i < s.Length && n < 12; i++, n++)
        {
            var c = s[i];
            if (c < 0x20 || c == '<' || c == '>' || c == '"') break;
            sb.Append("U+").Append(((int)c).ToString("X4")).Append(' ');
        }
        return sb.ToString().TrimEnd();
    }

    static string Cut(string x) => (x.Length > 70 ? x.Substring(0, 70) : x).Replace("\r", " ").Replace("\n", " ");

    /// <summary>One short line for him: a count he can read, no code points and no before/after samples. The sample
    /// that proves which shape QuickBooks sent lives in the step log (see Diag).</summary>
    public static string Summary => fixedCount == 0
        ? "مفيش نص عربي احتاج تصحيح ترميز في الجلسة دي."
        : "صحّحت ترميز " + fixedCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " نص عربي.";
}
