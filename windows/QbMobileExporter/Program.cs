using System.Text;

namespace QbMobileExporter;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // No .NET crash dialog: a short Arabic line and the whole stack trace in a file, so the next failure names
        // itself instead of costing him a round trip.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Report(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Report(e.ExceptionObject as Exception);
        Enc.Init();
        ApplicationConfiguration.Initialize();

        // --selftest: build every window, measure it at four scales, write the report, exit 1 if anything failed.
        // No window is shown and nothing is clicked, so this runs without a person sitting in front of it.
        if (args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            var ok = SelfTest.RunAndWrite();
            var text = "";
            try { text = File.ReadAllText(SelfTest.ReportPath()); } catch { }
            var fails = text.Split('\n').Where(l => l.StartsWith("FAIL", StringComparison.Ordinal)).Take(8).ToArray();
            MessageBox.Show((ok ? "الفحص الذاتي: سليم — كل النوافذ اتقاست ومفيش تحكم ناقص." : "الفحص الذاتي: في " + fails.Length + "+ ملاحظة.") +
                Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, fails) +
                Environment.NewLine + Environment.NewLine + "التقرير: " + SelfTest.ReportPath(),
                "QB MOBILE — فحص ذاتي", MessageBoxButtons.OK, MessageBoxIcon.Information,
                MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            Environment.Exit(ok ? 0 : 1);
        }

        try { Application.Run(new MainForm()); }
        catch (Exception ex) { Report(ex); }
    }

    static void Report(Exception ex)
    {
        var path = "";
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QBMobile");
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "crash-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            File.WriteAllText(path, DateTime.Now.ToString("s") + Environment.NewLine +
                (ex?.ToString() ?? "unknown") + Environment.NewLine, Encoding.UTF8);
        }
        catch { }
        try
        {
            MessageBox.Show("حصل خطأ غير متوقع، والبرنامج سجّل تفاصيله في الملف ده:" + Environment.NewLine + path,
                "QB MOBILE", MessageBoxButtons.OK, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1,
                MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
        }
        catch { }
    }
}
