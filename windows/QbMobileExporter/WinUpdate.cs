using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace QbMobileExporter;

/// <summary>
/// The Windows updater reads the public GitHub release list. It chooses the newest release with a Windows zip, then
/// checks the downloaded bytes against that release asset's SHA-256 before replacing the current files.
/// </summary>
public static class WinUpdate
{
    /// <summary>GitHub releases for QB Mobile; the app selects the newest release that has the Windows zip asset.</summary>
    public const string UrlVersion = "https://api.github.com/repos/tefaalexandria/qbmobile/releases?per_page=100";
    static readonly Regex WindowsZipName = new(@"^qbmobile-windows-(?<version>\d+(?:\.\d+){1,3})\.zip$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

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

    /// <summary>Reads GitHub releases until it finds the newest Windows asset. Never throws or trusts an unverified zip.</summary>
    public static CheckResult Check(string endpoint = UrlVersion, string? current = null)
    {
        var installed = current ?? Current;
        var r = new CheckResult { Installed = installed };
        const int pageSize = 100;
        const int maxPages = 10;
        for (var page = 1; page <= maxPages; page++)
        {
            var got = Get(PageUrl(endpoint, page));
            if (!got.Ok)
            {
                r.Reason = "مش قادر أوصل لإصدارات GitHub";
                r.Detail = got.Detail;
                return r;
            }
            var info = ParseLatestWindowsRelease(got.Body, out var releaseCount, out var parseError);
            if (parseError != "")
            {
                r.Reason = "رد GitHub مش قائمة إصدارات مفهومة";
                r.Detail = got.Detail + "، " + parseError;
                return r;
            }
            if (info != null)
            {
                r.Remote = info.Version;
                if (!ValidSha(info.Sha))
                {
                    r.Reason = "إصدار ويندوز على GitHub مفيهوش بصمة SHA-256 صالحة";
                    r.Detail = "الإصدار " + info.Version;
                    return r;
                }
                if (!IsGitHubReleaseUrl(info.Url))
                {
                    r.Reason = "رابط تنزيل إصدار ويندوز مش رابط GitHub متوقع";
                    r.Detail = info.Url;
                    return r;
                }
                if (Newer(info.Version, installed))
                {
                    r.State = CheckState.Newer;
                    r.Info = info;
                }
                else r.State = CheckState.UpToDate;
                return r;
            }
            if (releaseCount < pageSize) break;
        }
        r.Reason = "مفيش ملف ويندوز منشور في إصدارات GitHub اللي اتفحصت";
        r.Detail = "تم فحص حتى " + maxPages + " صفحة من سجل الإصدارات";
        return r;
    }

    static string PageUrl(string endpoint, int page)
    {
        var withPage = Regex.Replace(endpoint, @"([?&])page=\d+", "${1}page=" + page, RegexOptions.IgnoreCase);
        if (withPage != endpoint) return withPage;
        return endpoint + (endpoint.Contains('?') ? "&" : "?") + "page=" + page;
    }

    public static Info ParseLatestWindowsRelease(string json, out int releaseCount, out string error)
    {
        releaseCount = 0;
        error = "";
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                error = "الجذر مش قائمة JSON";
                return null;
            }
            var releases = doc.RootElement;
            releaseCount = releases.GetArrayLength();
            Info best = null;
            DateTimeOffset bestPublished = DateTimeOffset.MinValue;
            foreach (var release in releases.EnumerateArray())
            {
                if (release.ValueKind != JsonValueKind.Object ||
                    (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)) continue;
                var published = release.TryGetProperty("published_at", out var pe) ? pe.GetString() : null;
                var publishedAt = DateTimeOffset.TryParse(published, out var parsed) ? parsed : DateTimeOffset.MinValue;
                if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;
                foreach (var asset in assets.EnumerateArray())
                {
                    if (asset.ValueKind != JsonValueKind.Object) continue;
                    var name = asset.TryGetProperty("name", out var ne) ? ne.GetString() ?? "" : "";
                    var match = WindowsZipName.Match(name);
                    if (!match.Success) continue;
                    var url = asset.TryGetProperty("browser_download_url", out var ue) ? ue.GetString() ?? "" : "";
                    var digest = asset.TryGetProperty("digest", out var de) ? de.GetString() ?? "" : "";
                    if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) digest = digest[7..];
                    var candidate = new Info { Version = match.Groups["version"].Value, Url = url, Sha = digest.Trim() };
                    if (best == null || publishedAt > bestPublished ||
                        (publishedAt == bestPublished && Newer(candidate.Version, best.Version)))
                    {
                        best = candidate;
                        bestPublished = publishedAt;
                    }
                }
            }
            return best;
        }
        catch (Exception e)
        {
            error = e.GetType().Name + ": " + e.Message;
            return null;
        }
    }

    static bool ValidSha(string value) => Regex.IsMatch(value ?? "", @"\A[0-9a-fA-F]{64}\z");

    static bool IsGitHubReleaseUrl(string value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.StartsWith("/tefaalexandria/qbmobile/releases/download/", StringComparison.OrdinalIgnoreCase);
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

    /// <summary>Downloads the selected GitHub asset and requires its published SHA-256 before returning the zip.</summary>
    public static string? Download(Info info, out string error, Action<int>? progress = null)
    {
        error = "";
        if (info == null || !IsGitHubReleaseUrl(info.Url)) { error = "رابط التحديث مش رابط GitHub متوقع."; return null; }
        if (!ValidSha(info.Sha)) { error = "بصمة تحديث GitHub غير صالحة."; return null; }
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "qbmobile-update-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            var zip = Path.Combine(dir, "QBMobile.zip");
            if (!Fetch(info.Url, zip, progress)) { error = "التنزيل فشل."; return null; }
            if (!IsZip(zip)) { error = "الملف اللي نزل مش ملف تحديث."; File.Delete(zip); return null; }
            var got = Sha256(zip);
            if (!string.Equals(got, info.Sha, StringComparison.OrdinalIgnoreCase))
            {
                error = "بصمة الملف مش مطابقة للمنشور، فوقفت.";
                File.Delete(zip);
                return null;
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

    /// <summary>One GitHub API request with a short timeout and a single retry.</summary>
    static Resp Get(string url)
    {
        var last = new Resp { Detail = "مفيش محاولة اتنفذت" };
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("QBMOBILE-Windows");
                http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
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
