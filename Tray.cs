using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace FpProxyManager;

/// <summary>
/// Tray icon: colour = proxy state, right-click = start / stop / restart / refresh, double-click = window.
/// Closing the window only hides it; the tray (and the proxy) keep running.
/// </summary>
internal sealed class Tray : IDisposable
{
    private readonly NotifyIcon _icon = new();
    private readonly ContextMenuStrip _menu = new();
    private readonly Runner _r;
    private readonly Action _showWindow, _quit;
    private readonly ToolStripMenuItem _head, _open, _start, _stop, _restart, _refresh, _watchdog, _autostart, _quitAll;
    private readonly Dictionary<string, Icon> _icons = new();
    private string _iconKey = "";

    public static readonly Color Lime = Color.FromArgb(200, 245, 90), Cyan = Color.FromArgb(92, 214, 255),
        Amber = Color.FromArgb(255, 181, 71), Coral = Color.FromArgb(255, 107, 107), Grey = Color.FromArgb(125, 133, 148);

    public Tray(Runner r, Action showWindow, Action quit)
    {
        _r = r; _showWindow = showWindow; _quit = quit;

        _head = new ToolStripMenuItem("…") { Enabled = false, Tag = "head" };
        _open = new ToolStripMenuItem("창 열기", null, (_, _) => _showWindow()) { Font = UiFont.Get(9.5f, semi: true) };
        _start = new ToolStripMenuItem("켜기  (Start)", null, (_, _) => _r.Do("start", e => e.Start(), "프록시를 켰습니다"));
        _stop = new ToolStripMenuItem("끄기  (Stop)", null, (_, _) => _r.Do("stop", e => e.Stop(), "프록시를 껐습니다"));
        _restart = new ToolStripMenuItem("재시작  (Restart)", null, (_, _) => _r.Do("restart", e => e.Restart(), "프록시를 재시작했습니다"));
        _refresh = new ToolStripMenuItem("상태 새로고침", null, (_, _) => { _r.Kick(); _ = _r.Do("refresh", _ => { }); });
        _watchdog = new ToolStripMenuItem("Watchdog (죽으면 자동 재기동)", null, (_, _) => _r.Do("watchdog", e => { e.S.Watchdog = !e.S.Watchdog; e.TrySave(); })) { CheckOnClick = false };
        _autostart = new ToolStripMenuItem("로그온 시 자동실행", null, (_, _) => _r.Do("autostart", _ => Autostart.Set(!Autostart.IsOn)));
        var quitMgr = new ToolStripMenuItem("매니저 종료  (프록시는 계속 실행)", null, (_, _) => _quit());
        _quitAll = new ToolStripMenuItem("프록시도 끄고 종료", null, async (_, _) => { await _r.Do("stop", e => e.Stop("종료")); _quit(); });

        _menu.Items.AddRange(new ToolStripItem[]
        {
            _head, new ToolStripSeparator(), _open, new ToolStripSeparator(),
            _start, _stop, _restart, _refresh, new ToolStripSeparator(),
            _watchdog, _autostart, new ToolStripSeparator(), quitMgr, _quitAll,
        });
        _menu.Font = UiFont.Get(9.5f);
        _open.Font = UiFont.Get(9.5f, semi: true);
        _head.Font = UiFont.Get(9f, semi: true);
        _menu.Renderer = new DarkRenderer();
        _menu.ShowImageMargin = false;
        _menu.ShowCheckMargin = true;
        _menu.Opening += (_, _) => { _r.Kick(); Sync(); };

        _icon.ContextMenuStrip = _menu;
        _icon.DoubleClick += (_, _) => _showWindow();
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) _showWindow(); };
        _icon.BalloonTipClicked += (_, _) => _showWindow();
        Sync();
        _icon.Visible = true;
    }

    /// <summary>Re-derive icon, tooltip and menu enablement from the engine's current verdict.</summary>
    public void Sync()
    {
        var e = _r.E;
        var (key, col, word) = e.State switch
        {
            ProxyState.Running => ("run", Lime, "실행 중"),
            ProxyState.HashMismatch => ("hash", Amber, "실행 중 · 해시 변경"),
            ProxyState.Foreign => ("foreign", Amber, "다른 프로세스가 점유"),
            ProxyState.Starting => ("start", Cyan, "기동 중"),
            ProxyState.Stopped when e.GaveUp => ("dead", Coral, "정지 · watchdog 포기"),
            ProxyState.Stopped when e.Burp.To(e.Yaml.Host, e.Yaml.Port).Any(r => r.Enabled) => ("dead", Coral, "정지 · Burp 규칙이 가리키는 중"),
            ProxyState.Stopped => ("stop", Grey, "정지"),
            _ => ("cfg", Grey, "설정 필요"),
        };
        if (key != _iconKey) { _iconKey = key; _icon.Icon = IconFor(key, col); }

        var up = e.Owner?.Started is { } st && e.IsUp ? " · " + Fmt(DateTime.Now - st) : "";
        var tip = $"fp·proxy — {word}\n{e.Yaml.Listen}{up}";
        _icon.Text = tip.Length > 127 ? tip[..127] : tip;
        _head.Text = $"●  {word}  ·  {e.Yaml.Listen}{up}";
        _head.ForeColor = col;

        bool cfg = e.State != ProxyState.Unconfigured;
        _start.Enabled = cfg && e.State is ProxyState.Stopped;
        _stop.Enabled = cfg && e.State is ProxyState.Running or ProxyState.HashMismatch or ProxyState.Starting;
        _restart.Enabled = cfg && e.State is ProxyState.Running or ProxyState.HashMismatch or ProxyState.Stopped;
        _quitAll.Enabled = _stop.Enabled;
        _watchdog.Checked = e.S.Watchdog;
        _autostart.Checked = Autostart.IsOn;
    }

    public void Balloon(string level, string text)
    {
        _icon.BalloonTipIcon = level switch { "error" => ToolTipIcon.Error, "warn" => ToolTipIcon.Warning, _ => ToolTipIcon.Info };
        _icon.BalloonTipTitle = "fp·proxy";
        _icon.BalloonTipText = text;
        _icon.ShowBalloonTip(5000);
    }

    private static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{t.Minutes}m {t.Seconds}s";

    // ----------------------------------------------------------------- icon art

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    private Icon IconFor(string key, Color col)
    {
        if (_icons.TryGetValue(key, out var ic)) return ic;
        int s = SystemInformation.SmallIconSize.Width;
        using var bmp = Draw(Math.Max(16, s), col, key);
        var h = bmp.GetHicon();
        ic = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return _icons[key] = ic;
    }

    /// <summary>Same mark as the window's brand: rounded tile with a pulse trace in the state colour.</summary>
    public static Bitmap Draw(int s, Color col, string key = "run")
    {
        var bmp = new Bitmap(s, s);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float k = s / 16f;
        var r = new RectangleF(.5f * k, .5f * k, 15f * k, 15f * k);
        using (var path = Round(r, 4f * k))
        {
            using var fill = new SolidBrush(Color.FromArgb(19, 22, 27));
            g.FillPath(fill, path);
            using var edge = new Pen(Color.FromArgb(90, col), Math.Max(1f, k));
            g.DrawPath(edge, path);
        }
        using var pen = new Pen(col, 1.6f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        if (key is "stop" or "cfg")
            g.DrawLine(pen, 3.5f * k, 8f * k, 12.5f * k, 8f * k);                       // flat line = no signal
        else
            g.DrawLines(pen, new[] { P(3, 8.5f), P(5.5f, 8.5f), P(7, 4.5f), P(9, 11.5f), P(10.5f, 8.5f), P(12.8f, 8.5f) });
        return bmp;

        PointF P(float x, float y) => new(x * k, y * k);
    }

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        foreach (var i in _icons.Values) i.Dispose();
    }

    // ----------------------------------------------------------------- dark menu

    private sealed class DarkRenderer : ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Tag as string == "head" ? e.Item.ForeColor          // status line keeps its state colour
                : e.Item.Enabled ? Color.FromArgb(225, 228, 235) : Color.FromArgb(95, 101, 112);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle;
            using var pen = new Pen(Lime, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(pen, new PointF[] { new(r.X + r.Width * .2f, r.Y + r.Height * .52f), new(r.X + r.Width * .42f, r.Y + r.Height * .74f), new(r.X + r.Width * .8f, r.Y + r.Height * .28f) });
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var p = new Pen(Color.FromArgb(46, 51, 60));
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(p, 8, y, e.Item.Width - 8, y);
        }

        private sealed class Colors : ProfessionalColorTable
        {
            private static readonly Color Bg = Color.FromArgb(24, 27, 33), Hi = Color.FromArgb(40, 45, 54), Line = Color.FromArgb(52, 57, 66);
            public override Color ToolStripDropDownBackground => Bg;
            public override Color ImageMarginGradientBegin => Bg;
            public override Color ImageMarginGradientMiddle => Bg;
            public override Color ImageMarginGradientEnd => Bg;
            public override Color MenuBorder => Line;
            public override Color MenuItemBorder => Hi;
            public override Color MenuItemSelected => Hi;
            public override Color MenuItemSelectedGradientBegin => Hi;
            public override Color MenuItemSelectedGradientEnd => Hi;
            public override Color CheckBackground => Bg;
            public override Color CheckSelectedBackground => Hi;
            public override Color CheckPressedBackground => Hi;
            public override Color SeparatorDark => Line;
            public override Color SeparatorLight => Bg;
        }
    }
}
