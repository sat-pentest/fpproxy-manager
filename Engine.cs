using Microsoft.Win32;

namespace FpProxyManager;

internal enum ProxyState { Unconfigured, Stopped, Starting, Running, HashMismatch, Foreign }

/// <summary>
/// The one place that decides what the proxy is doing and acts on it. GUI, tray and CLI all go
/// through here. Verdicts come from the listener's owner (port → PID → image path → SHA-256),
/// never from a remembered PID, because the PID changes on every restart.
/// </summary>
internal sealed class Engine
{
    public Settings S { get; }
    public LogTail Tail { get; } = new();

    public ProxyState State { get; private set; } = ProxyState.Unconfigured;
    public YamlInfo Yaml { get; private set; } = YamlInfo.Parse("");
    public PortProbe.Owner? Owner { get; private set; }
    public string? Sha { get; private set; }
    public BurpRulesResult Burp { get; private set; } = new(null, null, new(), null);
    public string? LastFailure { get; private set; }

    /// <summary>Raised after every refresh that changed something worth repainting.</summary>
    public event Action? Changed;
    /// <summary>Raised for manager-level events (watchdog, start failure) the tray may balloon.</summary>
    public event Action<string, string>? Notice;   // (level, text)

    private bool _userStopped;
    private DateTime _startingUntil;
    private readonly List<DateTime> _restarts = new();
    private DateTime? _nextRestart;
    private int _backoffIdx;
    private DateTime _runningSince = DateTime.MaxValue;
    private bool _gaveUp;
    private string _lastSig = "";
    private DateTime _burpMtime;

    private static readonly int[] Backoff = { 2, 5, 15 };

    // Stop/restart intent shared across processes: a CLI --stop must not be undone by the tray
    // instance's watchdog, and a CLI --restart's brief gap must not be counted as a crash.
    private static string IntentFile => Path.Combine(Settings.DataDir, "intent");
    private static void WriteIntent(string v) { try { Directory.CreateDirectory(Settings.DataDir); File.WriteAllText(IntentFile, v); } catch { } }
    private static void ClearIntent() { try { File.Delete(IntentFile); } catch { } }
    /// <summary>"stop" (until someone starts it) or "restart" (for 20 s), else null.</summary>
    private static string? ReadIntent()
    {
        try
        {
            if (!File.Exists(IntentFile)) return null;
            var v = File.ReadAllText(IntentFile).Trim();
            if (v == "restart" && DateTime.UtcNow - File.GetLastWriteTimeUtc(IntentFile) > TimeSpan.FromSeconds(20)) return null;
            return v is "stop" or "restart" ? v : null;
        }
        catch { return null; }
    }

    public Engine(Settings s)
    {
        S = s;
        Tail.Reset(S.StderrPath);
    }

    // ================================================================== refresh

    /// <summary>Probe the port and classify. Cheap (~ms); the SHA is cached on size+mtime.</summary>
    public void Refresh()
    {
        Yaml = YamlInfo.Read(S.ConfigPath);
        var prev = State;
        State = Classify(out var owner, out var sha);
        Owner = owner; Sha = sha;

        // Burp rules: re-read only when the file changed.
        var bp = S.BurpConfigPath ?? BurpRules.DefaultPath();
        var mt = bp != null && File.Exists(bp) ? File.GetLastWriteTimeUtc(bp) : DateTime.MinValue;
        if (bp != Burp.Path || mt != _burpMtime) { Burp = BurpRules.Load(bp); _burpMtime = mt; }

        Watchdog(prev);

        var sig = $"{State}|{owner?.Pid}|{sha}|{S.ExpectedSha256}|{Burp.Path}|{_burpMtime.Ticks}|{_nextRestart}|{_gaveUp}|{S.Watchdog}|{Autostart.IsOn}|{S.StartProxyOnLaunch}|{S.Root}";
        if (sig != _lastSig) { _lastSig = sig; Changed?.Invoke(); }
    }

    private ProxyState Classify(out PortProbe.Owner? owner, out string? sha)
    {
        owner = null; sha = null;
        if (S.ExePath is null || !File.Exists(S.ExePath)) return ProxyState.Unconfigured;
        sha = Integrity.Sha256(S.ExePath);
        if (S.ExpectedSha256 is null && sha != null) { S.ExpectedSha256 = sha; TrySave(); Log("pin", $"SHA-256 최초 등록 {Integrity.Short(sha)}"); }

        owner = PortProbe.Find(Yaml.Host, Yaml.Port);
        if (owner is null) return DateTime.UtcNow < _startingUntil ? ProxyState.Starting : ProxyState.Stopped;
        if (owner.Path is null || !SamePath(owner.Path, S.ExePath)) return ProxyState.Foreign;
        return sha != null && !string.Equals(sha, S.ExpectedSha256, StringComparison.OrdinalIgnoreCase)
            ? ProxyState.HashMismatch : ProxyState.Running;
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    public bool IsUp => State is ProxyState.Running or ProxyState.HashMismatch;

    // ================================================================== commands

    /// <summary>Start the registered exe. Throws with a user-facing reason on failure.</summary>
    public void Start(string why = "사용자")
    {
        Refresh();
        switch (State)
        {
            case ProxyState.Unconfigured: throw new InvalidOperationException("fp-proxy 폴더가 설정되지 않았거나 실행 파일이 없습니다.");
            case ProxyState.Running or ProxyState.HashMismatch: return;
            case ProxyState.Foreign: throw new InvalidOperationException($"포트 {Yaml.Port}를 다른 프로세스(PID {Owner?.Pid} · {Path.GetFileName(Owner?.Path ?? "?")})가 쓰고 있습니다.");
        }
        _userStopped = false; _gaveUp = false; LastFailure = null;
        Log("start", $"{why} → CreateProcess {S.ExeRel} -config {S.Config}");
        _startingUntil = DateTime.UtcNow.AddSeconds(8);
        int pid;
        try { pid = ProxyProcess.Launch(S.ExePath!, S.WorkDir!, S.Config, S.StdoutPath!, S.StderrPath!); }
        catch (Exception ex) { _startingUntil = default; Fail(ex.Message); throw; }

        // Wait for the listener (the proxy loads its CA and dialer first).
        var until = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < until)
        {
            Thread.Sleep(150);
            if (PortProbe.FindPid(Yaml.Host, Yaml.Port) == pid) { _startingUntil = default; ClearIntent(); Log("start", $"PID {pid} LISTEN {Yaml.Listen}"); Refresh(); return; }
            if (!ProxyProcess.IsAlive(pid)) break;
        }
        _startingUntil = default;
        var reason = TailOfStderr() ?? "listen 확인 전에 종료됨";
        if (ProxyProcess.IsAlive(pid)) { ProxyProcess.Kill(pid); reason = "8초 안에 LISTEN 되지 않음 · " + reason; }
        Fail(reason);
        Refresh();
        throw new InvalidOperationException("기동 실패: " + reason);
    }

    /// <summary>Stop every process running the registered exe. Never touches a foreign listener.</summary>
    public int Stop(string why = "사용자", bool user = true)
    {
        if (user) { _userStopped = true; _nextRestart = null; }
        WriteIntent(user ? "stop" : "restart");
        if (S.ExePath is null) return 0;
        var pids = ProxyProcess.PidsOf(S.ExePath);
        foreach (var pid in pids) ProxyProcess.Kill(pid);
        Log("stop", $"{why} → PID {string.Join(",", pids)} 종료");
        Refresh();
        return pids.Count;
    }

    public void Restart()
    {
        Stop("재시작", user: false);
        _userStopped = false;
        Start("재시작");
    }

    /// <summary>Kill the foreign listener the user confirmed, then start ours.</summary>
    public void KillForeignAndStart(int pid)
    {
        Refresh();
        if (State != ProxyState.Foreign || Owner?.Pid != pid) throw new InvalidOperationException("점유 프로세스가 바뀌었습니다. 다시 확인해 주세요.");
        Log("foreign", $"사용자 확인 → PID {pid} ({Owner.Path}) 종료");
        ProxyProcess.Kill(pid);
        Start("점유 해제 후");
    }

    public void Rehash()
    {
        var sha = Integrity.Sha256(S.ExePath);
        if (sha is null) return;
        Log("pin", $"SHA-256 재등록 {Integrity.Short(S.ExpectedSha256)} → {Integrity.Short(sha)}");
        S.ExpectedSha256 = sha; TrySave(); Refresh();
    }

    // ================================================================== watchdog

    private void Watchdog(ProxyState prev)
    {
        var now = DateTime.UtcNow;
        if (IsUp)
        {
            if (_runningSince == DateTime.MaxValue) _runningSince = now;
            _userStopped = false; _gaveUp = false;      // up again (maybe started by another instance): stop intent consumed
            if (now - _runningSince > TimeSpan.FromSeconds(60)) { _backoffIdx = 0; _restarts.Clear(); }
            _nextRestart = null;
            return;
        }
        _runningSince = DateTime.MaxValue;

        bool died = (prev is ProxyState.Running or ProxyState.HashMismatch) && State == ProxyState.Stopped;
        if (died && !_userStopped)
        {
            var intent = ReadIntent();
            if (intent == "stop") { _userStopped = true; Log("watchdog", "다른 인스턴스에서 정지함 → 재기동 안 함"); return; }
            if (intent == "restart") { Log("watchdog", "다른 인스턴스가 재시작 중 → 대기"); return; }
            var last = Tail.LastError?.Msg;
            Log("watchdog", "프록시 종료 감지" + (last != null ? " · 마지막 오류: " + last : ""));
            if (S.Watchdog && !_gaveUp) Schedule(now);
            else Notice?.Invoke("warn", "프록시가 종료되었습니다" + (S.Watchdog ? "" : " (watchdog 꺼짐)"));
        }

        if (_nextRestart is { } at && now >= at && State == ProxyState.Stopped && !_userStopped)
        {
            _nextRestart = null;
            if (ReadIntent() == "stop") { _userStopped = true; Log("watchdog", "예약 취소 · 다른 인스턴스에서 정지함"); return; }
            _backoffIdx++;
            _restarts.Add(now);
            try { Start($"watchdog({_restarts.Count}회)"); Notice?.Invoke("info", "watchdog: 프록시를 다시 띄웠습니다"); }
            catch (Exception ex) { Log("watchdog", "재기동 실패: " + ex.Message); Schedule(now); }
        }
    }

    private void Schedule(DateTime now)
    {
        _restarts.RemoveAll(t => now - t > TimeSpan.FromMinutes(5));
        if (_restarts.Count >= 3)
        {
            _gaveUp = true; _nextRestart = null;
            var why = LastFailure ?? Tail.LastError?.Msg ?? "원인 미상";
            Log("watchdog", "5분 안에 3회 실패 → 포기 · " + why);
            Notice?.Invoke("error", "watchdog 포기: 5분 안에 3회 실패\n" + why);
            return;
        }
        int sec = Backoff[Math.Min(_backoffIdx, Backoff.Length - 1)];
        _nextRestart = now.AddSeconds(sec);
        Log("watchdog", $"{sec}초 뒤 재기동 예약");
    }

    public DateTime? NextRestartUtc => _nextRestart;
    public bool GaveUp => _gaveUp;

    // ================================================================== helpers

    private void Fail(string reason) { LastFailure = reason; Log("fail", reason); }

    private string? TailOfStderr()
    {
        try
        {
            if (S.StderrPath is null || !File.Exists(S.StderrPath)) return null;
            using var fs = new FileStream(S.StderrPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            return sr.ReadToEnd().Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        }
        catch { return null; }
    }

    public void TrySave() { try { S.Save(); } catch { } }

    private static readonly object LogLock = new();
    public static void Log(string tag, string msg)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Settings.DataDir);
                var path = Path.Combine(Settings.DataDir, "manager.log");
                if (File.Exists(path) && new FileInfo(path).Length > 1 << 20) File.Move(path, path + ".1", overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{tag}] {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

/// <summary>Logon autostart via HKCU Run (no admin), plus migration off the old Startup shortcut.</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "FpProxyManager";

    public static string Command => $"\"{Environment.ProcessPath}\" --tray --start";

    public static bool IsOn
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(Name) is string v && v.Contains(Path.GetFileName(Environment.ProcessPath ?? "FpProxyManager.exe"), StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(Name, Command); else k.DeleteValue(Name, false);
        Engine.Log("autostart", on ? "HKCU Run 등록 " + Command : "HKCU Run 해제");
    }

    public static string LegacyLnk => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "impersonate-proxy.lnk");
    public static bool HasLegacy => File.Exists(LegacyLnk);

    /// <summary>Move the old shortcut aside (not deleted) and register ourselves instead.</summary>
    public static string MigrateLegacy()
    {
        var dir = Path.Combine(Settings.DataDir, "backup");
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, $"impersonate-proxy.{DateTime.Now:yyyyMMdd-HHmmss}.lnk");
        if (HasLegacy) File.Move(LegacyLnk, dest);
        Set(true);
        Engine.Log("autostart", $"Startup 바로가기 이동 → {dest}");
        return dest;
    }
}
