using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace FpProxyManager;

/// <summary>
/// Chromeless host window; the whole UI is the embedded HTML in a WebView2. Every browser "tell" is
/// switched off (context menu, zoom, accelerator keys, status bar, devtools), the UI is served from
/// exe resources at https://app.local/ and nothing else may load. ✕ hides to the tray.
/// </summary>
internal sealed class MainForm : Form
{
    private const string Origin = "https://app.local/";
    private static readonly Color Bg = Color.FromArgb(13, 15, 19);

    private readonly Runner _r;
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Bg };
    private bool _ready, _quitting;
    private const int Grip = 5;

    public MainForm(Runner r)
    {
        _r = r;
        Text = "fp·proxy";
        Icon = AppIcon.Get();
        BackColor = Bg;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(900, 600);
        Size = new Size(1120, 740);
        Padding = new Padding(Grip);          // resize edges belong to the form, not the WebView
        Controls.Add(_web);

        _r.Changed += j => Post(j);
        _r.Lines += (lines, reset, snap) => { Post($"{{\"type\":\"lines\",\"reset\":{(reset ? "true" : "false")},\"lines\":{lines}}}"); Post(snap); };
        _r.Toast += (lvl, text) => Post(JsonSerializer.Serialize(new { type = "toast", level = lvl, text }));
        _ = InitAsync();
    }

    public void AllowClose() => _quitting = true;

    // ------------------------------------------------------------------ webview

    private async Task InitAsync()
    {
        try
        {
            var data = Path.Combine(Settings.DataDir, "WebView2");
            Directory.CreateDirectory(data);
            var env = await CoreWebView2Environment.CreateAsync(null, data);
            await _web.EnsureCoreWebView2Async(env);
            var cw = _web.CoreWebView2;
            bool dev = Environment.GetEnvironmentVariable("FPPM_DEVTOOLS") == "1";
            var st = cw.Settings;
            st.AreDefaultContextMenusEnabled = false;
            st.IsZoomControlEnabled = false;
            st.AreBrowserAcceleratorKeysEnabled = dev;
            st.AreDevToolsEnabled = dev;
            st.IsStatusBarEnabled = false;
            st.IsPinchZoomEnabled = false;
            st.IsSwipeNavigationEnabled = false;
            st.IsGeneralAutofillEnabled = false;
            st.IsPasswordAutosaveEnabled = false;

            cw.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
            cw.WebResourceRequested += (_, e) => e.Response = Serve(env, e.Request.Uri);
            cw.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase)) e.Cancel = true; };
            cw.NewWindowRequested += (_, e) => e.Handled = true;
            cw.WebMessageReceived += (_, e) => OnMessage(e.WebMessageAsJson);
            cw.ProcessFailed += (_, e) => { Engine.Log("webview", "ProcessFailed " + e.ProcessFailedKind); if (!_quitting) _web.Reload(); };
            // FPPM_FX=a,b,... switches motion groups off (perf triage); the page reads ?fx=.
            var fx = Environment.GetEnvironmentVariable("FPPM_FX");
            cw.Navigate(Origin + "index.html" + (string.IsNullOrWhiteSpace(fx) ? "" : "?fx=" + Uri.EscapeDataString(fx)));
        }
        catch (Exception ex)
        {
            Engine.Log("webview", "init 실패: " + ex.Message);
            Controls.Remove(_web);
            Controls.Add(new Label
            {
                Dock = DockStyle.Fill, ForeColor = Color.FromArgb(236, 238, 243), BackColor = Bg, TextAlign = ContentAlignment.MiddleCenter,
                Text = "WebView2 Runtime을 초기화하지 못했습니다.\n" + ex.Message + "\n\n트레이 메뉴로 프록시 제어는 계속 할 수 있습니다.",
            });
        }
    }

    private static CoreWebView2WebResourceResponse Serve(CoreWebView2Environment env, string uri)
    {
        var path = Uri.UnescapeDataString(new Uri(uri).AbsolutePath.TrimStart('/'));
        if (path.Length == 0) path = "index.html";
        var stream = UiResource.Open(path);
        if (stream is null) return env.CreateWebResourceResponse(null, 404, "Not Found", "");
        var type = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8", ".css" => "text/css; charset=utf-8", ".js" => "text/javascript; charset=utf-8",
            ".ttf" => "font/ttf", ".woff2" => "font/woff2", ".svg" => "image/svg+xml", ".png" => "image/png", _ => "application/octet-stream",
        };
        return env.CreateWebResourceResponse(stream, 200, "OK", $"Content-Type: {type}\r\nCache-Control: no-store");
    }

    private void Post(string json)
    {
        if (!_ready || _web.CoreWebView2 is null) return;
        try { _web.CoreWebView2.PostWebMessageAsJson(json); } catch { }
    }

    // ------------------------------------------------------------------ page → host

    private async void OnMessage(string json)
    {
        JsonElement m;
        try { m = JsonDocument.Parse(json).RootElement; } catch { return; }
        string cmd = m.TryGetProperty("cmd", out var c) ? c.GetString() ?? "" : "";
        switch (cmd)
        {
            case "ready":
                _ready = true;
                var (snap, lines) = await _r.FullAsync();
                Post($"{{\"type\":\"lines\",\"reset\":true,\"lines\":{lines}}}");
                Post(snap);
                Post(JsonSerializer.Serialize(new { type = "win", maximized = WindowState == FormWindowState.Maximized }));
                break;
            case "start": await _r.Do("start", e => e.Start(), "프록시를 켰습니다"); break;
            case "stop": await _r.Do("stop", e => e.Stop(), "프록시를 껐습니다"); break;
            case "restart": await _r.Do("restart", e => e.Restart(), "프록시를 재시작했습니다"); break;
            case "refresh": await _r.Do("refresh", _ => { }); break;
            case "killForeign":
                int pid = m.TryGetProperty("pid", out var p) ? p.GetInt32() : 0;
                await _r.Do("foreign", e => e.KillForeignAndStart(pid), $"PID {pid}를 종료하고 프록시를 켰습니다");
                break;
            case "rehash": await _r.Do("rehash", e => e.Rehash(), "새 해시로 다시 등록했습니다"); break;
            case "setWatchdog": await _r.Do("set", e => { e.S.Watchdog = m.GetProperty("on").GetBoolean(); e.TrySave(); }); break;
            case "setStartOnLaunch": await _r.Do("set", e => { e.S.StartProxyOnLaunch = m.GetProperty("on").GetBoolean(); e.TrySave(); }); break;
            case "setAutostart": await _r.Do("autostart", _ => Autostart.Set(m.GetProperty("on").GetBoolean())); break;
            case "migrateStartup": await _r.Do("autostart", _ => Autostart.MigrateLegacy(), "기존 Startup 바로가기를 백업 폴더로 옮기고 자동실행을 등록했습니다"); break;
            case "openYaml": Open(_r.E.S.ConfigPath, text: true); break;
            case "openLog": Open(_r.E.S.StderrPath, text: true); break;
            case "openFolder": Open(_r.E.S.Root); break;
            case "openData": Open(Settings.DataDir); break;
            case "pickRoot": PickRoot(); break;
            case "pickBurp": PickBurp(); break;
            case "resetBurp": await _r.Do("burp", e => { e.S.BurpConfigPath = null; e.TrySave(); }); break;
            case "drag": DragWindow(); break;
            case "max": ToggleMax(); break;
            case "min": WindowState = FormWindowState.Minimized; break;
            case "close": HideToTray(); break;
        }
    }

    private void Open(string? path, bool text = false)
    {
        if (path is null || !(File.Exists(path) || Directory.Exists(path))) { Post(JsonSerializer.Serialize(new { type = "toast", level = "error", text = "경로가 없습니다: " + path })); return; }
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch when (text) { Process.Start("notepad.exe", $"\"{path}\""); }
        catch (Exception ex) { Post(JsonSerializer.Serialize(new { type = "toast", level = "error", text = ex.Message })); }
    }

    private void PickRoot()
    {
        using var d = new FolderBrowserDialog { Description = "fp-proxy 폴더 선택 (bin\\impersonate-proxy.exe 가 들어 있는 폴더)", UseDescriptionForTitle = true, InitialDirectory = _r.E.S.Root ?? "" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var root = d.SelectedPath;
        if (!File.Exists(Path.Combine(root, _r.E.S.ExeRel)))
        {
            Post(JsonSerializer.Serialize(new { type = "toast", level = "error", text = $"{_r.E.S.ExeRel} 가 없는 폴더입니다" }));
            return;
        }
        _ = _r.Do("root", e => { e.S.Root = root; e.S.ExpectedSha256 = null; e.TrySave(); e.Tail.Reset(e.S.StderrPath); Engine.Log("root", root); }, "fp-proxy 폴더를 설정했습니다");
    }

    private void PickBurp()
    {
        using var d = new OpenFileDialog
        {
            Title = "Burp 설정 파일 (UserConfig*.json 또는 Settings export)", Filter = "JSON (*.json)|*.json|All files|*.*",
            InitialDirectory = Path.GetDirectoryName(_r.E.Burp.Path ?? "") ?? "",
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var path = d.FileName;
        _ = _r.Do("burp", e => { e.S.BurpConfigPath = path; e.TrySave(); }, "Burp 설정 파일을 지정했습니다");
    }

    // ------------------------------------------------------------------ show / hide

    public void ShowFromTray()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        try { if (_web.CoreWebView2?.IsSuspended == true) _web.CoreWebView2.Resume(); } catch { }
        _r.Visible = true;
        Activate();
        BringToFront();
    }

    public async void HideToTray()
    {
        Hide();
        _r.Visible = false;
        // Hidden WebView2 → suspend the renderer: zero frames, zero timers while we sit in the tray.
        try { await Task.Delay(300); if (!Visible && _web.CoreWebView2 != null) await _web.CoreWebView2.TrySuspendAsync(); } catch { }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // WM_CLOSE from outside (taskbar "Close window", other tools) arrives as CloseReason.None — also just hide.
        if (!_quitting && e.CloseReason is CloseReason.UserClosing or CloseReason.None) { e.Cancel = true; HideToTray(); return; }
        base.OnFormClosing(e);
    }

    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); _r.Visible = Visible && WindowState != FormWindowState.Minimized; }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Padding = new Padding(WindowState == FormWindowState.Maximized ? 0 : Grip);
        _r.Visible = Visible && WindowState != FormWindowState.Minimized;
        Post(JsonSerializer.Serialize(new { type = "win", maximized = WindowState == FormWindowState.Maximized }));
    }

    // ------------------------------------------------------------------ chromeless window

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

    private void DragWindow()
    {
        ReleaseCapture();
        SendMessage(Handle, 0x00A1 /*WM_NCLBUTTONDOWN*/, (IntPtr)2 /*HTCAPTION*/, IntPtr.Zero);
    }

    private void ToggleMax()
    {
        MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;
        WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // WS_THICKFRAME (Snap, native resize) + min/max boxes (Win+Arrow). Never WS_SYSMENU: it brings the caption back.
            cp.Style |= 0x00040000 | 0x00010000 | 0x00020000;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; DwmSetWindowAttribute(Handle, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, ref round, 4);
        int border = 0x00362E2A; DwmSetWindowAttribute(Handle, 34 /*DWMWA_BORDER_COLOR (BGR)*/, ref border, 4);
        int dark = 1; DwmSetWindowAttribute(Handle, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, ref dark, 4);
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        if (WindowState == FormWindowState.Normal && IsHandleCreated) MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case 0x0083 when m.WParam != IntPtr.Zero: m.Result = IntPtr.Zero; return;   // WM_NCCALCSIZE: client = window
            case 0x0085: m.Result = IntPtr.Zero; return;                               // WM_NCPAINT
            case 0x0086: m.Result = (IntPtr)1; return;                                 // WM_NCACTIVATE: no caption repaint
            case 0x0084 when WindowState == FormWindowState.Normal:                    // WM_NCHITTEST: resize edges in the padding
                var pt = PointToClient(new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF)));
                bool l = pt.X < Grip, r = pt.X >= ClientSize.Width - Grip, t = pt.Y < Grip, b = pt.Y >= ClientSize.Height - Grip;
                int hit = l && t ? 13 : r && t ? 14 : l && b ? 16 : r && b ? 17 : l ? 10 : r ? 11 : t ? 12 : b ? 15 : 0;
                if (hit != 0) { m.Result = (IntPtr)hit; return; }
                break;
        }
        base.WndProc(ref m);
    }
}

/// <summary>The app icon, drawn once (same mark as the tray, in lime).</summary>
internal static class AppIcon
{
    private static Icon? _icon;
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    public static Icon Get()
    {
        if (_icon != null) return _icon;
        using var bmp = Tray.Draw(32, Tray.Lime);
        var h = bmp.GetHicon();
        _icon = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return _icon;
    }
}
