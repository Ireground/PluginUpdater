using System.Drawing.Drawing2D;

namespace PluginUpdater;

/// <summary>StageDeck colour scheme (FabFilter Pro-R-like dark blue).</summary>
public static class Theme
{
    public static readonly Color BgTop = Color.FromArgb(0x22, 0x30, 0x3f);
    public static readonly Color BgBottom = Color.FromArgb(0x11, 0x1a, 0x23);
    public static readonly Color Panel = Color.FromArgb(0x0e, 0x16, 0x1f);
    public static readonly Color PanelEdge = Color.FromArgb(0x2a, 0x3a, 0x4b);
    public static readonly Color Text = Color.FromArgb(0xe9, 0xee, 0xf3);
    public static readonly Color Dim = Color.FromArgb(0x83, 0x94, 0xa6);
    public static readonly Color Faint = Color.FromArgb(0x3b, 0x4d, 0x60);
    public static readonly Color Blue = Color.FromArgb(0x5a, 0xb4, 0xe8);
    public static readonly Color Gold = Color.FromArgb(0xf2, 0xc1, 0x4e);
    public static readonly Color Green = Color.FromArgb(0x6c, 0xd4, 0x8a);
    public static readonly Color Red = Color.FromArgb(0xef, 0x6b, 0x6b);
    public static readonly Color Badge = Color.FromArgb(0x0d, 0x15, 0x1d);
    public static readonly Color RowHover = Color.FromArgb(0x16, 0x22, 0x2e);

    public static float Scale = 1f;
    public static int S(float px) => (int)Math.Round(px * Scale);

    public static Font UI(float pt, FontStyle style = FontStyle.Regular) => new("Segoe UI", pt, style, GraphicsUnit.Point);

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        rad = Math.Min(rad, Math.Min(r.Width, r.Height) / 2f);
        if (rad <= 0.5f) { p.AddRectangle(r); return p; }
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Fill(Graphics g, RectangleF r, float rad, Color c)
    {
        using var p = Round(r, rad);
        using var b = new SolidBrush(c);
        g.FillPath(b, p);
    }

    public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float w = 1f)
    {
        using var p = Round(r, rad);
        using var pen = new Pen(c, w);
        g.DrawPath(pen, p);
    }

    public static void TextIn(Graphics g, string s, Font f, Color c, RectangleF r, ContentAlignment a = ContentAlignment.MiddleLeft)
    {
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsTranslateTransform;
        flags |= a switch
        {
            ContentAlignment.MiddleCenter => TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter,
            ContentAlignment.MiddleRight => TextFormatFlags.Right | TextFormatFlags.VerticalCenter,
            ContentAlignment.TopLeft => TextFormatFlags.Top | TextFormatFlags.Left,
            _ => TextFormatFlags.VerticalCenter | TextFormatFlags.Left,
        };
        TextRenderer.DrawText(g, s, f, Rectangle.Round(r), c, flags);
    }

    public static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}

/// <summary>Flat rounded button drawn in the theme.</summary>
public class FlatButton : Control
{
    public bool Primary;
    bool hover, down;

    public FlatButton(string text, bool primary = false)
    {
        Text = text; Primary = primary;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
        Font = Theme.UI(9.5f, primary ? FontStyle.Bold : FontStyle.Regular);
        Cursor = Cursors.Hand;
        Height = Theme.S(32);
        AutoSizeToText();
    }

    public void AutoSizeToText()
    {
        var sz = TextRenderer.MeasureText(Text, Font);
        Width = sz.Width + Theme.S(28);
    }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); AutoSizeToText(); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Color fill, edge, text;
        if (!Enabled) { fill = Theme.Panel; edge = Theme.Faint; text = Theme.Faint; }
        else if (Primary) { fill = down ? Theme.Mix(Theme.Blue, Color.Black, .25f) : hover ? Theme.Mix(Theme.Blue, Color.White, .12f) : Theme.Blue; edge = fill; text = Theme.BgBottom; }
        else { fill = down ? Theme.Badge : hover ? Theme.Faint : Theme.Panel; edge = hover ? Theme.Blue : Theme.PanelEdge; text = Theme.Text; }
        Theme.Fill(g, r, Theme.S(6), fill);
        Theme.Stroke(g, r, Theme.S(6), edge);
        Theme.TextIn(g, Text, Font, text, r, ContentAlignment.MiddleCenter);
    }
}

/// <summary>Small themed tick box with a label.</summary>
public class FlatCheck : Control
{
    bool on;
    public bool Checked { get => on; set { on = value; Invalidate(); } }
    public event EventHandler CheckedChanged;

    public FlatCheck(string text, bool value)
    {
        Text = text; on = value;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
        Font = Theme.UI(9f);
        Cursor = Cursors.Hand;
        Height = Theme.S(24);
        Width = TextRenderer.MeasureText(text, Font).Width + Theme.S(30);
    }

    protected override void OnClick(EventArgs e)
    {
        on = !on; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); base.OnClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int b = Theme.S(16);
        var box = new RectangleF(1, (Height - b) / 2f, b, b);
        DrawTick(g, box, on);
        Theme.TextIn(g, Text, Font, Theme.Dim, new RectangleF(b + Theme.S(8), 0, Width - b - Theme.S(8), Height));
    }

    public static void DrawTick(Graphics g, RectangleF box, bool on)
    {
        Theme.Fill(g, box, Theme.S(4), on ? Theme.Blue : Theme.Badge);
        Theme.Stroke(g, box, Theme.S(4), on ? Theme.Blue : Theme.Faint);
        if (on)
        {
            using var pen = new Pen(Theme.BgBottom, Math.Max(2f, Theme.Scale * 2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(pen, new[]
            {
                new PointF(box.X + box.Width * .24f, box.Y + box.Height * .52f),
                new PointF(box.X + box.Width * .43f, box.Y + box.Height * .72f),
                new PointF(box.X + box.Width * .78f, box.Y + box.Height * .30f),
            });
        }
    }
}
