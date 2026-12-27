using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ClientDiffDemo;

/// <summary>浅色界面配色与字体（白色侧栏 + 顶部原画横幅 + 白色表单卡片）。</summary>
internal static class Theme
{
    public static readonly Color Bg = Color.FromArgb(0xF4, 0xF6, 0xF9);
    public static readonly Color Sidebar = Color.FromArgb(0xFF, 0xFF, 0xFF);
    public static readonly Color Line = Color.FromArgb(0xE3, 0xE7, 0xEE);
    public static readonly Color Panel = Color.FromArgb(0xFF, 0xFF, 0xFF);
    public static readonly Color PanelBorder = Color.FromArgb(0xDF, 0xE4, 0xEC);
    public static readonly Color Input = Color.FromArgb(0xFF, 0xFF, 0xFF);
    public static readonly Color InputBorder = Color.FromArgb(0xD3, 0xDA, 0xE5);
    public static readonly Color Text = Color.FromArgb(0x1E, 0x26, 0x33);
    public static readonly Color TextDim = Color.FromArgb(0x4E, 0x5B, 0x6E);
    public static readonly Color Muted = Color.FromArgb(0x7E, 0x8A, 0x9C);
    public static readonly Color Accent = Color.FromArgb(0x3D, 0x4A, 0x63);
    public static readonly Color AccentHover = Color.FromArgb(0x49, 0x58, 0x7A);
    public static readonly Color AccentDown = Color.FromArgb(0x30, 0x3A, 0x4E);
    public static readonly Color AccentInk = Color.FromArgb(0xFF, 0xFF, 0xFF);
    public static readonly Color Success = Color.FromArgb(0x1E, 0x9E, 0x63);
    public static readonly Color Danger = Color.FromArgb(0xD6, 0x45, 0x45);
    public static readonly Color Info = Color.FromArgb(0x2E, 0x6F, 0xD8);
    public static readonly Color Warn = Color.FromArgb(0xC4, 0x76, 0x1A);
    public static readonly Color LogBg = Color.FromArgb(0xF7, 0xF9, 0xFC);
    public static readonly Color LogFg = Color.FromArgb(0x3B, 0x46, 0x58);
    public static readonly Color BarBg = Color.FromArgb(0xFF, 0xFF, 0xFF);

    public static Font Ui(float size, FontStyle style = FontStyle.Regular) =>
        new("Microsoft YaHei UI", size, style);

    /// <summary>让下拉框在浅色主题下也保持一致（编辑区由系统画，箭头按钮与下拉列表自绘）。</summary>
    public static void StyleDarkCombo(ComboBox cb)
    {
        cb.DrawMode = DrawMode.OwnerDrawFixed;
        cb.FlatStyle = FlatStyle.Flat;
        cb.ItemHeight = 22;
        cb.IntegralHeight = false;
        cb.MaxDropDownItems = 12;
        cb.DropDownHeight = 260;
        cb.DrawItem += (_, e) =>
        {
            var g = e.Graphics;
            if (e.Index < 0) return;

            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(sel ? Color.FromArgb(0xE8, 0xEE, 0xF8) : Theme.Input))
                g.FillRectangle(bg, e.Bounds);
            string text = cb.Items[e.Index]?.ToString() ?? "";
            TextRenderer.DrawText(g, text, cb.Font,
                new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 6, e.Bounds.Height),
                sel ? Theme.Accent : Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        };
    }

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal enum PillKind
{
    Primary,
    Secondary,
    Ghost,
}

/// <summary>胶囊按钮：Primary（深蓝主按钮）/ Secondary（白底描边）/ Ghost（文字按钮）。</summary>
internal sealed class PillButton : Button
{
    private readonly PillKind _kind;
    private bool _hover;
    private bool _down;

    /// <summary>主按钮左侧是否画"▶"圆形图标。</summary>
    public bool ShowPlayIcon { get; set; }

    public PillButton(string text, PillKind kind, int width, int height = 40)
    {
        _kind = kind;
        Text = text;
        Size = new Size(width, height);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = Theme.Ui(9.5f, kind == PillKind.Primary ? FontStyle.Bold : FontStyle.Regular);
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
        BackColor = Theme.Panel;
        TabStop = true;
        Margin = new Padding(0);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor is { A: 255 } pc ? pc : Theme.Panel);
        bool en = Enabled;

        Color fill, text;
        switch (_kind)
        {
            case PillKind.Primary:
                fill = !en ? Color.FromArgb(0xC7, 0xCE, 0xDA)
                    : _down ? Theme.AccentDown : _hover ? Theme.AccentHover : Theme.Accent;
                text = en ? Theme.AccentInk : Color.FromArgb(0xF2, 0xF4, 0xF7);
                break;
            case PillKind.Ghost:
                fill = en && (_hover || _down) ? Color.FromArgb(0xEC, 0xF0, 0xF6)
                    : Parent?.BackColor is { A: 255 } pb ? pb : Theme.BarBg;
                text = en ? Theme.TextDim : Color.FromArgb(0xB2, 0xBA, 0xC7);
                break;
            default:
                fill = !en ? Color.FromArgb(0xF3, 0xF5, 0xF8)
                    : _down ? Color.FromArgb(0xE2, 0xE8, 0xF2) : _hover ? Color.FromArgb(0xF1, 0xF5, 0xFB) : Color.White;
                text = en ? Color.FromArgb(0x2A, 0x34, 0x44) : Color.FromArgb(0xAE, 0xB6, 0xC3);
                break;
        }

        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.RoundedRect(r, Height / 2f))
        using (var b = new SolidBrush(fill))
            g.FillPath(b, path);

        if (_kind == PillKind.Secondary)
        {
            using var p = new Pen(en ? Color.FromArgb(0xD3, 0xDA, 0xE5) : Color.FromArgb(0xE6, 0xEA, 0xF0));
            using var path2 = Theme.RoundedRect(r, Height / 2f);
            g.DrawPath(p, path2);
        }

        var textRect = ClientRectangle;
        if (_kind == PillKind.Primary && ShowPlayIcon)
        {
            float d = Math.Min(24f, Height - 14f);
            float cx = 16f; // 图标左距
            var circle = new RectangleF(cx, (Height - d) / 2f, d, d);
            using (var cb = new SolidBrush(en ? Theme.AccentInk : Color.FromArgb(0xE9, 0xEC, 0xF2)))
                g.FillEllipse(cb, circle);
            // 三角形
            float tw = d * 0.34f, th = d * 0.42f;
            var tri = new[]
            {
                new PointF(circle.X + d * 0.40f, circle.Y + (d - th) / 2f),
                new PointF(circle.X + d * 0.40f, circle.Y + (d + th) / 2f),
                new PointF(circle.X + d * 0.40f + tw, circle.Y + d / 2f),
            };
            using (var tb = new SolidBrush(en ? Theme.Accent : Color.FromArgb(0xB8, 0xC0, 0xCC)))
                g.FillPolygon(tb, tri);

            textRect = new Rectangle((int)(cx + d), 0, Width - (int)(cx + d) - 8, Height);
        }

        TextRenderer.DrawText(g, Text, Font, textRect, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (Focused && ShowFocusCues)
        {
            var fr = Rectangle.Inflate(ClientRectangle, -5, -5);
            using var fp = Theme.RoundedRect(fr, Math.Max(2, Height / 2f - 5));
            using var fpen = new Pen(Color.FromArgb(0x99, en ? Theme.Accent : Theme.Muted)) { DashStyle = DashStyle.Dot };
            g.DrawPath(fpen, fp);
        }
    }
}

/// <summary>左侧栏导航项。</summary>
internal sealed class SidebarNavItem : Button
{
    private readonly Font _fontNormal = Theme.Ui(11f);
    private readonly Font _fontActive = Theme.Ui(11f, FontStyle.Bold);
    private readonly Font _fontDesc = Theme.Ui(8f);
    private bool _hover;
    private bool _active;
    private string _description = "";

    public bool Active
    {
        get => _active;
        set { if (_active != value) { _active = value; Invalidate(); } }
    }

    public string Description
    {
        get => _description;
        set { _description = value ?? ""; Invalidate(); }
    }

    public SidebarNavItem(string text, string description = "")
    {
        Text = text;
        _description = description ?? "";
        Size = new Size(210, 64);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = _fontNormal;
        Cursor = Cursors.Hand;
        BackColor = Theme.Sidebar;
        Margin = new Padding(0);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.Sidebar);

        int padX = LogicalToDeviceUnits(26);
        int barW = Math.Max(2, LogicalToDeviceUnits(3));
        int barPadY = LogicalToDeviceUnits(10);
        int textW = Math.Max(8, Width - padX - LogicalToDeviceUnits(14));
        var font = _active ? _fontActive : _fontNormal;
        bool hasDesc = !string.IsNullOrEmpty(_description);
        int titleH = TextRenderer.MeasureText(Text, font, new Size(textW, 0),
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Height;
        int descH = hasDesc
            ? TextRenderer.MeasureText(_description, _fontDesc, new Size(textW, 0),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis).Height
            : 0;
        int gap = hasDesc ? LogicalToDeviceUnits(2) : 0;
        int blockH = titleH + gap + descH;
        int titleY = Math.Max(LogicalToDeviceUnits(8), (Height - blockH) / 2);

        bool en = Enabled;
        if (_active && en)
        {
            using var bg = new SolidBrush(Color.FromArgb(0xEC, 0xF1, 0xF9));
            g.FillRectangle(bg, ClientRectangle);
            using var bar = new SolidBrush(Theme.Accent);
            g.FillRectangle(bar, 0, barPadY, barW, Math.Max(barW, Height - barPadY * 2));
        }
        else if (en && _hover)
        {
            using var bg = new SolidBrush(Color.FromArgb(0xF4, 0xF6, 0xFA));
            g.FillRectangle(bg, ClientRectangle);
        }

        Color titleColor = !en ? Color.FromArgb(0xB4, 0xBC, 0xC8)
            : _active ? Theme.Accent : _hover ? Theme.Text : Color.FromArgb(0x4A, 0x56, 0x68);
        Color descColor = !en ? Color.FromArgb(0xC4, 0xCB, 0xD4)
            : _active ? Color.FromArgb(0x6A, 0x78, 0x90) : Theme.Muted;

        TextRenderer.DrawText(g, Text, font,
            new Rectangle(padX, titleY, textW, titleH), titleColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        if (hasDesc)
        {
            TextRenderer.DrawText(g, _description, _fontDesc,
                new Rectangle(padX, titleY + titleH + gap, textW, descH), descColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }
}

/// <summary>无边框窗口右上角的最小化 / 关闭按钮（浮在原画横幅上，带浅色底）。</summary>
internal sealed class CaptionButton : Button
{
    private readonly bool _isClose;
    private bool _hover;

    public CaptionButton(bool isClose)
    {
        _isClose = isClose;
        Size = new Size(40, 28);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        TabStop = false;
        Text = "";
        Cursor = Cursors.Hand;
        BackColor = Theme.Bg;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        ArtPanel.PaintBehind(this, g);

        var rr = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.RoundedRect(rr, 6f))
        using (var bg = new SolidBrush(_hover
                   ? (_isClose ? Color.FromArgb(0xD6, 0x45, 0x45) : Color.FromArgb(0xDC, 0xE3, 0xEE))
                   : Color.FromArgb(0xE8, 0xFF, 0xFF, 0xFF)))
        {
            g.FillPath(bg, path);
        }

        Color fg = _hover ? Color.White : Color.FromArgb(0x33, 0x3E, 0x50);
        using var pen = new Pen(fg, 1.3f);
        float cx = Width / 2f, cy = Height / 2f;
        if (_isClose)
        {
            float r = 4f;
            g.DrawLine(pen, cx - r, cy - r, cx + r, cy + r);
            g.DrawLine(pen, cx - r, cy + r, cx + r, cy - r);
        }
        else
        {
            g.DrawLine(pen, cx - 5f, cy, cx + 4f, cy);
        }
    }
}

/// <summary>表单区域：白色圆角卡片（1px 描边）。画在 OnPaintBackground 上，透明子控件才能正确透出底色。</summary>
internal sealed class SurfacePanel : Panel
{
    public int Radius { get; set; } = 12;

    public SurfacePanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        ArtPanel.PaintBehind(this, g);
        float radius = LogicalToDeviceUnits(Radius);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.RoundedRect(r, radius);
        using (var b = new SolidBrush(Theme.Panel)) g.FillPath(b, path);
        using (var p = new Pen(Theme.PanelBorder)) g.DrawPath(p, path);
    }
}

/// <summary>主区域背景：顶部一条原画横幅（右侧露画、左侧渐隐到浅色），下方为浅灰底。</summary>
internal sealed class ArtPanel : Panel
{
    public const int HeroHeight = 236;

    public Image? Art
    {
        get => _art;
        set
        {
            if (ReferenceEquals(_art, value)) return;
            _art = value;
            InvalidateCache();
            Invalidate();
        }
    }

    private Image? _art;
    private Bitmap? _cache;
    private Size _cacheSize;
    private int _cacheDpi;

    public ArtPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cache?.Dispose();
            _cache = null;
        }
        base.Dispose(disposing);
    }

    protected override void OnResize(EventArgs eventargs)
    {
        InvalidateCache();
        base.OnResize(eventargs);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        InvalidateCache();
        base.OnDpiChangedAfterParent(e);
    }

    private void InvalidateCache()
    {
        _cache?.Dispose();
        _cache = null;
        _cacheSize = Size.Empty;
        _cacheDpi = 0;
    }

    /// <summary>把原画+渐隐栅格化一次；切页时子控件只贴缓存，避免反复 HighQualityBicubic 卡顿。</summary>
    private void EnsureCache()
    {
        var size = ClientSize;
        int dpi = DeviceDpi;
        if (_cache != null && _cacheSize == size && _cacheDpi == dpi) return;
        InvalidateCache();
        if (size.Width <= 0 || size.Height <= 0) return;

        _cache = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        _cacheSize = size;
        _cacheDpi = dpi;
        using var g = Graphics.FromImage(_cache);
        PaintArt(g, size.Width, size.Height);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        EnsureCache();
        if (_cache != null)
            e.Graphics.DrawImageUnscaled(_cache, 0, 0);
        else
            PaintArt(e.Graphics, Width, Height);
    }

    private void PaintArt(Graphics g, int w, int h)
    {
        g.Clear(Theme.Bg);
        if (w <= 0 || h <= 0) return;

        int heroH = Math.Min(LogicalToDeviceUnits(HeroHeight), h);
        var hero = new Rectangle(0, 0, w, heroH);

        if (_art != null)
        {
            float scale = Math.Max((float)w / _art.Width, (float)heroH / _art.Height);
            float dw = _art.Width * scale, dh = _art.Height * scale;
            float dx = w - dw;                       // 右对齐
            float dy = (heroH - dh) / 2f;
            var st = g.Save();
            g.SetClip(hero);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(_art, new RectangleF(dx, dy, dw, dh));
            g.Restore(st);
        }

        // 横幅左侧 → 右侧的白色渐隐：让左侧标题/说明区干净可读，右侧保留原画
        var blend = new ColorBlend
        {
            Colors =
            [
                Color.FromArgb(250, Theme.Bg),
                Color.FromArgb(236, Theme.Bg),
                Color.FromArgb(112, Theme.Bg),
                Color.FromArgb(14, Theme.Bg),
                Color.FromArgb(0, Theme.Bg),
            ],
            Positions = [0f, 0.36f, 0.57f, 0.78f, 1f],
        };
        using (var lg = new LinearGradientBrush(new Rectangle(0, 0, w, 2), Color.White, Theme.Bg, 0f))
        {
            lg.InterpolationColors = blend;
            lg.WrapMode = WrapMode.TileFlipX;
            var st = g.Save();
            g.SetClip(hero);
            g.FillRectangle(lg, hero);
            g.Restore(st);
        }

        // 横幅底部柔和过渡到浅灰底
        int fade = Math.Min(LogicalToDeviceUnits(34), heroH / 4);
        using (var vg = new LinearGradientBrush(new Rectangle(0, heroH - fade, w, fade), Color.Transparent, Theme.Bg, 90f))
        {
            var st = g.Save();
            g.SetClip(new Rectangle(0, heroH - fade, w, fade));
            g.FillRectangle(vg, new Rectangle(0, heroH - fade, w, fade));
            g.Restore(st);
        }
    }

    /// <summary>把本面板（横幅原画 + 渐隐）按 c 的位置画到 g 上，供透明子控件/圆角卡片露出后面的内容。</summary>
    private void PaintInto(Graphics g, Control c, Rectangle clipInControl)
    {
        if (!IsHandleCreated || !c.IsHandleCreated || Width <= 0 || Height <= 0) return;
        EnsureCache();
        var off = PointToClient(c.PointToScreen(Point.Empty));
        if (_cache != null)
        {
            var dest = clipInControl;
            var src = new Rectangle(off.X + dest.X, off.Y + dest.Y, dest.Width, dest.Height);
            src.Intersect(new Rectangle(0, 0, _cache.Width, _cache.Height));
            if (src.Width <= 0 || src.Height <= 0) return;
            dest = new Rectangle(dest.X + (src.X - off.X - dest.X), dest.Y + (src.Y - off.Y - dest.Y), src.Width, src.Height);
            g.DrawImage(_cache, dest, src, GraphicsUnit.Pixel);
            return;
        }

        var state = g.Save();
        g.TranslateTransform(-off.X, -off.Y);
        PaintArt(g, Width, Height);
        g.Restore(state);
    }

    /// <summary>沿父链找到最近的原画面板并把该区域原样铺回；找不到就用不透明父级底色。</summary>
    public static void PaintBehind(Control c, Graphics g)
    {
        for (Control? p = c.Parent; p != null; p = p.Parent)
        {
            if (p is ArtPanel art)
            {
                art.PaintInto(g, c, c.ClientRectangle);
                return;
            }
            if (p.BackColor.A == 255)
            {
                var art2 = FindArt(p);
                if (art2 != null)
                {
                    art2.PaintInto(g, c, c.ClientRectangle);
                    return;
                }
                using var b = new SolidBrush(p.BackColor);
                g.FillRectangle(b, c.ClientRectangle);
                return;
            }
        }
        g.Clear(Theme.Bg);
    }

    private static ArtPanel? FindArt(Control root)
    {
        foreach (Control ch in root.Controls)
        {
            if (ch is ArtPanel a) return a;
            var r = FindArt(ch);
            if (r != null) return r;
        }
        return null;
    }
}

/// <summary>输入框外壳：白底圆角和聚焦时的高亮描边。下拉框自带裁剪与自绘箭头，去掉系统边框。</summary>
internal sealed class InputHost : Panel
{
    private readonly int _padLeft;
    private readonly ComboBox? _combo;
    private ComboArrow? _arrow;

    public Control Inner { get; }

    public InputHost(Control inner, int width, int height = 38, int padLeft = 11, int padRight = 8)
    {
        Inner = inner;
        _padLeft = padLeft;
        Size = new Size(width, height);
        Margin = new Padding(0);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        inner.BackColor = Theme.Input;
        inner.ForeColor = Theme.Text;

        if (inner is ComboBox cb)
        {
            _combo = cb;
            cb.Dock = DockStyle.None;
            Controls.Add(cb);
            _arrow = new ComboArrow(cb) { Width = 26 };
            Controls.Add(_arrow);
        }
        else
        {
            Padding = new Padding(padLeft, (height - 24) / 2, padRight, 0);
            inner.Dock = DockStyle.Fill;
            Controls.Add(inner);
        }

        inner.Enter += (_, _) => Invalidate();
        inner.Leave += (_, _) => Invalidate();
        Resize += (_, _) => LayoutInner();
        LayoutInner();
    }

    private void LayoutInner()
    {
        if (_combo == null) return;
        int ph = _combo.PreferredHeight;
        int x = Math.Max(LogicalToDeviceUnits(2), _padLeft - LogicalToDeviceUnits(4));
        int arrowW = LogicalToDeviceUnits(26);
        int arrowPad = LogicalToDeviceUnits(4);
        _combo.SetBounds(x, (Height - ph) / 2, Math.Max(10, Width - x - arrowW - arrowPad), ph);
        // 裁掉系统绘制的 1~2px 边框
        int inset = Math.Max(1, LogicalToDeviceUnits(2));
        _combo.Region = new Region(new Rectangle(inset, 1, Math.Max(1, _combo.Width - inset * 2), Math.Max(1, _combo.Height - 2)));
        if (_arrow != null)
        {
            _arrow.SetBounds(Width - arrowW - arrowPad, (Height - ph) / 2, arrowW, ph);
            _arrow.BackColor = Theme.Input;
            _arrow.BringToFront();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor is { A: 255 } pc ? pc : Theme.Panel);
        bool focused = Inner.Focused || (_combo != null && _combo.Focused);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.RoundedRect(r, 7f);
        using (var b = new SolidBrush(focused ? Color.FromArgb(0xF7, 0xFA, 0xFF) : Theme.Input)) g.FillPath(b, path);
        using (var p = new Pen(focused ? Theme.Accent : Theme.InputBorder, focused ? 1.4f : 1f)) g.DrawPath(p, path);
    }
}

/// <summary>下拉框右侧的自绘箭头按钮。</summary>
internal sealed class ComboArrow : Control
{
    private readonly ComboBox _combo;
    private bool _hover;

    public ComboArrow(ComboBox combo)
    {
        _combo = combo;
        Cursor = Cursors.Hand;
        TabStop = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !_combo.Enabled) return;
        _combo.Focus();
        _combo.DroppedDown = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(_combo.Focused ? Color.FromArgb(0xF7, 0xFA, 0xFF) : Theme.Input))
            g.FillRectangle(bg, ClientRectangle);
        using var pen = new Pen(_hover ? Theme.Accent : Color.FromArgb(0x6C, 0x78, 0x8A), 1.5f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        float cx = Width / 2f, cy = Height / 2f;
        g.DrawLines(pen, new[]
        {
            new PointF(cx - 4.5f, cy - 2f),
            new PointF(cx, cy + 2.5f),
            new PointF(cx + 4.5f, cy - 2f),
        });
    }
}

/// <summary>底部细进度条。</summary>
internal sealed class LineProgressBar : Control
{
    private int _value;

    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Clamp(value, 0, 1000);
            if (v == _value) return;
            _value = v;
            Invalidate();
        }
    }

    public LineProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(200, 4);
        TabStop = false;
        BackColor = Theme.BarBg;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.BarBg);
        using (var track = new SolidBrush(Color.FromArgb(0xE5, 0xE9, 0xF0)))
            g.FillRectangle(track, 0, 0, Width, Height);
        if (_value <= 0) return;
        int w = (int)Math.Round(Width * (_value / 1000.0));
        if (w < 1) return;
        using var fill = new SolidBrush(Theme.Accent);
        g.FillRectangle(fill, 0, 0, w, Height);
    }
}

internal static class Native
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string? pszSubIdList);

    [DllImport("user32.dll")]
    public static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public static void UseDarkScrollbar(IntPtr hwnd)
    {
        try { SetWindowTheme(hwnd, "DarkMode_Explorer", null); } catch { /* ignore */ }
    }
}

/// <summary>无边框窗口拖动：子控件盖住客户区时，Form 的 HTCAPTION 点不到。</summary>
internal static class WindowChrome
{
    private const int WmNcLButtonDown = 0x00A1;
    private const int HtCaption = 2;

    public static void Drag(Form form)
    {
        if (!form.IsHandleCreated) return;
        if (form.WindowState == FormWindowState.Maximized) return;
        Native.ReleaseCapture();
        Native.SendMessage(form.Handle, WmNcLButtonDown, (IntPtr)HtCaption, IntPtr.Zero);
    }

    public static void Attach(Control control, Form form, Func<Point, bool>? allow = null)
    {
        control.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (allow != null && !allow(e.Location)) return;
            Drag(form);
        };
    }
}

/// <summary>
/// 顶部标题区拖动：在消息层拦截，不盖控件、不挡标题。
/// 点到按钮/输入框时不拖；点横幅、侧栏品牌、页标题空白则拖窗口。
/// </summary>
internal sealed class DragCaptionFilter : IMessageFilter
{
    private const int WmLButtonDown = 0x0201;
    private readonly MainForm _form;

    public DragCaptionFilter(MainForm form) => _form = form;

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg != WmLButtonDown || !_form.IsHandleCreated) return false;
        if (_form.WindowState == FormWindowState.Maximized) return false;

        var screen = Control.MousePosition;
        var client = _form.PointToClient(screen);
        if (client.Y < 0 || client.X < 0) return false;
        int captionH = _form.LogicalToDeviceUnits(64);
        int chromeRight = _form.LogicalToDeviceUnits(100);
        int sidebarW = _form.LogicalToDeviceUnits(210);
        int navTop = _form.LogicalToDeviceUnits(120);
        if (client.Y >= captionH) return false;
        if (client.X >= _form.ClientSize.Width - chromeRight) return false;

        // 侧栏导航条目在 navTop 以下，顶栏品牌区可拖
        if (client.X < sidebarW && client.Y >= navTop) return false;

        var hit = DeepHitTest(_form, client);
        if (IsInteractive(hit)) return false;

        WindowChrome.Drag(_form);
        return true;
    }

    private static Control? DeepHitTest(Control root, Point formClient)
    {
        Control current = root;
        Point pt = formClient;
        while (true)
        {
            var child = current.GetChildAtPoint(
                pt, GetChildAtPointSkip.Invisible | GetChildAtPointSkip.Disabled);
            if (child == null)
                return current == root ? null : current;
            current = child;
            pt = current.PointToClient(root.PointToScreen(formClient));
        }
    }

    private static bool IsInteractive(Control? hit)
    {
        for (Control? c = hit; c != null; c = c.Parent)
        {
            if (c is CaptionButton or SidebarNavItem or PillButton or Button
                or TextBox or ComboBox or ComboArrow or CheckBox or InputHost)
                return true;
        }
        return false;
    }
}