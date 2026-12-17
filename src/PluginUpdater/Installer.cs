using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace PluginUpdater;

/// <summary>Downloads, installs and rolls back plugins and apps.</summary>
public static class Installer
{
    static string Staging => Path.Combine(AppState.Dir, "staging");
    static string Backups => Path.Combine(AppState.Dir, "backups");
    static string Stamp => DateTime.Now.ToString("yyyyMMdd-HHmmss");

    // ───────────────────────── file jobs (may run elevated) ─────────────────────────

    /// <summary>Runs a file job here if we may write to the targets, otherwise in an admin copy of PluginUpdater (one Windows prompt).</summary>
    public static async Task<FileJobResult> RunFileJob(FileJob job)
    {
        if (job.Items.Count == 0) return new FileJobResult();
        bool needAdmin = job.Items.Any(i => !CanWrite(i.TargetDir));
        if (!needAdmin) return await Task.Run(() => Apply(job));

        Directory.CreateDirectory(Staging);
        var jobFile = Path.Combine(Staging, "job-" + Stamp + ".json");
        var resFile = Path.ChangeExtension(jobFile, ".result.json");
        File.WriteAllText(jobFile, JsonSerializer.Serialize(job));
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!, $"--apply \"{jobFile}\" \"{resFile}\"")
            { UseShellExecute = true, Verb = "runas" };
            var p = Process.Start(psi);
            await Task.Run(() => p!.WaitForExit());
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return AllFailed(job, "Windows admin permission was declined, so nothing was changed.");
        }
        if (!File.Exists(resFile)) return AllFailed(job, "The install helper didn't finish.");
        var res = JsonSerializer.Deserialize<FileJobResult>(File.ReadAllText(resFile)) ?? new FileJobResult();
        TryDelete(jobFile); TryDelete(resFile);
        return res;
    }

    static FileJobResult AllFailed(FileJob job, string msg)
    {
        var r = new FileJobResult();
        foreach (var i in job.Items) r.Errors[i.Name] = msg;
        return r;
    }

    /// <summary>Entry point of the elevated helper: PluginUpdater.exe --apply job.json result.json</summary>
    public static int ApplyFromFile(string jobFile, string resultFile)
    {
        FileJobResult res;
        try
        {
            var job = JsonSerializer.Deserialize<FileJob>(File.ReadAllText(jobFile)) ?? new FileJob();
            res = Apply(job);
        }
        catch (Exception ex)
        {
            res = new FileJobResult();
            res.Errors["job"] = ex.Message;
        }
        File.WriteAllText(resultFile, JsonSerializer.Serialize(res));
        return 0;
    }

    public static FileJobResult Apply(FileJob job)
    {
        var res = new FileJobResult();
        foreach (var it in job.Items)
        {
            try { ApplyOne(it); }
            catch (Exception ex) { res.Errors[it.Name] = Friendly(ex); }
        }
        return res;
    }

    static string Friendly(Exception ex) =>
        ex is IOException || ex is UnauthorizedAccessException
            ? "A file is in use or protected. Close your DAW (or the app) and try again. (" + ex.Message + ")"
            : ex.Message;

    static void ApplyOne(FileJobItem it)
    {
        Directory.CreateDirectory(it.TargetDir);
        bool mirror = it.Entries.Count == 0;
        // Only the files/folders that the new version brings are replaced; anything else
        // in the folder (settings, user files) is left alone.
        var newEntries = mirror
            ? Directory.EnumerateFileSystemEntries(it.SourceDir).Select(x => Path.GetFileName(x)).ToList()
            : it.Entries;
        var entries = newEntries;

        // 1) move what's there now out of the way (into the backup, or a temp folder)
        var aside = string.IsNullOrEmpty(it.BackupDir) ? Path.Combine(it.TargetDir, ".pu-old-" + Stamp) : it.BackupDir;
        var moved = new List<string>();
        try
        {
            foreach (var e in entries)
            {
                var cur = Path.Combine(it.TargetDir, e);
                if (!Exists(cur)) continue;
                Directory.CreateDirectory(aside);
                MoveEntry(cur, Path.Combine(aside, e));
                moved.Add(e);
            }
        }
        catch
        {
            foreach (var e in moved) { try { MoveEntry(Path.Combine(aside, e), Path.Combine(it.TargetDir, e)); } catch { } }
            throw;
        }

        // 2) copy the new version in
        var copied = new List<string>();
        try
        {
            foreach (var e in newEntries)
            {
                var src = Path.Combine(it.SourceDir, e);
                if (!Exists(src)) throw new FileNotFoundException("Missing in download: " + e);
                CopyEntry(src, Path.Combine(it.TargetDir, e));
                copied.Add(e);
            }
        }
        catch
        {
            foreach (var e in copied) DeleteEntry(Path.Combine(it.TargetDir, e));
            foreach (var e in moved) { try { MoveEntry(Path.Combine(aside, e), Path.Combine(it.TargetDir, e)); } catch { } }
            throw;
        }

        if (string.IsNullOrEmpty(it.BackupDir)) DeleteEntry(aside);
    }

    static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

    static void MoveEntry(string from, string to)
    {
        DeleteEntry(to);
        bool dir = Directory.Exists(from);
        if (Path.GetPathRoot(from)!.Equals(Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase))
        {
            if (dir) Directory.Move(from, to); else File.Move(from, to);
            return;
        }
        CopyEntry(from, to);
        DeleteEntry(from);
    }

    static void CopyEntry(string from, string to)
    {
        if (File.Exists(from)) { Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(from, to, true); return; }
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyEntry(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static void DeleteEntry(string p)
    {
        if (File.Exists(p)) { File.SetAttributes(p, FileAttributes.Normal); File.Delete(p); }
        else if (Directory.Exists(p))
        {
            foreach (var f in Directory.GetFiles(p, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(p, true);
        }
    }

    static void TryDelete(string p) { try { DeleteEntry(p); } catch { } }

    public static bool CanWrite(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var t = Path.Combine(dir, ".pu-write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(t, "");
            File.Delete(t);
            return true;
        }
        catch { return false; }
    }

    // ───────────────────────── plugins ─────────────────────────

    /// <summary>Downloads and installs several plugins with a single admin prompt.</summary>
    public static async Task<Dictionary<Item, string>> InstallPlugins(List<Item> items, AppState st, Action<Item, string> report)
    {
        var errors = new Dictionary<Item, string>();
        var job = new FileJob();
        var map = new Dictionary<string, (Item item, List<string> bundles, string backup)>();

        foreach (var it in items)
        {
            try
            {
                report(it, "Downloading…");
                var zip = Path.Combine(Staging, it.Repo, it.AssetName);
                await GitHub.Download(it.AssetUrl, zip, f => report(it, $"Downloading… {f:P0}"));
                var ex = Path.Combine(Staging, it.Repo, "new");
                TryDelete(ex);
                ZipFile.ExtractToDirectory(zip, ex);
                var bundles = Directory.GetDirectories(ex, "*.vst3").Select(x => Path.GetFileName(x)).ToList();
                if (bundles.Count == 0) throw new Exception("The download didn't contain a VST3 plugin.");
                var backup = Path.Combine(Backups, it.Repo, Stamp);
                job.Items.Add(new FileJobItem { Name = it.Repo, SourceDir = ex, TargetDir = PluginFiles.HomeOf(bundles, st.Vst3Folder), Entries = bundles, BackupDir = backup });
                map[it.Repo] = (it, bundles, backup);
                report(it, "Installing…");
            }
            catch (Exception e) { errors[it] = e.Message; }
        }

        var res = await RunFileJob(job);
        foreach (var (repo, v) in map)
        {
            if (res.Errors.TryGetValue(repo, out var err)) { errors[v.item] = err; continue; }
            st.Installed.TryGetValue(repo, out var old);
            var rec = new InstallRecord
            {
                ReleaseId = v.item.ReleaseId, Tag = v.item.Tag, Commit = v.item.Commit,
                BuildDate = Catalog.NewestChange(v.item), InstalledAt = DateTime.Now,
                Label = v.item.LatestLabel, Bundles = v.bundles,
            };
            bool hadOld = Directory.Exists(v.backup) && Directory.EnumerateFileSystemEntries(v.backup).Any();
            if (hadOld)
            {
                rec.BackupPath = v.backup;
                rec.Previous = old != null ? Strip(old) : new InstallRecord { Label = "previous (installed by hand)", Bundles = v.bundles };
            }
            st.Installed[repo] = rec;
            PruneBackups(repo, keep: hadOld ? v.backup : null);
            TryDelete(Path.Combine(Staging, repo));
        }
        st.Save();
        return errors;
    }

    static InstallRecord Strip(InstallRecord r) => new()
    {
        ReleaseId = r.ReleaseId, Tag = r.Tag, Commit = r.Commit, BuildDate = r.BuildDate, InstalledAt = r.InstalledAt,
        Label = r.Label, Bundles = r.Bundles, Folder = r.Folder,
    };

    /// <summary>Keeps only the one backup that "Roll back" needs.</summary>
    static void PruneBackups(string repo, string keep)
    {
        try
        {
            var dir = Path.Combine(Backups, repo);
            if (!Directory.Exists(dir)) return;
            foreach (var d in Directory.GetDirectories(dir))
            {
                if (Path.GetFileName(d).Equals("installer", StringComparison.OrdinalIgnoreCase)) continue;
                if (keep != null && Path.GetFullPath(d).Equals(Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)) continue;
                TryDelete(d);
            }
        }
        catch { }
    }

    /// <summary>Swaps the current version with the previous one (pressing it again swaps back).</summary>
    public static async Task<string> RollBack(Item it, AppState st)
    {
        if (!st.Installed.TryGetValue(it.Repo, out var rec) || rec.Previous == null || string.IsNullOrEmpty(rec.BackupPath))
            return "There's no previous version to go back to.";

        if (it.Kind == ItemKind.Installer)
        {
            if (!File.Exists(rec.BackupPath)) return "The previous installer is gone.";
            var err = await RunSetup(it, rec.BackupPath);
            if (err != null) return err;
            var cur = Strip(rec);
            cur.BackupPath = InstallerCopyPath(it, rec);  // current installer, to swap back
            var prev = Strip(rec.Previous);
            prev.BackupPath = File.Exists(cur.BackupPath) ? cur.BackupPath : "";
            prev.Previous = File.Exists(cur.BackupPath) ? Strip(rec) : null;
            st.Installed[it.Repo] = prev;
            st.Save();
            return null;
        }

        if (!Directory.Exists(rec.BackupPath)) return "The backup of the previous version is gone.";
        var target = it.Kind == ItemKind.Plugin
            ? PluginFiles.HomeOf(Directory.EnumerateFileSystemEntries(rec.BackupPath).Select(x => Path.GetFileName(x)), st.Vst3Folder)
            : rec.Folder;
        if (it.Kind == ItemKind.Portable) { var e = CloseApp(it, target); if (e != null) return e; }
        var entries = it.Kind == ItemKind.Plugin
            ? Directory.EnumerateFileSystemEntries(rec.BackupPath).Select(x => Path.GetFileName(x)).ToList()
            : new List<string>();
        var newBackup = Path.Combine(Backups, it.Repo, Stamp + "-swap");
        var job = new FileJob();
        job.Items.Add(new FileJobItem { Name = it.Repo, SourceDir = rec.BackupPath, TargetDir = target, Entries = entries, BackupDir = newBackup });
        var res = await RunFileJob(job);
        if (res.Errors.Count > 0) return res.Errors.Values.First();

        var restored = Strip(rec.Previous);
        restored.Folder = rec.Folder;
        restored.BackupPath = newBackup;
        restored.Previous = Strip(rec);
        if (restored.Bundles == null || restored.Bundles.Count == 0) restored.Bundles = entries;
        st.Installed[it.Repo] = restored;
        PruneBackups(it.Repo, newBackup);
        st.Save();
        return null;
    }

    // ───────────────────────── apps ─────────────────────────

    static string InstallerCopyPath(Item it, InstallRecord rec) =>
        Path.Combine(Backups, it.Repo, "installer", (rec.Tag.Length > 0 ? rec.Tag : rec.ReleaseId.ToString()) + "-" + "setup.exe");

    public static async Task<string> InstallApp(Item it, AppState st, Action<Item, string> report, Func<Item, string> chooseFolder)
    {
        try
        {
            st.Installed.TryGetValue(it.Repo, out var old);

            if (it.Kind == ItemKind.Installer)
            {
                report(it, "Downloading…");
                var dir = Path.Combine(Backups, it.Repo, "installer");
                var exe = Path.Combine(dir, (it.Tag.Length > 0 ? it.Tag : it.ReleaseId.ToString()) + "-setup.exe");
                await GitHub.Download(it.AssetUrl, exe, f => report(it, $"Downloading… {f:P0}"));

                if (it.IsSelf)
                {
                    // Update PluginUpdater itself: start the installer and get out of its way (it reopens the app).
                    Process.Start(new ProcessStartInfo(exe, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS") { UseShellExecute = true });
                    Application.Exit();
                    return null;
                }

                report(it, "Installing…");
                var err = await RunSetup(it, exe);
                if (err != null) return err;
                string prevExe = old != null ? Path.Combine(dir, (old.Tag.Length > 0 ? old.Tag : old.ReleaseId.ToString()) + "-setup.exe") : "";
                var rec = new InstallRecord
                {
                    ReleaseId = it.ReleaseId, Tag = it.Tag, InstalledAt = DateTime.Now, Label = it.LatestLabel,
                    BuildDate = Catalog.NewestChange(it),
                };
                if (old != null && File.Exists(prevExe) && !prevExe.Equals(exe, StringComparison.OrdinalIgnoreCase))
                { rec.BackupPath = prevExe; rec.Previous = Strip(old); }
                // keep only the current and previous installers
                foreach (var f in Directory.GetFiles(dir, "*.exe"))
                    if (!f.Equals(exe, StringComparison.OrdinalIgnoreCase) && !f.Equals(rec.BackupPath, StringComparison.OrdinalIgnoreCase)) TryDelete(f);
                st.Installed[it.Repo] = rec;
                st.Save();
                return null;
            }

            // Portable app (a zip with the program folder)
            var folder = old?.Folder;
            if (string.IsNullOrEmpty(folder)) folder = Catalog.FindRunningFolder(it.Repo);
            if (string.IsNullOrEmpty(folder))
            {
                folder = chooseFolder(it);
                if (string.IsNullOrEmpty(folder)) return "No folder chosen.";
            }

            report(it, "Downloading…");
            var zip = Path.Combine(Staging, it.Repo, it.AssetName);
            await GitHub.Download(it.AssetUrl, zip, f => report(it, $"Downloading… {f:P0}"));
            var ex = Path.Combine(Staging, it.Repo, "new");
            TryDelete(ex);
            ZipFile.ExtractToDirectory(zip, ex);
            // If the zip holds one folder (e.g. "Cubby\"), use what's inside it.
            var root = ex;
            if (Directory.GetFiles(ex).Length == 0 && Directory.GetDirectories(ex).Length == 1) root = Directory.GetDirectories(ex)[0];

            var close = CloseApp(it, folder);
            if (close != null) return close;

            report(it, "Installing…");
            var backup = Path.Combine(Backups, it.Repo, Stamp);
            var job = new FileJob();
            job.Items.Add(new FileJobItem { Name = it.Repo, SourceDir = root, TargetDir = folder, Entries = new List<string>(), BackupDir = backup });
            var res = await RunFileJob(job);
            if (res.Errors.Count > 0) return res.Errors.Values.First();

            var r2 = new InstallRecord
            {
                ReleaseId = it.ReleaseId, Tag = it.Tag, InstalledAt = DateTime.Now, Label = it.LatestLabel,
                BuildDate = Catalog.NewestChange(it), Folder = folder,
            };
            bool hadOld = Directory.Exists(backup) && Directory.EnumerateFileSystemEntries(backup).Any();
            if (hadOld)
            {
                r2.BackupPath = backup;
                r2.Previous = old != null ? Strip(old) : new InstallRecord { Label = "previous", Folder = folder };
            }
            st.Installed[it.Repo] = r2;
            PruneBackups(it.Repo, hadOld ? backup : null);
            TryDelete(Path.Combine(Staging, it.Repo));
            st.Save();
            return null;
        }
        catch (Exception e) { return e.Message; }
    }

    /// <summary>Runs an app installer silently and waits for it.</summary>
    static async Task<string> RunSetup(Item it, string exe)
    {
        var close = CloseApp(it, null);
        if (close != null) return close;
        // Tauri apps use NSIS ("_x64-setup.exe", silent = /S); the others use Inno Setup.
        bool nsis = it.AssetName.Contains("_x64-setup", StringComparison.OrdinalIgnoreCase);
        var args = nsis ? "/S" : "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS";
        try
        {
            var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
            await Task.Run(() => p!.WaitForExit());
            if (p!.ExitCode != 0) return $"The installer stopped with code {p.ExitCode}.";
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return "Windows admin permission was declined."; }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Asks the app to close if it's running (from that folder, if given).</summary>
    static string CloseApp(Item it, string folder)
    {
        var names = new[] { it.Repo, it.DisplayName, it.DisplayName.Replace(" ", "") }.Distinct(StringComparer.OrdinalIgnoreCase);
        var running = new List<Process>();
        foreach (var n in names)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(n))
                {
                    if (p.Id == Environment.ProcessId) continue;
                    if (folder != null)
                    {
                        try { if (!(p.MainModule?.FileName ?? "").StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue; }
                        catch { }
                    }
                    running.Add(p);
                }
            }
            catch { }
        }
        if (running.Count == 0) return null;

        var ok = MessageBox.Show($"{it.DisplayName} is open. Close it now so it can be updated?", "PluginUpdater",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (ok != DialogResult.OK) return $"Skipped: {it.DisplayName} is still open.";
        foreach (var p in running)
        {
            try { p.CloseMainWindow(); if (!p.WaitForExit(5000)) { p.Kill(true); p.WaitForExit(5000); } }
            catch { }
        }
        Thread.Sleep(500);
        return null;
    }
}
