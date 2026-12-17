using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PluginUpdater;

/// <summary>Finds every Ireground repo that publishes a Windows plugin or app, and works out what is installed.</summary>
public static class Catalog
{
    public static async Task<List<Item>> Discover(Action<string> status)
    {
        status?.Invoke("Looking up your GitHub repos…");
        var repos = new List<string>();
        using (var doc = await GitHub.GetJson($"/users/{GitHub.Owner}/repos?per_page=100&type=owner"))
        {
            if (doc != null)
                foreach (var r in doc.RootElement.EnumerateArray())
                {
                    if (r.TryGetProperty("archived", out var a) && a.GetBoolean()) continue;
                    repos.Add(r.GetProperty("name").GetString());
                }
        }

        var items = new List<Item>();
        int i = 0;
        foreach (var repo in repos.OrderBy(r => r, StringComparer.OrdinalIgnoreCase))
        {
            status?.Invoke($"Checking {repo}… ({++i}/{repos.Count})");
            using var rel = await GitHub.GetJson($"/repos/{GitHub.Owner}/{repo}/releases/latest");
            if (rel == null) continue;
            var item = FromRelease(repo, rel.RootElement);
            if (item != null) items.Add(item);
        }
        return items;
    }

    static Item FromRelease(string repo, JsonElement rel)
    {
        var assets = rel.GetProperty("assets").EnumerateArray()
            .Select(a => (name: a.GetProperty("name").GetString() ?? "",
                          url: a.GetProperty("browser_download_url").GetString() ?? "",
                          size: a.GetProperty("size").GetInt64()))
            .ToList();

        DateTime published = default;
        if (rel.TryGetProperty("published_at", out var pub) && pub.ValueKind == JsonValueKind.String) published = pub.GetDateTime();
        var it = new Item
        {
            Repo = repo,
            ReleaseId = rel.GetProperty("id").GetInt64(),
            Tag = rel.GetProperty("tag_name").GetString() ?? "",
            PublishedAt = published,
            DisplayName = repo,
        };

        (string name, string url, long size) pick;
        var vst = assets.FirstOrDefault(a => a.name.EndsWith("-VST3.zip", StringComparison.OrdinalIgnoreCase));
        var setup = assets.FirstOrDefault(a => a.name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && a.name.Contains("setup", StringComparison.OrdinalIgnoreCase));
        var zip = assets.FirstOrDefault(a => a.name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

        if (vst.name != null) { it.Kind = ItemKind.Plugin; pick = vst; }
        else if (setup.name != null) { it.Kind = ItemKind.Installer; pick = setup; }
        else if (zip.name != null) { it.Kind = ItemKind.Portable; pick = zip; }
        else return null; // Android apps, empty releases, etc.

        it.AssetName = pick.name; it.AssetUrl = pick.url; it.AssetSize = pick.size;

        var body = rel.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? "" : "";
        ParseNotes(it, body);

        // the bundle named like the repo first ("StageDeck + StageDeck Send")
        it.Bundles = it.Bundles.OrderBy(x => Path.GetFileNameWithoutExtension(x).Equals(repo, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                               .ThenBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        if (it.Kind == ItemKind.Plugin && it.Bundles.Count > 0)
            it.DisplayName = string.Join(" + ", it.Bundles.Select(x => Path.GetFileNameWithoutExtension(x)));
        else if (repo.Equals("QuickMark", StringComparison.OrdinalIgnoreCase))
            it.DisplayName = "Quick Mark";
        return it;
    }

    // Release notes written by the plugin build:  Bundles: A.vst3; B.vst3 / Commit: sha / Changes: / 2026-11-30T10:00:00-05:00 | message
    static void ParseNotes(Item it, string body)
    {
        bool inChanges = false;
        foreach (var raw in body.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("Bundles:", StringComparison.OrdinalIgnoreCase))
                it.Bundles = line[8..].Split(';').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            else if (line.StartsWith("Commit:", StringComparison.OrdinalIgnoreCase))
                it.Commit = line[7..].Trim();
            else if (line.StartsWith("Changes:", StringComparison.OrdinalIgnoreCase))
                inChanges = true;
            else if (inChanges && line.Contains(" | "))
            {
                var k = line.IndexOf(" | ", StringComparison.Ordinal);
                var text = line[(k + 3)..];
                if (text.StartsWith("Publish each build as a 'latest' release", StringComparison.OrdinalIgnoreCase)) continue;
                if (DateTime.TryParse(line[..k], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d))
                    it.Changes.Add(new Change { Date = d, Text = text });
            }
        }
        if (it.Changes.Count == 0 && it.PublishedAt != default)
            it.Changes.Add(new Change { Date = it.PublishedAt, Text = "New build" });
    }

    public static DateTime NewestChange(Item it) => it.Changes.Count > 0 ? it.Changes.Max(c => c.Date) : it.PublishedAt;

    /// <summary>Works out what is on this computer and sets Status / InstalledLabel.</summary>
    public static void Detect(Item it, AppState st)
    {
        st.Installed.TryGetValue(it.Repo, out var rec);
        it.CanRollBack = rec?.Previous != null && !string.IsNullOrEmpty(rec.BackupPath) &&
                         (File.Exists(rec.BackupPath) || Directory.Exists(rec.BackupPath));

        switch (it.Kind)
        {
            case ItemKind.Plugin:
            {
                var bundles = it.Bundles.Count > 0 ? it.Bundles : rec?.Bundles ?? new List<string>();
                var found = bundles.Select(b => PluginFiles.Find(st.Vst3Folder, b)).Where(p => p != null).ToList();
                if (found.Count == 0) { Set(it, ItemStatus.NotInstalled, "Not installed", "—"); return; }
                // Put there by hand (PluginUpdater always installs folders, so a single file isn't its work):
                // the build time of the file tells which version it is.
                if (rec == null || !found.Any(Directory.Exists))
                {
                    var built = found.Select(PluginFiles.BuiltUtc).Where(d => d != null).Max();
                    if (built == null) { Set(it, ItemStatus.Unknown, "Installed by hand — update to track it", "unknown"); return; }
                    bool current = PluginFiles.IsBuildOf(built.Value, it.PublishedAt);
                    bool newer = built.Value > it.PublishedAt.ToUniversalTime();
                    Set(it, current || newer ? ItemStatus.UpToDate : ItemStatus.UpdateAvailable, current || newer ? "Up to date" : "Update available",
                        current ? it.LatestLabel : built.Value.ToLocalTime().ToString("MMM d, HH:mm"));
                    return;
                }
                bool same = (it.Commit.Length > 0 && rec.Commit.Equals(it.Commit, StringComparison.OrdinalIgnoreCase)) || rec.ReleaseId == it.ReleaseId;
                Set(it, same ? ItemStatus.UpToDate : ItemStatus.UpdateAvailable, same ? "Up to date" : "Update available", rec.Label);
                return;
            }
            case ItemKind.Installer:
            {
                var (found, ver) = FindUninstallEntry(it.Repo, it.DisplayName);
                if (!found) { Set(it, ItemStatus.NotInstalled, "Not installed", "—"); return; }
                var latest = it.Tag.TrimStart('v', 'V');
                if (Version.TryParse(ver, out var vi) && Version.TryParse(latest, out var vl))
                    Set(it, vi >= vl ? ItemStatus.UpToDate : ItemStatus.UpdateAvailable, vi >= vl ? "Up to date" : "Update available", ver);
                else if (rec != null && rec.ReleaseId == it.ReleaseId)
                    Set(it, ItemStatus.UpToDate, "Up to date", string.IsNullOrEmpty(ver) ? rec.Label : ver);
                else
                    Set(it, ItemStatus.Unknown, "Installed — version unknown", string.IsNullOrEmpty(ver) ? "unknown" : ver);
                return;
            }
            case ItemKind.Portable:
            {
                var folder = rec?.Folder;
                if (string.IsNullOrEmpty(folder)) folder = FindRunningFolder(it.Repo);
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder) || !Directory.EnumerateFiles(folder, "*.exe").Any())
                { Set(it, ItemStatus.NotInstalled, "Not installed (or folder not chosen)", "—"); return; }
                if (rec == null || rec.ReleaseId == 0) { Set(it, ItemStatus.Unknown, "Found — version unknown", "unknown"); return; }
                bool same = rec.ReleaseId == it.ReleaseId;
                Set(it, same ? ItemStatus.UpToDate : ItemStatus.UpdateAvailable, same ? "Up to date" : "Update available", rec.Label);
                return;
            }
        }
    }

    static void Set(Item it, ItemStatus s, string text, string installed)
    {
        it.Status = s; it.StatusText = text; it.InstalledLabel = installed;
    }

    /// <summary>Looks through Windows' "installed apps" list for this app.</summary>
    public static (bool found, string version) FindUninstallEntry(string repo, string display)
    {
        var views = new (RegistryHive hive, RegistryView view)[]
        {
            (RegistryHive.CurrentUser, RegistryView.Default),
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
        };
        foreach (var (hive, view) in views)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var un = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if (un == null) continue;
                foreach (var name in un.GetSubKeyNames())
                {
                    using var k = un.OpenSubKey(name);
                    var dn = k?.GetValue("DisplayName") as string;
                    if (string.IsNullOrEmpty(dn)) continue;
                    if (Matches(dn, repo) || Matches(dn, display))
                        return (true, (k.GetValue("DisplayVersion") as string ?? "").Trim());
                }
            }
            catch { }
        }
        return (false, "");
    }

    static bool Matches(string displayName, string want)
    {
        if (string.IsNullOrEmpty(want)) return false;
        if (displayName.Equals(want, StringComparison.OrdinalIgnoreCase)) return true;
        // Inno Setup names it "WhatYouHear version 1.0.2"
        return Regex.IsMatch(displayName, "^" + Regex.Escape(want) + @"(\s+version\b|\s+\d)", RegexOptions.IgnoreCase);
    }

    /// <summary>If a portable app is running right now, its folder tells us where it lives.</summary>
    public static string FindRunningFolder(string repo)
    {
        foreach (var name in new[] { repo, repo.Replace("QuickMark", "Quick Mark") })
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try { var f = p.MainModule?.FileName; if (!string.IsNullOrEmpty(f)) return Path.GetDirectoryName(f); }
                    catch { }
                }
            }
            catch { }
        }
        return null;
    }

    /// <summary>DAWs that lock plugin files while they're open.</summary>
    public static List<string> RunningDaws()
    {
        var found = new List<string>();
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                var n = p.ProcessName.ToLowerInvariant();
                if (n.StartsWith("reaper") && !found.Contains("REAPER")) found.Add("REAPER");
                else if (n.StartsWith("bitwig") && !found.Contains("Bitwig")) found.Add("Bitwig");
                else if ((n.StartsWith("ableton live") || n == "live") && !found.Contains("Ableton Live")) found.Add("Ableton Live");
                else if (n.StartsWith("fl64") && !found.Contains("FL Studio")) found.Add("FL Studio");
            }
        }
        catch { }
        return found;
    }
}
