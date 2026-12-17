namespace PluginUpdater;

/// <summary>
/// Finds a plugin in the VST3 folder. A VST3 can be a folder ("Name.vst3\Contents\x86_64-win\Name.vst3") or just the
/// single file inside it ("Name.vst3"); DAWs load both. Sub-folders such as "Claude VSTs" are searched too.
/// </summary>
public static class PluginFiles
{
    /// <summary>Full path of the bundle (folder or single file), or null when it isn't there.</summary>
    public static string Find(string root, string bundle, int depth = 0)
    {
        if (string.IsNullOrEmpty(root)) return null;
        var p = Path.Combine(root, bundle);
        if (Directory.Exists(p) || File.Exists(p)) return p;
        if (depth >= 2) return null;
        try
        {
            foreach (var d in Directory.EnumerateDirectories(root))
            {
                if (d.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase)) continue;
                if (Find(d, bundle, depth + 1) is { } hit) return hit;
            }
        }
        catch { }
        return null;
    }

    /// <summary>The folder a plugin lives in now, so that an update replaces it there; otherwise the chosen VST3 folder.</summary>
    public static string HomeOf(IEnumerable<string> bundles, string root)
    {
        foreach (var b in bundles)
            if (Find(root, b) is { } hit) return Path.GetDirectoryName(hit);
        return root;
    }

    /// <summary>When the plugin file was built (UTC), or null.</summary>
    public static DateTime? BuiltUtc(string path)
    {
        try
        {
            var file = path;
            if (Directory.Exists(path))
            {
                var win = Path.Combine(path, "Contents", "x86_64-win");
                file = Directory.Exists(win) ? Directory.EnumerateFiles(win, "*.vst3").FirstOrDefault() : null;
            }
            if (file == null || !File.Exists(file)) return null;
            // GitHub's computers run on UTC and zip files don't store a time zone,
            // so the clock time shown on this computer is really the UTC build time.
            return DateTime.SpecifyKind(File.GetLastWriteTime(file), DateTimeKind.Utc);
        }
        catch { return null; }
    }

    /// <summary>A release is published moments after its files are built.</summary>
    public static bool IsBuildOf(DateTime builtUtc, DateTime publishedAt)
    {
        var gap = publishedAt.ToUniversalTime() - builtUtc;
        return gap > TimeSpan.FromMinutes(-1) && gap < TimeSpan.FromMinutes(3);
    }
}
