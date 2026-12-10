using System.Windows.Forms;
namespace QbMobileExporter;

public class MainForm : Form
{
    TextBox qbw = new() { Width = 420 }, outp = new() { Width = 420 }, logBox = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    DateField from = new() { Value = new DateTime(DateTime.Today.Year, 1, 1) }, to = new() { Value = DateTime.Today };
    QbButton go = new() { Text = "تصدير", AutoSize = true, Fill = Theme.Rail, BorderColor = Theme.RailDark, ForeColor = Color.White, Font = new Font("Segoe UI", 11.5f, FontStyle.Bold) };
    /// <summary>Everything that must not be touched while a run is going: the toolbar, the dates, the file row.</summary>
    readonly List<Control> lockedWhileRunning = new();
    CancellationTokenSource cts; bool running;
    // The stop colour is a muted red-brown, not an alarm red: it has to sit next to the slate-teal without shouting.
    static readonly Color StopFill = Color.FromArgb(0x9A, 0x53, 0x47), StopBorder = Color.FromArgb(0x7E, 0x44, 0x39);

    public MainForm()
    {
        // Name and version only, from the same single source the About line and the log use.
        Text = "QB MOBILE " + AppVersion.Text; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; Font = new Font("Segoe UI", 10);
        // The fixed rows (title band, fields, toolbar) are 410 high and the log strip takes the rest, so the window
        // may not be dragged shorter than that plus a usable strip: nothing is ever pushed off the bottom.
        MinimumSize = new Size(700, 410 + 120 + 39);
        StartPosition = FormStartPosition.Manual;
        // Opens at the size and place he left it, or at 900x700 centred on his screen the first time. A saved
        // rectangle that no longer fits the screen is dropped rather than opening off-screen.
        Bounds = LoadBounds();
        FormClosing += (_, _) => SaveBounds();
        // Once the window is on screen, the first launch of a build measures every window and logs one line; later
        // launches of the same build read that answer back. A defect shows up here instead of in his hands.
        Shown += (_, _) => BeginInvoke(() => SelfTest.RunOncePerVersion(Log));
        Diag.Write = s => { lock (detailBuf) detailBuf.AppendLine(s); };
        try { this.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        var b2 = new QbButton { Text = "حفظ باسم…", AutoSize = true, Fill = Color.FromArgb(0xF2, 0xF8, 0xFA), BorderColor = Theme.Line, ForeColor = Theme.Ink, Font = new Font("Segoe UI", 9f) };
        b2.Click += async (_, _) =>
        {
            b2.Enabled = false;
            // Finding the open company's path is a WMI query and can take seconds: it never runs on the UI thread,
            // because a UI thread waiting on WMI is exactly what a hang looks like.
            var suggested = await Task.Run(() => QbSession.SuggestedName());
            b2.Enabled = true;
            Log(suggested == "" ? "اسم الملف المقترح: company (مفيش شركة مفتوحة ولا مسار معروف)" : "اسم الملف المقترح: " + suggested + ".TEFA (من " + QbSession.SuggestedSource + ")");
            if (suggested == "") { var t = qbw.Text.Trim().Trim('"'); if (t != "") suggested = QbSession.Sanitize(Path.GetFileNameWithoutExtension(t)); }
            using var d = new SaveFileDialog { Filter = "TEFA (*.TEFA)|*.TEFA", FileName = (suggested == "" ? "company" : suggested) + ".TEFA", DefaultExt = "TEFA", AddExtension = true, OverwritePrompt = true, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
            if (d.ShowDialog() == DialogResult.OK) outp.Text = d.FileName;
        };
        // QuickBooks' own chrome, from his screenshot: a slate-teal rail, the light title band, the content ground,
        // white cards with a hairline, the toolbar band and the status strip. A fixed four-row table, so nothing
        // depends on dock order: title band, fields, toolbar band, and the log strip takes whatever height is left.
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Theme.Ground };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 304));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var titleBand = new Panel { Dock = DockStyle.Fill, BackColor = Theme.TitleBand, Padding = new Padding(22, 12, 22, 8) };
        var title = Theme.Text("مصدر بيانات كويك بوكس ٢٠١٢ إلى ملف .TEFA", 12, Theme.Ink, true);
        title.Dock = DockStyle.Top; title.Height = 26;
        // He tried single-user on his own machine: BeginSession against a single-user file did not complete, so this
        // line names multi-user as a requirement. Do not soften it on a reading of the connection path.
        var helpLine = Theme.Text("افتح الشركة في كويك بوكس في وضع المستخدمين المتعدد، ثم اضغط تصدير.", 9.5f, Theme.Muted);
        helpLine.Dock = DockStyle.Top; helpLine.Height = 20;
        titleBand.Controls.Add(helpLine); titleBand.Controls.Add(title);
        root.Controls.Add(titleBand, 0, 0);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, BackColor = Theme.Ground, Padding = new Padding(22, 16, 22, 0) };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // 86 = 3px margin above and below + the card's own 10px padding + an 18px caption + an 8px gap + a 34px
        // control row. The row heights have to add up exactly, or the controls are squeezed into what is left.
        foreach (var h in new[] { 86, 12, 86, 14, 44, 10, 18 }) body.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // A card body is a caption, an 8px gap and a 34px control row: the mock's inputs are 34px, so the controls
        // must not stretch to fill the card.
        static TableLayoutPanel Stack(Control caption, Control controls)
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Color.Transparent, Margin = new Padding(0) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 8));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            if (caption != null) t.Controls.Add(caption, 0, 0);
            t.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent }, 0, 1);
            t.Controls.Add(controls, 0, 2);
            return t;
        }
        var card1 = Theme.Card(); card1.Dock = DockStyle.Fill;
        var l1 = Theme.Text("اسم الملف المقترح / مكان حفظ ملف .TEFA", 8.5f, Theme.Muted);
        var row1 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent, Margin = new Padding(0) };
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
        outp.AutoSize = false; outp.Dock = DockStyle.Fill; outp.Font = new Font("Segoe UI", 9.5f); outp.BorderStyle = BorderStyle.FixedSingle;
        b2.AutoSize = false; b2.Dock = DockStyle.Fill;
        row1.Controls.Add(outp, 0, 0); row1.Controls.Add(b2, 1, 0);
        card1.Controls.Add(Stack(l1, row1));
        body.Controls.Add(card1, 0, 0);
        body.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Ground }, 0, 1);

        var card2 = Theme.Card(); card2.Dock = DockStyle.Fill;
        var row2 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = Color.Transparent, Margin = new Padding(0) };
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        row2.RowStyles.Add(new RowStyle(SizeType.Absolute, 18));
        row2.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        void DateCell(DateField picker, string caption, int col)
        {
            row2.Controls.Add(Theme.Text(caption, 8.5f, Theme.Muted), col, 0);
            picker.Dock = DockStyle.Fill; picker.Margin = new Padding(0, 0, 0, 0);
            row2.Controls.Add(picker, col, 1);
        }
        DateCell(from, "من تاريخ", 0); DateCell(to, "إلى تاريخ", 1);
        // The date card holds its own two rows (captions, then the fields), so it is not wrapped in Stack: wrapping
        // it cost 8px and left the fields 8 pixels tall, which is why the dates were invisible.
        card2.Controls.Add(row2);
        body.Controls.Add(card2, 0, 2);
        body.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Ground }, 0, 3);

        go.AutoSize = false; go.Dock = DockStyle.Fill;
        body.Controls.Add(go, 0, 4);
        body.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Ground }, 0, 5);
        body.Controls.Add(Theme.Text("أول مرة؟ اضغط «خطوات التصدير».", 8.5f, Theme.Muted), 0, 6);
        root.Controls.Add(body, 0, 1);

        var toolbarHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Band };
        toolbarHost.Paint += (_, e) =>
        {
            ControlPaint.DrawBorder(e.Graphics, toolbarHost.ClientRectangle,
                Color.FromArgb(0x9F, 0xBD, 0xC6), 0, ButtonBorderStyle.Solid,
                Color.FromArgb(0x9F, 0xBD, 0xC6), 1, ButtonBorderStyle.Solid,
                Color.FromArgb(0x9F, 0xBD, 0xC6), 0, ButtonBorderStyle.Solid,
                Color.FromArgb(0x9F, 0xBD, 0xC6), 1, ButtonBorderStyle.Solid);
        };
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Band, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(12, 3, 12, 3) };
        // A toolbar item always has a handler: the crash he hit was this lambda calling a null delegate, because
        // one item was built with no action at all.
        Button ToolItem(string text, Color chip, Action onClick)
        {
            if (onClick == null) throw new ArgumentNullException(nameof(onClick));
            var b = Theme.Flat(text, Theme.Band, Theme.Ink, Theme.Line, 28);
            b.AutoSize = true; b.Image = Theme.Chip(chip);
            b.Click += (_, _) => onClick();
            return b;
        }
        var about = ToolItem("عن البرنامج", Theme.ChipAmber, () => { using var af = new AboutForm(); af.ShowDialog(this); Log("عن البرنامج: " + af.Measured); });
        var steps = ToolItem("خطوات التصدير", Theme.ChipBlue, () => { using var sf = new StepsForm(); sf.ShowDialog(this); });
        Button upd = null;
        upd = ToolItem("ابحث عن تحديث", Theme.ChipGreen, () => _ = CheckUpdate(upd));
        lockedWhileRunning.AddRange(new Control[] { about, steps, upd, from, to, outp, b2 });
        toolbar.Controls.Add(about); toolbar.Controls.Add(steps); toolbar.Controls.Add(upd);
        toolbarHost.Controls.Add(toolbar);
        root.Controls.Add(toolbarHost, 0, 2);

        var status = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Status, Padding = new Padding(18, 9, 18, 12) };
        status.Paint += (_, e) => e.Graphics.DrawLine(new Pen(Color.FromArgb(0xC2, 0xD2, 0xD6)), 0, 0, status.Width, 0);
        logBox.BorderStyle = BorderStyle.None; logBox.BackColor = Theme.Status; logBox.ForeColor = Theme.Muted;
        logBox.Font = new Font("Segoe UI", 8.5f); logBox.Dock = DockStyle.Fill;
        var statusHead = Theme.Text("السجل", 7.5f, Theme.Muted); statusHead.Dock = DockStyle.Top; statusHead.Height = 18; statusHead.Margin = new Padding(0, 0, 0, 4);
        status.Controls.Add(logBox); status.Controls.Add(statusHead);
        root.Controls.Add(status, 0, 3);

        // The rail is the outer table's first column rather than a docked panel: in a mirrored form the first column
        // is drawn on the right, which is where the mock puts it, and the same rule then orders every other row.
        var outer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Rail };
        outer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
        outer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var rail = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Rail };
        rail.Paint += (_, e) => e.Graphics.DrawLine(new Pen(Theme.RailDark), 0, 0, 0, rail.Height);
        // The rail carries nothing: he wants his mark on the About window only.
        outer.Controls.Add(rail, 0, 0);
        outer.Controls.Add(root, 1, 0);

        Controls.Add(outer);
        go.Click += async (_, _) =>
        {
            if (running) { RequestStop(); return; }
            await Export();
        };
        FormClosing += OnClosingWhileRunning;
    }
    /// <summary>The button he presses: read the published file, and only then download and swap. Never on start-up.</summary>
    async Task CheckUpdate(Button btn)
    {
        btn.Enabled = false;
        try
        {
            // the log opens with the program version, on every export and every update check
            if (go.Enabled) { logBox.Clear(); lock (logBuf) logBuf.Clear(); }
            Log(WinUpdate.VersionLine());
            Log("بجرب أتصل…");
            var res = await Task.Run(() => WinUpdate.Check());
            if (res.State == WinUpdate.CheckState.Failed) { Log("مش قادر أتأكد من التحديث: " + res.Reason + "."); Diag.Say("فحص التحديث: " + res.Detail); return; }
            if (res.State == WinUpdate.CheckState.UpToDate) { Log("انت على آخر إصدار: " + res.Remote + " (اللي عندك " + res.Installed + ")."); return; }
            var info = res.Info;
            Log("فيه إصدار أحدث: " + info.Version + " — بنزّل…");
            var zip = await Task.Run(() => WinUpdate.Download(info, out var err, p => { if (p % 10 == 0) Log("  " + p + "%"); }));
            if (zip == null) { Log("التحديث مش نزل. جرّب تاني بعدين."); return; }
            Log("التحديث نزل ومطابق للمنشور. البرنامج هيتقفل، يتحدث، ويفتح تاني.");
            if (WinUpdate.Apply(zip, out var aerr)) { Application.Exit(); return; }
            Log("تعذّر تركيب التحديث: " + aerr);
        }
        finally { btn.Enabled = true; }
    }

    /// <summary>The window while a run is going: the button becomes the stop button and everything that would change
    /// what is being exported is locked.</summary>
    void SetBusy(bool busy)
    {
        if (IsDisposed) return;
        foreach (var c in lockedWhileRunning) c.Enabled = !busy;
        if (busy)
        {
            go.Enabled = true;
            go.Text = "إيقاف"; go.Fill = StopFill; go.BorderColor = StopBorder; go.ForeColor = Color.White;
        }
        else
        {
            go.Enabled = true;
            go.Text = "تصدير"; go.Fill = Theme.Rail; go.BorderColor = Theme.RailDark; go.ForeColor = Color.White;
        }
        go.Invalidate();
    }

    /// <summary>Asks the run to stop. It stops before the next request, never mid-request, and the window says so
    /// until the session is released.</summary>
    void RequestStop()
    {
        if (!running) return;
        go.Text = "بيوقف…"; go.Enabled = false; go.Invalidate();
        try { cts?.Cancel(); } catch { }
    }

    /// <summary>Waits for the run to finish without blocking the UI thread, so the window stays responsive and can
    /// still repaint while the session is being released.</summary>
    async Task<bool> WaitForRun(TimeSpan max)
    {
        var until = DateTime.UtcNow + max;
        while (running && DateTime.UtcNow < until) await Task.Delay(100);
        return !running;
    }

    /// <summary>Closing mid-run cancels the run the same way the stop button does, and only then closes. If the
    /// session cannot be released in time, it says so in one line and closes anyway: a closed program beats a hung
    /// one, and the worker thread is a background thread so nothing can keep the process alive.</summary>
    async void OnClosingWhileRunning(object sender, FormClosingEventArgs e)
    {
        if (!running || _closing) return;
        e.Cancel = true;
        _closing = true;
        RequestStop();
        var released = await WaitForRun(TimeSpan.FromSeconds(10));
        if (!released) Log("مقدرتش أقفل جلسة كويك بوكس في الوقت المتاح — هقفل البرنامج، وكويك بوكس هيفضل مفتوح.");
        Close();
    }
    bool _closing;

    /// <summary>Where the window was last left, one line of four numbers in the local app data folder.</summary>
    static string BoundsFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QBMobile", "window.txt");

    static Rectangle DefaultBounds()
    {
        var screen = Screen.PrimaryScreen ?? Screen.AllScreens.FirstOrDefault();
        var wa = screen?.WorkingArea ?? new Rectangle(0, 0, 1024, 768);
        var w = Math.Min(900, Math.Max(720, wa.Width - 40));
        var h = Math.Min(700, Math.Max(540, wa.Height - 40));
        return new Rectangle(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2, w, h);
    }

    Rectangle LoadBounds()
    {
        try
        {
            if (File.Exists(BoundsFile))
            {
                var p = File.ReadAllText(BoundsFile).Split(',');
                if (p.Length == 4 && int.TryParse(p[0], out var x) && int.TryParse(p[1], out var y) &&
                    int.TryParse(p[2], out var w) && int.TryParse(p[3], out var h))
                {
                    var r = new Rectangle(x, y, w, h);
                    var screen = Screen.FromRectangle(r);
                    if (r.Width >= MinimumSize.Width && r.Height >= MinimumSize.Height && screen.WorkingArea.Contains(r))
                        return r;
                }
            }
        }
        catch { }
        return DefaultBounds();
    }

    void SaveBounds()
    {
        try
        {
            if (WindowState != FormWindowState.Normal) return;
            Directory.CreateDirectory(Path.GetDirectoryName(BoundsFile));
            File.WriteAllText(BoundsFile, Left + "," + Top + "," + Width + "," + Height);
        }
        catch { }
    }

    static Control Row(string label, params Control[] c) { var f = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft }; f.Controls.Add(new Label { Text = label, AutoSize = true, Width = 260, Padding = new Padding(0, 6, 0, 0) }); foreach (var x in c) f.Controls.Add(x); return f; }
    readonly System.Text.StringBuilder logBuf = new();
    /// <summary>What a developer needs and he does not: written to the step log next to the .TEFA, never to the strip.</summary>
    readonly System.Text.StringBuilder detailBuf = new();
    void Log(string s)
    {
        lock (logBuf) logBuf.AppendLine(s);
        // A line that arrives after the window has gone must not throw: the buffer keeps it, the screen does not.
        if (IsDisposed || logBox.IsDisposed) return;
        try
        {
            if (InvokeRequired) { BeginInvoke(() => { if (!logBox.IsDisposed) logBox.AppendText(s + Environment.NewLine); }); return; }
            logBox.AppendText(s + Environment.NewLine);
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    async Task Export()
    {
        if (outp.Text == "") { MessageBox.Show("اختر مكان حفظ الملف."); return; }
        var ext = Path.GetExtension(outp.Text).ToLowerInvariant();
        if (ext == ".qbw" || ext == ".qbb" || ext == ".qbm" || ext == ".nd" || ext == ".tlg" || ext == ".ds") { MessageBox.Show("لا تحفظ فوق ملف كويك بوكس! اختر اسماً جديداً بامتداد .TEFA."); return; }
        if (ext != ".tefa") outp.Text += ".TEFA";
        // A typed date has to be a real day before anything is exported: the field refuses it rather than guessing.
        if (!from.Commit() || !to.Commit())
        {
            MessageBox.Show("التاريخ لازم يكون يوم حقيقي بصيغة يوم/شهر/سنة، زي 01/01/2026.");
            return;
        }
        logBox.Clear(); lock (logBuf) logBuf.Clear(); Log(WinUpdate.VersionLine());
        var (qp, op, f, t) = (qbw.Text.Trim().Trim('"'), outp.Text, from.Value.Date, to.Value.Date);
        cts = new CancellationTokenSource();
        var token = cts.Token;
        running = true; SetBusy(true);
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
                        qb = new QbSession { Log = Log, Token = token }; Log("الاتصال بكويك بوكس… (لو ظهرت نافذة تفويض في كويك بوكس وافق عليها)"); qb.Open(qp); Diag.Say("المكوّن: " + qb.ProgIdUsed); try { var cf = qb.CompanyFile; if (cf.EndsWith(".qbw", StringComparison.OrdinalIgnoreCase)) { Directory.CreateDirectory(Path.GetDirectoryName(QbSession.LastPathFile)); File.WriteAllText(QbSession.LastPathFile, cf); } } catch { } Log("الشركة: " + Path.GetFileName(qb.CompanyFile) + " (qbXML " + qb.Version + ")");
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
                    catch (ExportCancelled) { Log("اتوقف التصدير — مفيش ملف اتكتب."); }
                    catch (IOException e) when ((e.HResult & 0xFFFF) is 32 or 33) { Log("ملف مستخدم من برنامج آخر: " + e.Message + " — البرنامج لا يفتح ملف الشركة؛ اختر اسم/مكان آخر لملف TEFA، واترك كويك بوكس يفتح الشركة بنفسه."); }
                    catch (Exception e) { Log("خطأ: " + e.Message); if (e is System.Runtime.InteropServices.COMException ce) Diag.Say("COM 0x" + ce.ErrorCode.ToString("X8") + " · " + e); else Diag.Say(e.ToString()); }
                    finally
                    {
                        // A stopped run leaves nothing behind: no .TEFA (it is only written after the whole run), no
                        // request log, no step log, and none of the raw dumps made on the way.
                        var cancelled = token.IsCancellationRequested;
                        if (tmp != null) QbmWriter.Wipe(tmp);
                        if (cancelled)
                            foreach (var extra in new[] { op + ".bs.xml", op + ".items-fields.txt" })
                                try { if (File.Exists(extra)) File.Delete(extra); } catch { }
                        try
                        {
                            if (qb != null)
                            {
                                if (!cancelled) { File.WriteAllText(op + ".requests.txt", qb.Requests.ToString()); Log("سجل الطلبات المُرسلة لكويك بوكس: " + op + ".requests.txt"); }
                                // EndSession is the call that can sit inside QuickBooks forever. It runs here, on the
                                // worker, and the window never waits on it past its own time limit.
                                qb.Dispose();
                            }
                        }
                        catch { }
                        if (!cancelled)
                        {
                            // the step log itself, next to the file: this is what gets sent when something looks wrong
                            try
                            {
                                var lp = op + ".log.txt"; string body;
                                lock (logBuf) lock (detailBuf)
                                    body = "تفاصيل تقنية للمطور — " + DateTime.Now.ToString("s") + Environment.NewLine +
                                           detailBuf + Environment.NewLine + "سجل الشاشة:" + Environment.NewLine + logBuf;
                                body += "سجل الخطوات محفوظ في: " + lp + Environment.NewLine;
                                File.WriteAllText(lp, body);
                                Log("سجل الخطوات محفوظ في: " + lp);
                            }
                            catch (Exception le) { Log("تعذّر حفظ سجل الخطوات: " + le.Message); }
                        }
                    }
                })
                // Background on purpose: if QuickBooks never answers, a foreground thread would keep the process
                // alive after the window closed, which is the hang he sees.
                { IsBackground = true };
                th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
            });
        }
        finally
        {
            running = false; SetBusy(false);
            try { cts?.Dispose(); } catch { }
            cts = null;
        }
    }
}
