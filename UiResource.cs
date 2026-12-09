using System.Reflection;

namespace FpProxyManager;

/// <summary>
/// Embedded ui/** files. MSBuild's %(RecursiveDir) puts a backslash into the logical name
/// ("ui/fonts\x.ttf"), so names are normalised to forward slashes once and looked up from that map.
/// </summary>
internal static class UiResource
{
    private static readonly Assembly Asm = typeof(UiResource).Assembly;
    private static readonly Dictionary<string, string> Map =
        Asm.GetManifestResourceNames().ToDictionary(n => n.Replace('\\', '/'), n => n, StringComparer.OrdinalIgnoreCase);

    /// <summary>path relative to ui/, e.g. "fonts/IBMPlexMono-Regular.ttf". Null if not embedded.</summary>
    public static Stream? Open(string path)
    {
        var key = "ui/" + path.Replace('\\', '/').TrimStart('/');
        return Map.TryGetValue(key, out var real) ? Asm.GetManifestResourceStream(real) : null;
    }

    public static IEnumerable<string> Names => Map.Keys;
}
