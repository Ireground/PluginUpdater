using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PluginUpdater;

// ─────────────────────────────────────────────────────────────────────────────
//  "Other plugins" tab: third-party VST3s in the VST3 folder.
//  1. Scan the folder and read each plugin's version from the file (no plugin is loaded).
//  2. Plugins from companies with their own updater app (Waves Central, Native Access…) are grouped, not checked.
//  3. For the rest, find the plugin's KVR Audio page once (remembered), read the newest version from it.
//  Nothing is ever downloaded or installed: "Get update" opens a web page.
// ─────────────────────────────────────────────────────────────────────────────

public enum OtherStatus { NotChecked, Checking, UpToDate, UpdateAvailable, Manual, SelfUpdating }

public class OtherPlugin
{
    public string Key = "";            // file/bundle name, e.g. "Sylenth1.vst3"
    public string Name = "";           // shown name
    public string Vendor = "";
    public string Path = "";           // .vst3 file or bundle folder
    public string InstalledText = "";  // "3.0.7.3" or "" when the file has no version
    public int[] Installed;
    public DateTime FileDate;
    public string Manager = "";        // "Waves Central" etc. when the company has its own updater

    public string LatestText = "";
    public int[] Latest;
    public OtherStatus Status = OtherStatus.NotChecked;
    public string Note = "";           // short reason, shown under the name
}

/// <summary>What PluginUpdater remembers per third-party plugin (inside state.json).</summary>
public class OtherRecord
{
    public string KvrUrl { get; set; } = "";      // found automatically, or set by "Fix link…"
    public bool KvrSearched { get; set; }         // searched once and found nothing: don't search again
    public string Link { get; set; } = "";        // the user's own update page (used by "Get update")
    public string Latest { get; set; } = "";
    public DateTime LatestCheckedAt { get; set; }
    public bool Hidden { get; set; }
}

// ───────────────────────── versions ─────────────────────────

public static class Ver
{
    /// <summary>"v3.0.7.3" / "1,3,7,0" / "3.073" → numbers, trailing zeros dropped. null if there is no number.</summary>
    public static int[] Parse(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Replace(',', '.');
        var m = Regex.Match(s, @"\d+(?:\.\d+)*");
        if (!m.Success) return null;
        var raw = m.Value.Split('.');
        // "3.073" means 3.0.7.3 (a leading zero only makes sense digit by digit)
        if (raw.Length == 2 && raw[1].Length >= 2 && raw[1][0] == '0' && raw[0].Length <= 9 && int.TryParse(raw[0], out var major))
        {
            var d = new List<int> { major };
            d.AddRange(raw[1].Select(ch => ch - '0'));
            return Trim(d);
        }
        var parts = new List<int>();
        foreach (var p in raw)
        {
            if (p.Length > 9 || !int.TryParse(p, out var n)) return null;
            parts.Add(n);
        }
        return Trim(parts);
    }

    static int[] Trim(List<int> parts)
    {
        while (parts.Count > 1 && parts[^1] == 0) parts.RemoveAt(parts.Count - 1);
        return parts.ToArray();
    }

    /// <summary>Also read "3.073" as 3.0.7.3 (some companies write versions like that).</summary>
    static int[] DigitSplit(int[] v)
    {
        var parts = new List<int> { v[0] };
        foreach (var n in v.Skip(1))
            foreach (var c in n.ToString()) parts.Add(c - '0');
        return Trim(parts);
    }

    static int Plain(int[] a, int[] b)
    {
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        return 0;
    }

    /// <summary>Compare two versions. Written-differently-but-equal ("3.073" vs "3.0.7.3") counts as equal.</summary>
    public static int Compare(int[] a, int[] b)
    {
        int c = Plain(a, b);
        if (c == 0) return 0;
        var da = DigitSplit(a); var db = DigitSplit(b);
        if (Plain(da, b) == 0 || Plain(a, db) == 0 || Plain(da, db) == 0) return 0;
        return c;
    }

    public static string Show(int[] v) => v == null ? "" : string.Join(".", (v.Length == 1 ? new[] { v[0], 0 } : v).Select(n => n.ToString()));
}

// ───────────────────────── scanning ─────────────────────────

public static class OtherScanner
{
    /// <summary>Companies that update their plugins through their own app. Matched against company name and file name.</summary>
    static readonly (string manager, string[] keys)[] Managers =
    {
        ("Waves Central", new[] { "waves audio", "waveshell" }),
        ("Native Access", new[] { "native instruments", "kontakt", "battery 4", "massive x", "reaktor", "guitar rig", "izotope" }),
        ("Arturia Software Center", new[] { "arturia", "analog lab", "pigments", "dx7 v", "jun-6 v", "jup-8 v", "mini v3", "op-xa v", "sem v2", "solina v2", "stage-73 v2", "mellotron v", "matrix-12 v2", "prophet-5 v", "chorus jun-6", "filter ms-20", "tape mello-fi" }),
        ("Plugin Alliance Installation Manager", new[] { "plugin alliance", "brainworx", "bx_", "acme ", "amek ", "black box analog", "dangerous bax", "knif audio", "looptrotter", "maag eq", "neold", "purple audio", "spl big", "unfiltered audio", "tbtech", "adptr", "fiedler audio" }),
        ("IK Product Manager", new[] { "ik multimedia", "tr5 ", "modo bass" }),
        ("Auto-Tune Central", new[] { "antares", "auto-tune" }),
        ("Softube Central", new[] { "softube" }),
        ("UA Connect", new[] { "universal audio", "uadx" }),
        ("Steinberg Download Assistant", new[] { "steinberg" }),
        ("MPluginManager (Melda)", new[] { "meldaproduction", "melda" }),
        ("Kilohearts Installer", new[] { "kilohearts" }),
        ("Toontrack Product Manager", new[] { "toontrack" }),
        ("Spitfire Audio app", new[] { "spitfire" }),
        ("Output Hub", new[] { "output inc", "output, inc" }),
        ("Slate Digital Connect", new[] { "slate digital" }),
        ("UVI Portal", new[] { "uvi player", "uvi workstation", "uvi falcon", "falcon.vst3" }),
        ("Celemony (Melodyne updater)", new[] { "celemony", "melodyne" }),
        ("Spectrasonics (built-in updater)", new[] { "spectrasonics", "omnisphere", "keyscape", "trilian" }),
    };

    public static string ManagerFor(string vendor, string fileName)
    {
        var hay = (" " + vendor + " | " + fileName + " ").ToLowerInvariant();
        foreach (var (manager, keys) in Managers)
            if (keys.Any(k => hay.Contains(k))) return manager;
        return "";
    }

    /// <summary>Walks the VST3 folder (vendor sub-folders included). Runs on a background thread.</summary>
    public static List<OtherPlugin> Scan(string folder, Func<string, string, bool> isMine)
    {
        var list = new List<OtherPlugin>();
        if (!Directory.Exists(folder)) return list;
        Walk(folder, 0, list, isMine);

        // Same name twice (e.g. a vendor folder copy and a loose copy): keep the newer version.
        return list.GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                   .Select(g => g.OrderByDescending(p => p.Installed == null ? 0 : 1)
                                 .ThenByDescending(p => p.FileDate).First())
                   .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static void Walk(string dir, int depth, List<OtherPlugin> list, Func<string, string, bool> isMine)
    {
        if (depth > 4) return;
        IEnumerable<string> entries;
        try { entries = Directory.EnumerateFileSystemEntries(dir).ToList(); } catch { return; }
        foreach (var e in entries)
        {
            var name = System.IO.Path.GetFileName(e);
            bool isDir = Directory.Exists(e);
            if (name.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var p = isDir ? ReadBundle(e) : ReadFile(e, e);
                    if (p != null && !isMine(p.Name, p.Vendor)) list.Add(p);
                }
                catch { }
            }
            else if (isDir && !name.Equals("Claude VSTs", StringComparison.OrdinalIgnoreCase))
                Walk(e, depth + 1, list, isMine);
        }
    }

    static OtherPlugin ReadBundle(string bundle)
    {
        // Windows binary inside the bundle: Contents\x86_64-win\Name.vst3
        string bin = null;
        var winDir = System.IO.Path.Combine(bundle, "Contents", "x86_64-win");
        if (Directory.Exists(winDir))
            bin = Directory.EnumerateFiles(winDir, "*.vst3").FirstOrDefault();
        var p = ReadFile(bin, bundle);
        if (p == null) return null;

        // Newer plugins describe themselves in moduleinfo.json — the most reliable version when present.
        var mi = System.IO.Path.Combine(bundle, "Contents", "Resources", "moduleinfo.json");
        if (File.Exists(mi))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(mi),
                    new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                var root = doc.RootElement;
                if (root.TryGetProperty("Version", out var v) && v.ValueKind == JsonValueKind.String)
                {
                    var parsed = Ver.Parse(v.GetString());
                    if (parsed != null) { p.Installed = parsed; p.InstalledText = Ver.Show(parsed); }
                }
                if (p.Vendor.Length == 0 && root.TryGetProperty("Factory Info", out var fi) &&
                    fi.TryGetProperty("Vendor", out var ven) && ven.ValueKind == JsonValueKind.String)
                    p.Vendor = ven.GetString()?.Trim() ?? "";
            }
            catch { }
        }
        p.Manager = ManagerFor(p.Vendor, p.Key);
        return p;
    }

    /// <summary>Reads the Windows version info of a plugin binary. bin may be null (bundle without a Windows binary).</summary>
    static OtherPlugin ReadFile(string bin, string shownPath)
    {
        var key = System.IO.Path.GetFileName(shownPath);
        var p = new OtherPlugin
        {
            Key = key,
            Path = shownPath,
            Name = CleanName(System.IO.Path.GetFileNameWithoutExtension(shownPath)),
        };
        try { p.FileDate = File.GetLastWriteTime(bin ?? shownPath); } catch { }
        if (bin != null && File.Exists(bin))
        {
            var fv = FileVersionInfo.GetVersionInfo(bin);
            p.Vendor = (fv.CompanyName ?? "").Split('/')[0].Trim();
            if (p.Vendor.Contains("http", StringComparison.OrdinalIgnoreCase)) p.Vendor = "";

            int[] fromNumbers = null;
            if (fv.FileMajorPart + fv.FileMinorPart + fv.FileBuildPart + fv.FilePrivatePart > 0)
                fromNumbers = Ver.Parse($"{fv.FileMajorPart}.{fv.FileMinorPart}.{fv.FileBuildPart}.{fv.FilePrivatePart}");
            var fromText = Ver.Parse(fv.ProductVersion) ?? Ver.Parse(fv.FileVersion);
            p.Installed = fromNumbers ?? fromText;
            p.InstalledText = Ver.Show(p.Installed);
        }
        p.Manager = ManagerFor(p.Vendor, key);
        return p;
    }

    /// <summary>"Hive(x64)" → "Hive", "Realphones x64" → "Realphones".</summary>
    public static string CleanName(string n)
    {
        n = Regex.Replace(n, @"[\s_-]*\(?x64\)?$", "", RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @"[\s_-]*\(?64[\s-]?bit\)?$", "", RegexOptions.IgnoreCase);
        return n.Trim();
    }
}

// ───────────────────────── newest version (KVR Audio) ─────────────────────────

public static class Kvr
{
    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, AllowAutoRedirect = true });
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 PluginUpdater/1.0");
        h.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        h.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.8");
        h.Timeout = TimeSpan.FromSeconds(25);
        return h;
    }

    public static bool IsKvrProductUrl(string url) =>
        Regex.IsMatch(url ?? "", @"^https?://(www\.)?kvraudio\.com/product/[a-z0-9_-]+", RegexOptions.IgnoreCase);

    public static string DetailsUrl(string url)
    {
        var m = Regex.Match(url, @"kvraudio\.com/product/([a-z0-9_-]+)", RegexOptions.IgnoreCase);
        return m.Success ? $"https://www.kvraudio.com/product/{m.Groups[1].Value.ToLowerInvariant()}/details" : url;
    }

    static string Alnum(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");

    /// <summary>Finds the plugin's KVR product page with a web search. null if none fits.</summary>
    public static async Task<string> FindPage(string name, string vendor, CancellationToken ct)
    {
        var searchName = Regex.Replace(name, @"\s+v?\d+(\.\d+)*$", "");       // "Trackspacer25" stays, "Mini V3" → "Mini V3"
        var q = $"site:kvraudio.com/product {searchName} {vendor}".Trim();
        var url = "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(q);
        using var resp = await Http.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"search answered {(int)resp.StatusCode}");
        var html = await resp.Content.ReadAsStringAsync(ct);
        // A "please slow down" page instead of results: don't treat that as "not found".
        if ((int)resp.StatusCode == 202 || html.Contains("anomaly", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("captcha", StringComparison.OrdinalIgnoreCase) || !html.Contains("result", StringComparison.OrdinalIgnoreCase))
            throw new HttpRequestException("search is busy");

        var slugs = new List<string>();
        foreach (Match m in Regex.Matches(html, @"href=""([^""]+)"""))
        {
            var href = WebUtility.HtmlDecode(m.Groups[1].Value);
            var u = Regex.Match(href, @"[?&]uddg=([^&]+)");
            if (u.Success) href = Uri.UnescapeDataString(u.Groups[1].Value);
            var s = Regex.Match(href, @"kvraudio\.com/product/([a-z0-9_-]+)", RegexOptions.IgnoreCase);
            if (s.Success && !slugs.Contains(s.Groups[1].Value.ToLowerInvariant())) slugs.Add(s.Groups[1].Value.ToLowerInvariant());
        }
        if (slugs.Count == 0) return null;

        // The page must actually be about this plugin: its address has to contain the plugin's name.
        var want = Alnum(Regex.Replace(searchName, @"\d+$", ""));
        var firstWord = Alnum(searchName.Split(' ', '_', '-')[0]);
        string best = slugs.FirstOrDefault(s => want.Length > 1 && Alnum(s).Contains(want))
                   ?? slugs.FirstOrDefault(s => firstWord.Length > 2 && Alnum(s).StartsWith(firstWord));
        return best == null ? null : $"https://www.kvraudio.com/product/{best}/details";
    }

    /// <summary>Reads the newest Windows/any version from a KVR product page. null if the page lists none.</summary>
    public static async Task<string> ReadLatest(string pageUrl, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(DetailsUrl(pageUrl), ct);
        if (resp.StatusCode == HttpStatusCode.NotFound) return null;
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"KVR answered {(int)resp.StatusCode}");
        var html = await resp.Content.ReadAsStringAsync(ct);
        var text = WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " "));
        text = Regex.Replace(text, @"\s+", " ");

        // KVR writes "Product Version 3.0.7.5" (one per platform). Only fall back to a bare "Version x.y"
        // when that label is missing, so things like "macOS version 10.15" can't sneak in.
        var found = Regex.Matches(text, @"Product\s+Version\s*:?\s*v?(\d+(?:[.,]\d+){1,3})", RegexOptions.IgnoreCase);
        if (found.Count == 0)
            found = Regex.Matches(text, @"(?<!(?:mac\s?os|os\s?x|windows|ios|android|nks|sdk)\s?)\bVersion\s*:?\s*v?(\d+(?:[.,]\d+){1,3})", RegexOptions.IgnoreCase);
        int[] best = null; string bestText = null;
        foreach (Match m in found)
        {
            var v = Ver.Parse(m.Groups[1].Value);
            if (v == null) continue;
            if (best == null || Ver.Compare(v, best) > 0) { best = v; bestText = m.Groups[1].Value.Replace(',', '.'); }
        }
        return bestText;
    }
}

// ───────────────────────── running a check ─────────────────────────

public static class OtherChecker
{
    static readonly TimeSpan Fresh = TimeSpan.FromHours(6);

    /// <summary>Fills in Latest/Status for every plugin. Calls changed(p) on the UI thread after each one.</summary>
    public static async Task Run(List<OtherPlugin> plugins, AppState st, Action<OtherPlugin> changed, Action<string> status, CancellationToken ct)
    {
        var todo = new List<OtherPlugin>();
        foreach (var p in plugins)
        {
            var rec = Rec(st, p);
            if (rec.Hidden) continue;                       // hidden: not worth a lookup
            if (p.Manager.Length > 0 && !st.CheckHereVendors.Contains(p.Manager, StringComparer.OrdinalIgnoreCase))
            {
                p.Status = OtherStatus.SelfUpdating; p.Note = "Updated by " + p.Manager; changed(p); continue;
            }
            // Recent answer: reuse it so pressing Check twice is instant.
            if (rec.Latest.Length > 0 && DateTime.Now - rec.LatestCheckedAt < Fresh) { Apply(p, rec.Latest); changed(p); continue; }
            if (rec.KvrSearched && rec.KvrUrl.Length == 0)
            {
                p.Status = OtherStatus.Manual; p.Note = "No version page found — use Get update or Fix link"; changed(p); continue;
            }
            p.Status = OtherStatus.Checking; changed(p);
            todo.Add(p);
        }

        int done = 0, failures = 0;
        bool searchBlocked = false;
        using var gate = new SemaphoreSlim(3);
        var searchGate = new SemaphoreSlim(1);
        var tasks = todo.Select(async p =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var rec = Rec(st, p);
                if (rec.KvrUrl.Length == 0 && !searchBlocked)
                {
                    // one search at a time, spaced out, so the search engine doesn't block us
                    await searchGate.WaitAsync(ct);
                    try
                    {
                        if (!searchBlocked)
                        {
                            try
                            {
                                var page = await Kvr.FindPage(p.Name, p.Vendor, ct);
                                rec.KvrSearched = true;
                                rec.KvrUrl = page ?? "";
                            }
                            catch (HttpRequestException) { searchBlocked = true; }
                            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { searchBlocked = true; }
                            await Task.Delay(1200, ct);
                        }
                    }
                    finally { searchGate.Release(); }
                }

                if (rec.KvrUrl.Length == 0)
                {
                    p.Status = OtherStatus.Manual;
                    p.Note = searchBlocked && !rec.KvrSearched ? "Search is busy — press Check again later" : "No version page found — use Get update or Fix link";
                }
                else
                {
                    string latest = null; bool failed = false;
                    try { latest = await Kvr.ReadLatest(rec.KvrUrl, ct); }
                    catch (HttpRequestException) { failures++; failed = true; }
                    catch (TaskCanceledException) when (!ct.IsCancellationRequested) { failures++; failed = true; }
                    if (latest != null)
                    {
                        rec.Latest = latest; rec.LatestCheckedAt = DateTime.Now;
                        Apply(p, latest);
                    }
                    else if (failed && rec.Latest.Length > 0) { Apply(p, rec.Latest); p.Note = "Page didn't answer — showing the last known version"; }
                    else
                    {
                        p.Status = OtherStatus.Manual;
                        p.Note = failed ? "Its page didn't answer — press Check again later" : "Couldn't read a version from its page";
                    }
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                p.Status = OtherStatus.Manual; p.Note = "Check failed: " + ex.Message;
            }
            finally
            {
                gate.Release();
                done++;
                status($"Checking other plugins… {done}/{todo.Count}");
                changed(p);
            }
        }).ToList();

        try { await Task.WhenAll(tasks); }
        finally { st.Save(); }
        if (failures > 0) status($"{failures} page{(failures == 1 ? "" : "s")} didn't answer — press Check again to retry them.");
    }

    public static OtherRecord Rec(AppState st, OtherPlugin p)
    {
        if (!st.Other.TryGetValue(p.Key, out var r)) st.Other[p.Key] = r = new OtherRecord();
        return r;
    }

    /// <summary>Sets Latest and the status from a version string.</summary>
    public static void Apply(OtherPlugin p, string latest)
    {
        p.LatestText = latest;
        p.Latest = Ver.Parse(latest);
        if (p.Latest == null) { p.Status = OtherStatus.Manual; p.Note = "Couldn't read a version from its page"; return; }
        p.LatestText = Ver.Show(p.Latest);
        if (p.Installed == null)
        {
            p.Status = OtherStatus.Manual;
            p.Note = "This plugin doesn't store its version in the file — open it in your DAW to see yours";
            return;
        }
        int c = Ver.Compare(p.Installed, p.Latest);
        if (c >= 0) { p.Status = OtherStatus.UpToDate; p.Note = c > 0 ? "Newer than the version KVR lists" : ""; }
        else { p.Status = OtherStatus.UpdateAvailable; p.Note = ""; }
    }

    /// <summary>Where "Get update" goes: the user's own link, else the KVR page, else a web search.</summary>
    public static string UpdateLink(AppState st, OtherPlugin p)
    {
        st.Other.TryGetValue(p.Key, out var r);
        if (r != null && r.Link.Length > 0) return r.Link;
        if (r != null && r.KvrUrl.Length > 0) return r.KvrUrl.Replace("/details", "");
        return "https://www.google.com/search?q=" + Uri.EscapeDataString($"{p.Vendor} {p.Name} download latest version".Trim());
    }
}
