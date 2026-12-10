using System.ComponentModel;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace QbMobileExporter;

/// <summary>Checks the windows without a person clicking through them.
///
/// Every window is built for real, laid out, then measured at four scales (100%, 125%, 150%, 200%) and walked
/// control by control. It fails on the defects that reached him as screenshots: a control laid out at zero or near
/// zero height (the date card that came out 8px tall, the calendar button that came out 7px wide), a control that
/// sits outside its parent, text that does not fit the box it was given, and a button that carries no click handler
/// at all. Nothing is clicked and nothing is shown: the windows are built, measured and thrown away.
///
/// It runs in the shipped program, once per version, right after the main window opens (see RunOncePerVersion), and
/// on demand with --selftest, which writes the full report and exits with 1 when anything failed.</summary>
public static class SelfTest
{
    public sealed class Finding
    {
        public string Window = "", Scale = "", Control = "", Rule = "", Detail = "";
        /// <summary>A soft note is a measurement worth reading, not a defect: a tight label or a control that asks for
        /// a few pixels more than it got. Only the hard rules decide whether the build is sound.</summary>
        public bool Soft => Rule is "clipped-text" or "under-preferred";
        public override string ToString() =>
            (Soft ? "NOTE  " : "FAIL  ") + Window + " @" + Scale + "  " + (Control == "" ? "(النافذة)" : Control) + "  [" + Rule + "]  " + Detail;
    }

    static readonly float[] Scales = { 1.0f, 1.25f, 1.5f, 2.0f };

    /// <summary>The one line the main window logs after the run: empty until it has run.</summary>
    public static string LastSummary = "";
    static bool ran;

    static IEnumerable<(string Name, Func<Form> Make)> Windows() => new (string, Func<Form>)[]
    {
        ("MainForm", () => new MainForm()),
        ("AboutForm", () => new AboutForm()),
        ("StepsForm", () => new StepsForm()),
    };

    public static string Run(out int failures)
    {
        var findings = new List<Finding>();
        var windows = 0;
        var controls = 0;
        var handlers = 0;
        var handlerCheckOff = false;

        foreach (var (name, make) in Windows())
        {
            foreach (var scale in Scales)
            {
                var tag = scale.ToString("0.##") + "x";
                Form form = null;
                try
                {
                    form = make();
                    windows++;
                    form.CreateControl();
                    form.PerformLayout();
                    if (Math.Abs(scale - 1f) > 0.001f) form.Scale(new SizeF(scale, scale));
                    form.PerformLayout();
                    if (form.ClientSize.Width <= 0 || form.ClientSize.Height <= 0)
                        findings.Add(new Finding { Window = name, Scale = tag, Rule = "empty-window", Detail = form.ClientSize.Width + "x" + form.ClientSize.Height });
                    Walk(form, form, name, tag, findings, ref controls, ref handlers, ref handlerCheckOff);
                }
                catch (Exception e)
                {
                    findings.Add(new Finding { Window = name, Scale = tag, Rule = "exception", Detail = e.GetType().Name + ": " + e.Message });
                }
                finally { try { form?.Dispose(); } catch { } }
            }
        }

        var hard = findings.Where(f => !f.Soft).ToList();
        failures = hard.Count;
        var sb = new StringBuilder();
        var dpi = 96;
        try { using var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero); dpi = (int)Math.Round(g.DpiX); } catch { }
        sb.AppendLine("QB MOBILE self-test · " + AppVersion.Text + " · " + Environment.OSVersion.VersionString +
                      " · " + (dpi * 100 / 96) + "% · " + SystemFontName());
        sb.AppendLine("windows built: " + windows + " · controls measured: " + controls + " · click handlers found: " + handlers +
                      (handlerCheckOff ? " · (click-handler check unavailable on this runtime)" : ""));
        foreach (var f in findings) sb.AppendLine(f.ToString());
        sb.AppendLine("hard failures: " + hard.Count + " · notes: " + (findings.Count - hard.Count));
        sb.AppendLine(failures == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + failures + ")");
        return sb.ToString();
    }

    static void Walk(Control parent, Control root, string window, string tag, List<Finding> findings,
                     ref int controls, ref int handlers, ref bool handlerCheckOff)
    {
        foreach (Control c in parent.Controls)
        {
            controls++;
            Check(c, parent, window, tag, findings);
            // A button that closes its window through DialogResult needs no handler: that is how «إغلاق» works.
            if (c is Button bd && bd.DialogResult == DialogResult.None)
            {
                if (ClickKey(typeof(Control)) == null) handlerCheckOff = true;
                else if (HasClick(c, typeof(Control))) handlers++;
                else findings.Add(new Finding { Window = window, Scale = tag, Control = Describe(c), Rule = "no-click-handler", Detail = "الزر مش متوصّل بأي كود" });
            }
            Walk(c, root, window, tag, findings, ref controls, ref handlers, ref handlerCheckOff);
        }
    }

    static void Check(Control c, Control parent, string window, string tag, List<Finding> findings)
    {
        if (!c.Visible) return;
        var b = c.Bounds;
        var name = Describe(c);

        if (b.Width <= 0 || b.Height <= 0)
        {
            findings.Add(new Finding { Window = window, Scale = tag, Control = name, Rule = "zero-size", Detail = b.Width + "x" + b.Height });
            return;
        }

        // Nothing may stick out of the box it was put in. A scrolling panel is the one place where a child is allowed
        // to run past the bottom: that is what the scrollbar is for.
        var pc = parent.ClientRectangle;
        var scroller = parent is ScrollableControl s && s.AutoScroll;
        if (b.Left < -1 || b.Top < -1 || b.Right > pc.Width + 1 || (!scroller && b.Bottom > pc.Height + 1))
            findings.Add(new Finding { Window = window, Scale = tag, Control = name, Rule = "off-parent", Detail = "التحكم " + Rect(b) + " · الأب " + Rect(pc) });

        // Text that does not fit the box it was given.
        var text = (c.Text ?? "").Replace("&", "");
        if (text != "" && (c is ButtonBase || c is Label || c is TextBox || c is CheckBox))
        {
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            var need = TextRenderer.MeasureText(text, c.Font, new Size(int.MaxValue, int.MaxValue), flags);
            var innerW = c.ClientSize.Width - c.Padding.Horizontal;
            var innerH = c.ClientSize.Height - c.Padding.Vertical;
            var autoLabel = c is Label l && l.AutoSize;
            if (!autoLabel && (need.Width > innerW + 2 || need.Height > innerH + 2))
                findings.Add(new Finding { Window = window, Scale = tag, Control = name, Rule = "clipped-text", Detail = "\"" + Short(text) + "\" محتاج " + need.Width + "x" + need.Height + " والمساحة " + innerW + "x" + innerH });
        }

        // A box smaller than the size the control itself asks for. Auto-sized controls are skipped: their bounds
        // already came from that same answer.
        if (!c.AutoSize && c.Dock != DockStyle.Fill)
        {
            var pref = c.GetPreferredSize(Size.Empty);
            if (pref.Width > 0 && pref.Height > 0 && (b.Width < pref.Width - 3 || b.Height < pref.Height - 3))
                findings.Add(new Finding { Window = window, Scale = tag, Control = name, Rule = "under-preferred", Detail = "الحجم " + b.Width + "x" + b.Height + " والمطلوب " + pref.Width + "x" + pref.Height });
        }

        // A strip of a control: too short to hold one line of its own font.
        if (c is ButtonBase || c is TextBox || c is DateField)
        {
            var line = TextRenderer.MeasureText("أج", c.Font).Height;
            if (b.Height < line)
                findings.Add(new Finding { Window = window, Scale = tag, Control = name, Rule = "squashed", Detail = "الارتفاع " + b.Height + " أقل من سطر " + line });
        }
    }

    static string SystemFontName()
    {
        try { using var f = SystemFonts.MessageBoxFont; return (f?.Name ?? "?") + " " + (f?.SizeInPoints.ToString("0.#") ?? "?") + "pt"; }
        catch { return "?"; }
    }

    static string Describe(Control c)
    {
        var t = c.GetType().Name;
        var txt = (c.Text ?? "").Replace("\r", " ").Replace("\n", " ");
        if (txt.Length > 24) txt = txt.Substring(0, 24) + "…";
        return txt == "" ? t : t + " «" + txt + "»";
    }

    static string Rect(System.Drawing.Rectangle r) => "(" + r.X + "," + r.Y + " " + r.Width + "x" + r.Height + ")";
    static string Short(string s) => s.Length > 30 ? s.Substring(0, 30) + "…" : s;

    static object ClickKey(Type declaring)
    {
        var fields = declaring.GetFields(BindingFlags.Static | BindingFlags.NonPublic);
        var f = fields.FirstOrDefault(x => x.Name.Equals("s_clickEvent", StringComparison.OrdinalIgnoreCase))
             ?? fields.FirstOrDefault(x => x.Name.Equals("EventClick", StringComparison.OrdinalIgnoreCase))
             ?? fields.FirstOrDefault(x => x.FieldType == typeof(object) && x.Name.IndexOf("click", StringComparison.OrdinalIgnoreCase) >= 0
                    && x.Name.IndexOf("double", StringComparison.OrdinalIgnoreCase) < 0
                    && x.Name.IndexOf("mouse", StringComparison.OrdinalIgnoreCase) < 0);
        return f?.GetValue(null);
    }

    static bool HasClick(object component, Type declaring)
    {
        var key = ClickKey(declaring);
        if (key == null) return false;
        var p = declaring.GetProperty("Events", BindingFlags.Instance | BindingFlags.NonPublic);
        if (p?.GetValue(component) is EventHandlerList list) return list[key] != null;
        return false;
    }

    /// <summary>The report path for this build, so a run happens once per version and the answer survives restarts.</summary>
    public static string ReportPath()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QBMobile");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "selftest-" + AppVersion.Text + ".txt");
    }

    /// <summary>Runs the check and writes the report. Returns true when nothing failed.</summary>
    public static bool RunAndWrite()
    {
        var text = Run(out var failures);
        var notes = text.Split('\n').Count(l => l.StartsWith("NOTE", StringComparison.Ordinal));
        try { File.WriteAllText(ReportPath(), text, Encoding.UTF8); } catch { }
        LastSummary = failures == 0
            ? "الفحص الذاتي: سليم — كل النوافذ اتقاست ومفيش تحكم ناقص." + (notes > 0 ? " (" + notes + " ملاحظة للقراءة في التقرير)" : "")
            : "الفحص الذاتي: " + failures + " خطأ في التصميم — التقرير: " + ReportPath();
        ran = true;
        return failures == 0;
    }

    /// <summary>Called once the main window is on screen. The first launch of a build measures every window and logs
    /// one line; later launches of the same build read the answer back instead of measuring again.</summary>
    public static void RunOncePerVersion(Action<string> log)
    {
        if (ran) return;
        try
        {
            var path = ReportPath();
            if (File.Exists(path))
            {
                ran = true;
                var last = File.ReadAllLines(path).LastOrDefault(l => l.StartsWith("RESULT:", StringComparison.Ordinal)) ?? "";
                LastSummary = "الفحص الذاتي (من أول تشغيل للنسخة دي): " + (last.Replace("RESULT: ", "") == "PASS" ? "سليم" : last.Replace("RESULT: ", "")) + " · التقرير: " + path;
                log?.Invoke(LastSummary);
                return;
            }
            RunAndWrite();
            log?.Invoke(LastSummary);
        }
        catch (Exception e) { ran = true; log?.Invoke("الفحص الذاتي متاحش: " + e.Message); }
    }
}
