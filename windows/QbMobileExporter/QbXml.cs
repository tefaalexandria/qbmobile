using System.Xml;
namespace QbMobileExporter;

public class QbError : Exception { public int Code; public QbError(int code, string msg) : base(msg) { Code = code; } }

/// <summary>Talks to QuickBooks Desktop through the official qbXML request processor (QBXMLRP2, installed with QuickBooks / the QB SDK).
/// Late-bound COM, so the project compiles without the SDK installed. Read-only: only *Query requests are ever sent.</summary>
public class QbSession : IDisposable
{
    dynamic rp; string ticket; public string Version = "6.0"; public string CompanyFile = "";
    static readonly string[] ProgIds = { "QBXMLRP2.RequestProcessor2", "QBXMLRP2.RequestProcessor", "QBXMLRP2.RequestProcessor.1", "QBXMLRP2Lib.RequestProcessor2", "QBXMLRP.RequestProcessor2", "QBXMLRP.RequestProcessor" };
    public string ProgIdUsed = "";
    public Action<string> Log;
    public System.Text.StringBuilder Requests = new();
    /// <summary>Checked before every request, so a stop never lands in the middle of one.</summary>
    public CancellationToken Token = CancellationToken.None;
    bool probed; bool probedBytes;

    /// <summary>Lists registered ProgIDs that start with QBXML (32-bit registry view) to help diagnose a missing component.</summary>
    static string FindRegistered()
    {
        try
        {
            using var hk = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.ClassesRoot, Microsoft.Win32.RegistryView.Registry32);
            var found = hk.GetSubKeyNames().Where(n => n.StartsWith("QBXML", StringComparison.OrdinalIgnoreCase) || n.StartsWith("QBFC", StringComparison.OrdinalIgnoreCase)).ToList();
            return found.Count == 0 ? "لا يوجد أي مكوّن QBXML مسجّل في ويندوز (نسخة 32 بت)." : "المكوّنات المسجّلة: " + string.Join(", ", found);
        }
        catch (Exception e) { return "تعذّر فحص السجل: " + e.Message; }
    }

    public string PathSource = "";
    /// <summary>Reads (string only) the .qbw path from the running QBW32 command line via WMI. Never touches the file.</summary>
    static List<string> DetectPathsFromProcess()
    {
        var found = new List<string>();
        try
        {
            using var s = new System.Management.ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE Name='QBW32.EXE' OR Name='QBW.EXE'");
            foreach (System.Management.ManagementBaseObject o in s.Get())
            {
                var cl = o["CommandLine"] as string; if (string.IsNullOrEmpty(cl)) continue;
                var m = System.Text.RegularExpressions.Regex.Match(cl, "(?<p>([A-Za-z]:\\\\|\\\\\\\\)[^\"]*?\\.qbw)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success && !found.Any(f => SamePath(f, m.Groups["p"].Value))) found.Add(m.Groups["p"].Value);
            }
        }
        catch { }
        return found;
    }
    /// <summary>Two paths mean the same company file when they resolve to the same full path, ignoring case.</summary>
    static bool SamePath(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try { return string.Equals(Path.GetFullPath(a.Trim().Trim('"')), Path.GetFullPath(b.Trim().Trim('"')), StringComparison.OrdinalIgnoreCase); }
        catch { return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase); }
    }
    /// <summary>The open company's name, taken from the .qbw QuickBooks is running with: WOOD WORLD.qbw gives WOOD WORLD.
    /// The saved file is named after the company, so he never has to name it himself.</summary>
    /// <summary>The company name QuickBooks shows in its own window title, or "" when no company is open.</summary>
    public static string TitleCompanyName()
    {
        try
        {
            foreach (var pr in System.Diagnostics.Process.GetProcessesByName("QBW32").Concat(System.Diagnostics.Process.GetProcessesByName("QBW")))
            {
                string t; try { pr.Refresh(); t = pr.MainWindowTitle ?? ""; } catch { continue; }
                var n = NameSuggest.CompanyFromTitle(t);
                if (n != "") return n;
            }
        }
        catch { }
        return "";
    }

    public static string SuggestedName()
    {
        // The company QuickBooks has open right now, read from its own window title. The process command line keeps the
        // path QuickBooks was started with, which goes stale the moment he switches company inside QuickBooks, and that
        // is how "Canadian company.TEFA" was suggested while Sand codes was open.
        var fromTitle = TitleCompanyName();
        if (fromTitle != "") { SuggestedSource = "عنوان نافذة كويك بوكس المفتوحة"; return fromTitle; }
        var p = DetectPathsFromProcess().FirstOrDefault();
        if (!string.IsNullOrEmpty(p))
        {
            var n = Sanitize(Path.GetFileNameWithoutExtension(p));
            if (n != "") { SuggestedSource = "مسار ملف الشركة اللي كويك بوكس شغال عليه"; return n; }
        }
        try
        {
            if (File.Exists(LastPathFile))
            {
                var lp = File.ReadAllText(LastPathFile).Trim().Trim('"');
                if (lp != "")
                {
                    var n3 = Sanitize(Path.GetFileNameWithoutExtension(lp));
                    if (n3 != "") { SuggestedSource = "آخر ملف شركة استخدمه البرنامج"; return n3; }
                }
            }
        }
        catch { }
        SuggestedSource = "";
        return "";
    }

    public static string SuggestedSource = "";
    public static string Sanitize(string s) => NameSuggest.Sanitize(s);

    public static string LastPathFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QbMobileExporter", "lastpath.txt");

    /// <summary>True when we connected by letting QuickBooks start itself (nothing was running).</summary>
    public bool StartedQb;
    /// <summary>The caller sets this once the export finished, so Dispose leaves a QuickBooks we started alone.</summary>
    public bool Completed;
    public string ConnTypeUsed = "";
    public static string ConnTypeName = "";
    HashSet<int> qbBefore = new();
    DateTime openedAt = DateTime.Now;

    /// <summary>Running elevated? QuickBooks has to be at the same privilege level, otherwise COM cannot reach it
    /// and the SDK is free to start a QuickBooks of its own.</summary>
    static bool Elevated()
    {
        try { using var id = System.Security.Principal.WindowsIdentity.GetCurrent(); return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); }
        catch { return false; }
    }

    /// <summary>The connection type is a named member of QBXMLRP2's QBXMLRPConnectionType enum (localQBD,
    /// localQBDLaunchUI, ...). We read the name out of the type library QuickBooks registered on this machine instead
    /// of hard-coding a number; the documented order is only a fallback if the enum cannot be read.</summary>
    static int ConnType(string name, int fallback)
    {
        try
        {
            var t = Type.GetTypeFromProgID("QBXMLRP2.RequestProcessor");
            if (t != null)
                foreach (var en in t.Assembly.GetTypes())
                {
                    if (!en.IsEnum || en.Name.IndexOf("ConnectionType", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var n = Enum.GetNames(en).FirstOrDefault(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
                    if (n == null) continue;
                    var v = Convert.ToInt32(Enum.Parse(en, n, true));
                    ConnTypeName = en.FullName + "." + n + " = " + v;
                    return v;
                }
        }
        catch { }
        ConnTypeName = name + " = " + fallback + " (لم أستطع قراءة أسماء الأنواع من المكتبة، فاستخدمت الرقم المحفوظ)";
        return fallback;
    }

    string step = ""; DateTime stepAt = DateTime.Now; System.Threading.Timer watch;
    /// <summary>Names the step we are on, so a slow QuickBooks shows what it is waiting for instead of a frozen window.</summary>
    void Step(string s) { step = s; stepAt = DateTime.Now; Log?.Invoke("→ " + s); }
    void StartWatch()
    {
        stepAt = DateTime.Now;
        watch = new System.Threading.Timer(_ =>
        {
            var sec = (int)(DateTime.Now - stepAt).TotalSeconds;
            if (sec < 12) return;
            var hint = step.Contains("BeginSession")
                ? "كويك بوكس ممكن يكون بيسأل عن اسم مستخدم وكلمة مرور، أو فيه نافذة حوار مفتوحة ورا النوافذ."
                : step.Contains("OpenConnection")
                    ? "لو ظهرت نافذة تفويض في كويك بوكس اضغط Yes, always ثم Continue."
                    : "استنى شوية، ولو زادت عن دقيقتين اقفل كويك بوكس وافتحه تاني.";
            Log?.Invoke("⏳ لسه مستني: " + step + " — مرت " + sec + " ثانية. " + hint);
        }, null, 6000, 12000);
    }
    void StopWatch() { try { watch?.Dispose(); } catch { } watch = null; }

    public void Open(string qbwPath)
    {
        Enc.Log = Log;
        openedAt = DateTime.Now;
        if (Environment.Is64BitProcess) throw new Exception("البرنامج يعمل 64 بت لكن مكوّن كويك بوكس 32 بت. استخدم نسخة win-x86.");
        var qb = System.Diagnostics.Process.GetProcessesByName("QBW32").Concat(System.Diagnostics.Process.GetProcessesByName("QBW")).ToList();
        bool running = qb.Count > 0;
        if (running) qbBefore = qb.Select(p => p.Id).ToHashSet();
        int me = System.Diagnostics.Process.GetCurrentProcess().SessionId;
        foreach (var p in qb)
        {
            string title = "(تعذّر القراءة)";
            try { p.Refresh(); title = p.MainWindowTitle; } catch { }
            Log?.Invoke("عملية كويك بوكس: " + p.ProcessName + " pid=" + p.Id + " جلسة=" + p.SessionId + " (جلسة البرنامج=" + me + ") عنوان النافذة: [" + title + "]");
            if (p.SessionId != me) Log?.Invoke("⚠ تحذير: كويك بوكس في جلسة ويندوز مختلفة؛ سأحاول الاتصال على أي حال.");
            try { _ = p.MainModule; } catch (System.ComponentModel.Win32Exception) { Log?.Invoke("⚠ تحذير: لا أستطيع فحص عملية كويك بوكس (ربما تعمل كمسؤول والبرنامج لا)؛ سأحاول الاتصال على أي حال."); }
        }
        if (Elevated()) Log?.Invoke("⚠ البرنامج شغّال كمسؤول (Run as administrator). كويك بوكس لازم يكون بنفس مستوى الصلاحيات؛ الأفضل تشغيل البرنامج عادي بدون Run as administrator.");
        // A window titled "(Secondary)" is QuickBooks having opened a second instance instead of joining the running
        // one. Connecting through it is what turns one QuickBooks into three, so stop and say so.
        var secondary = new List<string>();
        foreach (var p in qb) { try { var t2 = p.MainWindowTitle ?? ""; if (t2.IndexOf("(Secondary)", StringComparison.OrdinalIgnoreCase) >= 0) secondary.Add(t2); } catch { } }
        if (secondary.Count > 0)
        {
            foreach (var st in secondary) Log?.Invoke("⚠ نسخة كويك بوكس إضافية (Secondary): [" + st + "]");
            throw new Exception("كويك بوكس عنده نافذة إضافية عنوانها فيه (Secondary)، والبرنامج مش هيتصل بيها عشان ما يفتحش نسخة تالتة.\r\n" +
                "اقفل النافذة الإضافية، واترك نسخة واحدة مفتوحة على الشركة، واضغط تصدير تاني.");
        }
        // QuickBooks itself says it has no company open. With a path we can ask it to open that company in the same
        // window; without one there is nothing to connect to.
        bool noCompany = running && qb.All(p => { try { var ti = p.MainWindowTitle ?? ""; return ti == "" || ti.IndexOf("No Company Open", StringComparison.OrdinalIgnoreCase) >= 0; } catch { return true; } });
        if (noCompany) Log?.Invoke("كويك بوكس مفتوح لكن بدون شركة (No Company Open)؛ سأستخدم المسار لفتح الشركة فيه.");
        // Which company to send: the one QuickBooks actually has open wins. A path is only a hint for when nothing can
        // be detected, because sending a path for a company that is not open makes QuickBooks try to open it (or answer
        // for the wrong company). When QuickBooks is not running, the path is the company we ask it to open.
        var typed = (qbwPath ?? "").Trim().Trim('"');
        var remembered = ""; try { if (File.Exists(LastPathFile)) remembered = File.ReadAllText(LastPathFile).Trim().Trim('"'); } catch { }
        var detected = DetectPathsFromProcess();
        if (detected.Count > 1)
            Log?.Invoke("⚠ أكثر من شركة مفتوحة في كويك بوكس (" + string.Join(" | ", detected) + "). كويك بوكس يرفض الاتصال في هذه الحالة؛ أغلق كل النسخ وافتح واحدة.");
        var open = detected.FirstOrDefault() ?? "";
        if (open != "")
        {
            qbwPath = open; PathSource = " (الشركة المفتوحة الآن)";
            var other = typed != "" && !SamePath(typed, open) ? typed : (remembered != "" && !SamePath(remembered, open) ? remembered : "");
            if (other != "")
            {
                var isTyped = typed != "" && !SamePath(typed, open);
                if (isTyped)
                    throw new Exception("المسار المكتوب لا يطابق الشركة المفتوحة في كويك بوكس.\r\nالمفتوح الآن: " + open + "\r\nالمكتوب في الخانة: " + typed + "\r\nافتح الشركة المكتوبة، أو امسح الخانة ليعمل البرنامج على الشركة المفتوحة، ثم اضغط تصدير.");
                Log?.Invoke("⚠ المسار المحفوظ من مرة سابقة لا يطابق الشركة المفتوحة، فتجاهلته.\r\n  المفتوح الآن: " + open + "\r\n  المحفوظ: " + other);
            }
        }
        else if (typed != "")
        {
            qbwPath = typed; PathSource = " (مكتوب في الخانة)";
        }
        else if (remembered != "")
        {
            qbwPath = remembered; PathSource = " (آخر مسار مستخدم، ولم أتمكن من كشف الشركة المفتوحة)";
        }
        else { qbwPath = ""; PathSource = ""; }
        // A company is open in QuickBooks. The session then attaches to whatever is open and must not be sent a path:
        // sending the path of another company is exactly what QuickBooks answers with 0x8004040A. This also covers the
        // case where the path could not be read at all, which is where a remembered path used to leak in.
        var titleName = running && !noCompany ? TitleCompanyName() : "";
        if (titleName != "")
        {
            var typedName = typed == "" ? "" : Sanitize(Path.GetFileNameWithoutExtension(typed));
            if (typedName != "" && !string.Equals(typedName, titleName, StringComparison.OrdinalIgnoreCase))
                throw new Exception("الخانة فيها مسار شركة غير اللي مفتوحة في كويك بوكس.\r\nالمفتوح الآن: " + titleName + "\r\nالمكتوب في الخانة: " + typed + "\r\nافتح الشركة المكتوبة، أو امسح الخانة ليعمل البرنامج على الشركة المفتوحة، ثم اضغط تصدير.");
            if (qbwPath != "") Log?.Invoke("هتصل بالشركة المفتوحة مباشرة بدون إرسال مسار (المسار اللي كان محدد: " + qbwPath + ").");
            qbwPath = ""; PathSource = " (الشركة المفتوحة الآن — الاتصال بدون مسار)";
        }
        qbwPath = string.IsNullOrWhiteSpace(qbwPath) ? "" : qbwPath; // only ever a string; we never open the .qbw ourselves
        // Nothing running and no path: starting QuickBooks now would leave an empty window behind. Ask for the path first.
        if (!running && qbwPath == "")
            throw new Exception("كويك بوكس غير مفتوح، ومفيش مسار محفوظ لملف الشركة. افتح الشركة في كويك بوكس ثم اضغط تصدير.");
        if (noCompany && qbwPath == "")
            throw new Exception("كويك بوكس مفتوح لكن لا توجد شركة مفتوحة فيه (No Company Open). افتح الشركة في كويك بوكس ثم اضغط تصدير.");
        Type t = null; var tried = new List<string>();
        foreach (var id in ProgIds) { t = Type.GetTypeFromProgID(id); tried.Add(id + (t != null ? " ✓" : " ✗")); if (t != null) { ProgIdUsed = id; break; } }
        if (t == null) throw new Exception("مكوّن QBXMLRP2 غير مسجّل في ويندوز. جرّبنا: " + string.Join("، ", tried) + ". " + FindRegistered() +
            " الحل: أغلق كويك بوكس، ثم افتح Command Prompt كمسؤول وسجّل الملف: cd \"C:\\Program Files (x86)\\Common Files\\Intuit\\QuickBooks\" ثم regsvr32 QBXMLRP2.dll . أو أعد تثبيت/إصلاح كويك بوكس (Repair).");
        rp = Activator.CreateInstance(t);
        // localQBD joins the QuickBooks that is already running. localQBDLaunchUI is only used when nothing is running,
        // and only after we know which company to open, so QuickBooks never starts up empty.
        var connName = running ? "localQBD" : "localQBDLaunchUI";
        int conn = ConnType(connName, running ? 1 : 2);
        ConnTypeUsed = connName + " (" + ConnTypeName + ")";
        if (!running) { StartedQb = true; Log?.Invoke("كويك بوكس غير مفتوح: البرنامج هيفتحه على الشركة " + qbwPath + " (وهيقفله لو التصدير ما كملش)."); }
        Log?.Invoke("نوع الاتصال بكويك بوكس: " + ConnTypeUsed);
        Step("الاتصال بكويك بوكس المفتوح (OpenConnection2، نوع " + connName + ")");
        StartWatch();
        try { rp.OpenConnection2("", "QB MOBILE", conn); }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { rp.OpenConnection("", "QB MOBILE"); } // older class without OpenConnection2
        finally { StopWatch(); }
        Log?.Invoke("تم الاتصال بكويك بوكس.");
        // 2 = qbFileOpenDoNotCare (works whether the file is open single or multi user). If the company file has users/passwords,
        // QuickBooks itself shows its authorization dialog (user name / password of an Admin) and we wait for it.
        Log?.Invoke("المسار المُرسل إلى كويك بوكس: " + (qbwPath == "" ? "(فارغ = الشركة المفتوحة)" : qbwPath + PathSource) + " | المكوّن: " + ProgIdUsed);
        // A running QuickBooks with no company open is asked to open this company in the window it already has. The
        // launch path is never used while a QuickBooks process exists, because that is what started a second window.
        Step(noCompany && qbwPath != ""
            ? "طلب فتح الشركة في نافذة كويك بوكس المفتوحة (BeginSession بالمسار، بدون تشغيل نسخة جديدة)"
            : running ? "فتح جلسة على الشركة المفتوحة (BeginSession)" : "فتح كويك بوكس على الشركة (BeginSession)");
        StartWatch();
        try { ticket = rp.BeginSession(qbwPath, 2); }
        catch (System.Runtime.InteropServices.COMException e)
        {
            var code = "[كود 0x" + e.ErrorCode.ToString("X8") + "] ";
            if ((uint)e.ErrorCode == 0x8004040A)
                throw new Exception(code + "كويك بوكس رافض الجلسة لأن فيه شركة تانية مفتوحة، أو أكتر من شركة مفتوحة.\r\n" +
                    "اقفل نوافذ كويك بوكس الزيادة واترك نسخة واحدة على الشركة اللي عايز تصدّرها، ثم اضغط تصدير تاني.");
            if ((uint)e.ErrorCode == 0x80040438)
                throw new Exception(code + "البرنامج مش قادر يوصل لكويك بوكس اللي مفتوح عندك.\r\n" +
                    "اقفل أي نافذة كويك بوكس زيادة ظهرت (خصوصاً لو عنوانها فيه Secondary)، واترك نسخة واحدة مفتوحة على الشركة، واضغط تصدير تاني.\r\n" +
                    (Elevated() ? "البرنامج شغّال كمسؤول (Run as administrator): اقفله وشغّله عادي، لأن كويك بوكس لازم يكون بنفس مستوى الصلاحيات.\r\n" : "") +
                    (StartedQb ? "البرنامج كان فتح كويك بوكس بنفسه لأن مفيش نسخة كانت مفتوحة، وهيتم قفلها لأن التصدير ما كملش.\r\n" : "") +
                    "لو لسه بتظهر الرسالة: اتأكد من التفويض في كويك بوكس (Yes, always) ومن مستخدم Admin. تفاصيل كويك بوكس: " + e.Message, e);
            if ((uint)e.ErrorCode == 0x80040417)
                throw new Exception(code + "كويك بوكس لم يُظهر الشركة المفتوحة للبرنامج. اكتب المسار الكامل لملف الشركة .QBW في خانة المسار (من الملف: Shift + كليك يمين ← Copy as path) ثم اضغط تصدير مرة أخرى. وبعده فقط تأكد من: الملف في وضع المستخدمين المتعدد، ومستخدم Admin، ولا توجد نافذة حوار مفتوحة في كويك بوكس. تفاصيل كويك بوكس: " + e.Message, e);
            throw new Exception(code + "تعذّر الاتصال بملف الشركة. تأكد من: التفويض في كويك بوكس (Yes, always)، مستخدم Admin، لا توجد نافذة حوار مفتوحة، والملف في وضع المستخدمين المتعدد، ثم لا ملفات .lck عالقة. تفاصيل كويك بوكس: " + e.Message, e);
        }
        finally { StopWatch(); }
        // If a QuickBooks window appeared while we were connecting to one that was already running, that is a second
        // instance and it is not the one we want. Say so instead of letting the export continue against it.
        if (running)
        {
            var now = System.Diagnostics.Process.GetProcessesByName("QBW32").Concat(System.Diagnostics.Process.GetProcessesByName("QBW")).ToList();
            var added = now.Where(p => !qbBefore.Contains(p.Id)).Select(p => { try { return p.Id + " [" + (p.MainWindowTitle ?? "") + "]"; } catch { return p.Id.ToString(); } }).ToList();
            if (added.Count > 0) Log?.Invoke("⚠ ظهرت نسخة كويك بوكس إضافية بعد الاتصال: " + string.Join(" | ", added) + " — اقفلها لو ظهرت، والتصدير بيكمل على الجلسة اللي اتفتحت.");
        }
        CompanyFile = Enc.Fix(rp.GetCurrentCompanyFileName(ticket));
        double best = 0;
        try
        {
            string[] vs = rp.QBXMLVersionsForSession(ticket);
            try { Log?.Invoke("الإصدارات اللي كويك بوكس عرضها: " + string.Join(", ", vs)); } catch { }
            foreach (var v in vs) if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d <= 12.0 && d > best) best = d;
        }
        catch { }
        if (best < 2.0)
        { // ask QuickBooks itself which qbXML versions it supports
            Version = "2.0";
            var host = Send("<HostQueryRq/>");
            foreach (XmlNode n in host.SelectNodes("//SupportedQBXMLVersion")) if (double.TryParse(n.InnerText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d <= 12.0 && d > best) best = d;
        }
        if (best < 2.0) throw new Exception("تعذّر تحديد إصدار qbXML المدعوم من كويك بوكس.");
        // Transfer needs 12.0, but the session version applies to every request, so prove QuickBooks accepts it
        // before the whole export runs on it, and step down rather than export nothing.
        if (best < 12.0) Log?.Invoke("كويك بوكس ما عرضش إصدار 12.0 — أعلى إصدار معروض " + best.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "، والتحويلات بين الحسابات محتاجة 12.0.");
        var ok = false;
        foreach (var v in new[] { best, 11.0, 10.0, 9.0, 8.0 })
        {
            if (v > best) continue;
            Version = v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            Log?.Invoke("بجرّب qbXML " + Version + "…");
            try { Send("<HostQueryRq/>"); Log?.Invoke("إصدار qbXML المستخدم: " + Version); ok = true; break; }
            catch (QbError qe) { Log?.Invoke("إصدار qbXML " + Version + " مرفوض من كويك بوكس (كود " + qe.Code + "): " + qe.Message); }
            catch (Exception ex) { Log?.Invoke("إصدار qbXML " + Version + " فشل: " + ex.Message); }
        }
        if (!ok) throw new Exception("كويك بوكس رفض كل إصدارات qbXML اللي جرّبناها (12.0 و11.0 و10.0 و9.0 و8.0).");
    }
    public XmlDocument Send(string body)
    {
        if (Token.IsCancellationRequested) throw new ExportCancelled();
        var req = "<?xml version=\"1.0\" encoding=\"utf-8\"?><?qbxml version=\"" + Version + "\"?><QBXML><QBXMLMsgsRq onError=\"stopOnError\">" + body + "</QBXMLMsgsRq></QBXML>";
        Requests.Append(req).Append("\r\n\r\n");
        string resp;
        try { resp = rp.ProcessRequest(ticket, req); }
        catch (System.Runtime.InteropServices.COMException e) { Log?.Invoke("الطلب المُرسل (حرفياً): " + req); throw new Exception(e.Message + " [0x" + e.ErrorCode.ToString("X8") + "]", e); }
        if (!probed)
        {
            probed = true;
            var pi = req.IndexOf("?>", 2);
            Log?.Invoke("ترويسة الطلب: " + (pi > 0 ? req.Substring(0, pi + 2) : req.Substring(0, Math.Min(80, req.Length))));
            var head = resp.Substring(0, Math.Min(200, resp.Length));
            var m = System.Text.RegularExpressions.Regex.Match(head, "encoding\\s*=\\s*[\"']([^\"']+)[\"']");
            Log?.Invoke("ترميز الاستجابة المعلن: " + (m.Success ? m.Groups[1].Value : "(غير معلن)"));
        }
        var repaired = Enc.FixDoc(resp);
        if (!probedBytes)
        {
            var before = Enc.HexProbe(resp);
            if (before != "")
            {
                probedBytes = true;
                Log?.Invoke("أول نص غير لاتيني وصل من كويك بوكس — الأكواد قبل التصحيح: " + before + " | بعد التصحيح: " + Enc.HexProbe(repaired));
            }
        }
        resp = repaired;
        var doc = new XmlDocument(); doc.LoadXml(resp);
        var r = doc.SelectSingleNode("//*[@statusCode]");
        if (r != null) { int code = int.Parse(r.Attributes["statusCode"].Value); if (code != 0 && code != 1) throw new QbError(code, r.Attributes["statusMessage"]?.Value ?? "QuickBooks error"); }
        return doc;
    }
    /// <summary>Runs a query with QuickBooks' iterator so large lists are paged (100 per call).</summary>
    /// <summary>Single (non-iterator) query, for requests that do not support iterators or MaxReturned (CompanyQuery, PreferencesQuery).</summary>
    public IEnumerable<XmlNode> QuerySimple(string rqName, string retName, string innerXml = "")
    {
        var doc = Send(innerXml == "" ? "<" + rqName + "/>" : "<" + rqName + ">" + innerXml + "</" + rqName + ">");
        foreach (XmlNode n in doc.SelectNodes("//" + retName)) yield return n;
    }
    public IEnumerable<XmlNode> Query(string rqName, string retName, string innerXml)
    {
        string iterId = null; int remaining = 1;
        var first = true;
        while (remaining > 0)
        {
            string attrs = first ? " iterator=\"Start\"" : " iterator=\"Continue\" iteratorID=\"" + iterId + "\"";
            // iterator attributes must come on the Rq element; MaxReturned is the first child after it
            var doc = Send("<" + rqName + attrs + "><MaxReturned>100</MaxReturned>" + innerXml + "</" + rqName + ">");
            var rs = doc.SelectSingleNode("//" + rqName.Replace("Rq", "Rs"));
            iterId = rs?.Attributes["iteratorID"]?.Value;
            remaining = int.Parse(rs?.Attributes["iteratorRemainingCount"]?.Value ?? "0");
            first = false;
            foreach (XmlNode n in doc.SelectNodes("//" + retName)) yield return n;
            if (iterId == null) break;
        }
    }
    public void Dispose()
    {
        try { if (ticket != null) rp.EndSession(ticket); } catch { }
        try { rp?.CloseConnection(); } catch { }
        ticket = null;
        // Never leave behind a QuickBooks we started and did not use.
        if (!StartedQb || Completed) return;
        foreach (var p2 in System.Diagnostics.Process.GetProcessesByName("QBW32").Concat(System.Diagnostics.Process.GetProcessesByName("QBW")))
        {
            if (qbBefore.Contains(p2.Id)) continue;
            try
            {
                if (p2.StartTime < openedAt.AddSeconds(-2)) continue; // it was already there before we connected
                Log?.Invoke("أقفل نسخة كويك بوكس اللي فتحها البرنامج (pid=" + p2.Id + ")");
                if (p2.CloseMainWindow() && p2.WaitForExit(10000)) continue;
                p2.Kill();
            }
            catch (Exception ex) { Log?.Invoke("تعذّر قفل نسخة كويك بوكس (pid=" + p2.Id + "): " + ex.Message); }
        }
    }
}

/// <summary>Thrown before a request when the run has been stopped. It is not an error: nothing was written.</summary>
public class ExportCancelled : Exception
{
    public ExportCancelled() : base("stopped") { }
}
