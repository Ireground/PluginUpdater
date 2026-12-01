using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace PluginUpdater;

public class MainForm : Form
{
    readonly AppState st;
    List<Item> items = new();
    readonly Dictionary<string, RowControl> rows = new(StringComparer.OrdinalIgnoreCase);
    bool busy;

    readonly GradientPanel header = new();
    readonly Panel banner = new();
    readonly Label bannerText = new();
    readonly Panel list = new();
    readonly GradientPanel footer = new() { Flip = true };
    readonly Label title = new();
    readonly Label status = new();
    readonly FlatButton btnCheck = new("Check now");
    readonly FlatButton btnAll = new("Update all", true);
    readonly FlatCheck chkStartup;
    readonly FlatCheck chkSkipped;
    readonly FlatButton btnFolder = new("VST3 folder…");
    readonly FlatButton btnBackups = new("Backups");
    readonly Label folderLabel = new();
    readonly TabButton tabMine = new("My plugins & apps");
    readonly TabButton tabOther = new("Other plugins");
    readonly OtherView otherView;
    bool otherScanned;

    public MainForm(AppState state)
    {
        st = state;
        Text = "PluginUpdater";
        Icon = LoadIcon();
        BackColor = Theme.BgBottom;
        ForeColor = Theme.Text;
        Font = Theme.UI(9f);
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(Theme.S(820), Theme.S(420));
        Size = st.WindowWidth > 0 ? new Size(st.WindowWidth, st.WindowHeight) : new Size(Theme.S(1060), Theme.S(700));
        DoubleBuffered = true;

        // header
        header.Dock = DockStyle.Top;
        header.Height = Theme.S(78);
        title.Text = "PluginUpdater";
        title.Font = Theme.UI(15f, FontStyle.Bold);
        title.ForeColor = Theme.Text;
        title.BackColor = Color.Transparent;
        title.AutoSize = true;
        title.Location = new Point(Theme.S(18), Theme.S(12));
        status.Text = "";
        status.Font = Theme.UI(9f);
        status.ForeColor = Theme.Dim;
        status.BackColor = Color.Transparent;
        status.AutoSize = false;
        status.AutoEllipsis = true;
        status.Location = new Point(Theme.S(20), Theme.S(46));
        status.Size = new Size(Theme.S(560), Theme.S(22));
        header.Controls.AddRange(new Control[] { title, status, btnCheck, btnAll, tabMine, tabOther });
        header.Resize += (_, _) => LayoutHeader();

        // DAW warning banner
        banner.Dock = DockStyle.Top;
        banner.Height = Theme.S(38);
        banner.BackColor = Theme.Mix(Theme.Gold, Theme.BgBottom, .78f);
        banner.Visible = false;
        bannerText.Dock = DockStyle.Fill;
        bannerText.ForeColor = Theme.Gold;
        bannerText.Font = Theme.UI(9.5f, FontStyle.Bold);
        bannerText.TextAlign = ContentAlignment.MiddleLeft;
        bannerText.Padding = new Padding(Theme.S(18), 0, 0, 0);
        banner.Controls.Add(bannerText);

        // list
        list.Dock = DockStyle.Fill;
        list.AutoScroll = true;
        list.BackColor = Theme.BgBottom;
        list.Padding = new Padding(Theme.S(6), Theme.S(4), Theme.S(6), Theme.S(12));

        // footer
        footer.Dock = DockStyle.Bottom;
        footer.Height = Theme.S(52);
        chkStartup = new FlatCheck("Check for updates when Windows starts", st.StartWithWindows);
        chkSkipped = new FlatCheck("Show skipped", st.ShowSkipped);
        folderLabel.ForeColor = Theme.Dim;
        folderLabel.BackColor = Color.Transparent;
        folderLabel.AutoEllipsis = true;
        folderLabel.TextAlign = ContentAlignment.MiddleRight;
        folderLabel.Font = Theme.UI(8.5f);
        footer.Controls.AddRange(new Control[] { chkStartup, chkSkipped, folderLabel, btnFolder, btnBackups });
        footer.Resize += (_, _) => LayoutFooter();

        otherView = new OtherView(st, IsMine) { Dock = DockStyle.Fill, Visible = false };
        Controls.Add(otherView);
        Controls.Add(list);
        Controls.Add(footer);
        Controls.Add(banner);
        Controls.Add(header);

        btnCheck.Click += async (_, _) => await CheckNow();
        tabMine.Click += (_, _) => ShowTab(0);
        tabOther.Click += (_, _) => ShowTab(1);
        btnAll.Click += async (_, _) => await UpdateAll();
        chkStartup.CheckedChanged += (_, _) => { st.StartWithWindows = chkStartup.Checked; Startup.Apply(st.StartWithWindows); st.Save(); };
        chkSkipped.CheckedChanged += (_, _) => { st.ShowSkipped = chkSkipped.Checked; st.Save(); BuildList(); };
        btnFolder.Click += (_, _) => ChooseVst3Folder();
        btnBackups.Click += (_, _) =>
        {
            var d = Path.Combine(AppState.Dir, "backups");
            Directory.CreateDirectory(d);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{d}\"") { UseShellExecute = true });
        };

        UpdateFolderLabel();
        Shown += async (_, _) => { LayoutHeader(); LayoutFooter(); ShowTab(st.Tab == 1 ? 1 : 0); await CheckNow(); };
        Activated += (_, _) => UpdateDawBanner();
        ResizeEnd += (_, _) => { if (WindowState == FormWindowState.Normal) { st.WindowWidth = Width; st.WindowHeight = Height; st.Save(); } };
    }

    public static Icon LoadIcon()
    {
        try
        {
            using var s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico");
            if (s != null) return new Icon(s);
        }
        catch { }
        return SystemIcons.Application;
    }

    void LayoutHeader()
    {
        int pad = Theme.S(18);
        int y = (header.Height - btnAll.Height) / 2;
        btnAll.Location = new Point(header.Width - pad - btnAll.Width, y);
        btnCheck.Location = new Point(btnAll.Left - Theme.S(10) - btnCheck.Width, y);
        tabMine.Location = new Point(title.Right + Theme.S(26), title.Top + (title.Height - tabMine.Height) / 2 + Theme.S(2));
        tabOther.Location = new Point(tabMine.Right + Theme.S(4), tabMine.Top);
        status.Width = Math.Max(Theme.S(200), btnCheck.Left - status.Left - Theme.S(16));
    }

    void LayoutFooter()
    {
        int pad = Theme.S(18);
        int cy = (footer.Height - chkStartup.Height) / 2;
        chkStartup.Location = new Point(pad, cy);
        chkSkipped.Location = new Point(chkStartup.Right + Theme.S(20), cy);
        int by = (footer.Height - btnBackups.Height) / 2;
        btnBackups.Location = new Point(footer.Width - pad - btnBackups.Width, by);
        btnFolder.Location = new Point(btnBackups.Left - Theme.S(8) - btnFolder.Width, by);
        int lx = chkSkipped.Right + Theme.S(16);
        folderLabel.SetBounds(lx, by, Math.Max(0, btnFolder.Left - Theme.S(10) - lx), btnFolder.Height);
    }

    void UpdateFolderLabel() => folderLabel.Text = "Plugins go to: " + st.Vst3Folder;

    void SetStatus(string s) { status.Text = s; status.Refresh(); }

    void UpdateDawBanner()
    {
        var daws = Catalog.RunningDaws();
        banner.Visible = daws.Count > 0;
        if (daws.Count > 0)
            bannerText.Text = $"⚠  {string.Join(" and ", daws)} {(daws.Count > 1 ? "are" : "is")} open — plugins it has loaded can't be replaced. Close it before updating plugins.";
    }

    void SetBusy(bool b)
    {
        busy = b;
        btnCheck.Enabled = !b;
        RefreshUpdateAllButton();
    }

    List<Item> UpdateCandidates() => items.Where(i =>
        !st.IsSkipped(i.Repo) && i.Status is ItemStatus.UpdateAvailable or ItemStatus.Unknown).ToList();

    void RefreshUpdateAllButton()
    {
        int n = UpdateCandidates().Count;
        btnAll.Text = n > 0 ? $"Update all ({n})" : "Update all";
        btnAll.Enabled = !busy && n > 0;
        LayoutHeader();
    }

    // ───────────────────────── checking ─────────────────────────

    async Task CheckNow()
    {
        if (busy) return;
        SetBusy(true);
        UpdateDawBanner();
        try
        {
            items = await Catalog.Discover(SetStatus);
            foreach (var it in items) Catalog.Detect(it, st);
            BuildList();
            SummaryStatus();
        }
        catch (GitHub.RateLimitException ex) { SetStatus(ex.Message); }
        catch (Exception ex) { SetStatus("Couldn't reach GitHub: " + ex.Message); }
        finally { SetBusy(false); }
    }

    void SummaryStatus()
    {
        int upd = UpdateCandidates().Count;
        int notInst = items.Count(i => i.Status == ItemStatus.NotInstalled && !st.IsSkipped(i.Repo));
        var parts = new List<string>();
        parts.Add(upd == 0 ? "Everything is up to date." : $"{upd} update{(upd == 1 ? "" : "s")} available.");
        if (notInst > 0) parts.Add($"{notInst} not installed yet.");
        parts.Add("Checked " + DateTime.Now.ToString("HH:mm") + ".");
        SetStatus(string.Join("  ", parts));
    }

    void BuildList()
    {
        list.SuspendLayout();
        foreach (var c in list.Controls.Cast<Control>().ToArray()) c.Dispose();
        list.Controls.Clear();
        rows.Clear();

        var ordered = new List<Control>();
        void Section(string name, IEnumerable<Item> src)
        {
            var visible = src.Where(i => st.ShowSkipped || !st.IsSkipped(i.Repo))
                .OrderBy(i => StatusOrder(i.Status)).ThenBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
            if (visible.Count == 0) return;
            int upd = visible.Count(i => !st.IsSkipped(i.Repo) && i.Status is ItemStatus.UpdateAvailable or ItemStatus.Unknown);
            ordered.Add(new SectionHeader(name) { RightText = $"{visible.Count} total · {upd} to update" });
            foreach (var it in visible)
            {
                var r = new RowControl(it) { Skipped = st.IsSkipped(it.Repo) };
                st.Installed.TryGetValue(it.Repo, out var recd); r.Record = recd;
                r.SkipToggled += OnSkip;
                r.PrimaryClicked += async row => await OnPrimary(row);
                r.RollBackClicked += async row => await OnRollBack(row);
                r.ExpandToggled += row => { row.Expanded = !row.Expanded; row.UpdateHeight(); };
                rows[it.Repo] = r;
                ordered.Add(r);
            }
        }
        Section("Plugins", items.Where(i => i.Kind == ItemKind.Plugin));
        Section("Apps", items.Where(i => i.Kind != ItemKind.Plugin));

        for (int i = ordered.Count - 1; i >= 0; i--) list.Controls.Add(ordered[i]);
        list.ResumeLayout(true);
        RefreshUpdateAllButton();
    }

    static int StatusOrder(ItemStatus s) => s switch
    {
        ItemStatus.UpdateAvailable => 0, ItemStatus.Unknown => 1, ItemStatus.Error => 2,
        ItemStatus.UpToDate => 3, ItemStatus.NotInstalled => 4, _ => 5,
    };

    void OnSkip(RowControl r)
    {
        if (st.IsSkipped(r.Item.Repo)) st.Skipped.RemoveAll(s => s.Equals(r.Item.Repo, StringComparison.OrdinalIgnoreCase));
        else st.Skipped.Add(r.Item.Repo);
        st.Save();
        r.Skipped = st.IsSkipped(r.Item.Repo);
        r.Invalidate();
        RefreshUpdateAllButton();
        SummaryStatus();
    }

    void Report(Item it, string text)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => Report(it, text))); return; }
        if (rows.TryGetValue(it.Repo, out var r)) { r.Busy = true; r.BusyText = text; r.Invalidate(); }
    }

    // ───────────────────────── actions ─────────────────────────

    bool ConfirmDawClosed()
    {
        var daws = Catalog.RunningDaws();
        if (daws.Count == 0) return true;
        var res = MessageBox.Show(this,
            $"{string.Join(" and ", daws)} {(daws.Count > 1 ? "are" : "is")} open.\n\nWindows locks plugins while a DAW has them loaded, so updating those will fail. " +
            "Close it first, then press Retry.\n\nPress Ignore to try anyway (plugins that aren't loaded will still update).",
            "PluginUpdater", MessageBoxButtons.AbortRetryIgnore, MessageBoxIcon.Warning);
        if (res == DialogResult.Retry) return ConfirmDawClosed();
        return res == DialogResult.Ignore;
    }

    async Task OnPrimary(RowControl r)
    {
        if (busy) return;
        await Run(new List<Item> { r.Item });
    }

    async Task UpdateAll()
    {
        if (busy) return;
        await Run(UpdateCandidates());
    }

    async Task Run(List<Item> todo)
    {
        if (todo.Count == 0) return;
        var plugins = todo.Where(i => i.Kind == ItemKind.Plugin).ToList();
        var apps = todo.Where(i => i.Kind != ItemKind.Plugin && !i.IsSelf).ToList();
        var self = todo.FirstOrDefault(i => i.IsSelf);
        if (plugins.Count > 0 && !ConfirmDawClosed()) return;

        SetBusy(true);
        var errors = new Dictionary<Item, string>();
        try
        {
            if (plugins.Count > 0)
            {
                SetStatus($"Updating {plugins.Count} plugin{(plugins.Count == 1 ? "" : "s")}…" +
                          (Installer.CanWrite(st.Vst3Folder) ? "" : "  Windows will ask for admin permission once."));
                foreach (var (k, v) in await Installer.InstallPlugins(plugins, st, Report)) errors[k] = v;
            }
            foreach (var a in apps)
            {
                SetStatus($"Updating {a.DisplayName}…");
                var e = await Installer.InstallApp(a, st, Report, ChoosePortableFolder);
                if (e != null) errors[a] = e;
            }
            if (self != null)
            {
                SetStatus("Updating PluginUpdater — it will reopen by itself.");
                var e = await Installer.InstallApp(self, st, Report, ChoosePortableFolder);
                if (e != null) errors[self] = e;
            }
        }
        catch (Exception ex) { SetStatus("Something went wrong: " + ex.Message); }
        finally { SetBusy(false); }

        foreach (var it in items) Catalog.Detect(it, st);
        foreach (var (it, err) in errors) { it.Status = ItemStatus.Error; it.StatusText = "Failed"; }
        BuildList();
        SummaryStatus();
        if (errors.Count > 0)
            MessageBox.Show(this, string.Join("\n\n", errors.Select(e => $"{e.Key.DisplayName}: {e.Value}")),
                "Some updates didn't finish", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    async Task OnRollBack(RowControl r)
    {
        if (busy) return;
        var it = r.Item;
        st.Installed.TryGetValue(it.Repo, out var rec);
        var prevLabel = rec?.Previous?.Label ?? "the previous version";
        if (MessageBox.Show(this, $"Go back to {it.DisplayName} {prevLabel}?\n\nYou can press Roll back again to return to the version you have now.",
                "Roll back", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        if (it.Kind == ItemKind.Plugin && !ConfirmDawClosed()) return;
        SetBusy(true);
        Report(it, "Rolling back…");
        string err;
        try { err = await Installer.RollBack(it, st); }
        catch (Exception ex) { err = ex.Message; }
        SetBusy(false);
        foreach (var x in items) Catalog.Detect(x, st);
        BuildList();
        SummaryStatus();
        if (err != null) MessageBox.Show(this, err, "Roll back didn't finish", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    string ChoosePortableFolder(Item it)
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = $"Where is {it.DisplayName}? Pick its folder if you already have it, or a folder to install it into.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return null;
        var f = dlg.SelectedPath;
        var name = Path.GetFileName(f.TrimEnd('\\'));
        bool isAppFolder = Directory.EnumerateFiles(f, "*.exe").Any() ||
                           name.Equals(it.Repo, StringComparison.OrdinalIgnoreCase) ||
                           name.Equals(it.DisplayName, StringComparison.OrdinalIgnoreCase);
        return isAppFolder ? f : Path.Combine(f, it.DisplayName);
    }

    void ChooseVst3Folder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Folder where your VST3 plugins are installed",
            UseDescriptionForTitle = true,
            SelectedPath = st.Vst3Folder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        st.Vst3Folder = dlg.SelectedPath;
        st.Save();
        UpdateFolderLabel();
        foreach (var it in items) Catalog.Detect(it, st);
        BuildList();
        SummaryStatus();
        if (otherScanned) _ = otherView.Scan();
    }

    // ───────────────────────── tabs ─────────────────────────

    void ShowTab(int t)
    {
        st.Tab = t; st.Save();
        bool mine = t == 0;
        tabMine.Selected = mine; tabOther.Selected = !mine;
        list.Visible = mine; otherView.Visible = !mine;
        btnCheck.Visible = btnAll.Visible = status.Visible = mine;
        chkSkipped.Visible = mine;
        if (!mine && !otherScanned) { otherScanned = true; _ = otherView.Scan(); }
    }

    /// <summary>True for Ireground plugins: those stay on the first tab.</summary>
    bool IsMine(string name, string vendor)
    {
        if (vendor.Contains("Ireground", StringComparison.OrdinalIgnoreCase)) return true;
        bool Same(string bundle) => Path.GetFileNameWithoutExtension(bundle).Equals(name, StringComparison.OrdinalIgnoreCase);
        if (items.Any(i => i.Kind == ItemKind.Plugin && i.Bundles.Any(Same))) return true;
        return st.Installed.Values.Any(r => r.Bundles.Any(Same));
    }

    /// <summary>Called by the tray/second instance to bring the window up.</summary>
    public void BringUp()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }
}

/// <summary>Panel with the vertical StageDeck gradient.</summary>
public class GradientPanel : Panel
{
    public bool Flip;
    public GradientPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Width <= 0 || Height <= 0) return;
        using var b = new LinearGradientBrush(ClientRectangle, Flip ? Theme.BgBottom : Theme.BgTop, Flip ? Theme.Panel : Theme.BgBottom, LinearGradientMode.Vertical);
        e.Graphics.FillRectangle(b, ClientRectangle);
        using var pen = new Pen(Theme.PanelEdge);
        if (Flip) e.Graphics.DrawLine(pen, 0, 0, Width, 0);
        else e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }
}

/// <summary>"Check when Windows starts" — a per-user Run entry, no admin needed.</summary>
public static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static void Apply(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue("PluginUpdater", $"\"{Environment.ProcessPath}\" --background");
            else k.DeleteValue("PluginUpdater", false);
        }
        catch { }
    }
}

/// <summary>Header tab ("My plugins & apps" / "Other plugins").</summary>
public class TabButton : Control
{
    bool selected, hover;
    public bool Selected { get => selected; set { selected = value; Invalidate(); } }

    public TabButton(string text)
    {
        Text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
        Font = Theme.UI(10f, FontStyle.Bold);
        Cursor = Cursors.Hand;
        Height = Theme.S(30);
        Width = TextRenderer.MeasureText(text, Font).Width + Theme.S(24);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        if (selected) Theme.Fill(g, r, Theme.S(6), Theme.Mix(Theme.Blue, Theme.BgTop, .78f));
        else if (hover) Theme.Fill(g, r, Theme.S(6), Theme.Mix(Theme.Faint, Theme.BgTop, .5f));
        Theme.TextIn(g, Text, Font, selected ? Theme.Blue : hover ? Theme.Text : Theme.Dim, r, ContentAlignment.MiddleCenter);
        if (selected)
            using (var b = new SolidBrush(Theme.Blue))
                g.FillRectangle(b, Theme.S(12), Height - Theme.S(3), Width - Theme.S(24), Theme.S(2));
    }
}
