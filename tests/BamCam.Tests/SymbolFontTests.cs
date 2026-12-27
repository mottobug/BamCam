using System.Text;
using Xunit;

namespace BamCam.Tests;

/// <summary>
/// The browser version has only the fonts it brings along, and Inter lacks some signs BamCam uses. They are drawn here
/// and kept as a font (Symbols.ttf). After a change: run with BAMCAM_WRITE_EXAMPLES=1.
/// </summary>
public class SymbolFontTests
{
    private const int Em = 1000;

    private static readonly SortedDictionary<int, (int Width, int[][] Contours)> Glyphs = new()
    {
        [0x2220] = (760, [Line(80, 40, 680, 40), Line(80, 40, 600, 640)]),                 // angle
        [0x2225] = (520, [Line(170, -40, 170, 740), Line(350, -40, 350, 740)]),            // parallel
        [0x22A5] = (760, [Line(80, 35, 680, 35), Line(380, 35, 380, 700)]),                // perpendicular
        [0x21E9] = (760, [[270, 700, 490, 700, 490, 340, 650, 340, 380, 0, 110, 340, 270, 340], Reverse([325, 645, 435, 645, 435, 285, 535, 285, 380, 90, 225, 285, 325, 285])]), // arrow down
        [0x2312] = (860, [Arc(430, 60, 390, 160, 20, 70)]),                                // arc
        [0x25B8] = (520, [[90, 620, 440, 360, 90, 100]]),                                  // small triangle right
        [0x25BE] = (640, [[60, 520, 580, 520, 320, 170]]),                                 // small triangle down
        [0x25CE] = (860, [Circle(430, 350, 350), Reverse(Circle(430, 350, 285)), Circle(430, 350, 180), Reverse(Circle(430, 350, 115))]), // concentric
        [0x2715] = (760, [Line(120, 90, 640, 610), Line(120, 610, 640, 90)]),              // cross
        [0x275A] = (330, [[75, 740, 255, 740, 255, -40, 75, -40]]),                        // bar
    };

    private static string File => Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "BamCam.Browser.View", "Assets", "Symbols.ttf");

    [Fact]
    public void Symbol_font_is_the_drawn_one()
    {
        var font = Build();
        if (Environment.GetEnvironmentVariable("BAMCAM_WRITE_EXAMPLES") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllBytes(File, font);
        }
        Assert.Equal(System.IO.File.ReadAllBytes(File), font);
        using var typeface = SkiaSharp.SKTypeface.FromData(SkiaSharp.SKData.CreateCopy(font));
        Assert.Equal("BamCam Symbols", typeface.FamilyName);
        foreach (var c in Glyphs.Keys) Assert.NotEqual(0, typeface.GetGlyph(c));
    }

    // Outer contours run clockwise (y up), holes the other way round.
    private static int[] Line(double x1, double y1, double x2, double y2, double width = 65)
    {
        var l = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
        var (nx, ny) = (-(y2 - y1) / l * width / 2, (x2 - x1) / l * width / 2);
        return Round([x1 + nx, y1 + ny, x2 + nx, y2 + ny, x2 - nx, y2 - ny, x1 - nx, y1 - ny]);
    }

    private static int[] Circle(double x, double y, double r) =>
        Round(Enumerable.Range(0, 32).SelectMany(i => new[] { x + r * Math.Cos(-i * Math.PI / 16), y + r * Math.Sin(-i * Math.PI / 16) }));

    /// <summary>A band from the angle <paramref name="from"/> down to <paramref name="to"/> (degrees).</summary>
    private static int[] Arc(double x, double y, double r, double from, double to, double width)
    {
        var angles = Enumerable.Range(0, 21).Select(i => (from + (to - from) * i / 20) * Math.PI / 180).ToList();
        IEnumerable<double> At(double a, double radius) => [x + radius * Math.Cos(a), y + radius * Math.Sin(a)];
        return Round(angles.SelectMany(a => At(a, r + width / 2)).Concat(Enumerable.Reverse(angles).SelectMany(a => At(a, r - width / 2))));
    }

    private static int[] Round(IEnumerable<double> values) => values.Select(v => (int)Math.Round(v)).ToArray();

    private static int[] Reverse(int[] contour) => contour.Chunk(2).Reverse().SelectMany(p => p).ToArray();

    // ---- the TrueType file

    private sealed class Table
    {
        public readonly List<byte> Data = [];
        public Table U8(params int[] v) { foreach (var x in v) Data.Add((byte)x); return this; }
        public Table U16(params int[] v) { foreach (var x in v) U8(x >> 8, x); return this; }
        public Table U32(params long[] v) { foreach (var x in v) U16((int)(x >> 16) & 0xFFFF, (int)x & 0xFFFF); return this; }
        public Table Pad() { while (Data.Count % 4 != 0) Data.Add(0); return this; }
    }

    private static byte[] Build()
    {
        var glyphs = new List<(int Width, int[][] Contours)> { (500, []) };
        glyphs.AddRange(Glyphs.Values);
        Table glyf = new(), loca = new(), hmtx = new();
        foreach (var (width, contours) in glyphs)
        {
            loca.U32(glyf.Data.Count);
            var xs = contours.SelectMany(c => c.Where((_, i) => i % 2 == 0)).ToList();
            var ys = contours.SelectMany(c => c.Where((_, i) => i % 2 == 1)).ToList();
            hmtx.U16(width, xs.DefaultIfEmpty().Min());
            if (contours.Length == 0) continue;
            glyf.U16(contours.Length, xs.Min(), ys.Min(), xs.Max(), ys.Max());
            var end = -1;
            foreach (var c in contours) glyf.U16(end += c.Length / 2);
            glyf.U16(0);
            foreach (var _ in xs) glyf.U8(1);
            foreach (var axis in new[] { xs, ys })
            {
                var last = 0;
                foreach (var v in axis)
                {
                    glyf.U16(v - last);
                    last = v;
                }
            }
            glyf.Pad();
        }
        loca.U32(glyf.Data.Count);

        // One segment per character, and the closing one.
        var codes = Glyphs.Keys.ToList();
        var n = codes.Count + 1;
        var power = 1 << (int)Math.Log2(n);
        var cmap = new Table().U16(0, 1, 3, 1).U32(12).U16(4, 16 + 8 * n, 0, 2 * n, 2 * power, (int)Math.Log2(power), 2 * (n - power));
        foreach (var c in codes) cmap.U16(c);
        cmap.U16(0xFFFF, 0);
        foreach (var c in codes) cmap.U16(c);
        cmap.U16(0xFFFF);
        for (var i = 0; i < codes.Count; i++) cmap.U16(i + 1 - codes[i]);
        cmap.U16(1);
        for (var i = 0; i < n; i++) cmap.U16(0);

        string[] texts = ["BamCam Symbols", "Regular", "BamCam Symbols", "BamCam Symbols", "Version 1.0", "BamCamSymbols"];
        Table name = new(), strings = new();
        name.U16(0, texts.Length, 6 + 12 * texts.Length);
        for (var i = 0; i < texts.Length; i++)
        {
            name.U16(3, 1, 0x409, i + 1, texts[i].Length * 2, strings.Data.Count);
            strings.Data.AddRange(Encoding.BigEndianUnicode.GetBytes(texts[i]));
        }
        name.Data.AddRange(strings.Data);

        const int ascent = 800, descent = -200;
        var points = Glyphs.Values.Max(g => g.Contours.Sum(c => c.Length / 2));
        var tables = new SortedDictionary<string, Table>(StringComparer.Ordinal)
        {
            ["OS/2"] = new Table().U16(4, 600, 400, 5, 0, 650, 600, 0, 75, 650, 600, 0, 350, 50, 260, 0).U8(new int[10]).U32(0, 0, 0, 0).U8('B', 'a', 'm', 'C')
                .U16(0x40, codes[0], codes[^1], ascent, descent, 0, ascent, -descent).U32(1, 0).U16(500, 700, 0, 32, 1),
            ["cmap"] = cmap,
            ["glyf"] = glyf,
            ["head"] = new Table().U32(0x10000, 0x10000, 0, 0x5F0F3CF5).U16(3, Em).U32(0, 0, 0, 0).U16(0, descent, 1000, ascent, 0, 8, 2, 1, 0),
            ["hhea"] = new Table().U32(0x10000).U16(ascent, descent, 0, 1000, 0, 0, 1000, 1, 0, 0, 0, 0, 0, 0, 0, glyphs.Count),
            ["hmtx"] = hmtx,
            ["loca"] = loca,
            ["maxp"] = new Table().U32(0x10000).U16(glyphs.Count, points, 4, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0),
            ["name"] = name,
            ["post"] = new Table().U32(0x30000, 0).U16(-100, 50).U32(0, 0, 0, 0, 0),
        };

        var log = (int)Math.Log2(tables.Count);
        var file = new Table().U32(0x10000).U16(tables.Count, 16 << log, log, 16 * tables.Count - (16 << log));
        var offset = 12 + 16 * tables.Count;
        foreach (var (tag, table) in tables)
        {
            var length = table.Data.Count;
            table.Pad();
            file.U8(tag.Select(c => (int)c).ToArray()).U32(Sum(table.Data), offset, length);
            offset += table.Data.Count;
        }
        var headAt = 0;
        foreach (var (tag, table) in tables)
        {
            if (tag == "head") headAt = file.Data.Count;
            file.Data.AddRange(table.Data);
        }
        var adjust = new Table().U32(unchecked((uint)(0xB1B0AFBA - Sum(file.Data)))).Data;
        for (var i = 0; i < 4; i++) file.Data[headAt + 8 + i] = adjust[i];
        return file.Data.ToArray();
    }

    private static uint Sum(List<byte> data)
    {
        uint sum = 0;
        for (var i = 0; i + 3 < data.Count; i += 4) sum = unchecked(sum + ((uint)data[i] << 24 | (uint)data[i + 1] << 16 | (uint)data[i + 2] << 8 | data[i + 3]));
        return sum;
    }
}
