using System.Runtime.InteropServices;
using System.Text.Json;

namespace FpProxyManager;

/// <summary>
/// FpProxyManager.exe
///   (no args)            open the window (or bring the running one forward)
///   --tray [--start]     start hidden in the tray; --start also starts the proxy if StartProxyOnLaunch
///   --status [--json]    print state, exit 0 RUNNING · 1 STOPPED · 2 FOREIGN · 3 HASH≠ · 4 not configured
///   --start | --stop | --restart   act headless and exit (the proxy outlives us)
///   --selftest           parser/classifier checks, exit 0 when all pass
/// </summary>
internal static class Program
{
    public static string VersionText => "v" + (typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");

    private const string MutexName = @"Local\FpProxyManager.Instance";
    private const string ShowEventName = @"Local\FpProxyManager.Show";

    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int pid);

    private static void Console8() { AttachConsole(-1); try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { } }

    [STAThread]
    private static int Main(string[] args)
    {
        var a = new HashSet<string>(args.Select(x => x.ToLowerInvariant()));
        bool tray = a.Contains("--tray"), start = a.Contains("--start");

        if (a.Contains("--selftest")) { Console8(); return SelfTest.Run(); }
        if (a.Contains("--make-icon")) { Console8(); return IconFile.Write(args.SkipWhile(x => x != "--make-icon").Skip(1).FirstOrDefault() ?? "app.ico"); }
        if (a.Contains("--status")) { Console8(); return Status(a.Contains("--json")); }
        if (!tray && (start || a.Contains("--stop") || a.Contains("--restart"))) { Console8(); return Headless(a); }

        using var mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            // Already running: bring it forward (a logon --tray launch just leaves quietly).
            if (!tray) try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            return 0;
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Engine.Log("crash", e.Exception.ToString());
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Engine.Log("crash", e.ExceptionObject.ToString() ?? "");
        Application.Run(new TrayApp(showWindow: !tray, startProxy: start, ShowEventName));
        return 0;
    }

    private static int Status(bool json)
    {
        var e = new Engine(Settings.Load());
        e.Refresh();
        int code = e.State switch
        {
            ProxyState.Running => 0, ProxyState.Stopped or ProxyState.Starting => 1,
            ProxyState.Foreign => 2, ProxyState.HashMismatch => 3, _ => 4,
        };
        if (json)
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                state = e.State.ToString().ToLowerInvariant(), code, listen = e.Yaml.Listen, pid = e.Owner?.Pid,
                owner = e.Owner?.Path, exe = e.S.ExePath, sha256 = e.Sha, expected = e.S.ExpectedSha256,
                burpRules = e.Burp.To(e.Yaml.Host, e.Yaml.Port).Count(r => r.Enabled),
            }));
        else
            Console.WriteLine($"{e.State.ToString().ToUpperInvariant()}  {e.Yaml.Listen}  pid={e.Owner?.Pid.ToString() ?? "-"}  sha={Integrity.Short(e.Sha)}");
        return code;
    }

    private static int Headless(HashSet<string> a)
    {
        var e = new Engine(Settings.Load());
        try
        {
            if (a.Contains("--stop")) { int n = e.Stop("CLI"); Console.WriteLine($"stopped {n}"); return 0; }
            if (a.Contains("--restart")) e.Restart(); else e.Start("CLI");
            Console.WriteLine($"{e.State.ToString().ToUpperInvariant()}  {e.Yaml.Listen}  pid={e.Owner?.Pid}");
            return e.IsUp ? 0 : 1;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}

/// <summary>Owns the tray, the engine and (lazily) the window for the app's whole life.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly Runner _runner;
    private readonly Tray _tray;
    private MainForm? _form;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle _showWait;

    public TrayApp(bool showWindow, bool startProxy, string showEventName)
    {
        // A hidden control gives this thread a WindowsFormsSynchronizationContext before the Runner captures it.
        using (var c = new Control()) { _ = c.Handle; }
        var settings = Settings.Load();
        var engine = new Engine(settings);
        _runner = new Runner(engine);
        _tray = new Tray(_runner, ShowWindow, Quit);
        _runner.Changed += _ => _tray.Sync();
        _runner.Notice += (lvl, text) => _tray.Balloon(lvl, text);
        _runner.Toast += (lvl, text) => { if (_form is null || !_form.Visible) _tray.Balloon(lvl == "error" ? "error" : "info", text); };

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, showEventName);
        var sync = SynchronizationContext.Current!;
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => sync.Post(_ => ShowWindow(), null), null, -1, false);

        Engine.Log("launch", $"{Program.VersionText} tray={!showWindow} start={startProxy} root={settings.Root ?? "(미설정)"}");
        if (startProxy && settings.StartProxyOnLaunch) _ = _runner.Do("start", e => e.Start("로그온"));
        if (showWindow) ShowWindow();
    }

    private void ShowWindow()
    {
        if (_form is null || _form.IsDisposed) _form = new MainForm(_runner);
        _form.ShowFromTray();
    }

    private void Quit()
    {
        Engine.Log("quit", "매니저 종료 (프록시 상태 유지)");
        _showWait.Unregister(null);
        _form?.AllowClose();
        _form?.Close();
        _runner.Dispose();
        _tray.Dispose();
        ExitThread();
    }
}

/// <summary>Writes a multi-size .ico (PNG frames) from the same drawing the tray uses.</summary>
internal static class IconFile
{
    public static int Write(string path)
    {
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        var frames = sizes.Select(s => { using var b = Tray.Draw(s, Tray.Lime); using var ms = new MemoryStream(); b.Save(ms, System.Drawing.Imaging.ImageFormat.Png); return ms.ToArray(); }).ToList();
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
            w.Write(frames[i].Length); w.Write(offset); offset += frames[i].Length;
        }
        foreach (var f in frames) w.Write(f);
        Console.WriteLine("wrote " + Path.GetFullPath(path));
        return 0;
    }
}
