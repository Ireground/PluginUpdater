using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace PluginUpdater;

/// <summary>
/// Talks to the public GitHub API (no login needed: all Ireground repos are public).
/// Answers are cached with ETags: GitHub doesn't count "nothing changed" answers
/// against the 60-requests-per-hour limit, so checking often stays free.
/// </summary>
public class GitHub
{
    public const string Owner = "Ireground";

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All });
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PluginUpdater", "1.0"));
        h.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        h.Timeout = TimeSpan.FromMinutes(30);
        return h;
    }

    static string CacheDir => Path.Combine(AppState.Dir, "cache");

    public class RateLimitException : Exception
    {
        public RateLimitException(string m) : base(m) { }
    }

    /// <summary>GET an API path; returns null on 404.</summary>
    public static async Task<JsonDocument> GetJson(string path)
    {
        Directory.CreateDirectory(CacheDir);
        var key = string.Concat(path.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        var bodyFile = Path.Combine(CacheDir, key + ".json");
        var etagFile = Path.Combine(CacheDir, key + ".etag");

        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com" + path);
        if (File.Exists(bodyFile) && File.Exists(etagFile))
        {
            var et = File.ReadAllText(etagFile).Trim();
            if (et.Length > 0) req.Headers.TryAddWithoutValidation("If-None-Match", et);
        }

        using var resp = await Http.SendAsync(req);
        if (resp.StatusCode == HttpStatusCode.NotModified && File.Exists(bodyFile))
            return JsonDocument.Parse(await File.ReadAllTextAsync(bodyFile));

        if (resp.StatusCode == HttpStatusCode.NotFound)
            return null;

        if (resp.StatusCode == HttpStatusCode.Forbidden || (int)resp.StatusCode == 429)
        {
            string when = "";
            if (resp.Headers.TryGetValues("X-RateLimit-Reset", out var v) && long.TryParse(v.FirstOrDefault(), out var secs))
                when = " Try again after " + DateTimeOffset.FromUnixTimeSeconds(secs).ToLocalTime().ToString("HH:mm") + ".";
            if (File.Exists(bodyFile))
                return JsonDocument.Parse(await File.ReadAllTextAsync(bodyFile)); // use the last answer we had
            throw new RateLimitException("GitHub's hourly check limit was reached." + when);
        }

        resp.EnsureSuccessStatusCode();
        var text = await resp.Content.ReadAsStringAsync();
        try
        {
            await File.WriteAllTextAsync(bodyFile, text);
            await File.WriteAllTextAsync(etagFile, resp.Headers.ETag?.ToString() ?? "");
        }
        catch { }
        return JsonDocument.Parse(text);
    }

    /// <summary>Download a release file, reporting progress 0..1.</summary>
    public static async Task Download(string url, string dest, Action<double> progress, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Clear();
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? -1;
        var tmp = dest + ".part";
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var fs = File.Create(tmp))
        {
            var buf = new byte[1 << 16];
            long done = 0; int n; var last = DateTime.MinValue;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0 && (DateTime.Now - last).TotalMilliseconds > 100)
                {
                    last = DateTime.Now;
                    progress?.Invoke((double)done / total);
                }
            }
        }
        File.Move(tmp, dest, true);
        progress?.Invoke(1);
    }
}
