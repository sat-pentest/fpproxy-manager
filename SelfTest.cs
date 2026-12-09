using System.Text.Json;

namespace FpProxyManager;

/// <summary>--selftest: checks against the real formats (proxy.go log strings, pentest.yaml, Burp JSON).</summary>
internal static class SelfTest
{
    private static int _pass, _fail;

    public static int Run()
    {
        _pass = _fail = 0;
        Console.WriteLine($"FpProxyManager {Program.VersionText} selftest");

        // --- log lines: the exact Printf formats in proxy/proxy.go
        var c = LogLine.Parse("2026/12/08 13:31:02 CONNECT www.example.com:443  proto=h2 preset=chrome upstream=direct");
        Eq("conn kind", "conn", c.Kind); Eq("conn host", "www.example.com", c.Host); Eq("conn proto", "h2", c.Proto); Eq("conn time", "13:31:02", c.Time);
        var c1 = LogLine.Parse("2026/12/08 13:31:03 CONNECT api.example.com:8443  proto=http/1.1 preset=chrome upstream=direct");
        Eq("conn h1 proto", "http/1.1", c1.Proto); Eq("conn port stripped", "api.example.com", c1.Host);
        var e1 = LogLine.Parse("2026/12/08 13:31:09 h2 roundtrip(api.example.net): stream error: stream ID 7; INTERNAL_ERROR");
        Eq("roundtrip kind", "err", e1.Kind); Eq("roundtrip host", "api.example.net", e1.Host);
        var e2 = LogLine.Parse("2026/12/08 13:31:09 dial(api.example.net:443) via upstream=direct: i/o timeout");
        Eq("dial kind", "err", e2.Kind); Eq("dial host", "api.example.net", e2.Host);
        Eq("handshake", "err", LogLine.Parse("2026/12/08 13:00:00 client handshake(x.com): EOF").Kind);
        Eq("cert", "err", LogLine.Parse("2026/12/08 13:00:00 cert(x.com): boom").Kind);
        Eq("fatal load config", "err", LogLine.Parse("2026/12/08 13:00:00 load config: open pentest.yaml: missing").Kind);
        Eq("listening", "info", LogLine.Parse("2026/12/08 13:25:13 listening on 127.0.0.1:8090  preset=chrome").Kind);
        Eq("warning", "warn", LogLine.Parse("2026/12/08 13:25:13 WARNING: proxy is listening on a non-loopback address").Kind);
        var pt = LogLine.Parse("2026/12/08 13:25:13 PASSTHROUGH cdn.x.net:443  upstream=direct");
        Eq("passthrough", "pass", pt.Kind); Eq("passthrough host", "cdn.x.net", pt.Host);
        var hp = LogLine.Parse("2026/12/08 13:25:13 HTTP  GET http://plain.example/a?b → 200");
        Eq("http", "http", hp.Kind); Eq("http host", "plain.example", hp.Host);
        Eq("no prefix", "info", LogLine.Parse("garbage without timestamp").Kind);

        // --- tail accounting: conn/err/h2 and truncate reset
        var tmp = Path.Combine(Path.GetTempPath(), $"fppm-selftest-{Environment.ProcessId}.log");
        try
        {
            File.WriteAllText(tmp, "2026/12/08 13:25:13 listening on 127.0.0.1:8090  preset=chrome\n" +
                                   "2026/12/08 13:31:02 CONNECT a.com:443  proto=h2 preset=chrome upstream=direct\n" +
                                   "2026/12/08 13:31:03 CONNECT a.com:443  proto=http/1.1 preset=chrome upstream=direct\n" +
                                   "2026/12/08 13:31:04 h2 roundtrip(a.com): context canceled\n" +
                                   "2026/12/08 13:31:05 CONNECT b.com:443  pro");          // partial line, no newline
            var t = new LogTail(); t.Reset(tmp);
            var first = t.Poll(out _);
            Eq("tail lines (partial held back)", 4, first.Count);
            Eq("tail conn", 2, t.Conn); Eq("tail err", 1, t.Err); Eq("tail h2", 1, t.H2);
            Eq("host a.com n", 2, t.Hosts["a.com"].N); Eq("host a.com e", 1, t.Hosts["a.com"].E);
            File.AppendAllText(tmp, "to=h2 preset=chrome upstream=direct\n");
            var more = t.Poll(out var r1);
            Eq("partial completed", 1, more.Count); Eq("partial host", "b.com", more[0].Host); Eq("no reset on append", false, r1);
            File.WriteAllText(tmp, "2026/12/08 14:00:00 listening on 127.0.0.1:8090  preset=chrome\n");
            t.Poll(out var r2);
            Eq("truncate → reset", true, r2); Eq("reset clears conn", 0, t.Conn);
        }
        finally { try { File.Delete(tmp); } catch { } }

        // --- pentest.yaml (the real file's shape: comments, quoted values, tls.preset nested)
        var y = YamlInfo.Parse("# comment\nlisten: \"127.0.0.1:8090\"\nmgmt_listen: \"\"\nca_cert: \"ca.crt\"\ntls:\n  preset: \"chrome\"\nhttp:\n  user_agent: \"\"        # keep\n  preset: \"nope\"\n");
        Eq("yaml listen", "127.0.0.1:8090", y.Listen); Eq("yaml host", "127.0.0.1", y.Host); Eq("yaml port", 8090, y.Port);
        Eq("yaml preset (tls only)", "chrome", y.Preset); Eq("yaml mgmt", "", y.MgmtListen);
        Eq("yaml other port", 9100, YamlInfo.Parse("listen: 127.0.0.1:9100 # x").Port);
        Eq("yaml default", "127.0.0.1:8090", YamlInfo.Parse("").Listen);

        // --- Burp JSON: confirmed path + tolerant field names + port as string
        var burp = JsonDocument.Parse("""
        {"user_options":{"connections":{"upstream_proxy":{"servers":[
          {"destination_host":"*.example.com","proxy_host":"127.0.0.1","proxy_port":8090,"enabled":true,"authentication_type":"none"},
          {"destination_host":"*.example.org","proxy_host":"localhost","proxy_port":"8090","enabled":false},
          {"destination_host":"*","proxy_host":"10.0.0.5","proxy_port":3128,"enabled":true}]}}},
         "project_options":{"connections":{"upstream_proxy":{"servers":[{"destination":"*.example.net","server":"127.0.0.1","port":8090}],"use_user_options":false}}}}
        """).RootElement;
        var rules = BurpRules.Parse(burp);
        Eq("burp total", 4, rules.Count);
        var res = new BurpRulesResult("x", null, rules, null);
        var to = res.To("127.0.0.1", 8090).ToList();
        Eq("burp → 8090 (localhost ≡ 127.0.0.1)", 3, to.Count);
        Eq("burp disabled kept", false, to.Single(r => r.Dest == "*.example.org").Enabled);
        Eq("burp project scope", "project", to.Single(r => r.Dest == "*.example.net").Scope);
        Eq("burp empty servers", 0, BurpRules.Parse(JsonDocument.Parse("""{"user_options":{"connections":{"upstream_proxy":{"servers":[]}}}}""").RootElement).Count);
        Eq("burp garbage root", 0, BurpRules.Parse(JsonDocument.Parse("[1,2]").RootElement).Count);

        // --- helpers
        Eq("samepath case", true, Engine.SamePath(@"D:\A\b.exe", @"d:\a\B.EXE"));
        Eq("samepath dotdot", true, Engine.SamePath(@"D:\A\x\..\b.exe", @"D:\A\b.exe"));
        Eq("sha short", "87d01de4…c2a9", Integrity.Short("87d01de4aaaaaaaaaaaaaaaaaaaac2a9"));

        // --- embedded UI: every file the page asks for must resolve (logical names carry backslashes)
        Eq("ui index.html", true, UiResource.Open("index.html") != null);
        foreach (var f in new[] { "IBMPlexSansKR-Regular.ttf", "IBMPlexSansKR-Medium.ttf", "IBMPlexSansKR-SemiBold.ttf", "NotoSansKR-Regular.ttf", "NotoSansKR-Medium.ttf", "NotoSansKR-SemiBold.ttf",
                                  "IBMPlexMono-Regular.ttf", "IBMPlexMono-Medium.ttf", "IBMPlexMono-SemiBold.ttf", "IBMPlexMono-Bold.ttf" })
            Eq("ui font " + f, true, UiResource.Open("fonts/" + f) != null);

        // --- live probes (read-only): the port table and the configured tree
        var s = Settings.Load();
        Console.WriteLine($"  · root={s.Root ?? "(미설정)"}  exe={(s.ExePath != null && File.Exists(s.ExePath) ? "ok" : "missing")}");
        Eq("port table readable", true, PortProbe.FindPid("127.0.0.1", 1) >= 0);

        Console.WriteLine($"{_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    private static void Eq<T>(string name, T want, T got)
    {
        if (EqualityComparer<T>.Default.Equals(want, got)) { _pass++; return; }
        _fail++;
        Console.WriteLine($"  FAIL {name}: want «{want}» got «{got}»");
    }
}
