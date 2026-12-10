using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace QbMobileExporter;

/// <summary>
/// The Windows half of the update check, the same shape as the Android one: one published file with a version and a
/// link, read only when he presses the button. The downloaded zip is checked against the published hash before anything
/// is replaced, and the swap happens after this program exits, so the running exe is never overwritten under itself.
/// </summary>
public static class WinUpdate
{
    /// <summary>The published file: {"version":"1.29.0","url":"…zip","sha256":"…"}.</summary>
    public const string UrlVersion = "https://drive.google.com/uc?export=download&id=1sxWfAYaXJtM-tiU2JBKIWeMBgJILPAr_";

    public static string Current => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    public sealed class Info { public string Version = ""; public string Url = ""; public string Sha = ""; }

    /// <summary>Reads the published file. Null when it cannot be read or when this build is already the newest.</summary>
    public static Info Check(string endpoint = UrlVersion, string? current = null)
    {
        try
        {
            var text = Get(endpoint);
            if (string.IsNullOrWhiteSpace(text)) return null;
            using var doc = JsonDocument.Parse(text);
            var o = doc.RootElement;
            var v = o.TryGetProperty("version", out var ve) ? ve.GetString() ?? "" : "";
            var u = o.TryGetProperty("url", out var ue) ? ue.GetString() ?? "" : "";
            var s = o.TryGetProperty("sha256", out var se) ? se.GetString() ?? "" : "";
            if (v == "" || u == "") return null;
            return Newer(v, current ?? Current) ? new Info { Version = v, Url = u, Sha = s } : null;
        }
        catch { return null; }
    }

    /// <summary>True when the published version is ahead of the installed one, compared by number, not by text.</summary>
    public static bool Newer(string remote, string installed)
    {
        var a = Parts(remote); var b = Parts(installed);
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            var x = i < a.Count ? a[i] : 0; var y = i < b.Count ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    static List<int> Parts(string v) => v.Trim().Split('.', '-', '+', ' ')
        .Where(p => p.Length > 0).Select(p => int.TryParse(new string(p.TakeWhile(char.IsDigit).ToArray()), out var n) ? n : 0).ToList();

    /// <summary>Downloads the build and proves it is the published one. Returns the zip path, or null with a reason.</summary>
    public static string? Download(Info info, out string error, Action<int>? progress = null)
    {
        error = "";
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "qbmobile-update-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var zip = Path.Combine(dir, "QBMobile.zip");
            var target = info.Url;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (!Fetch(target, zip, progress)) { error = "التنزيل فشل."; return null; }
                if (IsZip(zip)) break;
                // the host answers with its virus-scan page first; the form in it names the real request
                var html = File.ReadAllText(zip, Encoding.UTF8);
                File.Delete(zip);
                var next = ConfirmUrl(target, html) ?? (target.Contains("confirm=") ? null : target + (target.Contains('?') ? "&" : "?") + "confirm=t");
                if (next == null || next == target) { error = "الرابط مش بيرجّع ملف التحديث."; return null; }
                target = next;
                if (attempt == 2) { error = "الرابط مش بيرجّع ملف التحديث."; return null; }
            }
            if (!IsZip(zip)) { error = "الملف اللي نزل مش ملف تحديث."; return null; }
            if (info.Sha != "")
            {
                var got = Sha256(zip);
                if (!string.Equals(got, info.Sha, StringComparison.OrdinalIgnoreCase)) { error = "بصمة الملف مش مطابقة للمنشور، فوقفت."; return null; }
            }
            return zip;
        }
        catch (Exception e) { error = e.Message; return null; }
    }

    /// <summary>Replaces this program's files after it exits, then starts it again. Nothing is touched before that.</summary>
    public static bool Apply(string zipPath, out string error)
    {
        error = "";
        try
        {
            var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName!;
            var dir = Path.GetDirectoryName(exe)!;
            var stage = Path.Combine(Path.GetDirectoryName(zipPath)!, "unpacked");
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            ZipFile.ExtractToDirectory(zipPath, stage);
            if (!File.Exists(Path.Combine(stage, Path.GetFileName(exe)))) { error = "ملف التحديث مفيهوش البرنامج."; return false; }
            var cmd = Path.Combine(Path.GetDirectoryName(zipPath)!, "apply.cmd");
            File.WriteAllText(cmd,
                "@echo off\r\n" +
                "timeout /t 2 /nobreak >nul\r\n" +
                "xcopy /Y /E /I \"" + stage + "\\*\" \"" + dir + "\\\" >nul\r\n" +
                "start \"\" \"" + exe + "\"\r\n" +
                "rd /s /q \"" + Path.GetDirectoryName(zipPath)! + "\"\r\n", Encoding.Default);
            Process.Start(new ProcessStartInfo(cmd) { UseShellExecute = true, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
            return true;
        }
        catch (Exception e) { error = e.Message; return false; }
    }

    public static string ConfirmUrl(string baseUrl, string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var action = Regex.Match(html, "<form[^>]*action=\"([^\"]+)\"", RegexOptions.IgnoreCase).Groups[1].Value.Replace("&amp;", "&");
        var fields = Regex.Matches(html, "<input[^>]*type=\"hidden\"[^>]*name=\"([^\"]+)\"[^>]*value=\"([^\"]*)\"", RegexOptions.IgnoreCase);
        if (fields.Count == 0) return null;
        var root = action != "" ? action : baseUrl.Split('?')[0];
        var q = new StringBuilder();
        foreach (Match f in fields)
        {
            if (q.Length > 0) q.Append('&');
            q.Append(f.Groups[1].Value).Append('=').Append(Uri.EscapeDataString(f.Groups[2].Value.Replace("&amp;", "&")));
        }
        return root + (root.Contains('?') ? "&" : "?") + q;
    }

    public static bool IsZip(string path)
    {
        try
        {
            using var f = File.OpenRead(path);
            if (f.Length < 1024) return false;
            var head = new byte[2]; f.Read(head, 0, 2);
            return head[0] == (byte)'P' && head[1] == (byte)'K';
        }
        catch { return false; }
    }

    public static string Sha256(string path)
    {
        using var s = SHA256.Create();
        using var f = File.OpenRead(path);
        return Convert.ToHexString(s.ComputeHash(f)).ToLowerInvariant();
    }

    static bool Fetch(string url, string dest, Action<int>? progress)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("QBMOBILE-Windows");
            using var resp = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode) return false;
            var total = resp.Content.Headers.ContentLength ?? 0;
            using var input = resp.Content.ReadAsStream();
            using var outF = File.Create(dest);
            var buf = new byte[81920]; long read = 0; var last = -1;
            while (true)
            {
                var n = input.Read(buf, 0, buf.Length); if (n <= 0) break;
                outF.Write(buf, 0, n); read += n;
                if (total > 0) { var p = (int)(read * 100 / total); if (p != last) { last = p; progress?.Invoke(p); } }
            }
            return new FileInfo(dest).Length > 0;
        }
        catch { return false; }
    }

    static string Get(string url)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("QBMOBILE-Windows");
            return http.GetStringAsync(url).GetAwaiter().GetResult();
        }
        catch { return ""; }
    }
}
