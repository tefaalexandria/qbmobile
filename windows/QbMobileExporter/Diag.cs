using System;
namespace QbMobileExporter;

/// <summary>Detail a developer needs and he does not. Anything routed here goes to the step log next to the .TEFA
/// and never to the screen: raw code points, request ids, COM hex codes and key counts stay out of the log strip,
/// which is written in his language and only carries what he can read and act on.</summary>
public static class Diag
{
    public static Action<string> Write;
    public static void Say(string s) { try { Write?.Invoke(s); } catch { } }
}
