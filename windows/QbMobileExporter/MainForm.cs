using System.Windows.Forms;
namespace QbMobileExporter;

public class MainForm : Form
{
    TextBox qbw = new() { Width = 420 }, outp = new() { Width = 420 }, logBox = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    DateTimePicker from = new() { Value = new DateTime(DateTime.Today.Year, 1, 1), Format = DateTimePickerFormat.Short }, to = new() { Value = DateTime.Today, Format = DateTimePickerFormat.Short };
    Button go = new() { Text = "تصدير", AutoSize = true, Padding = new Padding(20, 6, 20, 6) };

    public MainForm()
    {
        Text = "QB MOBILE — مصدّر بيانات كويك بوكس"; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; Width = 760; Height = 640; Font = new Font("Segoe UI", 10); StartPosition = FormStartPosition.CenterScreen;
        try { this.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        var b2 = new Button { Text = "حفظ باسم…", AutoSize = true }; b2.Click += (_, _) => { var suggested = QbSession.SuggestedName();
            Log(suggested == "" ? "اسم الملف المقترح: company (مفيش شركة مفتوحة ولا مسار معروف)" : "اسم الملف المقترح: " + suggested + ".TEFA (من " + QbSession.SuggestedSource + ")"); if (suggested == "") { var t = qbw.Text.Trim().Trim('"'); if (t != "") suggested = QbSession.Sanitize(Path.GetFileNameWithoutExtension(t)); }
            using var d = new SaveFileDialog { Filter = "TEFA (*.TEFA)|*.TEFA", FileName = (suggested == "" ? "company" : suggested) + ".TEFA", DefaultExt = "TEFA", AddExtension = true, OverwritePrompt = true, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) }; if (d.ShowDialog() == DialogResult.OK) outp.Text = d.FileName; };
        var help = new Label { AutoSize = true, MaximumSize = new Size(700, 0), ForeColor = Color.DarkRed, Text = "QB MOBILE — مصدّر بيانات كويك بوكس 2012 إلى ملف .TEFA\r\n\r\n⚠ اعمل على نسخة من ملف العميل، وليس الأصل: فتح الملف في كويك بوكس يعدّل الملف نفسه.\r\n\r\nالطريقة: افتح الشركة في كويك بوكس 2012 (وضع المستخدمين المتعدد)، ثم هنا اختر مكان حفظ ملف TEFA واضغط تصدير. المسار يُرسل لكويك بوكس كنص فقط، والبرنامج لا يفتح الملف ولا يقرأه. لو كويك بوكس مفتوح على الشركة سيب الخانة فارغة والبرنامج يتصل بالشركة المفتوحة. ولو كويك بوكس مقفول، اكتب مسار ملف .QBW عشان البرنامج يفتحه بنفسه.\r\n• ملف محمول .QBM أو نسخة احتياطية .QBB: لا يمكن قراءتهما مباشرة. استعدهما أولاً من داخل كويك بوكس (File ← Open or Restore Company).\r\nأول مرة سيسأل كويك بوكس عن تفويض البرنامج: Yes, always ثم Continue. لو الملف له مستخدمين، كويك بوكس نفسه سيطلب اسم مستخدم Admin وكلمة مروره (قد تظهر النافذة خلف النوافذ الأخرى)." };
        var panel = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, Padding = new Padding(12), WrapContents = false };
        panel.Controls.Add(help);
        panel.Controls.Add(Row("مسار .QBW (الصقه هنا؛ يُملأ تلقائياً إن أمكن):", qbw)); panel.Controls.Add(Row("مكان حفظ ملف TEFA:", outp, b2));
        panel.Controls.Add(Row("من تاريخ:", from)); panel.Controls.Add(Row("إلى تاريخ:", to));
        panel.Controls.Add(new Label { AutoSize = true, ForeColor = Color.DimGray, Text = "التصدير دايماً على أساس الاستحقاق — تقارير كويك بوكس المحفوظة جوه الملف بتتحفظ بنفس الأساس ده." });
        var about = new Button { Text = "عن البرنامج", AutoSize = true }; about.Click += (_, _) => { using var af = new AboutForm(); af.ShowDialog(this); Log("عن البرنامج: " + af.Measured); };
        var upd = new Button { Text = "ابحث عن تحديث", AutoSize = true }; upd.Click += async (_, _) => await CheckUpdate(upd);
        panel.Controls.Add(go);
        panel.Controls.Add(new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Controls = { upd, about } });
        Controls.Add(logBox); Controls.Add(panel);
        // deliberately empty: the open company is what we send. The remembered path is only a fallback inside QbSession.Open.
        qbw.PlaceholderText = "اتركه فارغاً لاستخدام الشركة المفتوحة في كويك بوكس";
        go.Click += async (_, _) => await Export();
    }
    /// <summary>The button he presses: read the published file, and only then download and swap. Never on start-up.</summary>
    async Task CheckUpdate(Button btn)
    {
        btn.Enabled = false;
        try
        {
            Log("بجرب أتصل…");
            var info = await Task.Run(() => WinUpdate.Check());
            if (info == null) { Log("انت على آخر إصدار، أو مش قادر أتأكد دلوقتي."); return; }
            Log("فيه إصدار أحدث: " + info.Version + " — بنزّل…");
            var zip = await Task.Run(() => WinUpdate.Download(info, out var err, p => { if (p % 10 == 0) Log("  " + p + "%"); }));
            if (zip == null) { Log("التحديث مش نزل. جرّب تاني بعدين."); return; }
            Log("التحديث نزل ومطابق للمنشور. البرنامج هيتقفل، يتحدث، ويفتح تاني.");
            if (WinUpdate.Apply(zip, out var aerr)) { Application.Exit(); return; }
            Log("تعذّر تركيب التحديث: " + aerr);
        }
        finally { btn.Enabled = true; }
    }

    static Control Row(string label, params Control[] c) { var f = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft }; f.Controls.Add(new Label { Text = label, AutoSize = true, Width = 260, Padding = new Padding(0, 6, 0, 0) }); foreach (var x in c) f.Controls.Add(x); return f; }
    readonly System.Text.StringBuilder logBuf = new();
    void Log(string s)
    {
        lock (logBuf) logBuf.AppendLine(s);
        if (InvokeRequired) { BeginInvoke(() => logBox.AppendText(s + Environment.NewLine)); return; }
        logBox.AppendText(s + Environment.NewLine);
    }

    async Task Export()
    {
        if (outp.Text == "") { MessageBox.Show("اختر مكان حفظ الملف."); return; }
        var ext = Path.GetExtension(outp.Text).ToLowerInvariant();
        if (ext == ".qbw" || ext == ".qbb" || ext == ".qbm" || ext == ".nd" || ext == ".tlg" || ext == ".ds") { MessageBox.Show("لا تحفظ فوق ملف كويك بوكس! اختر اسماً جديداً بامتداد .TEFA."); return; }
        if (ext != ".tefa") outp.Text += ".TEFA";
        go.Enabled = false; logBox.Clear();
        var (qp, op, f, t) = (qbw.Text.Trim().Trim('"'), outp.Text, from.Value.Date, to.Value.Date);
        try
        {
            await Task.Run(() =>
            {
                // COM objects need an STA thread
                var th = new Thread(() =>
                {
                    string tmp = null; QbSession qb = null;
                    try
                    {
                        qb = new QbSession { Log = Log }; Log("الاتصال بكويك بوكس… (لو ظهرت نافذة تفويض في كويك بوكس وافق عليها)"); qb.Open(qp); Log("المكوّن: " + qb.ProgIdUsed); try { var cf = qb.CompanyFile; if (cf.EndsWith(".qbw", StringComparison.OrdinalIgnoreCase)) { Directory.CreateDirectory(Path.GetDirectoryName(QbSession.LastPathFile)); File.WriteAllText(QbSession.LastPathFile, cf); } } catch { } Log("الشركة: " + Path.GetFileName(qb.CompanyFile) + " (qbXML " + qb.Version + ")");
                        // log only, never on screen: a file named for one company that holds another is how a client ends
                        // up with someone else's numbers
                        try
                        {
                            var openName = NameSuggest.Sanitize(Path.GetFileNameWithoutExtension(qb.CompanyFile ?? ""));
                            var fileBase = NameSuggest.Sanitize(Path.GetFileNameWithoutExtension(op));
                            if (openName != "" && fileBase != "" && !string.Equals(openName, fileBase, StringComparison.OrdinalIgnoreCase))
                                Log("⚠ اسم ملف TEFA (" + fileBase + ") مش مطابق للشركة المفتوحة (" + openName + ").");
                        }
                        catch { }
                        Exporter.RawBsPath = op + ".bs.xml";
                        Exporter.ItemDiagPath = op + ".items-fields.txt";
                        using var db = QbmWriter.CreateDb(out tmp);
                        new Exporter(qb, db, f, t, false, Log).Run();
                        db.Close(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                        QbmWriter.WritePlain(tmp, op); Log("تم إنشاء الملف: " + op); Log(Enc.Summary); qb.Completed = true;
                    }
                    catch (IOException e) when ((e.HResult & 0xFFFF) is 32 or 33) { Log("ملف مستخدم من برنامج آخر: " + e.Message + " — البرنامج لا يفتح ملف الشركة؛ اختر اسم/مكان آخر لملف TEFA، واترك كويك بوكس يفتح الشركة بنفسه."); }
                    catch (Exception e) { Log("خطأ: " + e.Message + (e is System.Runtime.InteropServices.COMException ce ? " [0x" + ce.ErrorCode.ToString("X8") + "]" : "")); }
                    finally
                    {
                        if (tmp != null) QbmWriter.Wipe(tmp);
                        try { if (qb != null) { File.WriteAllText(op + ".requests.txt", qb.Requests.ToString()); Log("سجل الطلبات المُرسلة لكويك بوكس: " + op + ".requests.txt"); qb.Dispose(); } } catch { }
                        // the step log itself, next to the file: this is what gets sent when something looks wrong
                        try
                        {
                            var lp = op + ".log.txt"; string body; lock (logBuf) body = logBuf.ToString();
                            body += "سجل الخطوات محفوظ في: " + lp + Environment.NewLine;
                            File.WriteAllText(lp, body);
                            Log("سجل الخطوات محفوظ في: " + lp);
                        }
                        catch (Exception le) { Log("تعذّر حفظ سجل الخطوات: " + le.Message); }
                    }
                });
                th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
            });
        }
        finally { go.Enabled = true; }
    }
}
