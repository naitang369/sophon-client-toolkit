using System.Reflection;

namespace ClientDiffDemo;

internal sealed class MainForm : Form
{
    // 公开 Sophon getBuild 目前仍可拉的国服完整客户端（4.1 及更早已下架）。
    private static readonly string[] SophonVersions =
    [
        "7.3.0", "7.2.0", "7.1.0", "7.0.0",
        "6.7.0", "6.6.0", "6.5.0", "6.4.0", "6.3.0", "6.2.0", "6.1.0", "6.0.0",
        "5.8.0", "5.7.0", "5.6.0", "5.5.0", "5.4.0", "5.3.0", "5.2.0", "5.1.0", "5.0.0",
        "4.8.0", "4.7.0", "4.6.0", "4.5.0", "4.4.0", "4.3.0", "4.2.0",
    ];

    private static string VersionRangeNote =>
        "可下载版本（国服完整包，公开 CDN）：\n" +
        "7.x　" + string.Join("、", SophonVersions.Where(v => v.StartsWith("7."))) + "\n" +
        "6.x　" + string.Join("、", SophonVersions.Where(v => v.StartsWith("6."))) + "\n" +
        "5.x　" + string.Join("、", SophonVersions.Where(v => v.StartsWith("5."))) + "\n" +
        "4.x　" + string.Join("、", SophonVersions.Where(v => v.StartsWith("4."))) + "\n" +
        "共 " + SophonVersions.Length + " 个。4.1.0 及更早已下架（not found）。非官方，不担保长期可用。";

    private const string LegalNotice =
        "本程序为非官方社区工具，与 miHoYo / HoYoverse / 原神官方无关，未获其授权或认可。\n\n" +
        "使用即表示你自行遵守游戏用户协议与当地法律；因下载、修改客户端或违反服务条款导致的账号、设备或法律风险由你自行承担。\n\n" +
        "请勿将本工具用于商业倒卖客户端、绕过鉴权或任何侵权行为。";

    private const int SidebarWidth = 210;
    private const int LogDrawerHeight = 200;

    private readonly Image? _bgImage = LoadBackground();
    private bool _logExpanded;

    // —— 左侧栏 ——
    private readonly Panel _sidebar = new() { Dock = DockStyle.Left, Width = SidebarWidth, BackColor = Theme.Sidebar };
    private readonly SidebarNavItem _navDiff = new("更新版本", "升/降版本，按官方清单同步");
    private readonly SidebarNavItem _navDownload = new("下载客户端", "整包下到新目录");
    private readonly SidebarNavItem _navSwitch = new("转服", "国服 ↔ 国际服，版本不变");
    private readonly ToolTip _tips = new() { AutoPopDelay = 12000, InitialDelay = 400, ReshowDelay = 200, ShowAlways = true };
    private readonly CaptionButton _minBtn = new(false);
    private readonly CaptionButton _closeBtn = new(true);
    private DragCaptionFilter? _dragFilter;

    // —— 主区域 ——
    private readonly ArtPanel _mainHost = new() { Dock = DockStyle.Fill };
    private readonly Panel _pages = new() { Dock = DockStyle.Fill, BackColor = Color.Transparent };
    private readonly Panel _logDrawer = new() { Dock = DockStyle.Bottom, Height = 0, BackColor = Theme.LogBg, Visible = false };
    private readonly Panel _bottomBar = new() { Dock = DockStyle.Bottom, Height = 72, BackColor = Theme.BarBg };
    private readonly LineProgressBar _bar = new() { Dock = DockStyle.Top, Height = 3 };
    private Panel[] _pageViews = [];

    // —— 降级页 ——
    private readonly TextBox _gameBox = new() { BorderStyle = BorderStyle.None, Font = Theme.Ui(10f) };
    private readonly InputHost _gameHost;
    private readonly PillButton _gameBrowseBtn = new("选择客户端…", PillKind.Secondary, 126, 38);
    private readonly Label _detectedLabel = new()
    {
        AutoSize = true,
        BackColor = Theme.Panel,
        ForeColor = Theme.Muted,
        Font = Theme.Ui(8.5f),
        Text = "未选择客户端",
    };
    // 当前版本跟启动器一样：自动识别，只读；用户只选「目标版本」。
    private string _fromVersion = "";
    private readonly Label _fromVersionCaption = new()
    {
        AutoSize = false,
        Size = new Size(120, 20),
        TextAlign = ContentAlignment.MiddleLeft,
        Font = Theme.Ui(8.5f),
        ForeColor = Theme.Muted,
        BackColor = Theme.Panel,
        Text = "当前版本",
    };
    private readonly Label _fromVersionLabel = new()
    {
        AutoSize = false,
        Size = new Size(140, 36),
        TextAlign = ContentAlignment.MiddleLeft,
        Font = Theme.Ui(20f, FontStyle.Bold),
        ForeColor = Theme.Text,
        BackColor = Theme.Panel,
        Text = "—",
    };
    private readonly Label _versionArrowLabel = new()
    {
        AutoSize = false,
        Size = new Size(36, 56),
        TextAlign = ContentAlignment.MiddleCenter,
        Font = Theme.Ui(16f),
        ForeColor = Theme.Muted,
        BackColor = Theme.Panel,
        Text = "→",
    };
    private readonly Label _toVersionCaption = new()
    {
        AutoSize = false,
        Size = new Size(120, 20),
        TextAlign = ContentAlignment.MiddleLeft,
        Font = Theme.Ui(8.5f),
        ForeColor = Theme.Muted,
        BackColor = Theme.Panel,
        Text = "目标版本",
    };
    private readonly ComboBox _toBox = new()
    {
        DropDownStyle = ComboBoxStyle.DropDown,
        FlatStyle = FlatStyle.Flat,
        BackColor = Theme.Input,
        ForeColor = Theme.Text,
        Font = Theme.Ui(9.5f),
    };
    private readonly InputHost _toHost;
    private readonly TextBox _categoryBox = new()
    {
        Text = "game",
        BorderStyle = BorderStyle.None,
        Font = Theme.Ui(9.5f),
    };
    private readonly InputHost _categoryHost;
    private readonly PillButton _compareBtn = new("只比对", PillKind.Secondary, 92, 40);
    private readonly PillButton _repairBtn = new("校验修复（白屏用）", PillKind.Secondary, 168, 40);
    private readonly PillButton _applyBtn = new("更新到目标版本", PillKind.Primary, 220, 46) { ShowPlayIcon = true };

    // —— 下载页 ——
    private readonly ComboBox _dlVerBox = new()
    {
        DropDownStyle = ComboBoxStyle.DropDown,
        FlatStyle = FlatStyle.Flat,
        BackColor = Theme.Input,
        ForeColor = Theme.Text,
        Font = Theme.Ui(9.5f),
    };
    private readonly InputHost _dlVerHost;
    private readonly TextBox _downloadBox = new() { BorderStyle = BorderStyle.None, Font = Theme.Ui(10f) };
    private readonly InputHost _downloadHost;
    private readonly PillButton _downloadBrowseBtn = new("选择下载目录…", PillKind.Secondary, 142, 38);
    private readonly Label _downloadHintLabel = new()
    {
        AutoSize = true,
        BackColor = Theme.Panel,
        ForeColor = Theme.Muted,
        Font = Theme.Ui(8.5f),
        Text = "下载装到独立目录，与「更新版本」页的客户端无关",
    };
    private readonly CheckBox _voiceCn = new() { Text = "中文语音", Checked = true, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.TextDim, Font = Theme.Ui(9.5f) };
    private readonly CheckBox _voiceEn = new() { Text = "英语", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.TextDim, Font = Theme.Ui(9.5f) };
    private readonly CheckBox _voiceJp = new() { Text = "日语", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.TextDim, Font = Theme.Ui(9.5f) };
    private readonly CheckBox _voiceKr = new() { Text = "韩语", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Panel, ForeColor = Theme.TextDim, Font = Theme.Ui(9.5f) };
    private readonly PillButton _downloadBtn = new("开始下载", PillKind.Primary, 180, 46) { ShowPlayIcon = true };
    private bool _downloadDirUserEdited;
    private string _lastSuggestedDownloadDir = "";

    // —— 转服页 ——
    private readonly TextBox _switchGameBox = new() { BorderStyle = BorderStyle.None, Font = Theme.Ui(10f) };
    private readonly InputHost _switchHost;
    private readonly PillButton _switchBrowseBtn = new("选择客户端…", PillKind.Secondary, 126, 38);
    private readonly Label _switchDetectLabel = new()
    {
        AutoSize = true,
        BackColor = Theme.Panel,
        ForeColor = Theme.Muted,
        Text = "未选择客户端",
        Font = Theme.Ui(12.5f, FontStyle.Bold),
    };
    private readonly Label _switchActionHint = new()
    {
        AutoSize = true,
        BackColor = Theme.Panel,
        ForeColor = Theme.TextDim,
        Text = "",
        Font = Theme.Ui(9f),
    };
    private readonly PillButton _toOsBtn = new("转国际服", PillKind.Primary, 168, 46) { ShowPlayIcon = true };
    private readonly PillButton _toCnBtn = new("转回国服", PillKind.Secondary, 152, 40);
    private SurfacePanel? _switchCard;
    private Label? _switchCdnHint;
    private SurfacePanel? _downloadCard;
    private Label? _downloadVersionHint;
    private Label? _voiceFieldLabel;
    private SurfacePanel? _diffCard;
    private Label? _diffHintOps;
    private Label? _diffHintVersions;
    private DiffEngine.GameRegion? _switchCurrentRegion;

    // —— 底部状态栏 / 日志抽屉 ——
    private readonly Label _phaseLabel = new()
    {
        AutoSize = false,
        AutoEllipsis = true,
        TextAlign = ContentAlignment.MiddleLeft,
        Font = Theme.Ui(9.5f, FontStyle.Bold),
        ForeColor = Theme.Text,
        BackColor = Theme.BarBg,
        Text = "状态：空闲",
    };
    private readonly Label _percentLabel = new()
    {
        AutoSize = false,
        Size = new Size(84, 32),
        TextAlign = ContentAlignment.MiddleRight,
        Text = "0%",
        Font = Theme.Ui(16f, FontStyle.Bold),
        ForeColor = Theme.Accent,
        BackColor = Theme.BarBg,
    };
    private readonly Label _statsLabel = new()
    {
        AutoSize = false,
        AutoEllipsis = true,
        TextAlign = ContentAlignment.MiddleLeft,
        Text = "已下载 — / —    速度 —    预计剩余 —    预计完成 —    文件 —/—",
        Font = Theme.Ui(8.5f),
        ForeColor = Theme.Muted,
        BackColor = Theme.BarBg,
    };
    private readonly PillButton _cancelBtn = new("取消", PillKind.Secondary, 88, 36);
    private readonly PillButton _logToggleBtn = new("日志 ▴", PillKind.Ghost, 78, 36);
    private readonly TextBox _logBox = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 9f),
        WordWrap = true,
        BorderStyle = BorderStyle.None,
        BackColor = Theme.LogBg,
        ForeColor = Theme.LogFg,
    };

    private CancellationTokenSource? _cts;

    public MainForm()
    {
        Text = "客户端工具（非官方）";
        ClientSize = new Size(1140, 730);
        MinimumSize = new Size(1000, 670);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Ui(9.5f);
        // 点阵布局按 96DPI 设计。AutoScaleMode.Dpi 会把「已经按 DPI 渲染的字体」再乘一次，
        // 导致 150%/200% 下卡片盖住标题、控件互相叠加。改为手动只缩放坐标/尺寸。
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;

        FillVersionCombo(_toBox, "7.2.0");
        FillVersionCombo(_dlVerBox, SophonVersions[0]);
        Theme.StyleDarkCombo(_toBox);
        Theme.StyleDarkCombo(_dlVerBox);

        // 下拉框放进外壳后由外壳画边，去掉原生边框留白
        foreach (var cb in new[] { _toBox, _dlVerBox })
        {
            cb.IntegralHeight = false;
            cb.TabStop = true;
        }

        // 只猜常见官方安装路径，不写死个人盘符。
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        foreach (var guess in new[]
                 {
                     Path.Combine(pf, "Genshin Impact", "Genshin Impact Game"),
                     Path.Combine(pf86, "Genshin Impact", "Genshin Impact Game"),
                     Path.Combine(pf, "原神", "Genshin Impact Game"),
                     Path.Combine(pf86, "原神", "Genshin Impact Game"),
                 })
        {
            var root = DiffEngine.FindGameRoot(guess);
            if (root == null) continue;
            _gameBox.Text = root;
            _switchGameBox.Text = root;
            break;
        }

        // 输入框外壳（必须在字段初始化之后创建）
        _gameHost = new InputHost(_gameBox, 442, 38);
        _toHost = new InputHost(_toBox, 108, 34, 10, 2);
        _categoryHost = new InputHost(_categoryBox, 150, 34);
        _dlVerHost = new InputHost(_dlVerBox, 108, 34, 10, 2);
        _downloadHost = new InputHost(_downloadBox, 442, 38);
        _switchHost = new InputHost(_switchGameBox, 442, 38);

        _mainHost.Art = _bgImage;

        BuildSidebar();
        BuildBottomBar();
        BuildLogDrawer();

        // 侧栏顺序：下载 → 转服 → 更新版本
        _pageViews = [BuildDownloadPage(), BuildSwitchPage(), BuildDowngradePage()];
        foreach (var page in _pageViews)
        {
            page.Visible = false;
            _pages.Controls.Add(page);
        }

        _mainHost.Controls.Add(_pages);
        _mainHost.Controls.Add(_logDrawer);
        _mainHost.Controls.Add(_bottomBar);

        Controls.Add(_mainHost);
        Controls.Add(_sidebar);

        // 无边框窗口右上角：最小化在左、关闭在右
        LayoutChromeButtons();
        Controls.Add(_minBtn);
        Controls.Add(_closeBtn);
        _minBtn.Click += (_, _) => WindowState = FormWindowState.Minimized;
        _closeBtn.Click += (_, _) => Close();
        Resize += (_, _) => LayoutChromeButtons();
        _minBtn.BringToFront();
        _closeBtn.BringToFront();

        WireEvents();
        ShowPage(PageDownload);
        RefreshDetected();
        RefreshSwitchDetect();
        SuggestDownloadDir(force: true);
    }

    private const int PageDownload = 0;
    private const int PageSwitch = 1;
    private const int PageDiff = 2;

    /// <summary>已应用到控件树的缩放（相对 96DPI）。</summary>
    private float _layoutScale = 1f;

    private int Sx(int px96) => LogicalToDeviceUnits(px96);

    /// <summary>
    /// 按当前监视器 DPI 等比缩放整棵控件树（只动 Location/Size，不动 Font）。
    /// 字体用点大小，系统会按 DPI 正确栅格化，避免 Dpi AutoScale 的双重放大。
    /// </summary>
    private void SyncDpiScale()
    {
        float target = DeviceDpi / 96f;
        if (target < 0.5f) target = 1f;
        float delta = target / _layoutScale;
        if (Math.Abs(delta - 1f) >= 0.01f)
        {
            SuspendLayout();
            Scale(new SizeF(delta, delta));
            _layoutScale = target;
            ResumeLayout(true);
        }

        ApplyDpiLayout();
        RelayoutPageCards();
        LayoutAllCards();
    }

    private void LayoutAllCards()
    {
        LayoutDownloadCard();
        LayoutSwitchCard();
        LayoutDiffCard();
    }

    /// <summary>
    /// 停靠宽高与运行时重排的坐标，用当前 DeviceDpi 的绝对像素对齐。
    /// </summary>
    private void ApplyDpiLayout()
    {
        _sidebar.Width = Sx(SidebarWidth);
        _bottomBar.Height = Sx(72);
        _bar.Height = Math.Max(1, Sx(3));
        if (_logExpanded)
            _logDrawer.Height = Sx(LogDrawerHeight);

        // 高 DPI 下副标题容易被裁，导航项略加高
        int navH = Sx(72);
        int navStep = Sx(76);
        int y = Sx(120);
        foreach (var item in new[] { _navDownload, _navSwitch, _navDiff })
        {
            item.Location = new Point(0, y);
            item.Size = new Size(_sidebar.Width, navH);
            y += navStep;
        }

        foreach (var cb in new[] { _toBox, _dlVerBox })
            cb.ItemHeight = Math.Max(18, Sx(22));

        LayoutChromeButtons();
        LayoutBottomBar();
        LayoutSidebarFooter();
    }

    /// <summary>确保每页白卡片在标题/副标题下方，避免高 DPI 下盖住页头。</summary>
    private void RelayoutPageCards()
    {
        int gapTitle = Sx(8);
        int gapCard = Sx(16);
        foreach (var page in _pageViews)
        {
            Label? title = null;
            Label? desc = null;
            SurfacePanel? card = null;
            foreach (Control c in page.Controls)
            {
                switch (c)
                {
                    case SurfacePanel sp:
                        card = sp;
                        break;
                    case Label lb when title is null:
                        title = lb;
                        break;
                    case Label lb when desc is null:
                        desc = lb;
                        break;
                }
            }

            if (title is null || desc is null || card is null) continue;

            if (desc.Top < title.Bottom + gapTitle)
                desc.Top = title.Bottom + gapTitle;

            int needTop = desc.Bottom + gapCard;
            if (card.Top < needTop)
                card.Top = needTop;
        }
    }

    private void LayoutChromeButtons()
    {
        int btnW = Sx(42);
        int btnH = Sx(28);
        int gap = Sx(4);
        int rightPad = Sx(10);
        int topPad = Sx(8);
        _closeBtn.Size = new Size(btnW, btnH);
        _minBtn.Size = new Size(btnW, btnH);
        _closeBtn.Location = new Point(ClientSize.Width - rightPad - btnW, topPad);
        _minBtn.Location = new Point(ClientSize.Width - rightPad - btnW - gap - btnW, topPad);
        _minBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _closeBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
    }

    private void LayoutSidebarFooter()
    {
        if (_sidebar.Controls.Count < 2) return;
        var tosLabel = _sidebar.Controls[^1];
        var verLabel = _sidebar.Controls[^2];
        if (verLabel is not Label || tosLabel is not Label) return;
        int x = Sx(26);
        verLabel.Location = new Point(x, _sidebar.ClientSize.Height - Sx(48));
        tosLabel.Location = new Point(x, _sidebar.ClientSize.Height - Sx(28));
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SyncDpiScale();
        _dragFilter = new DragCaptionFilter(this);
        Application.AddMessageFilter(_dragFilter);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        SyncDpiScale();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (_dragFilter != null)
        {
            Application.RemoveMessageFilter(_dragFilter);
            _dragFilter = null;
        }
        base.OnHandleDestroyed(e);
    }

    private static Image? LoadBackground()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var s = asm.GetManifestResourceStream("ClientDiffDemo.bg.jpg");
            if (s == null) return null;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            ms.Position = 0;
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }

    // ───────────────────────── 窗口外壳（无边框拖动/缩放） ─────────────────────────

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x0084;
        if (m.Msg == WM_NCHITTEST)
        {
            base.WndProc(ref m);
            if ((int)m.Result == 1) // HTCLIENT
            {
                int x = unchecked((short)(long)m.LParam);
                int y = unchecked((short)((long)m.LParam >> 16));
                var pt = PointToClient(new Point(x, y));
                int edge = Sx(6);
                if (WindowState == FormWindowState.Normal)
                {
                    bool left = pt.X <= edge, right = pt.X >= ClientSize.Width - edge;
                    bool top = pt.Y <= edge, bottom = pt.Y >= ClientSize.Height - edge;
                    if (left && top) { m.Result = (IntPtr)13; return; }
                    if (right && top) { m.Result = (IntPtr)14; return; }
                    if (left && bottom) { m.Result = (IntPtr)16; return; }
                    if (right && bottom) { m.Result = (IntPtr)17; return; }
                    if (left) { m.Result = (IntPtr)10; return; }
                    if (right) { m.Result = (IntPtr)11; return; }
                    if (top) { m.Result = (IntPtr)12; return; }
                    if (bottom) { m.Result = (IntPtr)15; return; }
                }
                // 顶部横幅可拖动（子控件未命中时的兜底；主路径见 DragCaptionFilter）
                if (pt.Y < Sx(148) && pt.X < ClientSize.Width - Sx(100))
                {
                    m.Result = (IntPtr)2; // HTCAPTION
                    return;
                }
            }
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        SyncDpiScale();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        BeginInvoke(() =>
        {
            _navDownload.Focus();
            MaybeShowLegalNotice();
        });
    }

    private void MaybeShowLegalNotice()
    {
        string flag = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SophonClientToolkit",
            "legal-notice-v1.accepted");
        if (File.Exists(flag)) return;

        var result = MessageBox.Show(
            this,
            LegalNotice + "\n\n点击「确定」表示已知晓。",
            "非官方工具声明",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information);
        if (result != DialogResult.OK)
        {
            Close();
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(flag)!);
            File.WriteAllText(flag, DateTime.UtcNow.ToString("o"));
        }
        catch
        {
            // 写不了标记就下次再提示，不拦使用
        }
    }

    // ───────────────────────── 构建左侧栏 / 底部栏 / 日志 ─────────────────────────

    private void BuildSidebar()
    {
        var mark = new BrandMark { Location = new Point(22, 24), Size = new Size(30, 30), BackColor = Theme.Sidebar };
        _sidebar.Controls.Add(mark);

        _sidebar.Controls.Add(new Label
        {
            Text = "客户端工具",
            AutoSize = true,
            Location = new Point(60, 22),
            Font = Theme.Ui(11.5f, FontStyle.Bold),
            ForeColor = Theme.Text,
            BackColor = Theme.Sidebar,
        });
        _sidebar.Controls.Add(new Label
        {
            Text = "非官方 · UNOFFICIAL",
            AutoSize = true,
            Location = new Point(62, 46),
            Font = Theme.Ui(7f),
            ForeColor = Theme.Muted,
            BackColor = Theme.Sidebar,
        });

        int y = 120;
        foreach (var item in new[] { _navDownload, _navSwitch, _navDiff })
        {
            item.Location = new Point(0, y);
            item.Size = new Size(SidebarWidth, 64);
            _sidebar.Controls.Add(item);
            y += 68;
        }

        _sidebar.Controls.Add(new Label
        {
            Text = "v1.0.1 · 非官方",
            AutoSize = true,
            Location = new Point(26, 730 - 54),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            Font = Theme.Ui(8f),
            ForeColor = Theme.Muted,
            BackColor = Theme.Sidebar,
        });
        _sidebar.Controls.Add(new Label
        {
            Text = "请遵守游戏用户协议",
            AutoSize = true,
            Location = new Point(26, 730 - 34),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            Font = Theme.Ui(7.5f),
            ForeColor = Theme.Muted,
            BackColor = Theme.Sidebar,
        });

        _sidebar.Resize += (_, _) => LayoutSidebarFooter();
        LayoutSidebarFooter();

        _sidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Line);
            e.Graphics.DrawLine(pen, _sidebar.Width - 1, 0, _sidebar.Width - 1, _sidebar.Height);
        };
    }

    private void BuildBottomBar()
    {
        _bottomBar.Controls.Add(_bar);

        _phaseLabel.Location = new Point(36, 12);
        _phaseLabel.Size = new Size(480, 22);
        _statsLabel.Location = new Point(36, 38);
        _statsLabel.Size = new Size(480, 20);
        _percentLabel.Location = new Point(560, 13);
        _cancelBtn.Location = new Point(720, 19);
        _logToggleBtn.Location = new Point(620, 19);

        _bottomBar.Controls.Add(_phaseLabel);
        _bottomBar.Controls.Add(_statsLabel);
        _bottomBar.Controls.Add(_percentLabel);
        _bottomBar.Controls.Add(_logToggleBtn);
        _bottomBar.Controls.Add(_cancelBtn);

        _bottomBar.Resize += (_, _) => LayoutBottomBar();
        _bottomBar.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Line);
            e.Graphics.DrawLine(pen, 0, 0, _bottomBar.Width, 0);
        };
        LayoutBottomBar();
    }

    private void LayoutBottomBar()
    {
        int w = _bottomBar.ClientSize.Width;
        if (w <= 0) return;
        int right = w - Sx(26);
        int btnY = Sx(19);
        int pctY = Sx(13);
        _cancelBtn.Location = new Point(right - _cancelBtn.Width, btnY);
        right -= _cancelBtn.Width + Sx(10);
        _logToggleBtn.Location = new Point(right - _logToggleBtn.Width, btnY);
        right -= _logToggleBtn.Width + Sx(10);
        _percentLabel.Location = new Point(right - _percentLabel.Width, pctY);
        int labelW = Math.Max(Sx(120), _percentLabel.Left - Sx(36) - Sx(18));
        _phaseLabel.Width = labelW;
        _statsLabel.Width = labelW;
        _phaseLabel.Location = new Point(Sx(36), Sx(12));
        _statsLabel.Location = new Point(Sx(36), Sx(38));
    }

    private void BuildLogDrawer()
    {
        var inner = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 8, 10, 10), BackColor = Theme.LogBg };
        inner.Controls.Add(_logBox);
        _logDrawer.Controls.Add(inner);
        _logDrawer.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Line);
            e.Graphics.DrawLine(pen, 0, _logDrawer.Height - 1, _logDrawer.Width, _logDrawer.Height - 1);
        };
    }

    private void SetLogExpanded(bool expanded)
    {
        if (_logExpanded == expanded && _logDrawer.Visible == expanded) return;
        _logExpanded = expanded;
        _logDrawer.Visible = expanded;
        _logDrawer.Height = expanded ? LogicalToDeviceUnits(LogDrawerHeight) : 0;
        _logToggleBtn.Text = expanded ? "日志 ▾" : "日志 ▴";
    }

    // ───────────────────────── 构建三个页面 ─────────────────────────

    /// <summary>页头：大标题 + 一行说明（96DPI 设计坐标；由 SyncDpiScale 统一放大）。</summary>
    private static Panel NewPage(string title, string desc, out int contentTop)
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        page.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = Theme.Text,
            Font = Theme.Ui(22f, FontStyle.Bold),
            Location = new Point(40, 24),
        });
        page.Controls.Add(new Label
        {
            Text = desc,
            AutoSize = false,
            Size = new Size(700, 28),
            BackColor = Color.Transparent,
            ForeColor = Theme.TextDim,
            Font = Theme.Ui(10f),
            Location = new Point(42, 68),
            TextAlign = ContentAlignment.MiddleLeft,
        });
        contentTop = 108;
        return page;
    }

    private static Label FieldLabel(string text, int x, int y, int width = 88, int height = 38) => new()
    {
        Text = text,
        AutoSize = false,
        Width = width,
        Height = height,
        Location = new Point(x, y),
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = Theme.TextDim,
        BackColor = Theme.Panel,
        Font = Theme.Ui(9.5f),
    };

    private static Label HintLabel(string text, int x, int y, int maxWidth = 660) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(maxWidth, 0),
        Location = new Point(x, y),
        Font = Theme.Ui(8.5f),
        ForeColor = Theme.Muted,
        BackColor = Theme.Panel,
    };

    private Panel BuildDowngradePage()
    {
        var page = NewPage("更新版本",
            "把现有客户端对齐到你选的目标版本。升级只补文件；降版本才会挪走多余文件。",
            out int top);

        var panel = new SurfacePanel { Location = new Point(40, top), Size = new Size(720, 340) };
        _diffCard = panel;

        panel.Controls.Add(FieldLabel("客户端目录", 26, 22));
        _gameHost.Location = new Point(118, 22);
        panel.Controls.Add(_gameHost);
        _gameBrowseBtn.Location = new Point(570, 22);
        panel.Controls.Add(_gameBrowseBtn);

        _detectedLabel.AutoSize = true;
        panel.Controls.Add(_detectedLabel);

        panel.Controls.Add(_fromVersionCaption);
        panel.Controls.Add(_fromVersionLabel);
        panel.Controls.Add(_versionArrowLabel);
        panel.Controls.Add(_toVersionCaption);
        panel.Controls.Add(_toHost);
        _toHost.Width = 132;

        panel.Controls.Add(FieldLabel("资源分类", 400, 114, 72, 34));
        _categoryHost.Location = new Point(478, 118);
        _categoryHost.Width = 120;
        panel.Controls.Add(_categoryHost);

        _diffHintOps = HintLabel(
            "· 只比对：只看差多少，不改文件\n" +
            "· 校验修复：按目标版清单重下坏文件（白屏急救，不挪多余）\n" +
            "· 更新到目标版本：真正改客户端；下完验 MD5，备份里能还原的优先还原",
            26, 172, 500);
        panel.Controls.Add(_diffHintOps);

        _diffHintVersions = HintLabel(
            "目标版本可选下表全部版本（与「下载客户端」相同）。4.1 及更早 CDN 已下架。",
            26, 236, 660);
        panel.Controls.Add(_diffHintVersions);

        _compareBtn.Width = 84;
        panel.Controls.Add(_compareBtn);
        panel.Controls.Add(_repairBtn);
        panel.Controls.Add(_applyBtn);

        _tips.SetToolTip(_compareBtn, "只拉取官方清单并对照本地，生成差多少的报告，不会移动或下载文件。");
        _tips.SetToolTip(_repairBtn, "白屏/进不去时用：按目标版本 MD5 校验并重下损坏文件，不会因为「多余」去挪文件。");
        _tips.SetToolTip(_applyBtn, "升级：只下载缺少或 MD5 不对的文件。\n降版本：先把多余挪进备份区，再下载缺少的。\n每个文件下完立刻验 MD5。");
        _tips.SetToolTip(_gameBrowseBtn, "选择已安装的游戏客户端根目录（含 YuanShen.exe 或 GenshinImpact.exe）。");
        _tips.SetToolTip(_toBox,
            "可下载/可同步版本：\n" + string.Join("、", SophonVersions));

        page.Controls.Add(panel);
        panel.Resize += (_, _) => LayoutDiffCard();
        LayoutDiffCard();
        return page;
    }

    private Panel BuildDownloadPage()
    {
        var page = NewPage("下载客户端",
            "从官方 CDN 整包下载到新文件夹，不会改你「更新版本」页里的现有客户端。",
            out int top);

        var panel = new SurfacePanel { Location = new Point(40, top), Size = new Size(720, 360) };
        _downloadCard = panel;

        panel.Controls.Add(FieldLabel("要下载的版本", 26, 22, 88, 34));
        _dlVerHost.Location = new Point(118, 22);
        panel.Controls.Add(_dlVerHost);

        panel.Controls.Add(FieldLabel("下载目录", 26, 68));
        _downloadHost.Location = new Point(118, 68);
        panel.Controls.Add(_downloadHost);
        _downloadBrowseBtn.Location = new Point(570, 68);
        panel.Controls.Add(_downloadBrowseBtn);

        _downloadHintLabel.AutoSize = true;
        panel.Controls.Add(_downloadHintLabel);

        _voiceFieldLabel = FieldLabel("语音包", 26, 140, 88, 24);
        panel.Controls.Add(_voiceFieldLabel);
        panel.Controls.Add(_voiceCn);
        panel.Controls.Add(_voiceEn);
        panel.Controls.Add(_voiceJp);
        panel.Controls.Add(_voiceKr);

        _downloadVersionHint = HintLabel(VersionRangeNote, 26, 172, 660);
        panel.Controls.Add(_downloadVersionHint);

        panel.Controls.Add(_downloadBtn);

        _tips.SetToolTip(_downloadBtn, "开始整包下载。目录必须是空的新位置；下完会验 MD5，支持断点续传。");
        _tips.SetToolTip(_dlVerBox,
            "可下载版本（共 " + SophonVersions.Length + " 个）：\n" + string.Join("、", SophonVersions));
        _tips.SetToolTip(_downloadBrowseBtn, "选择下载根路径；工具会自动在旁边生成不冲突的文件夹名。");

        page.Controls.Add(panel);
        panel.Resize += (_, _) => LayoutDownloadCard();
        LayoutDownloadCard();
        return page;
    }

    private Panel BuildSwitchPage()
    {
        var page = NewPage("转服",
            "国服 ↔ 国际服互转，游戏版本号不变。请先完全关闭游戏再操作。",
            out int top);

        var panel = new SurfacePanel { Location = new Point(40, top), Size = new Size(720, 280) };
        _switchCard = panel;

        panel.Controls.Add(FieldLabel("客户端目录", 26, 22));
        _switchHost.Location = new Point(118, 22);
        panel.Controls.Add(_switchHost);
        _switchBrowseBtn.Location = new Point(570, 22);
        panel.Controls.Add(_switchBrowseBtn);

        _switchDetectLabel.AutoSize = true;
        panel.Controls.Add(_switchDetectLabel);
        _switchActionHint.AutoSize = true;
        panel.Controls.Add(_switchActionHint);

        _switchCdnHint = HintLabel(
            "会从官方 CDN 拉取一小批区服专用文件（exe、Data 元数据、APMConfig 等），" +
            "并重命名 YuanShen_Data ↔ GenshinImpact_Data。\n" +
            "每个方向第一次大约几百 MB；之后缓存可复用，同版本再转会快很多。",
            26, 140, 660);
        panel.Controls.Add(_switchCdnHint);

        panel.Controls.Add(_toCnBtn);
        panel.Controls.Add(_toOsBtn);

        _tips.SetToolTip(_toCnBtn, "转到国服（CN）：写入国服包并改名为 YuanShen。");
        _tips.SetToolTip(_toOsBtn, "转到国际服（Global / OS）：写入国际服包并改名为 GenshinImpact。");
        _tips.SetToolTip(_switchBrowseBtn, "选择要转服的客户端根目录。");

        page.Controls.Add(panel);
        panel.Resize += (_, _) => LayoutSwitchCard();
        LayoutSwitchCard();
        return page;
    }

    /// <summary>
    /// 转服卡片按真实文字高度纵向堆叠，避免高 DPI 下状态行互相遮挡、说明被裁切。
    /// </summary>
    private void LayoutSwitchCard()
    {
        if (_switchCard is null) return;

        int padX = Sx(26);
        int padRight = Sx(24);
        int contentLeft = Sx(118);
        int gap = Sx(10);
        int textW = Math.Max(Sx(160), _switchCard.ClientSize.Width - contentLeft - padRight);
        int fullTextW = Math.Max(Sx(200), _switchCard.ClientSize.Width - padX - padRight);

        int row1Bottom = Math.Max(_switchHost.Bottom, _switchBrowseBtn.Bottom);

        _switchDetectLabel.MaximumSize = new Size(textW, 0);
        _switchDetectLabel.Location = new Point(contentLeft, row1Bottom + gap);
        _switchDetectLabel.Size = _switchDetectLabel.PreferredSize;

        _switchActionHint.MaximumSize = new Size(textW, 0);
        _switchActionHint.Location = new Point(contentLeft, _switchDetectLabel.Bottom + Sx(6));
        var hintSize = _switchActionHint.PreferredSize;
        if (hintSize.Height < Sx(16) && string.IsNullOrWhiteSpace(_switchActionHint.Text))
            hintSize = new Size(textW, 0);
        _switchActionHint.Size = hintSize;

        int y = Math.Max(_switchDetectLabel.Bottom, _switchActionHint.Bottom) + Sx(14);
        if (_switchCdnHint is not null)
        {
            _switchCdnHint.MaximumSize = new Size(fullTextW, 0);
            _switchCdnHint.Location = new Point(padX, y);
            _switchCdnHint.Size = _switchCdnHint.PreferredSize;
            y = _switchCdnHint.Bottom + Sx(18);
        }

        _toCnBtn.Location = new Point(
            _switchCard.ClientSize.Width - padRight - _toOsBtn.Width - Sx(12) - _toCnBtn.Width, y);
        _toOsBtn.Location = new Point(
            _switchCard.ClientSize.Width - padRight - _toOsBtn.Width, y);

        int needH = Math.Max(_toOsBtn.Bottom, _toCnBtn.Bottom) + Sx(24);
        if (_switchCard.Height != needH)
            _switchCard.Height = needH;
    }

    private void LayoutDownloadCard()
    {
        if (_downloadCard is null) return;

        int padX = Sx(26);
        int padRight = Sx(24);
        int contentLeft = Sx(118);
        int gap = Sx(10);
        int fullTextW = Math.Max(Sx(200), _downloadCard.ClientSize.Width - padX - padRight);

        int y = Math.Max(_downloadHost.Bottom, _downloadBrowseBtn.Bottom) + Sx(8);
        _downloadHintLabel.MaximumSize = new Size(fullTextW - (contentLeft - padX), 0);
        _downloadHintLabel.Location = new Point(contentLeft, y);
        _downloadHintLabel.Size = _downloadHintLabel.PreferredSize;

        y = _downloadHintLabel.Bottom + gap;
        if (_voiceFieldLabel is not null)
        {
            _voiceFieldLabel.Location = new Point(padX, y);
            _voiceFieldLabel.Size = new Size(Sx(88), Sx(24));
        }

        int voiceX = contentLeft;
        int voiceGap = Sx(12);
        foreach (var cb in new[] { _voiceCn, _voiceEn, _voiceJp, _voiceKr })
        {
            cb.Location = new Point(voiceX, y);
            cb.Size = cb.PreferredSize;
            voiceX += cb.Width + voiceGap;
        }

        int voiceBottom = y;
        foreach (var cb in new[] { _voiceCn, _voiceEn, _voiceJp, _voiceKr })
            voiceBottom = Math.Max(voiceBottom, cb.Bottom);

        y = voiceBottom + Sx(14);
        if (_downloadVersionHint is not null)
        {
            _downloadVersionHint.MaximumSize = new Size(fullTextW, 0);
            _downloadVersionHint.Location = new Point(padX, y);
            _downloadVersionHint.Size = _downloadVersionHint.PreferredSize;
            y = _downloadVersionHint.Bottom + Sx(18);
        }

        _downloadBtn.Location = new Point(
            _downloadCard.ClientSize.Width - padRight - _downloadBtn.Width, y);

        int needH = _downloadBtn.Bottom + Sx(24);
        if (_downloadCard.Height != needH)
            _downloadCard.Height = needH;
    }

    private void LayoutDiffCard()
    {
        if (_diffCard is null) return;

        int padX = Sx(26);
        int padRight = Sx(24);
        int contentLeft = Sx(118);
        int gap = Sx(10);
        int fullTextW = Math.Max(Sx(200), _diffCard.ClientSize.Width - padX - padRight);
        int textW = Math.Max(Sx(160), _diffCard.ClientSize.Width - contentLeft - padRight);

        int y = Math.Max(_gameHost.Bottom, _gameBrowseBtn.Bottom) + Sx(8);
        _detectedLabel.MaximumSize = new Size(textW, 0);
        _detectedLabel.Location = new Point(contentLeft, y);
        _detectedLabel.Size = _detectedLabel.PreferredSize;

        y = _detectedLabel.Bottom + Sx(14);
        _fromVersionCaption.Location = new Point(padX, y);
        _fromVersionCaption.Size = new Size(Sx(120), Sx(20));
        _toVersionCaption.Location = new Point(Sx(230), y);
        _toVersionCaption.Size = new Size(Sx(120), Sx(20));

        y += Sx(20);
        _fromVersionLabel.Location = new Point(padX, y);
        _fromVersionLabel.Size = new Size(Sx(140), Sx(36));
        _versionArrowLabel.Location = new Point(Sx(176), y - Sx(4));
        _versionArrowLabel.Size = new Size(Sx(36), Sx(56));
        _toHost.Location = new Point(Sx(230), y + Sx(4));
        _toHost.Width = Sx(132);
        _categoryHost.Location = new Point(Sx(478), y + Sx(2));
        _categoryHost.Width = Sx(120);

        // 「资源分类」标签跟分类框对齐
        foreach (Control c in _diffCard.Controls)
        {
            if (c is Label lb && lb.Text == "资源分类")
            {
                lb.Location = new Point(Sx(400), y);
                lb.Size = new Size(Sx(72), Sx(34));
                break;
            }
        }

        y = Math.Max(Math.Max(_fromVersionLabel.Bottom, _toHost.Bottom), _categoryHost.Bottom) + Sx(16);
        if (_diffHintOps is not null)
        {
            _diffHintOps.MaximumSize = new Size(Math.Min(fullTextW, Sx(500)), 0);
            _diffHintOps.Location = new Point(padX, y);
            _diffHintOps.Size = _diffHintOps.PreferredSize;
            y = _diffHintOps.Bottom + Sx(10);
        }
        if (_diffHintVersions is not null)
        {
            _diffHintVersions.MaximumSize = new Size(fullTextW, 0);
            _diffHintVersions.Location = new Point(padX, y);
            _diffHintVersions.Size = _diffHintVersions.PreferredSize;
            y = _diffHintVersions.Bottom + Sx(16);
        }

        _compareBtn.Location = new Point(Sx(24), y);
        _repairBtn.Location = new Point(Sx(114), y);
        _applyBtn.Location = new Point(_diffCard.ClientSize.Width - padRight - _applyBtn.Width, y - Sx(4));

        int needH = Math.Max(Math.Max(_compareBtn.Bottom, _repairBtn.Bottom), _applyBtn.Bottom) + Sx(24);
        if (_diffCard.Height != needH)
            _diffCard.Height = needH;
    }

    private void ShowPage(int index)
    {
        SuspendLayout();
        _mainHost.SuspendLayout();
        _pages.SuspendLayout();
        try
        {
            for (int i = 0; i < _pageViews.Length; i++)
                _pageViews[i].Visible = i == index;
            _navDownload.Active = index == PageDownload;
            _navSwitch.Active = index == PageSwitch;
            _navDiff.Active = index == PageDiff;

            // 只重排当前页，避免切页时三张卡片一起改尺寸触发原画反复重绘
            switch (index)
            {
                case PageDownload: LayoutDownloadCard(); break;
                case PageSwitch: LayoutSwitchCard(); break;
                case PageDiff: LayoutDiffCard(); break;
            }
        }
        finally
        {
            _pages.ResumeLayout(true);
            _mainHost.ResumeLayout(true);
            ResumeLayout(true);
        }
    }

    private void WireEvents()
    {
        _navDownload.Click += (_, _) => ShowPage(PageDownload);
        _navSwitch.Click += (_, _) => ShowPage(PageSwitch);
        _navDiff.Click += (_, _) => ShowPage(PageDiff);

        _gameBrowseBtn.Click += (_, _) => BrowseGame();
        _gameBox.Leave += (_, _) => RefreshDetected();
        _toBox.TextChanged += (_, _) => UpdateResumeHint();
        _toBox.SelectedIndexChanged += (_, _) => UpdateResumeHint();
        _compareBtn.Click += async (_, _) => await RunAsync(apply: false);
        _repairBtn.Click += async (_, _) => await RepairAsync();
        _applyBtn.Click += async (_, _) => await RunAsync(apply: true);

        _downloadBrowseBtn.Click += (_, _) => BrowseDownloadDir();
        _downloadBox.TextChanged += (_, _) =>
        {
            if (!_downloadDirUserEdited
                && !string.Equals(_downloadBox.Text.Trim(), _lastSuggestedDownloadDir, StringComparison.OrdinalIgnoreCase))
                _downloadDirUserEdited = true;
            RefreshDownloadHint();
        };
        _dlVerBox.TextChanged += (_, _) => SuggestDownloadDir(force: false);
        _dlVerBox.SelectedIndexChanged += (_, _) => SuggestDownloadDir(force: false);
        _downloadBtn.Click += async (_, _) => await DownloadAsync();

        _switchBrowseBtn.Click += (_, _) => BrowseSwitchGame();
        _switchGameBox.Leave += (_, _) => RefreshSwitchDetect();
        _toOsBtn.Click += async (_, _) => await SwitchAsync(DiffEngine.GameRegion.OS);
        _toCnBtn.Click += async (_, _) => await SwitchAsync(DiffEngine.GameRegion.CN);
        _cancelBtn.Click += (_, _) => _cts?.Cancel();
        _logToggleBtn.Click += (_, _) => SetLogExpanded(!_logExpanded);
    }

    private static void FillVersionCombo(ComboBox box, string selected)
    {
        box.BeginUpdate();
        box.Items.Clear();
        foreach (string v in SophonVersions)
            box.Items.Add(v);
        box.EndUpdate();
        SelectVersion(box, selected);
    }

    private static void SelectVersion(ComboBox box, string? version)
    {
        string? normalized = DiffEngine.NormalizeTag(version);
        string pick = normalized ?? "";
        int index = -1;
        for (int i = 0; i < box.Items.Count; i++)
        {
            if (box.Items[i] is string s &&
                string.Equals(s, pick, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }
        if (index >= 0)
        {
            box.SelectedIndex = index;
            box.Text = (string)box.Items[index]!;
        }
        else if (!string.IsNullOrWhiteSpace(pick))
        {
            box.Text = pick;
        }
    }

    private void BrowseGame()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "选择已有游戏客户端目录（更新版本）",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_gameBox.Text) ? _gameBox.Text : "",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var root = DiffEngine.FindGameRoot(dlg.SelectedPath) ?? dlg.SelectedPath;
        _gameBox.Text = root;
        RefreshDetected();
    }

    private void BrowseSwitchGame()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "选择要转服的客户端目录",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_switchGameBox.Text) ? _switchGameBox.Text : "",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var root = DiffEngine.FindGameRoot(dlg.SelectedPath) ?? dlg.SelectedPath;
        _switchGameBox.Text = root;
        RefreshSwitchDetect();
    }

    private void RefreshSwitchDetect()
    {
        _switchCurrentRegion = null;
        var root = DiffEngine.FindGameRoot(_switchGameBox.Text);
        if (root == null)
        {
            _switchDetectLabel.Text = "当前区服：未识别（需要 YuanShen.exe / GenshinImpact.exe 及对应 Data）";
            _switchDetectLabel.ForeColor = Theme.Danger;
            _switchActionHint.Text = "请先选择有效客户端目录";
            ApplySwitchButtonState(busy: _cts != null);
            LayoutSwitchCard();
            return;
        }

        if (!string.Equals(root, _switchGameBox.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            _switchGameBox.Text = root;

        bool filled = DiffEngine.EnsureConfigIni(root);
        var region = DiffEngine.DetectRegion(root);
        string? ver = DiffEngine.ReadInstalledVersion(root) ?? DiffEngine.ReadGameVersion(root);
        // 以前误写成 0.0.0 的 config.ini，用 APM 真版本盖回去。
        if (ver != null && ver != "0.0.0"
            && string.Equals(DiffEngine.ReadGameVersion(root), "0.0.0", StringComparison.Ordinal))
            DiffEngine.WriteGameVersion(root, ver);

        string? area = DiffEngine.ReadApmArea(root);
        string filledHint = filled ? " · 已自动补全 config.ini" : "";
        if (region == null)
        {
            _switchDetectLabel.Text =
                $"当前区服：不明（area={area ?? "?"} · 版本 {ver ?? "?"}）{filledHint}";
            _switchDetectLabel.ForeColor = Theme.Warn;
            _switchActionHint.Text = "区服不明，暂不能转服";
            ApplySwitchButtonState(busy: _cts != null);
            LayoutSwitchCard();
            return;
        }

        _switchCurrentRegion = region;
        bool isOs = region == DiffEngine.GameRegion.OS;
        _switchDetectLabel.Text =
            $"当前区服：{(isOs ? "国际服（Global / OS）" : "国服（CN）")}  ·  版本 {ver ?? "未知"}  ·  area={area ?? "?"}{filledHint}";
        _switchDetectLabel.ForeColor = isOs ? Theme.Info : Theme.Success;
        _switchActionHint.Text = isOs
            ? "已是国际服 →「转国际服」不可用，只能「转回国服」。同版本再转服时，有缓存会很快。"
            : "已是国服 →「转回国服」不可用，只能「转国际服」。同版本再转服时，有缓存会很快。";
        ApplySwitchButtonState(busy: _cts != null);
        LayoutSwitchCard();
    }

    private void ApplySwitchButtonState(bool busy)
    {
        if (busy)
        {
            _toOsBtn.Enabled = false;
            _toCnBtn.Enabled = false;
            return;
        }

        if (_switchCurrentRegion == null)
        {
            _toOsBtn.Enabled = false;
            _toCnBtn.Enabled = false;
            return;
        }

        // 已是目标区服则禁用对应按钮，避免误点。
        _toOsBtn.Enabled = _switchCurrentRegion != DiffEngine.GameRegion.OS;
        _toCnBtn.Enabled = _switchCurrentRegion != DiffEngine.GameRegion.CN;
        _toOsBtn.Text = _switchCurrentRegion == DiffEngine.GameRegion.OS ? "已是国际服" : "转国际服";
        _toCnBtn.Text = _switchCurrentRegion == DiffEngine.GameRegion.CN ? "已是国服" : "转回国服";
    }

    private void BrowseDownloadDir()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "选择空的下载目录（已有客户端的文件夹不能再下）",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_downloadBox.Text) ? _downloadBox.Text : "",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _downloadDirUserEdited = true;
        _downloadBox.Text = dlg.SelectedPath;
        RefreshDownloadHint();
    }

    private void SuggestDownloadDir(bool force)
    {
        string toTag = DiffEngine.NormalizeTag(_dlVerBox.Text.Trim()) ?? SophonVersions[0];
        string suggested = DiffEngine.AllocateFreeDownloadDir(BuildPreferredDownloadDir(toTag));
        if (!force
            && _downloadDirUserEdited
            && !string.Equals(_downloadBox.Text.Trim(), _lastSuggestedDownloadDir, StringComparison.OrdinalIgnoreCase))
        {
            RefreshDownloadHint();
            return;
        }

        _downloadDirUserEdited = false;
        _lastSuggestedDownloadDir = suggested;
        _downloadBox.Text = suggested;
        RefreshDownloadHint();
    }

    private string BuildPreferredDownloadDir(string toTag)
    {
        // 默认下到桌面；若已选客户端则下到同盘旁，避免写死个人盘符。
        string parent = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
            parent = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        string? client = DiffEngine.FindGameRoot(_gameBox.Text);
        if (client != null)
        {
            string? p = Path.GetDirectoryName(client);
            if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p))
                parent = p;
        }

        return Path.Combine(parent, $"GenshinImpact-{toTag}");
    }

    private void RefreshDownloadHint()
    {
        string dir = _downloadBox.Text.Trim();
        string toTag = DiffEngine.NormalizeTag(_dlVerBox.Text.Trim()) ?? "?";
        string? existingGame = string.IsNullOrWhiteSpace(dir) ? null : DiffEngine.FindGameRoot(dir);

        if (string.IsNullOrWhiteSpace(dir))
        {
            _downloadHintLabel.Text = "请填写下载目录";
            _downloadHintLabel.ForeColor = Theme.Danger;
            LayoutDownloadCard();
            return;
        }

        string freeText = "";
        try
        {
            freeText = $" · 磁盘剩余 {DiffEngine.FormatBytes(DiffEngine.GetDriveFreeBytes(dir))}";
        }
        catch
        {
            // ignore
        }

        string? downgradeRoot = DiffEngine.FindGameRoot(_gameBox.Text);
        if (downgradeRoot != null
            && string.Equals(Path.GetFullPath(dir), Path.GetFullPath(downgradeRoot), StringComparison.OrdinalIgnoreCase))
        {
            string alt = DiffEngine.AllocateFreeDownloadDir(BuildPreferredDownloadDir(toTag == "?" ? SophonVersions[0] : toTag));
            _downloadHintLabel.Text = $"不可用：与「更新版本」页的客户端相同。可改用 {alt}{freeText}";
            _downloadHintLabel.ForeColor = Theme.Danger;
            LayoutDownloadCard();
            return;
        }

        if (existingGame != null)
        {
            string? ver = DiffEngine.ReadGameVersion(existingGame) ?? "未知";
            string alt = DiffEngine.AllocateFreeDownloadDir(dir);
            _downloadHintLabel.Text = $"不可用：目录已有客户端 {ver}。请换文件夹，或自动用 {alt}{freeText}";
            _downloadHintLabel.ForeColor = Theme.Danger;
            LayoutDownloadCard();
            return;
        }

        bool hasPartial = Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any();
        _downloadHintLabel.Text = hasPartial
            ? $"将续传到：{dir}{freeText}"
            : $"将全新安装到：{dir}{freeText}";
        _downloadHintLabel.ForeColor = Theme.Success;
        LayoutDownloadCard();
    }

    private string BuildDownloadCategories()
    {
        var parts = new List<string> { "game" };
        if (_voiceCn.Checked) parts.Add("zh-cn");
        if (_voiceEn.Checked) parts.Add("en-us");
        if (_voiceJp.Checked) parts.Add("ja-jp");
        if (_voiceKr.Checked) parts.Add("ko-kr");
        return string.Join(",", parts);
    }

    private void RefreshDetected()
    {
        var root = DiffEngine.FindGameRoot(_gameBox.Text);
        if (root == null)
        {
            _fromVersion = "";
            _fromVersionLabel.Text = "—";
            _fromVersionLabel.ForeColor = Theme.Muted;
            _detectedLabel.Text = "未识别到有效客户端（需要 YuanShen.exe / GenshinImpact.exe 及对应 Data）";
            _detectedLabel.ForeColor = Theme.Danger;
            UpdateResumeHint();
            LayoutDiffCard();
            return;
        }
        if (!string.Equals(root, _gameBox.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            _gameBox.Text = root;
        bool filled = DiffEngine.EnsureConfigIni(root);
        string? ver = DiffEngine.ReadInstalledVersion(root) ?? DiffEngine.ReadGameVersion(root);
        _fromVersion = string.IsNullOrWhiteSpace(ver) ? "" : ver.Trim();
        _fromVersionLabel.Text = string.IsNullOrEmpty(_fromVersion) ? "未知" : _fromVersion;
        _fromVersionLabel.ForeColor = string.IsNullOrEmpty(_fromVersion) ? Theme.Warn : Theme.Text;
        _detectedLabel.Text = filled
            ? $"已识别客户端 · 版本由安装目录自动读取 · 已自动补全 config.ini"
            : "已识别客户端 · 版本由安装目录自动读取（与启动器一致，无需手填）";
        _detectedLabel.ForeColor = Theme.Success;
        UpdateResumeHint();
        LayoutDiffCard();
    }

    private void UpdateResumeHint()
    {
        var root = DiffEngine.FindGameRoot(_gameBox.Text);
        if (root == null) return;
        string toTag = _toBox.Text.Trim();
        bool incomplete = DiffEngine.HasIncompleteSession(root, _fromVersion, toTag);
        string change = string.IsNullOrEmpty(_fromVersion)
            ? "同步"
            : DiffEngine.DescribeVersionChange(_fromVersion, toTag);
        _applyBtn.Text = incomplete
            ? $"继续{change}（断点续传）"
            : change == "对齐"
                ? "对齐到目标版本"
                : $"{change}到目标版本";
        if (incomplete && _cts == null)
            _phaseLabel.Text = $"状态：检测到未完成{change}任务，可点继续";
    }

    private void ApplyProgress(DiffEngine.ProgressInfo p)
    {
        if (IsDisposed) return;
        BeginInvoke(() =>
        {
            _phaseLabel.Text = "状态：" + p.Phase
                               + (string.IsNullOrEmpty(p.CurrentFile) ? "" : "  ·  " + Path.GetFileName(p.CurrentFile));

            // 下载阶段按字节；挪备份/校验阶段按文件数，避免一直停在 0%。
            bool byFiles = p.BytesTotal <= 0 && p.FilesTotal > 0;
            if (p.BytesTotal > 0)
            {
                _bar.Value = (int)Math.Clamp(p.BytesDone * 1000.0 / p.BytesTotal, 0, 1000);
                _percentLabel.Text = $"{Math.Clamp(p.BytesDone * 100.0 / p.BytesTotal, 0, 100):F0}%";
            }
            else if (byFiles)
            {
                _bar.Value = (int)Math.Clamp(p.FilesDone * 1000.0 / p.FilesTotal, 0, 1000);
                _percentLabel.Text = $"{Math.Clamp(p.FilesDone * 100.0 / p.FilesTotal, 0, 100):F0}%";
            }
            else
            {
                _bar.Value = 0;
                _percentLabel.Text = "0%";
            }

            long left = Math.Max(0, p.BytesTotal - p.BytesDone);
            if (byFiles)
            {
                _statsLabel.Text =
                    $"挪备份/校验  {p.FilesDone}/{p.FilesTotal} 个文件" +
                    (string.IsNullOrEmpty(p.CurrentFile) ? "" : $"    当前 {Path.GetFileName(p.CurrentFile)}");
            }
            else
            {
                _statsLabel.Text =
                    $"已下载 {DiffEngine.FormatBytes(p.BytesDone)} / {DiffEngine.FormatBytes(p.BytesTotal)}" +
                    $"    速度 {DiffEngine.FormatSpeed(p.SpeedBytesPerSec)}" +
                    $"    预计剩余 {DiffEngine.FormatEta(left, p.SpeedBytesPerSec)}" +
                    $"    预计完成 {DiffEngine.FormatEtaClock(left, p.SpeedBytesPerSec)}" +
                    $"    文件 {p.FilesDone}/{p.FilesTotal}";
            }
        });
    }

    private void ResetProgressUi()
    {
        _logBox.Clear();
        _bar.Value = 0;
        _percentLabel.Text = "0%";
        _statsLabel.Text = "已下载 — / —    速度 —    预计剩余 —    预计完成 —    文件 —/—";
    }

    private void MarkProgressDone()
    {
        _bar.Value = 1000;
        _percentLabel.Text = "100%";
    }

    private async Task RunAsync(bool apply)
    {
        if (_cts != null) return;
        RefreshDetected();

        if (DiffEngine.FindGameRoot(_gameBox.Text) == null)
        {
            MessageBox.Show(this, "请先在「更新版本」页选择有效的游戏客户端目录。", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(_fromVersion))
        {
            MessageBox.Show(this, "未能识别当前版本，请确认客户端完整后再试。", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string toTag = _toBox.Text.Trim();
        string change = DiffEngine.DescribeVersionChange(_fromVersion, toTag);

        if (apply)
        {
            bool resume = DiffEngine.HasIncompleteSession(_gameBox.Text.Trim(), _fromVersion, toTag);
            var confirm = MessageBox.Show(this,
                resume
                    ? $"将从断点继续{change}剩余文件。\n请保持网络畅通，并关闭游戏。是否继续？"
                    : $"将把客户端从 {_fromVersion} {change}到 {toTag}。\n\n" +
                      "• 先对照本地：多余文件移除（进备份区）\n" +
                      "• 再下载缺少或 MD5 不对的文件\n" +
                      "• 支持断点续传；多余文件在客户端下 .client-diff-backup\n\n" +
                      "请先关闭游戏和启动器。是否继续？",
                resume ? $"继续{change}" : $"确认{change}",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;
        }

        ResetProgressUi();
        SetBusy(true);
        _cts = new CancellationTokenSource();
        try
        {
            await DiffEngine.RunAsync(new DiffEngine.Options
            {
                FromTag = _fromVersion,
                ToTag = toTag,
                Categories = _categoryBox.Text.Trim(),
                GameDir = _gameBox.Text.Trim(),
                WorkDir = Path.Combine(AppContext.BaseDirectory, "diff-out"),
                ApplyToGame = apply,
                CancellationToken = _cts.Token,
                Log = msg =>
                {
                    if (IsDisposed) return;
                    BeginInvoke(() => _logBox.AppendText(msg + Environment.NewLine));
                },
                Progress = ApplyProgress,
            });
            MarkProgressDone();
            RefreshDetected();
            MessageBox.Show(this,
                apply
                    ? $"{change}完成（下载过程与终检均已验 MD5）。\n\n若仍白屏：目标版本选当前版本，点「校验修复（白屏用）」。"
                    : change == "降版本"
                        ? "比对完成。确认后会把多余挪进备份，再下载缺少的；能还原的优先还原。"
                        : "比对完成。确认后只下载缺少/不对的（升级不挪多余）；备份区能还原的优先还原。",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException)
        {
            AppendLog($"已取消。进度已保存，可稍后点「继续{change}」。");
            _phaseLabel.Text = "状态：已取消（可续传）";
            UpdateResumeHint();
        }
        catch (Exception ex)
        {
            AppendLog("失败: " + ex.Message);
            AppendLog($"可重新点「{change}到目标版本」尝试断点续传。");
            _phaseLabel.Text = "状态：出错（可续传）";
            UpdateResumeHint();
            MessageBox.Show(this, ex.Message + "\n\n进度一般已保存，可再点继续。", "出错了",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    /// <summary>
    /// 白屏急救：不删多余、不改版本号逻辑外的东西，只按目标版清单 MD5 校验并重下坏文件。
    /// </summary>
    private async Task RepairAsync()
    {
        if (_cts != null) return;
        RefreshDetected();
        var root = DiffEngine.FindGameRoot(_gameBox.Text);
        if (root == null)
        {
            MessageBox.Show(this, "请先选择有效的游戏客户端目录。", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string toTag = DiffEngine.NormalizeTag(_toBox.Text.Trim())
                       ?? DiffEngine.NormalizeTag(_fromVersion)
                       ?? "7.2.0";
        SelectVersion(_toBox, toTag);

        if (MessageBox.Show(this,
                $"将按官方 {toTag} 校验本地文件（大小 + MD5）。\n" +
                "缺的或不对的会从 CDN 重下，一般只有几十～几百 MB，不用整包重下。\n\n" +
                "适用于：更新/降版本后白屏、进不去、提示 level0/sharedassets 损坏。\n" +
                "请先关闭游戏和启动器。是否开始？",
                "校验修复", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        ResetProgressUi();
        SetBusy(true);
        _phaseLabel.Text = "状态：正在校验并修复…";
        _cts = new CancellationTokenSource();
        try
        {
            await DiffEngine.RepairToVersionAsync(new DiffEngine.Options
            {
                ToTag = toTag,
                Categories = _categoryBox.Text.Trim(),
                GameDir = root,
                CancellationToken = _cts.Token,
                Log = msg =>
                {
                    if (IsDisposed) return;
                    BeginInvoke(() => _logBox.AppendText(msg + Environment.NewLine));
                },
                Progress = ApplyProgress,
            });
            MarkProgressDone();
            RefreshDetected();
            _phaseLabel.Text = "状态：校验修复完成";
            MessageBox.Show(this,
                $"已按官方 {toTag} 校验修复完成。\n请再启动客户端试一次。",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException)
        {
            AppendLog("已取消。进度已保存，可再点「校验修复（白屏用）」续传。");
            _phaseLabel.Text = "状态：已取消（可续传）";
        }
        catch (Exception ex)
        {
            AppendLog("失败: " + ex.Message);
            _phaseLabel.Text = "状态：修复出错（可续传）";
            MessageBox.Show(this, ex.Message, "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    private async Task DownloadAsync()
    {
        if (_cts != null) return;

        string toTag = DiffEngine.NormalizeTag(_dlVerBox.Text.Trim()) ?? SophonVersions[0];
        SelectVersion(_dlVerBox, toTag);

        string installDir = _downloadBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(installDir))
        {
            MessageBox.Show(this, "请填写「下载目录」。", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        installDir = Path.GetFullPath(installDir);
        string? downgradeRoot = DiffEngine.FindGameRoot(_gameBox.Text);
        bool sameAsDowngrade = downgradeRoot != null
            && string.Equals(installDir, Path.GetFullPath(downgradeRoot), StringComparison.OrdinalIgnoreCase);
        string? existingInTarget = DiffEngine.FindGameRoot(installDir);

        if (sameAsDowngrade || existingInTarget != null)
        {
            string why = sameAsDowngrade
                ? "下载目录和「更新版本」页的客户端是同一个文件夹。"
                : $"下载目录里已经有客户端（{DiffEngine.ReadGameVersion(existingInTarget!) ?? "未知"}）。";
            string alt = DiffEngine.AllocateFreeDownloadDir(
                sameAsDowngrade ? BuildPreferredDownloadDir(toTag) : installDir);

            var pick = MessageBox.Show(this,
                why + "\n不能再往这里下载。\n\n" +
                $"点「是」：自动改用新目录\n{alt}\n\n" +
                "点「否」：自己去改「下载目录」。",
                "需要更换下载目录",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (pick != DialogResult.Yes) return;

            _downloadDirUserEdited = false;
            _lastSuggestedDownloadDir = alt;
            _downloadBox.Text = alt;
            installDir = alt;
            RefreshDownloadHint();
        }

        string categories = BuildDownloadCategories();
        ResetProgressUi();
        SetBusy(true);
        _phaseLabel.Text = "状态：正在估算体积 / 检查磁盘…";
        _cts = new CancellationTokenSource();
        try
        {
            AppendLog("正在拉取官方清单并估算体积…");
            var estimate = await DiffEngine.EstimateDownloadAsync(toTag, categories, _cts.Token);
            long free = DiffEngine.GetDriveFreeBytes(installDir);
            const long reserveBytes = 8L * 1024 * 1024 * 1024;
            long need = estimate.UncompressedBytes + reserveBytes;

            AppendLog($"版本={estimate.Tag}  分类={string.Join(",", estimate.Categories)}  文件={estimate.FileCount}");
            AppendLog($"约下载 {DiffEngine.FormatBytes(estimate.CompressedBytes)}（压缩） / 约占盘 {DiffEngine.FormatBytes(estimate.UncompressedBytes)}");
            AppendLog($"目标盘剩余 {DiffEngine.FormatBytes(free)}  ·  建议至少 {DiffEngine.FormatBytes(need)}");

            if (free < need)
            {
                _phaseLabel.Text = "状态：磁盘空间不足";
                MessageBox.Show(this,
                    $"磁盘空间不够，已取消下载。\n\n" +
                    $"下载目录：{installDir}\n" +
                    $"剩余空间：{DiffEngine.FormatBytes(free)}\n" +
                    $"预计需要：{DiffEngine.FormatBytes(need)}（含余量）\n\n" +
                    "请换到空间更大的盘，或清理磁盘后再试。",
                    "磁盘空间不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show(this,
                    $"下载位置：\n{installDir}\n\n" +
                    $"版本：{toTag}\n分类：{categories}\n" +
                    $"约下载：{DiffEngine.FormatBytes(estimate.CompressedBytes)}\n" +
                    $"约占盘：{DiffEngine.FormatBytes(estimate.UncompressedBytes)}\n" +
                    $"磁盘剩余：{DiffEngine.FormatBytes(free)}\n\n" +
                    "与「更新版本」页无关。支持断点续传。是否开始？",
                    "确认下载客户端", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                _phaseLabel.Text = "状态：空闲";
                return;
            }

            Directory.CreateDirectory(installDir);
            AppendLog($"下载位置：{installDir}");
            _phaseLabel.Text = "状态：正在下载客户端…";

            await DiffEngine.DownloadClientAsync(new DiffEngine.Options
            {
                ToTag = toTag,
                Categories = categories,
                GameDir = installDir,
                CancellationToken = _cts.Token,
                Log = msg =>
                {
                    if (IsDisposed) return;
                    BeginInvoke(() => _logBox.AppendText(msg + Environment.NewLine));
                },
                Progress = ApplyProgress,
            });
            MarkProgressDone();
            _phaseLabel.Text = "状态：下载完成";
            MessageBox.Show(this,
                $"客户端 {toTag} 已下载到：\n{installDir}",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException)
        {
            AppendLog("已取消。进度已保存，可再点「开始下载」续传。");
            _phaseLabel.Text = "状态：已取消（可续传）";
        }
        catch (Exception ex)
        {
            AppendLog("失败: " + ex.Message);
            _phaseLabel.Text = "状态：下载出错（可续传）";
            MessageBox.Show(this, ex.Message, "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (_cts != null)
            {
                _cts.Dispose();
                _cts = null;
            }
            SetBusy(false);
        }
    }

    private async Task SwitchAsync(DiffEngine.GameRegion target)
    {
        if (_cts != null) return;
        RefreshSwitchDetect();
        var root = DiffEngine.FindGameRoot(_switchGameBox.Text);
        if (root == null)
        {
            MessageBox.Show(this, "请先在「转服」页选择有效客户端目录。", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var current = DiffEngine.DetectRegion(root);
        if (current == null)
        {
            MessageBox.Show(this, "无法识别当前区服，请确认 APMConfig.json / exe 完整。", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (current == target)
        {
            MessageBox.Show(this, $"已经是{DiffEngine.RegionDisplayName(target)}，无需转换。", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string? ver = DiffEngine.ReadInstalledVersion(root) ?? "?";
        if (MessageBox.Show(this,
                $"将把客户端从 {DiffEngine.RegionDisplayName(current.Value)} 转为 {DiffEngine.RegionDisplayName(target)}。\n" +
                $"版本保持 {ver}。\n\n" +
                "会下载一小批区服文件并替换，然后重命名 Data 目录与 exe。\n" +
                "第一次该方向较慢；缓存命中后同版本再转会很快。\n" +
                "请先关闭游戏和启动器。是否继续？",
                "确认转服", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        ResetProgressUi();
        SetBusy(true);
        _phaseLabel.Text = "状态：正在转服…";
        _cts = new CancellationTokenSource();
        try
        {
            await DiffEngine.SwitchRegionAsync(new DiffEngine.Options
            {
                GameDir = root,
                CancellationToken = _cts.Token,
                Log = msg =>
                {
                    if (IsDisposed) return;
                    BeginInvoke(() => _logBox.AppendText(msg + Environment.NewLine));
                },
                Progress = ApplyProgress,
            }, target);
            MarkProgressDone();
            RefreshSwitchDetect();
            RefreshDetected();
            _phaseLabel.Text = "状态：转服完成";
            MessageBox.Show(this,
                $"已转为{DiffEngine.RegionDisplayName(target)}。\n目录：{root}",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException)
        {
            AppendLog("已取消。");
            _phaseLabel.Text = "状态：已取消";
        }
        catch (Exception ex)
        {
            AppendLog("失败: " + ex.Message);
            _phaseLabel.Text = "状态：转服出错";
            MessageBox.Show(this, ex.Message, "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (_cts != null)
            {
                _cts.Dispose();
                _cts = null;
            }
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        if (busy) SetLogExpanded(true);
        _navDiff.Enabled = !busy;
        _navDownload.Enabled = !busy;
        _navSwitch.Enabled = !busy;
        _compareBtn.Enabled = !busy;
        _repairBtn.Enabled = !busy;
        _applyBtn.Enabled = !busy;
        _downloadBtn.Enabled = !busy;
        _cancelBtn.Enabled = busy;
        _gameBrowseBtn.Enabled = !busy;
        _downloadBrowseBtn.Enabled = !busy;
        _switchBrowseBtn.Enabled = !busy;
        _voiceCn.Enabled = !busy;
        _voiceEn.Enabled = !busy;
        _voiceJp.Enabled = !busy;
        _voiceKr.Enabled = !busy;
        ApplySwitchButtonState(busy);
    }

    private void AppendLog(string msg)
    {
        if (IsDisposed) return;
        _logBox.AppendText(msg + Environment.NewLine);
    }
}

/// <summary>侧栏左上角的应用标记：深蓝圆角方块 + 白色下载箭头（与 exe 图标一致）。</summary>
internal sealed class BrandMark : Control
{
    public BrandMark()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        float s = Math.Min(Width, Height);
        var box = new RectangleF(0, (Height - s) / 2f, s, s);
        using (var path = Theme.RoundedRect(box, s * 0.24f))
        using (var b = new SolidBrush(Theme.Accent))
            g.FillPath(b, path);

        // 下载箭头：竖杆 + 箭头 + 托盘
        using var pen = new Pen(Color.White, Math.Max(1.8f, s * 0.085f))
        {
            StartCap = System.Drawing.Drawing2D.LineCap.Round,
            EndCap = System.Drawing.Drawing2D.LineCap.Round,
            LineJoin = System.Drawing.Drawing2D.LineJoin.Round,
        };
        float cx = box.X + s * 0.5f;
        float top = box.Y + s * 0.24f;
        float bottom = box.Y + s * 0.62f;
        g.DrawLine(pen, cx, top, cx, bottom);
        g.DrawLines(pen, new[]
        {
            new PointF(cx - s * 0.15f, bottom - s * 0.13f),
            new PointF(cx, bottom),
            new PointF(cx + s * 0.15f, bottom - s * 0.13f),
        });
        float trayY = box.Y + s * 0.76f;
        float trayL = box.X + s * 0.26f;
        float trayR = box.X + s * 0.74f;
        g.DrawLines(pen, new[]
        {
            new PointF(trayL, trayY - s * 0.1f),
            new PointF(trayL, trayY),
            new PointF(trayR, trayY),
            new PointF(trayR, trayY - s * 0.1f),
        });
    }
}