using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;
using SkiaSharp;

namespace BamCam.App.Services;

/// <summary>Builds TrueType glyph outlines for text entities (closed polylines in drawing units).</summary>
public static class TextOutlines
{
    public static string DefaultFont { get; set; } = "Arial";

    /// <summary>Fonts from elsewhere than the system (the browser version has none of its own): the face for a family, or null.</summary>
    public static Func<string, SKFontStyle, SKTypeface?>? FontSource { get; set; }

    /// <summary>For texts of BamCam itself (print captions, dimensions).</summary>
    public static SKTypeface PlainFace => FontSource?.Invoke("", SKFontStyle.Normal) ?? SKTypeface.Default;

    private static SKTypeface Face(string family, SKFontStyle style) =>
        FontSource?.Invoke(family, style) ?? SKTypeface.FromFamilyName(family, style) ?? SKTypeface.Default;

    private static SKFontStyle Style(int weight, int stretch, bool italic) =>
        new(weight, stretch, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);

    /// <summary>
    /// The faces the font has, for the drop-down list of <see cref="TextEntity.FontStyle"/>: (value, name), the names as
    /// the font gives them (Regular, Italic, Bold, Light ...). The current face is always in the list.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> FaceChoices(string? font, string current)
    {
        var family = string.IsNullOrWhiteSpace(font) ? DefaultFont : font;
        var faces = new List<(int Weight, int Stretch, bool Italic, string Name)>();
        try
        {
            using var set = SKFontManager.Default.GetFontStyles(family);
            for (var i = 0; set != null && i < set.Count; i++)
            {
                using var style = set[i];
                faces.Add((style.Weight, style.Width, style.Slant != SKFontStyleSlant.Upright, set.GetStyleName(i) ?? ""));
            }
        }
        catch (Exception)
        {
            faces.Clear();
        }
        // A font the system does not list (or not by its faces): the four faces every font can be asked for.
        if (faces.Count == 0)
            faces = [(400, 5, false, ""), (400, 5, true, ""), (700, 5, false, ""), (700, 5, true, "")];
        var result = faces
            .OrderBy(f => Math.Abs(f.Stretch - 5)).ThenBy(f => f.Stretch).ThenBy(f => f.Weight).ThenBy(f => f.Italic)
            .Select(f => new KeyValuePair<string, string>($"{f.Weight},{f.Stretch},{(f.Italic ? 1 : 0)}",
                f.Name.Length > 0 ? Tr.T(f.Name) : FaceName(f.Weight, f.Stretch, f.Italic)))
            .DistinctBy(c => c.Key).ToList();
        if (result.All(c => c.Key != current))
        {
            var parts = current.Split(',');
            if (parts.Length == 3 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var s))
                result.Insert(0, new(current, FaceName(w, s, parts[2] == "1")));
        }
        return result;
    }

    /// <summary>A name for a face the font does not name: by its weight, width and slant (Bold Italic, Light, ...).</summary>
    public static string FaceName(int weight, int stretch, bool italic)
    {
        var w = weight switch
        {
            < 150 => "Thin", < 250 => "Extra Light", < 350 => "Light", < 450 => "Regular", < 550 => "Medium",
            < 650 => "Semi Bold", < 750 => "Bold", < 850 => "Extra Bold", _ => "Black",
        };
        var width = stretch switch { < 5 => "Condensed ", > 5 => "Expanded ", _ => "" };
        var name = width + (italic && w == "Regular" ? "Italic" : italic ? w + " Italic" : w);
        return Tr.T(name);
    }

    /// <summary>After <see cref="FontSource"/> has got another font.</summary>
    public static void FontsChanged() => Shaper.Clear();

    public static IEnumerable<Path2> Build(TextEntity t)
    {
        var result = new List<Path2>();
        if (string.IsNullOrEmpty(t.Text) || t.Height <= 0) return result;

        var family = string.IsNullOrWhiteSpace(t.Font) ? DefaultFont : t.Font;
        var typeface = Face(family, Style(t.Weight, t.Stretch, t.Italic));
        // Work at a fixed size for good flattening precision, then scale to the requested height.
        const float workSize = 200f;
        using var font = new SKPaint { Typeface = typeface, TextSize = workSize, IsAntialias = false };
        var scale = t.Height / workSize;
        var lines = t.Text.Replace("\r\n", "\n").Split('\n');
        var lineHeight = font.FontSpacing;
        var tol = Math.Max(0.5, workSize / 400.0);

        var shaper = Shaper.Get(family, t.Weight, t.Stretch, t.Italic, workSize);
        // Letter spacing in % of the text height: the height is the work size here.
        var spacing = (float)(workSize * t.LetterSpacing / 100);
        var perLine = new List<(List<List<Point2>> Contours, float Width)>();
        foreach (var line in lines)
        {
            if (shaper?.Shape(line, spacing) is { } shaped)
            {
                using var p = shaped.Path;
                perLine.Add((Contours(p, tol), shaped.Width));
                continue;
            }
            using var path = font.GetTextPath(line, 0, 0);
            var width = font.MeasureText(line);
            perLine.Add((Contours(path, tol), width));
        }
        var maxWidth = perLine.Count == 0 ? 0 : perLine.Max(l => l.Width);

        // Vertical alignment relative to the insertion point (bottom = first line's baseline).
        var totalHeight = lineHeight * (lines.Length - 1);
        var metrics = font.FontMetrics;
        double yShift = t.VerticalAlignment switch
        {
            TextVerticalAlignment.Top => metrics.Ascent,                  // ascent is negative in Skia
            TextVerticalAlignment.Center => (metrics.Ascent + totalHeight) / 2,
            _ => totalHeight,
        };

        for (var i = 0; i < perLine.Count; i++)
        {
            var (contours, width) = perLine[i];
            double xShift = t.HorizontalAlignment switch
            {
                TextAlignment.Center => -width / 2,
                TextAlignment.Right => -width,
                _ => 0,
            };
            _ = maxWidth;
            var y0 = i * lineHeight - yShift;
            foreach (var c in contours)
            {
                if (c.Count < 3) continue;
                var pts = c.Select(p => new Point2(
                    t.Position.X + (p.X + xShift) * scale,
                    t.Position.Y - (p.Y + y0) * scale)).ToList();
                result.Add(Path2.FromPoints(pts, closed: true, t.Position.Z));
            }
        }
        return result;
    }

    /// <summary>
    /// Sets a line of text with HarfBuzz (as word processors do): kerning, ligatures and the joining forms of script
    /// fonts, so that the letters of a handwriting font neither run into each other nor stand apart. Falls back to
    /// plain glyph advances (null) when the font data cannot be read. One per font and style, kept for the session
    /// (the font file is read once).
    /// </summary>
    private sealed class Shaper
    {
        private static readonly Dictionary<(string, int, int, bool, float), Shaper?> Cache = [];

        // Font data, face and typeface stay referenced for as long as the shaper lives.
        private readonly HarfBuzzSharp.Blob _blob;
        private readonly HarfBuzzSharp.Face _face;
        private readonly SKTypeface _typeface;
        private readonly HarfBuzzSharp.Font _hbFont;
        private readonly SKFont _font;
        private readonly float _scale;

        private Shaper(HarfBuzzSharp.Blob blob, HarfBuzzSharp.Face face, SKTypeface typeface, float size)
        {
            _blob = blob;
            _face = face;
            _typeface = typeface;
            _hbFont = new HarfBuzzSharp.Font(face);
            var upem = face.UnitsPerEm;
            _hbFont.SetScale(upem, upem);
            _scale = size / upem;
            _font = new SKFont(typeface, size) { Subpixel = true, LinearMetrics = true };
        }

        public static Shaper? Get(string family, int weight, int stretch, bool italic, float size)
        {
            lock (Cache)
            {
                var key = (family, weight, stretch, italic, size);
                if (!Cache.TryGetValue(key, out var shaper))
                {
                    // Its own typeface, kept alive with the shaper.
                    var typeface = Face(family, Style(weight, stretch, italic));
                    shaper = Create(typeface, size);
                    Cache[key] = shaper;
                }
                return shaper;
            }
        }

        public static void Clear()
        {
            lock (Cache) Cache.Clear();
        }

        private static Shaper? Create(SKTypeface typeface, float size)
        {
            try
            {
                using var asset = typeface.OpenStream(out var index);
                if (asset == null || asset.Length <= 0) return null;
                var length = asset.Length;
                var data = System.Runtime.InteropServices.Marshal.AllocCoTaskMem(length);
                if (asset.Read(data, length) != length)
                {
                    System.Runtime.InteropServices.Marshal.FreeCoTaskMem(data);
                    return null;
                }
                var blob = new HarfBuzzSharp.Blob(data, length, HarfBuzzSharp.MemoryMode.ReadOnly,
                    () => System.Runtime.InteropServices.Marshal.FreeCoTaskMem(data));
                var face = new HarfBuzzSharp.Face(blob, index);
                if (face.UnitsPerEm <= 0)
                {
                    face.Dispose();
                    blob.Dispose();
                    return null;
                }
                return new Shaper(blob, face, typeface, size);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The glyph outlines of one line from its baseline at the origin (Y down, as Skia), and its advance width.
        /// <paramref name="spacing"/> goes between the letters (clusters: a ligature or a letter with its accent stays together).
        /// </summary>
        public (SKPath Path, float Width)? Shape(string line, float spacing = 0)
        {
            lock (this) return ShapeLocked(line, spacing);
        }

        private (SKPath Path, float Width)? ShapeLocked(string line, float spacing)
        {
            var result = new SKPath();
            if (line.Length == 0) return (result, 0);
            using var buffer = new HarfBuzzSharp.Buffer();
            buffer.AddUtf16(line);
            buffer.GuessSegmentProperties();
            _hbFont.Shape(buffer);
            var infos = buffer.GlyphInfos;
            var positions = buffer.GlyphPositions;
            float x = 0, y = 0;
            for (var i = 0; i < infos.Length; i++)
            {
                if (i > 0 && infos[i].Cluster != infos[i - 1].Cluster) x += spacing;
                var pos = positions[i];
                using var glyph = _font.GetGlyphPath((ushort)infos[i].Codepoint);
                if (glyph != null && !glyph.IsEmpty)
                {
                    // HarfBuzz counts Y upwards, Skia downwards.
                    glyph.Transform(SKMatrix.CreateTranslation(x + pos.XOffset * _scale, y - pos.YOffset * _scale));
                    result.AddPath(glyph);
                }
                x += pos.XAdvance * _scale;
                y -= pos.YAdvance * _scale;
            }
            return (result, x);
        }
    }

    private static List<List<Point2>> Contours(SKPath path, double tol)
    {
        var contours = new List<List<Point2>>();
        List<Point2>? current = null;
        using var it = path.CreateRawIterator();
        var pts = new SKPoint[4];
        SKPathVerb verb;
        while ((verb = it.Next(pts)) != SKPathVerb.Done)
        {
            switch (verb)
            {
                case SKPathVerb.Move:
                    current = [new Point2(pts[0].X, pts[0].Y)];
                    contours.Add(current);
                    break;
                case SKPathVerb.Line:
                    current?.Add(new Point2(pts[1].X, pts[1].Y));
                    break;
                case SKPathVerb.Quad:
                case SKPathVerb.Conic:
                    if (current != null) Quad(current, pts[0], pts[1], pts[2], tol);
                    break;
                case SKPathVerb.Cubic:
                    if (current != null) Cubic(current, pts[0], pts[1], pts[2], pts[3], tol);
                    break;
                case SKPathVerb.Close:
                    if (current is { Count: > 1 } && current[0].AlmostEquals(current[^1], 1e-6)) current.RemoveAt(current.Count - 1);
                    current = null;
                    break;
            }
        }
        return contours;
    }

    private static int Steps(double length, double tol) => Math.Clamp((int)Math.Ceiling(Math.Sqrt(length / tol)), 2, 32);

    private static void Quad(List<Point2> c, SKPoint a, SKPoint b, SKPoint d, double tol)
    {
        var n = Steps(Dist(a, b) + Dist(b, d), tol);
        for (var i = 1; i <= n; i++)
        {
            var t = (double)i / n;
            var u = 1 - t;
            c.Add(new Point2(u * u * a.X + 2 * u * t * b.X + t * t * d.X, u * u * a.Y + 2 * u * t * b.Y + t * t * d.Y));
        }
    }

    private static void Cubic(List<Point2> c, SKPoint a, SKPoint b, SKPoint d, SKPoint e, double tol)
    {
        var n = Steps(Dist(a, b) + Dist(b, d) + Dist(d, e), tol);
        for (var i = 1; i <= n; i++)
        {
            var t = (double)i / n;
            var u = 1 - t;
            c.Add(new Point2(
                u * u * u * a.X + 3 * u * u * t * b.X + 3 * u * t * t * d.X + t * t * t * e.X,
                u * u * u * a.Y + 3 * u * u * t * b.Y + 3 * u * t * t * d.Y + t * t * t * e.Y));
        }
    }

    private static double Dist(SKPoint a, SKPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
