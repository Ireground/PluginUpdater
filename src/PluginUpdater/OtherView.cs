using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace PluginUpdater;

/// <summary>The "Other plugins" tab: toolbar + a fast custom-drawn list (copes with 600+ plugins).</summary>
public class OtherView : Panel
{
    readonly AppState st;
    readonly Func<string, string, bool> isMine;
    List<OtherPlugin> plugins = new();
    CancellationTokenSource cts;

    readonly GradientPanel bar = new() { Flip = true };
    readonly FlatButton btnCheck = new("Check other plugins", true);
    readonly Label status = new();
    readonly TextBox search = new();
    readonly FlatCheck chkHidden;
    readonly OtherList listView;

    public OtherView(AppState state, Func<string, string, bool> isMine)
    {
        st = state;
        this.isMine = isMine;
        BackColor = Theme.BgBottom;

        bar.Dock = DockStyle.Top;
        bar.Height = Theme.S(54);
        status.BackColor = Color.Transparent;
        status.ForeColor = Theme.Dim;
        status.Font = Theme.UI(9f);
        status.AutoEllipsis = true;
        status.TextAlign = ContentAlignment.MiddleLeft;
        search.BorderStyle = BorderStyle.FixedSingle;
        search.BackColor = Theme.Badge;
        search.ForeColor = Theme.Text;
        search.Font = Theme.UI(10f);
        search.PlaceholderText = "Search plugins or companies…";
        search.Width = Theme.S(230);
        chkHidden = new FlatCheck("Show hidden", st.ShowHiddenOther);
        bar.Controls.AddRange(new Control[] { btnCheck, status, search, chkHidden });
        bar.Resize += (_, _) => LayoutBar();

        listView = new OtherList(st) { Dock = DockStyle.Fill };
        Controls.Add(listView);
        Controls.Add(bar);

        btnCheck.Click += async (_, _) => await CheckOrStop();
        search.TextChanged += (_, _) => { listView.Filter = search.Text.Trim(); listView.Rebuild(); };
        chkHidden.CheckedChanged += (_, _) => { st.ShowHiddenOther = chkHidden.Checked; st.Save(); listView.Rebuild(); };
        listView.GetUpdateClicked += p => OpenUrl(OtherChecker.UpdateLink(st, p));
        listView.FixLinkClicked += async p => await FixLink(p);
        listView.CheckHereClicked += async p => await ToggleCheckHere(p);
        listView.HideToggled += p =>
        {
            var r = OtherChecker.Rec(st, p);
            r.Hidden = !r.Hidden;
            st.Save();
            listView.Rebuild();
            Summary();
        };
    }

    void LayoutBar()
    {
        int pad = Theme.S(18);
        int y = (bar.Height - btnCheck.Height) / 2;
        btnCheck.Location = new Point(pad, y);
        chkHidden.Location = new Point(bar.Width - pad - chkHidden.Width, (bar.Height - chkHidden.Height) / 2);
        search.Location = new Point(chkHidden.Left - Theme.S(16) - search.Width, (bar.Height - search.Height) / 2);
        int sx = btnCheck.Right + Theme.S(14);
        status.SetBounds(sx, y, Math.Max(0, search.Left - Theme.S(12) - sx), btnCheck.Height);
    }

    void SetStatus(string s) { status.Text = s; }

    /// <summary>Reads the VST3 folder (local and quick, no internet). Called when the tab is opened.</summary>
    public async Task Scan()
    {
        if (cts != null) return;
        LayoutBar();
        SetStatus("Reading your VST3 folder…");
        var folder = st.Vst3Folder;
        plugins = await Task.Run(() => OtherScanner.Scan(folder, isMine));
        foreach (var p in plugins)
        {
            st.Other.TryGetValue(p.Key, out var rec);
            if (p.Manager.Length > 0 && !st.CheckHereVendors.Contains(p.Manager, StringComparer.OrdinalIgnoreCase))
            { p.Status = OtherStatus.SelfUpdating; p.Note = "Updated by " + p.Manager; }
            else if (rec != null && rec.Latest.Length > 0) OtherChecker.Apply(p, rec.Latest);   // last known answer
            else if (rec != null && rec.KvrSearched && rec.KvrUrl.Length == 0)
            { p.Status = OtherStatus.Manual; p.Note = "No version page found — use Get update or Fix link"; }
            else { p.Status = OtherStatus.NotChecked; p.Note = ""; }
        }
        listView.Plugins = plugins;
        listView.Rebuild();
        Summary();
    }

    void Summary()
    {
        if (plugins.Count == 0) { SetStatus("No third-party VST3 plugins found in " + st.Vst3Folder); return; }
        var shown = plugins.Where(p => !OtherChecker.Rec(st, p).Hidden).ToList();
        int upd = shown.Count(p => p.Status == OtherStatus.UpdateAvailable);
        int ok = shown.Count(p => p.Status == OtherStatus.UpToDate);
        int man = shown.Count(p => p.Status == OtherStatus.Manual);
        int self = shown.Count(p => p.Status == OtherStatus.SelfUpdating);
        int notYet = shown.Count(p => p.Status == OtherStatus.NotChecked);
        var parts = new List<string> { $"{plugins.Count} plugins." };
        if (upd > 0) parts.Add($"{upd} update{(upd == 1 ? "" : "s")}.");
        if (ok > 0) parts.Add($"{ok} up to date.");
        if (man > 0) parts.Add($"{man} to check yourself.");
        if (self > 0) parts.Add($"{self} handled by their own apps.");
        if (notYet > 0) parts.Add($"{notYet} not checked yet — press Check.");
        SetStatus(string.Join("  ", parts));
    }

    async Task CheckOrStop()
    {
        if (cts != null) { cts.Cancel(); return; }
        if (plugins.Count == 0) await Scan();
        cts = new CancellationTokenSource();
        btnCheck.Text = "Stop";
        LayoutBar();
        try
        {
            string last = "";
            await OtherChecker.Run(plugins, st, p => listView.RowChanged(p), s => { last = s; SetStatus(s); }, cts.Token);
            listView.Rebuild();
            Summary();
            if (last.Contains("didn't answer")) SetStatus(status.Text + "  " + last);
        }
        catch (OperationCanceledException) { listView.Rebuild(); Summary(); SetStatus("Stopped.  " + status.Text); }
        catch (Exception ex) { listView.Rebuild(); SetStatus("Check stopped: " + ex.Message); }
        finally
        {
            foreach (var p in plugins.Where(p => p.Status == OtherStatus.Checking)) p.Status = OtherStatus.NotChecked;
            cts.Dispose(); cts = null;
            btnCheck.Text = "Check other plugins";
            LayoutBar();
            listView.Invalidate();
        }
    }

    async Task FixLink(OtherPlugin p)
    {
        var rec = OtherChecker.Rec(st, p);
        var current = rec.Link.Length > 0 ? rec.Link : rec.KvrUrl;
        using var dlg = new LinkDialog(p.Name, current);
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        var url = dlg.Url;
        if (url.Length == 0) { rec.Link = ""; rec.KvrUrl = ""; rec.KvrSearched = false; rec.Latest = ""; }
        else if (Kvr.IsKvrProductUrl(url)) { rec.KvrUrl = Kvr.DetailsUrl(url); rec.KvrSearched = true; rec.Latest = ""; rec.LatestCheckedAt = default; }
        else rec.Link = url;
        st.Save();

        // re-check just this one
        if (rec.KvrUrl.Length > 0 && cts == null)
        {
            p.Status = OtherStatus.Checking; listView.RowChanged(p);
            try
            {
                var latest = await Kvr.ReadLatest(rec.KvrUrl, CancellationToken.None);
                if (latest != null) { rec.Latest = latest; rec.LatestCheckedAt = DateTime.Now; OtherChecker.Apply(p, latest); }
                else { p.Status = OtherStatus.Manual; p.Note = "Couldn't read a version from that page"; }
            }
            catch (Exception ex) { p.Status = OtherStatus.Manual; p.Note = "Page didn't answer: " + ex.Message; }
            st.Save();
        }
        else if (rec.KvrUrl.Length == 0 && p.Status != OtherStatus.SelfUpdating)
        { p.Status = OtherStatus.Manual; p.Note = rec.Link.Length > 0 ? "Get update opens your link" : "Press Check to look it up again"; }
        listView.Rebuild();
        Summary();
    }

    async Task ToggleCheckHere(OtherPlugin p)
    {
        var mgr = p.Manager;
        bool on = st.CheckHereVendors.Contains(mgr, StringComparer.OrdinalIgnoreCase);
        var msg = on
            ? $"Leave every plugin handled by {mgr} to {mgr} again?"
            : $"Check every plugin handled by {mgr} here too?\n\nUsually {mgr} already tells you about updates, so this just adds more lookups to each Check.";
        if (MessageBox.Show(FindForm(), msg, "PluginUpdater", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        if (on) st.CheckHereVendors.RemoveAll(v => v.Equals(mgr, StringComparison.OrdinalIgnoreCase));
        else st.CheckHereVendors.Add(mgr);
        st.Save();
        await Scan();
    }

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}

/// <summary>Small dialog for "Fix link…".</summary>
public class LinkDialog : Form
{
    readonly TextBox box = new();
    public string Url => box.Text.Trim();

    public LinkDialog(string plugin, string current)
    {
        Text = "Link for " + plugin;
        Icon = MainForm.LoadIcon();
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.BgBottom;
        ForeColor = Theme.Text;
        Font = Theme.UI(9.5f);
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(Theme.S(560), Theme.S(190));

        var info = new Label
        {
            Text = "Paste the plugin's KVR Audio page (kvraudio.com/product/…) to read its newest version from there.\n" +
                   "Or paste any other page, like the company's download page: “Get update” will open it.\n" +
                   "Leave it empty and press OK to forget the link.",
            ForeColor = Theme.Dim, BackColor = Color.Transparent,
            Location = new Point(Theme.S(16), Theme.S(14)), Size = new Size(Theme.S(528), Theme.S(62)),
        };
        box.Text = current ?? "";
        box.BorderStyle = BorderStyle.FixedSingle;
        box.BackColor = Theme.Badge;
        box.ForeColor = Theme.Text;
        box.Font = Theme.UI(10f);
        box.Location = new Point(Theme.S(16), Theme.S(84));
        box.Width = Theme.S(528);

        var ok = new FlatButton("OK", true);
        var cancel = new FlatButton("Cancel");
        ok.Width = cancel.Width = Theme.S(96);
        cancel.Location = new Point(ClientSize.Width - Theme.S(16) - cancel.Width, Theme.S(136));
        ok.Location = new Point(cancel.Left - Theme.S(8) - ok.Width, Theme.S(136));
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.AddRange(new Control[] { info, box, ok, cancel });
        AcceptButton = null;
        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DialogResult = DialogResult.OK; Close(); }
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; DialogResult = DialogResult.Cancel; Close(); }
        };
    }
}

/// <summary>Custom-drawn, virtual list: only the visible rows are painted, so hundreds of plugins stay smooth.</summary>
public class OtherList : Control
{
    readonly AppState st;
    public List<OtherPlugin> Plugins = new();
    public string Filter = "";
    public event Action<OtherPlugin> GetUpdateClicked, FixLinkClicked, CheckHereClicked, HideToggled;

    abstract class Entry { public int Y, H; }
    class Header : Entry { public string Text = "", Right = ""; }
    class Row : Entry { public OtherPlugin P; public bool Hidden; }

    readonly List<Entry> entries = new();
    readonly VScrollBar scroll = new();
    int contentH;
    Row hotRow; string hotPart = "";

    readonly Font fName = Theme.UI(10f, FontStyle.Bold);
    readonly Font fSmall = Theme.UI(8.5f);
    readonly Font fCell = Theme.UI(9f);
    readonly Font fLabel = Theme.UI(7f, FontStyle.Bold);
    readonly Font fHead = Theme.UI(9f, FontStyle.Bold);
    readonly Font fBtnB = Theme.UI(9f, FontStyle.Bold);

    int RowH => Theme.S(56);
    int HeadH => Theme.S(40);

    public OtherList(AppState state)
    {
        st = state;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.BgBottom;
        scroll.Dock = DockStyle.Right;
        scroll.Scroll += (_, _) => Invalidate();
        scroll.ValueChanged += (_, _) => Invalidate();
        Controls.Add(scroll);
    }

    int Offset => scroll.Visible ? scroll.Value : 0;

    public void Rebuild()
    {
        entries.Clear();
        var f = Filter;
        bool Match(OtherPlugin p) => f.Length == 0 ||
            p.Name.Contains(f, StringComparison.OrdinalIgnoreCase) || p.Vendor.Contains(f, StringComparison.OrdinalIgnoreCase) ||
            p.Manager.Contains(f, StringComparison.OrdinalIgnoreCase);

        var visible = Plugins.Where(Match).Select(p => (p, hidden: st.Other.TryGetValue(p.Key, out var r) && r.Hidden)).ToList();

        void Section(string title, IEnumerable<(OtherPlugin p, bool hidden)> src, string right = null)
        {
            var l = src.ToList();
            if (l.Count == 0) return;
            entries.Add(new Header { Text = title, Right = right ?? $"{l.Count}" });
            foreach (var (p, hidden) in l) entries.Add(new Row { P = p, Hidden = hidden });
        }

        var live = visible.Where(x => !x.hidden).ToList();
        IEnumerable<(OtherPlugin p, bool hidden)> By(OtherStatus s) =>
            live.Where(x => x.p.Status == s).OrderBy(x => x.p.Name, StringComparer.OrdinalIgnoreCase);

        Section("Updates available", By(OtherStatus.UpdateAvailable));
        Section("Checking…", By(OtherStatus.Checking));
        Section("Check yourself", By(OtherStatus.Manual));
        Section("Not checked yet", By(OtherStatus.NotChecked));
        Section("Up to date", By(OtherStatus.UpToDate));
        var self = live.Where(x => x.p.Status == OtherStatus.SelfUpdating).ToList();
        Section("Updated by their own apps", self.OrderBy(x => x.p.Manager).ThenBy(x => x.p.Name, StringComparer.OrdinalIgnoreCase),
                $"{self.Count} · {self.Select(x => x.p.Manager).Distinct().Count()} apps");
        if (st.ShowHiddenOther)
            Section("Hidden", visible.Where(x => x.hidden).OrderBy(x => x.p.Name, StringComparer.OrdinalIgnoreCase));

        int y = Theme.S(4);
        foreach (var e in entries) { e.Y = y; e.H = e is Header ? HeadH : RowH; y += e.H; }
        contentH = y + Theme.S(12);
        UpdateScroll();
        Invalidate();
    }

    /// <summary>One plugin changed while checking: repaint it (cheap) without reshuffling the list under the mouse.</summary>
    public void RowChanged(OtherPlugin p)
    {
        foreach (var e in entries)
            if (e is Row r && r.P == p) { Invalidate(new Rectangle(0, r.Y - Offset, Width, r.H)); return; }
    }

    void UpdateScroll()
    {
        bool need = contentH > Height;
        scroll.Visible = need;
        if (need)
        {
            scroll.Maximum = contentH;
            scroll.LargeChange = Math.Max(1, Height);
            scroll.SmallChange = RowH;
            if (scroll.Value > contentH - Height) scroll.Value = Math.Max(0, contentH - Height);
        }
        else scroll.Value = 0;
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); UpdateScroll(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!scroll.Visible) return;
        int v = scroll.Value - Math.Sign(e.Delta) * RowH * 3;
        scroll.Value = Math.Max(0, Math.Min(contentH - Height, v));
    }

    protected override void OnMouseEnter(EventArgs e) { Focus(); base.OnMouseEnter(e); }

    int Usable => Width - (scroll.Visible ? scroll.Width : 0);

    // layout of one row (relative to the row's top)
    void RowRects(out Rectangle tick, out Rectangle btnGet, out Rectangle btnLink)
    {
        int pad = Theme.S(16), bh = Theme.S(28), by = (RowH - bh) / 2;
        int x = Usable - pad - Theme.S(8);
        btnLink = new Rectangle(x - Theme.S(92), by, Theme.S(92), bh); x = btnLink.Left - Theme.S(8);
        btnGet = new Rectangle(x - Theme.S(100), by, Theme.S(100), bh);
        int ts = Theme.S(18);
        tick = new Rectangle(pad + Theme.S(8), (RowH - ts) / 2, ts, ts);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.BgBottom);
        if (entries.Count == 0)
        {
            Theme.TextIn(g, Plugins.Count == 0 ? "" : "Nothing matches your search.", fCell, Theme.Dim,
                new RectangleF(0, Theme.S(30), Usable, Theme.S(24)), ContentAlignment.MiddleCenter);
            return;
        }
        int off = Offset;
        foreach (var en in entries)
        {
            int top = en.Y - off;
            if (top + en.H < e.ClipRectangle.Top || top > e.ClipRectangle.Bottom) continue;
            var state = g.Save();
            g.TranslateTransform(0, top);
            if (en is Header h) PaintHeader(g, h);
            else PaintRow(g, (Row)en);
            g.Restore(state);
        }
    }

    void PaintHeader(Graphics g, Header h)
    {
        Theme.TextIn(g, h.Text.ToUpperInvariant(), fHead, Theme.Blue, new RectangleF(Theme.S(22), Theme.S(12), Usable, Theme.S(24)));
        Theme.TextIn(g, h.Right, fSmall, Theme.Dim, new RectangleF(0, Theme.S(12), Usable - Theme.S(26), Theme.S(24)), ContentAlignment.MiddleRight);
    }

    void PaintRow(Graphics g, Row r)
    {
        var p = r.P;
        RowRects(out var tick, out var bGet, out var bLink);
        bool hot = hotRow == r;
        var card = new RectangleF(Theme.S(14), Theme.S(3), Usable - Theme.S(28), RowH - Theme.S(6));
        Theme.Fill(g, card, Theme.S(8), hot ? Theme.RowHover : Theme.Panel);
        Theme.Stroke(g, card, Theme.S(8), Theme.PanelEdge);
        FlatCheck.DrawTick(g, tick, !r.Hidden);

        int right = bGet.Left - Theme.S(12);
        int wStatus = Theme.S(150), wVer = Theme.S(96);
        var rStatus = new Rectangle(right - wStatus, 0, wStatus, RowH);
        var rLatest = new Rectangle(rStatus.Left - wVer, 0, wVer, RowH);
        var rInst = new Rectangle(rLatest.Left - wVer, 0, wVer, RowH);
        int nameX = tick.Right + Theme.S(14);
        int nameW = Math.Max(Theme.S(60), rInst.Left - nameX - Theme.S(8));
        bool narrow = rInst.Left < nameX + Theme.S(140);
        if (narrow) nameW = Math.Max(Theme.S(60), rStatus.Left - nameX - Theme.S(8));

        var dim = r.Hidden;
        Theme.TextIn(g, p.Name, fName, dim ? Theme.Dim : Theme.Text, new RectangleF(nameX, Theme.S(9), nameW, Theme.S(22)));
        var sub = r.Hidden ? "Hidden — left out of the list and the counts"
                : p.Note.Length > 0 && p.Status != OtherStatus.SelfUpdating ? p.Note
                : (p.Vendor.Length > 0 ? p.Vendor : "Unknown company") + (p.FileDate != default ? "  ·  file from " + p.FileDate.ToString("MMM yyyy") : "");
        Theme.TextIn(g, sub, fSmall, dim ? Theme.Faint : Theme.Dim, new RectangleF(nameX, Theme.S(30), nameW, Theme.S(18)));

        if (!narrow)
        {
            Cell(g, "Installed", p.InstalledText.Length > 0 ? p.InstalledText : "?", rInst, dim);
            Cell(g, "Latest", p.LatestText.Length > 0 ? p.LatestText : "—", rLatest, dim);
        }

        string text; Color c;
        switch (p.Status)
        {
            case OtherStatus.UpdateAvailable: text = "Update available"; c = Theme.Gold; break;
            case OtherStatus.UpToDate: text = "Up to date"; c = Theme.Green; break;
            case OtherStatus.Manual: text = "Check yourself"; c = Theme.Dim; break;
            case OtherStatus.Checking: text = "Checking…"; c = Theme.Blue; break;
            case OtherStatus.SelfUpdating: text = p.Manager; c = Theme.Blue; break;
            default: text = "Not checked yet"; c = Theme.Faint; break;
        }
        if (dim) c = Theme.Mix(c, Theme.Panel, .45f);
        int dot = Theme.S(8);
        using (var b = new SolidBrush(c)) g.FillEllipse(b, rStatus.X, (RowH - dot) / 2f, dot, dot);
        Theme.TextIn(g, text, fCell, c, new RectangleF(rStatus.X + dot + Theme.S(8), 0, rStatus.Width - dot - Theme.S(8), RowH));

        bool self = p.Status == OtherStatus.SelfUpdating;
        Btn(g, bGet, "Get update", hot && hotPart == "get", p.Status == OtherStatus.UpdateAvailable && !dim);
        bool checkedHere = p.Manager.Length > 0 && st.CheckHereVendors.Contains(p.Manager, StringComparer.OrdinalIgnoreCase);
        Btn(g, bLink, self ? "Check here" : checkedHere ? "Leave to app" : "Fix link…", hot && hotPart == "link", false);
    }

    void Cell(Graphics g, string label, string value, Rectangle r, bool dim)
    {
        Theme.TextIn(g, label.ToUpperInvariant(), fLabel, Theme.Faint, new RectangleF(r.X, Theme.S(10), r.Width, Theme.S(14)));
        Theme.TextIn(g, value, fCell, dim ? Theme.Dim : Theme.Text, new RectangleF(r.X, Theme.S(26), r.Width - Theme.S(6), Theme.S(20)));
    }

    void Btn(Graphics g, Rectangle r, string text, bool hover, bool primary)
    {
        var rf = new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1);
        Color fill, edge, tc;
        if (primary) { fill = hover ? Theme.Mix(Theme.Blue, Color.White, .12f) : Theme.Blue; edge = fill; tc = Theme.BgBottom; }
        else { fill = hover ? Theme.Faint : Theme.Badge; edge = hover ? Theme.Blue : Theme.PanelEdge; tc = Theme.Text; }
        Theme.Fill(g, rf, Theme.S(6), fill);
        Theme.Stroke(g, rf, Theme.S(6), edge);
        Theme.TextIn(g, text, primary ? fBtnB : fCell, tc, rf, ContentAlignment.MiddleCenter);
    }

    (Row row, string part) HitTest(Point pt)
    {
        int y = pt.Y + Offset;
        foreach (var en in entries)
        {
            if (y < en.Y || y >= en.Y + en.H) continue;
            if (en is not Row r) return (null, "");
            RowRects(out var tick, out var bGet, out var bLink);
            var local = new Point(pt.X, y - en.Y);
            if (bGet.Contains(local)) return (r, "get");
            if (bLink.Contains(local)) return (r, "link");
            if (Rectangle.Inflate(tick, Theme.S(8), Theme.S(12)).Contains(local)) return (r, "tick");
            return (r, "row");
        }
        return (null, "");
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var (row, part) = HitTest(e.Location);
        Cursor = (part is "get" or "link" or "tick") ? Cursors.Hand : Cursors.Default;
        if (row != hotRow || part != hotPart)
        {
            var old = hotRow;
            hotRow = row; hotPart = part;
            if (old != null) Invalidate(new Rectangle(0, old.Y - Offset, Width, old.H));
            if (row != null) Invalidate(new Rectangle(0, row.Y - Offset, Width, row.H));
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hotRow != null) { var old = hotRow; hotRow = null; Invalidate(new Rectangle(0, old.Y - Offset, Width, old.H)); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        var (row, part) = HitTest(e.Location);
        if (row == null) return;
        var p = row.P;
        switch (part)
        {
            case "tick": HideToggled?.Invoke(p); break;
            case "get": GetUpdateClicked?.Invoke(p); break;
            case "link":
                if (p.Manager.Length > 0 && (p.Status == OtherStatus.SelfUpdating || st.CheckHereVendors.Contains(p.Manager, StringComparer.OrdinalIgnoreCase)))
                    CheckHereClicked?.Invoke(p);
                else FixLinkClicked?.Invoke(p);
                break;
        }
    }
}
