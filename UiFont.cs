using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace FpProxyManager;

/// <summary>
/// The page's face (Noto Sans KR, static weights) for the GDI side (tray menu). The TTFs ship inside the exe;
/// they are copied once to %LocalAppData%\FpProxyManager\fonts and loaded process-private:
/// AddFontResourceEx(FR_PRIVATE) for GDI text (ToolStrip draws with TextRenderer) and a
/// PrivateFontCollection for the GDI+ Font objects. Nothing is installed system-wide.
/// Falls back to the system menu font if anything fails.
/// </summary>
internal static class UiFont
{
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern int AddFontResourceEx(string name, uint fl, IntPtr res);
    private const uint FR_PRIVATE = 0x10;

    private static readonly PrivateFontCollection Pfc = new();
    private static FontFamily? _regular, _semi;
    private static bool _loaded;

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            var dir = Path.Combine(Settings.DataDir, "fonts");
            Directory.CreateDirectory(dir);
            foreach (var name in new[] { "NotoSansKR-Regular.ttf", "NotoSansKR-SemiBold.ttf" })
            {
                using var src = UiResource.Open("fonts/" + name);
                if (src is null) continue;
                var path = Path.Combine(dir, name);
                if (!File.Exists(path) || new FileInfo(path).Length != src.Length)
                {
                    try { using var dst = File.Create(path); src.CopyTo(dst); } catch { /* locked by another instance: it is the same file */ }
                }
                if (!File.Exists(path)) continue;
                AddFontResourceEx(path, FR_PRIVATE, IntPtr.Zero);
                Pfc.AddFontFile(path);
            }
            // Each weight is its own GDI family ("Noto Sans KR", "Noto Sans KR SemiBold"), each with only a Regular style.
            _regular = Pfc.Families.FirstOrDefault(f => f.Name.Equals("Noto Sans KR", StringComparison.OrdinalIgnoreCase));
            _semi = Pfc.Families.FirstOrDefault(f => f.Name.Equals("Noto Sans KR SemiBold", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) { Engine.Log("font", "번들 폰트 로드 실패 → 시스템 폰트: " + ex.Message); }
    }

    public static Font Get(float size, bool semi = false)
    {
        Load();
        var fam = semi ? _semi ?? _regular : _regular ?? _semi;
        if (fam is null) return new Font(SystemFonts.MenuFont!.FontFamily, size, semi ? FontStyle.Bold : FontStyle.Regular);
        var style = fam.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold;
        // a missing semibold file still gets weight from synthetic bold on the regular face
        if (semi && _semi is null && fam.IsStyleAvailable(FontStyle.Bold)) style = FontStyle.Bold;
        return new Font(fam, size, style);
    }
}
