using System.Drawing.Drawing2D;

namespace ClientDiffDemo;

/// <summary>自定义的无边框圆角弹窗基类：白色卡片、应用图标标题、右上角关闭。</summary>
internal class ThemedDialog : Form
{
    protected readonly CaptionButton CloseBtn = new(true);
    protected int BodyTop => 56;

    protected ThemedDialog(string title, int width, int height)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
        Font = Theme.Ui(9.5f);
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(width, height);
        DoubleBuffered = true;

        Controls.Add(new BrandMark { Location = new Point(18, 13), Size = new Size(22, 22), BackColor = Theme.Panel });
        Controls.Add(new Label
        {
            Text = string.IsNullOrWhiteSpace(title) ? "客户端工具（非官方）" : title,
            AutoSize = true,
            Location = new Point(48, 14),
            Font = Theme.Ui(10f, FontStyle.Bold),
            ForeColor = Theme.Text,
            BackColor = Theme.Panel,
        });
        CloseBtn.Location = new Point(width - 40 - 8, 11);
        CloseBtn.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
        Controls.Add(CloseBtn);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        float scale = DeviceDpi / 96f;
        if (Math.Abs(scale - 1f) >= 0.01f)
            Scale(new SizeF(scale, scale));
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        using var path = Theme.RoundedRect(new RectangleF(0, 0, Width, Height), 10f);
        Region = new Region(path);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (Owner is Form of) CenterOn(of);
        else if (_ownerAnchor is Form af) CenterOn(af);
        else if (_ownerAnchor != null)
        {
            var r = _ownerAnchor is Control c ? c.RectangleToScreen(c.ClientRectangle) : Screen.PrimaryScreen!.Bounds;
            CenterOn(r);
        }
        else StartPosition = FormStartPosition.CenterScreen;
    }

    private IWin32Window? _ownerAnchor;
    public IWin32Window? AnchorWindow { get => _ownerAnchor; set => _ownerAnchor = value; }

    private void CenterOn(Form f)
    {
        var r = f.WindowState == FormWindowState.Normal ? f.Bounds : f.RestoreBounds;
        if (r.IsEmpty) r = Screen.FromControl(f).WorkingArea;
        CenterOn(r);
    }

    private void CenterOn(Rectangle anchor)
    {
        Location = new Point(anchor.Left + (anchor.Width - Width) / 2, anchor.Top + (anchor.Height - Height) / 2);
    }

    private const int WM_NCHITTEST = 0x0084;

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == WM_NCHITTEST && (int)m.Result == 1)
        {
            // 空白处按住即可拖动弹窗
            m.Result = (IntPtr)2; // HTCAPTION
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Theme.PanelBorder);
        using var path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 10f);
        g.DrawPath(pen, path);

        // 标题栏分隔线
        using var line = new Pen(Color.FromArgb(0xEE, 0xF1, 0xF6));
        g.DrawLine(line, 0, 46, Width, 46);
    }
}

/// <summary>自绘图标圆徽（信息 / 警告 / 错误 / 询问）。</summary>
internal sealed class BadgeIcon : Control
{
    private readonly MessageBoxIcon _kind;

    public BadgeIcon(MessageBoxIcon kind, int size = 36)
    {
        _kind = kind;
        Size = new Size(size, size);
        TabStop = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);
        var (color, glyph) = _kind switch
        {
            MessageBoxIcon.Warning => (Theme.Warn, "!"),
            MessageBoxIcon.Error => (Theme.Danger, "×"),
            MessageBoxIcon.Question => (Theme.Accent, "?"),
            _ => (Theme.Info, "i"),
        };
        using (var fill = new SolidBrush(color))
            g.FillEllipse(fill, 0, 0, Width - 1, Height - 1);
        using var f = Theme.Ui(Width * 0.38f, FontStyle.Bold);
        TextRenderer.DrawText(g, glyph, f,
            new Rectangle(0, 0, Width, Height - 1), Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

/// <summary>与界面同风格的提示 / 确认弹窗。</summary>
internal sealed class MessageDialog : ThemedDialog
{
    private readonly PillButton _primary;

    public MessageDialog(string caption, string text, MessageBoxButtons buttons, MessageBoxIcon icon)
        : base(caption, 440, 170)
    {
        const int padX = 22;
        const int iconSize = 36;
        int textX = padX + iconSize + 14;
        int textW = ClientSize.Width - textX - padX;

        var badge = new BadgeIcon(icon, iconSize) { Location = new Point(padX, BodyTop + 2) };
        Controls.Add(badge);

        var msg = new Label
        {
            Text = text,
            AutoSize = true,
            MaximumSize = new Size(textW, 0),
            Location = new Point(textX, BodyTop + 6),
            Font = Theme.Ui(9.5f),
            ForeColor = Theme.Text,
            BackColor = Theme.Panel,
        };
        Controls.Add(msg);

        int textH = TextRenderer.MeasureText(text, msg.Font, new Size(textW, int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        int contentBottom = BodyTop + Math.Max(iconSize + 2, textH + 6);
        int footerY = contentBottom + 20;
        ClientSize = new Size(440, footerY + 38 + 22);

        bool two = buttons == MessageBoxButtons.YesNo || buttons == MessageBoxButtons.OKCancel;
        int right = ClientSize.Width - padX;

        _primary = new PillButton(two ? "确定" : "确定", PillKind.Primary, 104, 38)
        {
            DialogResult = DialogResult.OK,
        };
        _primary.Location = new Point(right - _primary.Width, footerY);
        right -= _primary.Width + 10;

        if (two)
        {
            var secondary = new PillButton("取消", PillKind.Secondary, 94, 38)
            {
                Location = new Point(right - 94, footerY),
                DialogResult = DialogResult.Cancel,
            };
            Controls.Add(secondary);
            CancelButton = secondary;
        }

        Controls.Add(_primary);
        AcceptButton = _primary;
        CloseBtn.Location = new Point(ClientSize.Width - 48, 11);
    }


    public static DialogResult Show(IWin32Window? owner, string text, string caption,
        MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None)
    {
        using var dlg = new MessageDialog(caption, text, buttons, icon) { AnchorWindow = owner };
        var r = dlg.ShowDialog(owner);
        if (buttons == MessageBoxButtons.YesNo)
            return r == DialogResult.OK ? DialogResult.Yes : DialogResult.No;
        return DialogResult.OK;
    }
}

/// <summary>替换系统 MessageBox：全部走自绘的 MessageDialog。</summary>
internal static class MessageBox
{
    public static DialogResult Show(IWin32Window? owner, string text, string caption = "",
        MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None)
        => MessageDialog.Show(owner, text, caption, buttons, icon);

    public static DialogResult Show(string text, string caption = "",
        MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None)
        => MessageDialog.Show(null, text, caption, buttons, icon);
}
