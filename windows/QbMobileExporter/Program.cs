namespace QbMobileExporter;
static class Program { [STAThread] static void Main() { Enc.Init(); ApplicationConfiguration.Initialize(); Application.Run(new MainForm()); } }
