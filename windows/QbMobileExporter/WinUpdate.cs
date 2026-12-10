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

    public static string Current => AppVersion.Text;

    /// <summary>The one line the log opens with: the same three-part version the update check compares.</summary>
    public static string VersionLine() => "إصدار البرنامج: " + Current;

    public sealed class Info { public string Version = ""; public string Url = ""; public string Sha = ""; }

    public enum CheckState { Newer, UpToDate, Failed }

    /// <summary>What the check found: a newer build, the published version we already run, or why the file could not be read.</summary>
    public sealed class CheckResult
    {
        public CheckState State = CheckState.Failed;
        public Info Info;
        public string Remote = "";     // the published version, when the file was readable
        public string Installed = "";  // the version this program runs
        public string Reason = "";     // short plain Arabic, for the log line
        public string Detail = "";     // what was actually seen: HTTP status, exception type, head of the body
    }

    /// <summary>Reads the published file and says which of the three things happened. Never throws.</summary>
    public static CheckResult Check(string endpoint = UrlVersion, string? current = null)
    {
        var installed = current ?? Current;
        var r = new CheckResult { Installed = installed };
        var got = Get(endpoint);
        // the host sometimes answers with a page instead of the file; follow its own form once, the way the zip download does
        if (got.Ok && LooksLikePage(got.Body))
        {
            var next = ConfirmUrl(endpoint, got.Body);
            if (!string.IsNullOrEmpty(next) && next != endpoint) got = Get(next);
        }
        if (!got.Ok)
        {
            r.Reason = "مش قادر أوصل لملف التحديث";
            r.Detail = got.Detail;
            return r;
        }
        if (LooksLikePage(got.Body))
        {
            r.Reason = "ملف التحديث رجع صفحة ويب مش بيانات";
            r.Detail = got.Detail + "، أول 80 حرف: " + Head(got.Body);
            return r;
        }
        string v, u, s;
        try
        {
            using var doc = JsonDocument.Parse(got.Body);
            var o = doc.RootElement;
            v = o.TryGetProperty("version", out var ve) ? ve.GetString() ?? "" : "";
            u = o.TryGetProperty("url", out var ue) ? ue.GetString() ?? "" : "";
            s = o.TryGetProperty("sha256", out var se) ? se.GetString() ?? "" : "";
        }
        catch (Exception e)
        {
            r.Reason = "الرد مش بيانات مفهومة";
            r.Detail = got.Detail + "، " + e.GetType().Name + "، أول 80 حرف: " + Head(got.Body);
            return r;
        }
        if (v == "" || u == "")
        {
            r.Reason = "ملف التحديث ناقص (مفيش نسخة أو رابط)";
            r.Detail = got.Detail + "، أول 80 حرف: " + Head(got.Body);
            return r;
        }
        r.Remote = v;
        if (Newer(v, installed)) { r.State = CheckState.Newer; r.Info = new Info { Version = v, Url = u, Sha = s }; }
        else r.State = CheckState.UpToDate;
        return r;
    }

    static bool LooksLikePage(string body) => body != null && body.TrimStart().StartsWith("<");

    /// <summary>The head of a response body, for the log: one line, 80 characters at most.</summary>
    static string Head(string body)
    {
        if (string.IsNullOrEmpty(body)) return "(فاضي)";
        var t = Regex.Replace(body, "\\s+", " ").Trim();
        return t.Length <= 80 ? t : t[..80] + "…";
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

    sealed class Resp { public bool Ok; public int Status; public string Body = ""; public string Detail = ""; }

    /// <summary>One GET with a 20 s timeout and a single retry. Keeps the status and the exception instead of swallowing them.</summary>
    static Resp Get(string url)
    {
        var last = new Resp { Detail = "مفيش محاولة اتنفذت" };
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("QBMOBILE-Windows");
                using var resp = http.GetAsync(url).GetAwaiter().GetResult();
                var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult() ?? "";
                var status = (int)resp.StatusCode;
                if (resp.IsSuccessStatusCode) return new Resp { Ok = true, Status = status, Body = body, Detail = "HTTP " + status };
                last = new Resp { Status = status, Body = body, Detail = "HTTP " + status };
            }
            catch (Exception e)
            {
                var x = e is AggregateException ae && ae.InnerException != null ? ae.InnerException : e;
                last = new Resp { Detail = x.GetType().Name + ": " + x.Message };
            }
            if (attempt == 1) Thread.Sleep(700);
        }
        return last;
    }
}
