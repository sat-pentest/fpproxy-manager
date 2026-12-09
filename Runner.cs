using System.Text.Json;
using System.Text.Json.Nodes;

namespace FpProxyManager;

/// <summary>
/// Serialises every Engine call onto one background worker (Start can block ~8 s waiting for LISTEN),
/// and marshals results back to the UI thread. The poll loop lives here too:
/// 500 ms while the window is visible (log tail feels live), 5 s while hidden in the tray.
/// </summary>
internal sealed class Runner : IDisposable
{
    public Engine E { get; }
    private readonly SynchronizationContext _ui;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly System.Threading.Timer _timer;
    private volatile bool _visible;
    private int _tick;
    private int _busy;

    /// <summary>
    /// UI thread: state changed (snapshot JSON) · new log lines (lines JSON, reset = file restarted, snapshot JSON).
    /// JSON is built on the worker, inside the gate, so the UI never reads Engine state mid-update.
    /// </summary>
    public event Action<string>? Changed;
    public event Action<string, bool, string>? Lines;
    public event Action<string, string>? Notice;
    public event Action<string, string>? Toast;

    public Runner(Engine e)
    {
        E = e;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        E.Changed += () => { var j = SnapJson(); _ui.Post(_ => Changed?.Invoke(j), null); };
        E.Notice += (l, t) => _ui.Post(_ => Notice?.Invoke(l, t), null);
        _timer = new System.Threading.Timer(_ => Poll(), null, 0, 500);
    }

    public bool Visible { get => _visible; set { _visible = value; if (value) Kick(); } }

    public void Kick() => _timer.Change(0, 500);

    private void Poll()
    {
        // Hidden: only every 10th tick (5 s). Skip if a command is still running.
        if (!_visible && (_tick++ % 10) != 0) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await _gate.WaitAsync();
            try
            {
                E.Refresh();
                var fresh = E.Tail.Poll(out var reset);
                if (fresh.Count > 0 || reset)
                {
                    var lj = LinesJson(reset ? E.Tail.Lines : fresh).ToJsonString();
                    var sj = SnapJson();
                    _ui.Post(_ => Lines?.Invoke(lj, reset, sj), null);
                }
            }
            catch (Exception ex) { Engine.Log("poll", ex.Message); }
            finally { _gate.Release(); Interlocked.Exchange(ref _busy, 0); }
        });
    }

    /// <summary>Run a command on the worker; failures become an error toast.</summary>
    public Task Do(string label, Action<Engine> act, string? okText = null) => Task.Run(async () =>
    {
        await _gate.WaitAsync();
        try
        {
            act(E);
            if (okText != null) _ui.Post(_ => Toast?.Invoke("ok", okText), null);
        }
        catch (Exception ex)
        {
            Engine.Log(label, "실패: " + ex.Message);
            _ui.Post(_ => Toast?.Invoke("error", ex.Message), null);
        }
        finally
        {
            string sj = "";
            try { E.Refresh(); sj = SnapJson(); } catch { }
            _gate.Release();
            if (sj.Length > 0) _ui.Post(_ => Changed?.Invoke(sj), null);
        }
    });

    /// <summary>Full state for a page that just loaded: snapshot + every retained line. Runs in the gate.</summary>
    public Task<(string snap, string lines)> FullAsync() => Task.Run(async () =>
    {
        await _gate.WaitAsync();
        try { E.Refresh(); return (SnapJson(), LinesJson(E.Tail.Lines).ToJsonString()); }
        finally { _gate.Release(); }
    });

    private string SnapJson() => Snapshot().ToJsonString();

    public void Dispose() { _timer.Dispose(); }

    // ================================================================== snapshot

    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Everything the page renders, in one message.</summary>
    public JsonObject Snapshot()
    {
        var e = E; var s = e.S; var y = e.Yaml; var t = e.Tail;
        var routed = e.Burp.To(y.Host, y.Port).ToList();
        var hosts = new JsonArray();
        foreach (var h in t.Hosts.Values.OrderByDescending(h => h.N).Take(20))
            hosts.Add(new JsonObject { ["h"] = h.Host, ["n"] = h.N, ["e"] = h.E, ["last"] = h.Last });
        var rules = new JsonArray();
        foreach (var r in routed) rules.Add(new JsonObject { ["dest"] = r.Dest, ["on"] = r.Enabled, ["scope"] = r.Scope });

        return new JsonObject
        {
            ["type"] = "snap",
            ["state"] = e.State.ToString().ToLowerInvariant(),
            ["pid"] = e.Owner?.Pid,
            ["started"] = e.Owner?.Started?.ToString("o"),
            ["ownerPath"] = e.Owner?.Path,
            ["listen"] = y.Listen,
            ["preset"] = y.Preset,
            ["mgmt"] = y.MgmtListen,
            ["root"] = s.Root,
            ["exe"] = s.ExePath,
            ["exeRel"] = s.ExeRel,
            ["config"] = Path.Combine(s.WorkRel, s.Config),
            ["stderr"] = Path.Combine(s.WorkRel, "stderr.log"),
            ["sha"] = e.Sha,
            ["shaShort"] = Integrity.Short(e.Sha),
            ["expected"] = s.ExpectedSha256,
            ["expectedShort"] = Integrity.Short(s.ExpectedSha256),
            ["conn"] = t.Conn,
            ["err"] = t.Err,
            ["h2"] = t.Conn == 0 ? null : (int)Math.Round(100.0 * t.H2 / t.Conn),
            ["hosts"] = hosts,
            ["rules"] = rules,
            ["rulesTotal"] = e.Burp.Rules.Count,
            ["burpPath"] = e.Burp.Path,
            ["burpModified"] = e.Burp.Modified?.ToString("yyyy-MM-dd HH:mm"),
            ["burpError"] = e.Burp.Error,
            ["burpRunning"] = BurpRunning(),
            ["watchdog"] = s.Watchdog,
            ["autostart"] = Autostart.IsOn,
            ["startOnLaunch"] = s.StartProxyOnLaunch,
            ["legacyStartup"] = Autostart.HasLegacy,
            ["nextRestart"] = e.NextRestartUtc?.ToString("o"),
            ["gaveUp"] = e.GaveUp,
            ["lastFailure"] = e.LastFailure,
            ["settingsPath"] = Settings.FilePath,
            ["version"] = Program.VersionText,
        };
    }

    private static DateTime _burpAt; private static bool _burpUp;
    /// <summary>Is Burp up? (rules added while it runs reach the JSON only when it exits.) Cached 5 s.</summary>
    private static bool BurpRunning()
    {
        if (DateTime.UtcNow - _burpAt < TimeSpan.FromSeconds(5)) return _burpUp;
        _burpAt = DateTime.UtcNow;
        try
        {
            _burpUp = System.Diagnostics.Process.GetProcesses().Any(p =>
            {
                try { var n = p.ProcessName; return n.StartsWith("BurpSuite", StringComparison.OrdinalIgnoreCase) || n.StartsWith("burpsuite", StringComparison.OrdinalIgnoreCase); }
                catch { return false; } finally { p.Dispose(); }
            });
        }
        catch { _burpUp = false; }
        return _burpUp;
    }

    public static JsonArray LinesJson(IEnumerable<LogLine> lines)
    {
        var a = new JsonArray();
        foreach (var l in lines) a.Add(new JsonObject { ["t"] = l.Time, ["k"] = l.Kind, ["m"] = l.Msg, ["h"] = l.Host });
        return a;
    }
}
