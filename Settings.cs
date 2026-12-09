using System.Text.Json;
using System.Text.Json.Serialization;

namespace FpProxyManager;

/// <summary>
/// Persisted at %LocalAppData%\FpProxyManager\settings.json — never next to the exe, so moving or
/// replacing the exe keeps it. Paths to the fp-proxy tree are discovered, not hard-coded.
/// </summary>
internal sealed class Settings
{
    public string? Root { get; set; }                       // fp-proxy folder (holds bin\ and run\imp\)
    public string ExeRel { get; set; } = @"bin\impersonate-proxy.exe";
    public string WorkRel { get; set; } = @"run\imp";
    public string Config { get; set; } = "pentest.yaml";
    public string? ExpectedSha256 { get; set; }             // pinned on first sight, re-pinned on request
    public bool Watchdog { get; set; } = true;
    public bool StartProxyOnLaunch { get; set; } = true;    // what --tray --start does at logon
    public string? BurpConfigPath { get; set; }             // null = newest %AppData%\BurpSuite\UserConfig*.json

    [JsonIgnore] public string? ExePath => Root is null ? null : Path.Combine(Root, ExeRel);
    [JsonIgnore] public string? WorkDir => Root is null ? null : Path.Combine(Root, WorkRel);
    [JsonIgnore] public string? ConfigPath => WorkDir is null ? null : Path.Combine(WorkDir, Config);
    [JsonIgnore] public string? StderrPath => WorkDir is null ? null : Path.Combine(WorkDir, "stderr.log");
    [JsonIgnore] public string? StdoutPath => WorkDir is null ? null : Path.Combine(WorkDir, "stdout.log");

    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FpProxyManager");
    public static string FilePath => Path.Combine(DataDir, "settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        Settings s;
        try { s = File.Exists(FilePath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch { s = new(); }
        if (s.Root is null || !Directory.Exists(s.Root)) s.Root = DetectRoot(AppContext.BaseDirectory, s.ExeRel);
        return s;
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>
    /// Look for a sibling "fp-proxy" folder (tools\FpProxyManager → tools\fp-proxy), walking up a few
    /// levels from where the exe runs. Returns null if nothing holds the expected exe.
    /// </summary>
    public static string? DetectRoot(string from, string exeRel)
    {
        var dir = new DirectoryInfo(Path.GetFullPath(from));
        for (int i = 0; i < 7 && dir != null; i++, dir = dir.Parent)
        {
            foreach (var cand in new[] { Path.Combine(dir.FullName, "fp-proxy"), dir.FullName })
                if (File.Exists(Path.Combine(cand, exeRel))) return cand;
        }
        return null;
    }
}
