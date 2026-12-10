using System.Reflection;

namespace QbMobileExporter;

/// <summary>One place that answers "which build is this", read from the assembly itself, so the About line, the log
/// line and a stack trace all agree with the product version that was built.</summary>
public static class AppVersion
{
    public static string Text
    {
        get
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (!string.IsNullOrWhiteSpace(info)) return info.Split('+')[0];
                return asm.GetName().Version?.ToString(3) ?? "0.0.0";
            }
            catch { return "0.0.0"; }
        }
    }
}
