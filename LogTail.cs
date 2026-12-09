using System.Text;
using System.Text.RegularExpressions;

namespace FpProxyManager;

/// <summary>One stderr.log line, classified. Kind: conn · pass · http · err · warn · info.</summary>
internal sealed record LogLine(string Time, string Kind, string Msg, string? Host, string? Proto)
{
    // Go's log package prefix: "2006/01/02 15:04:05 "
    private static readonly Regex Prefix = new(@"^(\d{4}/\d{2}/\d{2}) (\d{2}:\d{2}:\d{2}) (.*)$", RegexOptions.Compiled);
    private static readonly Regex Connect = new(@"^CONNECT (\S+)\s+proto=(\S+)", RegexOptions.Compiled);
    private static readonly Regex Pass = new(@"^PASSTHROUGH (\S+)", RegexOptions.Compiled);
    private static readonly Regex Http = new(@"^HTTP\s+\S+\s+(\S+)", RegexOptions.Compiled);
    // proxy.go error forms: h2 roundtrip(host) · h2 dial(host) · h1 dial for upgrade(host) · dial(addr) via … · client handshake(host) · cert(host)
    private static readonly Regex Err = new(@"^(h2 roundtrip|h2 dial|h1 dial for upgrade|dial|client handshake|cert)\(([^)]*)\)", RegexOptions.Compiled);

    public static LogLine Parse(string raw)
    {
        string time = "", msg = raw;
        var m = Prefix.Match(raw);
        if (m.Success) { time = m.Groups[2].Value; msg = m.Groups[3].Value; }

        if ((m = Connect.Match(msg)).Success) return new(time, "conn", msg, HostOf(m.Groups[1].Value), m.Groups[2].Value);
        if ((m = Pass.Match(msg)).Success) return new(time, "pass", msg, HostOf(m.Groups[1].Value), "passthrough");
        if ((m = Http.Match(msg)).Success) return new(time, "http", msg, HostOfUrl(m.Groups[1].Value), "http/1.1");
        if ((m = Err.Match(msg)).Success) return new(time, "err", msg, HostOf(m.Groups[2].Value), null);
        if (msg.StartsWith("WARNING", StringComparison.Ordinal)) return new(time, "warn", msg, null, null);
        if (msg.StartsWith("accept:") || msg.StartsWith("load config") || msg.StartsWith("load CA") || msg.StartsWith("init "))
            return new(time, "err", msg, null, null);
        return new(time, "info", msg, null, null);
    }

    private static string HostOf(string hostPort)
    {
        if (hostPort.StartsWith('[')) { int e = hostPort.IndexOf(']'); return e > 0 ? hostPort[1..e] : hostPort; }
        int c = hostPort.LastIndexOf(':');
        return c > 0 ? hostPort[..c] : hostPort;
    }

    private static string? HostOfUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : null;
}

internal sealed class HostStat
{
    public string Host = "";
    public int N, E, H2;
    public string Last = "";
}

/// <summary>
/// Polls stderr.log by size (a FileSystemWatcher misses appends from another process's open handle).
/// A shrink means the proxy restarted and the file was truncated: start over and reset the stats.
/// </summary>
internal sealed class LogTail
{
    private const int Keep = 2000;
    private const long MaxInitial = 8L << 20;   // first read: at most the last 8 MB

    private string? _path;
    private long _offset;
    private string _partial = "";
    private readonly LinkedList<LogLine> _ring = new();
    public readonly Dictionary<string, HostStat> Hosts = new(StringComparer.OrdinalIgnoreCase);
    public int Conn, Err, H2;
    public int Generation { get; private set; }
    public LogLine? LastError { get; private set; }

    public IEnumerable<LogLine> Lines => _ring;

    public void Reset(string? path)
    {
        _path = path; _offset = 0; _partial = "";
        _ring.Clear(); Hosts.Clear(); Conn = Err = H2 = 0; LastError = null;
        Generation++;
    }

    /// <summary>Read what was appended since last time. <paramref name="reset"/> is true when everything restarted.</summary>
    public List<LogLine> Poll(out bool reset)
    {
        reset = false;
        var fresh = new List<LogLine>();
        if (_path is null || !File.Exists(_path)) return fresh;
        long len;
        try { len = new FileInfo(_path).Length; } catch { return fresh; }
        if (len < _offset) { Reset(_path); reset = true; }
        if (len == _offset) return fresh;

        try
        {
            using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            bool skipFirst = false;
            if (_offset == 0 && len > MaxInitial) { _offset = len - MaxInitial; skipFirst = true; }
            fs.Seek(_offset, SeekOrigin.Begin);
            var buf = new byte[len - _offset];
            int read = 0, n;
            while (read < buf.Length && (n = fs.Read(buf, read, buf.Length - read)) > 0) read += n;
            _offset += read;
            var text = _partial + Encoding.UTF8.GetString(buf, 0, read);
            int lastNl = text.LastIndexOf('\n');
            if (lastNl < 0) { _partial = text; return fresh; }
            _partial = text[(lastNl + 1)..];
            var lines = text[..lastNl].Split('\n');
            for (int i = skipFirst ? 1 : 0; i < lines.Length; i++)
            {
                var l = lines[i].TrimEnd('\r');
                if (l.Length == 0) continue;
                var ll = LogLine.Parse(l);
                Account(ll);
                fresh.Add(ll);
            }
        }
        catch (IOException) { }
        return fresh;
    }

    private void Account(LogLine l)
    {
        _ring.AddLast(l);
        if (_ring.Count > Keep) _ring.RemoveFirst();
        if (l.Kind == "err") { Err++; LastError = l; }
        if (l.Host is null) return;
        if (!Hosts.TryGetValue(l.Host, out var h)) Hosts[l.Host] = h = new HostStat { Host = l.Host };
        h.Last = l.Time;
        if (l.Kind == "err") { h.E++; return; }
        if (l.Kind is "conn" or "pass" or "http")
        {
            h.N++; Conn++;
            if (l.Proto == "h2") { h.H2++; H2++; }
        }
    }
}
