using System.Text.Json;

namespace FpProxyManager;

internal sealed record UpstreamRule(string Dest, string ProxyHost, int ProxyPort, bool Enabled, string Scope);

internal sealed record BurpRulesResult(string? Path, DateTime? Modified, List<UpstreamRule> Rules, string? Error)
{
    public IEnumerable<UpstreamRule> To(string host, int port) => Rules.Where(r => r.ProxyPort == port && IsSameHost(r.ProxyHost, host));

    private static bool IsSameHost(string a, string b)
    {
        static string N(string s) => s.Trim().ToLowerInvariant() is "localhost" or "127.0.0.1" or "::1" ? "loopback" : s.Trim().ToLowerInvariant();
        return N(a) == N(b);
    }
}

/// <summary>
/// Read-only view of Burp's upstream proxy rules. Burp keeps them at
/// user_options.connections.upstream_proxy.servers (confirmed in UserConfig.json) and may also carry
/// project_options.connections.upstream_proxy.servers in a project export. Field names inside a server
/// entry are not confirmed yet (the on-disk list was empty), so several spellings are accepted.
/// Burp writes the file when it exits — rules added in a running Burp show up after that or via an export.
/// </summary>
internal static class BurpRules
{
    public static string? DefaultPath()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BurpSuite");
        if (!Directory.Exists(dir)) return null;
        return Directory.EnumerateFiles(dir, "UserConfig*.json")
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    public static BurpRulesResult Load(string? path)
    {
        if (path is null || !File.Exists(path)) return new(path, null, new(), path is null ? "Burp 설정 파일을 찾지 못함" : "파일 없음");
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            return new(path, File.GetLastWriteTime(path), Parse(doc.RootElement), null);
        }
        catch (Exception ex) { return new(path, File.Exists(path) ? File.GetLastWriteTime(path) : null, new(), "파싱 실패: " + ex.Message); }
    }

    public static List<UpstreamRule> Parse(JsonElement root)
    {
        var list = new List<UpstreamRule>();
        foreach (var (scope, key) in new[] { ("user", "user_options"), ("project", "project_options") })
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(key, out var opts)) continue;
            if (!opts.TryGetProperty("connections", out var conns) || !conns.TryGetProperty("upstream_proxy", out var up)) continue;
            if (!up.TryGetProperty("servers", out var servers) || servers.ValueKind != JsonValueKind.Array) continue;
            foreach (var s in servers.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.Object) continue;
                list.Add(new UpstreamRule(
                    Str(s, "destination_host", "destination", "host_pattern", "host") ?? "*",
                    Str(s, "proxy_host", "proxy_server", "server") ?? "",
                    Int(s, "proxy_port", "port"),
                    Bool(s, "enabled") ?? true,
                    scope));
            }
        }
        return list;
    }

    private static string? Str(JsonElement o, params string[] names)
    {
        foreach (var n in names)
            if (o.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString();
        return null;
    }

    private static int Int(JsonElement o, params string[] names)
    {
        foreach (var n in names)
        {
            if (!o.TryGetProperty(n, out var v)) continue;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
            if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out i)) return i;
        }
        return 0;
    }

    private static bool? Bool(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}
