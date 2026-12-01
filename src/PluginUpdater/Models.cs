using System.Text.Json;
using System.Text.Json.Serialization;

namespace PluginUpdater;

public enum ItemKind { Plugin, Installer, Portable }

public enum ItemStatus { Checking, UpToDate, UpdateAvailable, NotInstalled, Unknown, Working, Error }

/// <summary>One thing PluginUpdater can install: a VST3 plugin repo or a Windows app repo.</summary>
public class Item
{
    public string Repo = "";
    public ItemKind Kind;
    public string DisplayName = "";

    // Latest release on GitHub
    public long ReleaseId;
    public string Tag = "";
    public DateTime PublishedAt;
    public string AssetName = "";
    public string AssetUrl = "";
    public long AssetSize;
    public string Commit = "";
    public List<string> Bundles = new();          // plugins: "StageDeck.vst3", "StageDeck Send.vst3"
    public List<Change> Changes = new();

    // What is on this computer
    public string InstalledLabel = "";
    public ItemStatus Status = ItemStatus.Checking;
    public string StatusText = "";
    public bool CanRollBack;

    public bool IsSelf => Repo.Equals("PluginUpdater", StringComparison.OrdinalIgnoreCase);

    public string LatestLabel =>
        Tag.Equals("latest", StringComparison.OrdinalIgnoreCase) || Tag.Length == 0
            ? (PublishedAt == default ? "—" : PublishedAt.ToLocalTime().ToString("MMM d, HH:mm"))
            : Tag.TrimStart('v', 'V');
}

public class Change
{
    public DateTime Date;
    public string Text = "";
}

/// <summary>Everything PluginUpdater remembers between runs (saved as JSON in %LOCALAPPDATA%\PluginUpdater).</summary>
public class AppState
{
    public string Vst3Folder { get; set; } = @"C:\Program Files\Common Files\VST3";
    public bool StartWithWindows { get; set; } = true;
    public bool FirstRunDone { get; set; }
    public bool ShowSkipped { get; set; } = true;
    public List<string> Skipped { get; set; } = new();
    public Dictionary<string, InstallRecord> Installed { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int WindowWidth { get; set; }

    // "Other plugins" tab
    public int Tab { get; set; }                                  // 0 = my plugins & apps, 1 = other plugins
    public bool ShowHiddenOther { get; set; }
    public List<string> CheckHereVendors { get; set; } = new();   // updater apps the user wants checked here anyway
    public Dictionary<string, OtherRecord> Other { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int WindowHeight { get; set; }

    public bool IsSkipped(string repo) => Skipped.Any(s => s.Equals(repo, StringComparison.OrdinalIgnoreCase));

    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PluginUpdater");
    static string FilePath => Path.Combine(Dir, "state.json");

    static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public static AppState Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppState>(File.ReadAllText(FilePath), Opts);
                if (s != null)
                {
                    s.Installed = new Dictionary<string, InstallRecord>(s.Installed ?? new(), StringComparer.OrdinalIgnoreCase);
                    s.Skipped ??= new();
                    s.CheckHereVendors ??= new();
                    s.Other = new Dictionary<string, OtherRecord>(s.Other ?? new(), StringComparer.OrdinalIgnoreCase);
                    return s;
                }
            }
        }
        catch { }
        return new AppState();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opts));
            File.Move(tmp, FilePath, true);
        }
        catch { }
    }
}

public class InstallRecord
{
    public long ReleaseId { get; set; }
    public string Tag { get; set; } = "";
    public string Commit { get; set; } = "";
    public DateTime BuildDate { get; set; }          // date of the newest change in the build that was installed
    public DateTime InstalledAt { get; set; }
    public string Label { get; set; } = "";          // what to show as "installed"
    public List<string> Bundles { get; set; } = new();
    public string Folder { get; set; } = "";         // portable apps: where the app lives

    // Previous version, for "Roll back"
    public string BackupPath { get; set; } = "";     // folder (plugins/portable) or installer .exe (installer apps)
    public InstallRecord Previous { get; set; }
}

/// <summary>Instructions handed to the elevated helper copy of PluginUpdater.</summary>
public class FileJob
{
    public List<FileJobItem> Items { get; set; } = new();
}

public class FileJobItem
{
    public string Name { get; set; } = "";
    public string SourceDir { get; set; } = "";      // folder that contains the new bundles / app files
    public string TargetDir { get; set; } = "";      // VST3 folder, or the portable app's folder
    public List<string> Entries { get; set; } = new(); // plugins: bundle folder names; empty = mirror whole folder (portable apps)
    public string BackupDir { get; set; } = "";      // where the current files are moved first ("" = don't keep)
}

public class FileJobResult
{
    public Dictionary<string, string> Errors { get; set; } = new();
}
