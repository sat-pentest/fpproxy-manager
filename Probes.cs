using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FpProxyManager;

/// <summary>The three keys the manager needs from pentest.yaml, read line by line (no YAML library).</summary>
internal sealed record YamlInfo(string Listen, string Preset, string MgmtListen)
{
    public string Host => Listen.Contains(':') ? Listen[..Listen.LastIndexOf(':')] : "127.0.0.1";
    public int Port => int.TryParse(Listen[(Listen.LastIndexOf(':') + 1)..], out var p) ? p : 8090;

    public static YamlInfo Read(string? path)
    {
        try { return Parse(path != null && File.Exists(path) ? File.ReadAllText(path) : ""); }
        catch { return Parse(""); }
    }

    public static YamlInfo Parse(string text)
    {
        string listen = "127.0.0.1:8090", preset = "chrome", mgmt = "";
        string section = "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var hash = IndexOfComment(line);
            if (hash >= 0) line = line[..hash];
            if (line.Trim().Length == 0) continue;
            bool top = !char.IsWhiteSpace(line[0]);
            var m = Regex.Match(line, @"^\s*([A-Za-z_]+)\s*:\s*(.*)$");
            if (!m.Success) continue;
            string key = m.Groups[1].Value, val = Unquote(m.Groups[2].Value.Trim());
            if (top) section = val.Length == 0 ? key : "";
            if (top && key == "listen") listen = val;
            else if (top && key == "mgmt_listen") mgmt = val;
            else if (!top && section == "tls" && key == "preset") preset = val;
        }
        return new YamlInfo(listen, preset, mgmt);
    }

    private static int IndexOfComment(string s)
    {
        bool inQ = false;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '"') inQ = !inQ;
            else if (s[i] == '#' && !inQ && (i == 0 || char.IsWhiteSpace(s[i - 1]))) return i;
        }
        return -1;
    }

    private static string Unquote(string v) =>
        v.Length >= 2 && (v[0] == '"' && v[^1] == '"' || v[0] == '\'' && v[^1] == '\'') ? v[1..^1] : v;
}

/// <summary>Who listens on a TCP port: GetExtendedTcpTable(LISTENER) → PID → full image path.</summary>
internal static class PortProbe
{
    public sealed record Owner(int Pid, string? Path, DateTime? Started);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, uint reserved);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder buf, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(IntPtr h, out long creation, out long exit, out long kernel, out long user);

    private const int AF_INET = 2, TCP_TABLE_OWNER_PID_LISTENER = 3;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    /// <summary>Listener on <paramref name="port"/> bound to <paramref name="host"/> or 0.0.0.0; null if none.</summary>
    public static Owner? Find(string host, int port)
    {
        int pid = FindPid(host, port);
        return pid <= 0 ? null : new Owner(pid, ImagePath(pid), StartTime(pid));
    }

    public static int FindPid(string host, int port)
    {
        IPAddress.TryParse(host == "localhost" ? "127.0.0.1" : host, out var want);
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0);
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0) != 0) return -1;
            int n = Marshal.ReadInt32(buf);
            for (int i = 0; i < n; i++)
            {
                // MIB_TCPROW_OWNER_PID: state, localAddr, localPort, remoteAddr, remotePort, pid (6 × DWORD)
                var row = buf + 4 + i * 24;
                uint addr = (uint)Marshal.ReadInt32(row, 4);
                int rawPort = Marshal.ReadInt32(row, 8);
                int p = ((rawPort & 0xFF) << 8) | ((rawPort >> 8) & 0xFF);
                if (p != port) continue;
                var ip = new IPAddress(addr);
                if (want == null || ip.Equals(want) || ip.Equals(IPAddress.Any)) return Marshal.ReadInt32(row, 20);
            }
            return 0;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public static string? ImagePath(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024); int len = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref len) ? sb.ToString(0, len) : null;
        }
        finally { CloseHandle(h); }
    }

    public static DateTime? StartTime(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try { return GetProcessTimes(h, out var c, out _, out _, out _) ? DateTime.FromFileTime(c) : null; }
        finally { CloseHandle(h); }
    }
}

/// <summary>SHA-256 of the proxy exe, cached on (path, size, mtime) so the 2 s poll never re-hashes 14 MB.</summary>
internal static class Integrity
{
    private static (string path, long len, DateTime mtime, string hash)? _cache;

    public static string? Sha256(string? path)
    {
        if (path is null || !File.Exists(path)) return null;
        var fi = new FileInfo(path);
        if (_cache is { } c && c.path.Equals(path, StringComparison.OrdinalIgnoreCase) && c.len == fi.Length && c.mtime == fi.LastWriteTimeUtc)
            return c.hash;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var hash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
            _cache = (path, fi.Length, fi.LastWriteTimeUtc, hash);
            return hash;
        }
        catch { return null; }
    }

    public static string Short(string? h) => string.IsNullOrEmpty(h) || h.Length < 12 ? h ?? "—" : $"{h[..8]}…{h[^4..]}";
}
