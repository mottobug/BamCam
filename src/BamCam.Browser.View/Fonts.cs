using Avalonia.Platform;
using BamCam.App.Controls;
using BamCam.App.Services;
using SkiaSharp;

namespace BamCam.App;

/// <summary>
/// The fonts for text objects. The page has only Inter; browsers based on Chromium also hand over the installed fonts
/// when the user allows it. A font is fetched when a text needs it first; until then the text is drawn with Inter.
/// </summary>
public static class Fonts
{
    private static readonly Dictionary<string, List<LocalFont>> Installed = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<SKTypeface>> Loaded = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Loading = new(StringComparer.OrdinalIgnoreCase);
    private static List<SKTypeface>? _inter;

    /// <summary>A font has arrived: texts are drawn again.</summary>
    public static event Action? Changed;

    /// <summary>A text wants a font that is not there (once for each font).</summary>
    public static event Action<string>? Missing;
    private static readonly HashSet<string> Wanted = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>At the start the list of fonts may still come: only then it is known what is missing.</summary>
    private static bool _listRead;

    /// <summary>Inter lacks some signs of the interface: they are in a font of their own (SymbolFontTests draws it).</summary>
    public static Avalonia.Media.FontManagerOptions Options => new()
    {
        FontFallbacks = [new Avalonia.Media.FontFallback { FontFamily = new Avalonia.Media.FontFamily("avares://BamCam/Assets/Symbols.ttf#BamCam Symbols") }],
    };

    public static void Setup() => TextOutlines.FontSource = Face;

    /// <summary>Reads the list of the installed fonts. True when there is one.</summary>
    public static async Task<bool> ReadInstalled(bool ask)
    {
        var fonts = await BrowserHost.Current.Fonts(ask);
        var first = !_listRead;
        _listRead = true;
        if (fonts.Count == 0)
        {
            foreach (var family in first ? Wanted.ToList() : []) Missing?.Invoke(family);
            return false;
        }
        Installed.Clear();
        foreach (var group in fonts.GroupBy(f => f.Family, StringComparer.OrdinalIgnoreCase)) Installed[group.Key] = group.ToList();
        PropertyGrid.MoreFonts = Installed.Keys.ToList();
        foreach (var family in Wanted.Where(f => !Installed.ContainsKey(f))) Missing?.Invoke(family);
        TextOutlines.FontsChanged();
        Changed?.Invoke();
        return true;
    }

    private static SKTypeface? Face(string family, SKFontStyle style)
    {
        if (Loaded.TryGetValue(family, out var faces) && faces.Count > 0) return Nearest(faces, style);
        if (Installed.TryGetValue(family, out var installed) && Loading.Add(family)) _ = Load(family, installed);
        else if (!Installed.ContainsKey(family) && family is not ("" or "Inter") && Wanted.Add(family) && _listRead) Missing?.Invoke(family);
        _inter ??= AssetLoader.GetAssets(new Uri("avares://Avalonia.Fonts.Inter/Assets"), null)
            .Where(u => u.AbsolutePath.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase))
            .Select(u =>
            {
                using var stream = AssetLoader.Open(u);
                return SKTypeface.FromData(SKData.Create(stream));
            }).Where(t => t != null).ToList();
        return _inter.Count > 0 ? Nearest(_inter, style) : null;
    }

    private static SKTypeface Nearest(List<SKTypeface> faces, SKFontStyle style) => faces
        .OrderBy(f => (f.FontSlant != SKFontStyleSlant.Upright) == (style.Slant != SKFontStyleSlant.Upright) ? 0 : 1)
        .ThenBy(f => Math.Abs(f.FontWidth - style.Width)).ThenBy(f => Math.Abs(f.FontWeight - style.Weight)).First();

    private static async Task Load(string family, List<LocalFont> installed)
    {
        var faces = new List<SKTypeface>();
        foreach (var font in installed)
            if (await BrowserHost.Current.FontData(font) is { } data && SKTypeface.FromData(SKData.CreateCopy(data)) is { } face) faces.Add(face);
        if (faces.Count == 0) return;
        Loaded[family] = faces;
        TextOutlines.FontsChanged();
        Changed?.Invoke();
    }
}
