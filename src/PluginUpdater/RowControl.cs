using System.Drawing.Drawing2D;

namespace PluginUpdater;

/// <summary>One plugin/app line in the list. Fully custom-drawn.</summary>
public class RowControl : Control
{
    public readonly Item Item;
    public bool Skipped;
    public bool Expanded;
    public bool Busy;
    public string BusyText = "";
    public InstallRecord Record;

    public event Action<RowControl> SkipToggled, PrimaryClicked, RollBackClicked, ExpandToggled;

    readonly Font fName = Theme.UI(10.5f, FontStyle.Bold);
    readonly Font fSmall = Theme.UI(8.5f);
    readonly Font fCell = Theme.UI(9f);
    readonly Font fBtn = Theme.UI(9f);
    readonly Font fBtnB = Theme.UI(9f, FontStyle.Bold);
    readonly Font fLabel = Theme.UI(7f, FontStyle.Bold);

    Rectangle rTick, rPrimary, rRoll, rNews;
    string hot = "";

    public RowControl(Item item)
    {
        Item = item;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.BgBottom;
        Dock = DockStyle.Top;
        UpdateHeight();
    }

    const int BaseH = 60;

    List<(Change c, bool isNew)> ChangeLines()
    {
        var since = Record?.BuildDate ?? DateTime.MinValue;
        return Item.Changes.OrderByDescending(c => c.Date).Take(10)
            .Select(c => (c, Record != null && c.Date > since.AddSeconds(1))).ToList();
    }

    public void UpdateHeight()
    {
        int h = Theme.S(BaseH);
        if (Expanded) h += Theme.S(14) + ChangeLines().Count * Theme.S(21) + Theme.S(8);
        if (Height != h) Height = h;
        Invalidate();
    }

    string PrimaryText => Item.Status switch
    {
        ItemStatus.NotInstalled => "Install",
        ItemStatus.UpdateAvailable => "Update",
        ItemStatus.Unknown => "Update",
        _ => "Reinstall",
    };

    bool PrimaryIsMain => Item.Status is ItemStatus.NotInstalled or ItemStatus.UpdateAvailable or ItemStatus.Unknown;

    void Layout2()
    {
        int pad = Theme.S(16), h = Theme.S(BaseH);
        int bh = Theme.S(28), by = (h - bh) / 2;
        int x = Width - pad;
        int wP = Theme.S(92), wR = Theme.S(84), wN = Theme.S(96);
        rPrimary = new Rectangle(x - wP, by, wP, bh); x -= wP + Theme.S(8);
        rRoll = Item.CanRollBack ? new Rectangle(x - wR, by, wR, bh) : Rectangle.Empty;
        if (Item.CanRollBack) x -= wR + Theme.S(8);
        rNews = new Rectangle(x - wN, by, wN, bh);
        int ts = Theme.S(18);
        rTick = new Rectangle(pad, (h - ts) / 2, ts, ts);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Layout2(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Layout2();
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int pad = Theme.S(16), h = Theme.S(BaseH);

        // card
        var card = new RectangleF(Theme.S(8), Theme.S(3), Width - Theme.S(16), Height - Theme.S(6));
        Theme.Fill(g, card, Theme.S(8), hot.Length > 0 ? Theme.RowHover : Theme.Panel);
        Theme.Stroke(g, card, Theme.S(8), Theme.PanelEdge);

        FlatCheck.DrawTick(g, rTick, !Skipped);

        // columns from the right edge of the name area
        int right = rNews.Left - Theme.S(12);
        int wStatus = Theme.S(150), wVer = Theme.S(118);
        var rStatus = new Rectangle(right - wStatus, 0, wStatus, h);
        var rLatest = new Rectangle(rStatus.Left - wVer, 0, wVer, h);
        var rInst = new Rectangle(rLatest.Left - wVer, 0, wVer, h);
        int nameX = rTick.Right + Theme.S(14);
        var rName = new Rectangle(nameX, Theme.S(10), Math.Max(Theme.S(60), rInst.Left - nameX - Theme.S(8)), Theme.S(22));
        var rSub = new Rectangle(nameX, Theme.S(31), rName.Width, Theme.S(18));

        var nameCol = Skipped ? Theme.Dim : Theme.Text;
        Theme.TextIn(g, Item.DisplayName, fName, nameCol, rName);
        string sub = Skipped ? "Skipped — not included in “Update all”"
            : Item.Changes.Count > 0 ? Item.Changes.OrderByDescending(c => c.Date).First().Text : Item.Repo;
        Theme.TextIn(g, sub, fSmall, Skipped ? Theme.Faint : Theme.Dim, rSub);

        bool narrow = rInst.Left < nameX + Theme.S(120);
        if (!narrow)
        {
            DrawCell(g, "Installed", Item.InstalledLabel, rInst);
            DrawCell(g, "Latest", Item.LatestLabel, rLatest);
        }

        // status pill
        string st = Busy ? BusyText : Item.StatusText;
        Color c = Busy ? Theme.Blue : Item.Status switch
        {
            ItemStatus.UpToDate => Theme.Green,
            ItemStatus.UpdateAvailable => Theme.Gold,
            ItemStatus.Unknown => Theme.Gold,
            ItemStatus.Error => Theme.Red,
            ItemStatus.NotInstalled => Theme.Dim,
            _ => Theme.Dim,
        };
        if (Skipped && !Busy) c = Theme.Mix(c, Theme.Panel, .45f);
        int dot = Theme.S(8);
        using (var cb = new SolidBrush(c)) g.FillEllipse(cb, rStatus.X, (h - dot) / 2f, dot, dot);
        Theme.TextIn(g, st, fCell, c, new RectangleF(rStatus.X + dot + Theme.S(8), 0, rStatus.Width - dot - Theme.S(8), h));

        // buttons
        DrawBtn(g, rNews, Expanded ? "Hide changes" : "What's new", hot == "news", false, true);
        if (Item.CanRollBack) DrawBtn(g, rRoll, "Roll back", hot == "roll", false, !Busy);
        DrawBtn(g, rPrimary, PrimaryText, hot == "primary", PrimaryIsMain && !Skipped, !Busy);

        // change list
        if (Expanded)
        {
            int y = h + Theme.S(2);
            using var linePen = new Pen(Theme.PanelEdge);
            g.DrawLine(linePen, nameX, y - Theme.S(4), Width - pad - Theme.S(8), y - Theme.S(4));
            var lines = ChangeLines();
            if (lines.Count == 0)
                Theme.TextIn(g, "No notes for this build.", fSmall, Theme.Dim, new RectangleF(nameX, y, Width, Theme.S(21)));
            foreach (var (ch, isNew) in lines)
            {
                if (isNew) using (var nb = new SolidBrush(Theme.Blue)) g.FillEllipse(nb, nameX - Theme.S(12), y + Theme.S(8), Theme.S(6), Theme.S(6));
                Theme.TextIn(g, ch.Date.ToLocalTime().ToString("MMM d"), fSmall, Theme.Dim, new RectangleF(nameX, y, Theme.S(60), Theme.S(21)));
                Theme.TextIn(g, ch.Text, fCell, isNew ? Theme.Text : Theme.Dim,
                    new RectangleF(nameX + Theme.S(62), y, Width - nameX - Theme.S(62) - pad - Theme.S(8), Theme.S(21)));
                y += Theme.S(21);
            }
        }
    }

    void DrawCell(Graphics g, string label, string value, Rectangle r)
    {
        Theme.TextIn(g, label.ToUpperInvariant(), fLabel, Theme.Faint, new RectangleF(r.X, Theme.S(11), r.Width, Theme.S(14)));
        Theme.TextIn(g, string.IsNullOrEmpty(value) ? "—" : value, fCell, Skipped ? Theme.Dim : Theme.Text, new RectangleF(r.X, Theme.S(27), r.Width - Theme.S(6), Theme.S(20)));
    }

    void DrawBtn(Graphics g, Rectangle r, string text, bool hover, bool primary, bool enabled)
    {
        var rf = new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1);
        Color fill, edge, tc;
        if (!enabled) { fill = Theme.Panel; edge = Theme.Faint; tc = Theme.Faint; }
        else if (primary) { fill = hover ? Theme.Mix(Theme.Blue, Color.White, .12f) : Theme.Blue; edge = fill; tc = Theme.BgBottom; }
        else { fill = hover ? Theme.Faint : Theme.Badge; edge = hover ? Theme.Blue : Theme.PanelEdge; tc = Theme.Text; }
        Theme.Fill(g, rf, Theme.S(6), fill);
        Theme.Stroke(g, rf, Theme.S(6), edge);
        Theme.TextIn(g, text, primary ? fBtnB : fBtn, tc, rf, ContentAlignment.MiddleCenter);
    }

    string HitTest(Point p)
    {
        if (rPrimary.Contains(p)) return "primary";
        if (Item.CanRollBack && rRoll.Contains(p)) return "roll";
        if (rNews.Contains(p)) return "news";
        var tickArea = Rectangle.Inflate(rTick, Theme.S(8), Theme.S(12));
        if (tickArea.Contains(p)) return "tick";
        return "row";
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = HitTest(e.Location);
        Cursor = h == "row" ? Cursors.Default : Cursors.Hand;
        if (h != hot) { hot = h; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { hot = ""; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        switch (HitTest(e.Location))
        {
            case "tick": SkipToggled?.Invoke(this); break;
            case "news": ExpandToggled?.Invoke(this); break;
            case "roll": if (!Busy) RollBackClicked?.Invoke(this); break;
            case "primary": if (!Busy) PrimaryClicked?.Invoke(this); break;
        }
    }
}

/// <summary>Section title ("Plugins", "Apps").</summary>
public class SectionHeader : Control
{
    public string RightText = "";
    public SectionHeader(string text)
    {
        Text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.BgBottom;
        Dock = DockStyle.Top;
        Height = Theme.S(40);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.TextIn(g, Text.ToUpperInvariant(), Theme.UI(9f, FontStyle.Bold), Theme.Blue, new RectangleF(Theme.S(14), Theme.S(12), Width, Theme.S(24)));
        Theme.TextIn(g, RightText, Theme.UI(8.5f), Theme.Dim, new RectangleF(0, Theme.S(12), Width - Theme.S(18), Theme.S(24)), ContentAlignment.MiddleRight);
    }
}
