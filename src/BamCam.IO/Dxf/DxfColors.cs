using BamCam.Core.Model;

namespace BamCam.IO.Dxf;

/// <summary>
/// The AutoCAD Color Index (ACI) of DXF files: 1 to 9 the basic colours, 10 to 249 24 hues in 10 shades each, 250 to
/// 255 greys. Index 7 is white (black on a white background).
/// </summary>
internal static class DxfColors
{
    private static readonly RgbColor[] Table = Build();

    private static RgbColor[] Build()
    {
        var t = new RgbColor[256];
        t[0] = RgbColor.White;
        t[1] = new RgbColor(255, 0, 0);
        t[2] = new RgbColor(255, 255, 0);
        t[3] = new RgbColor(0, 255, 0);
        t[4] = new RgbColor(0, 255, 255);
        t[5] = new RgbColor(0, 0, 255);
        t[6] = new RgbColor(255, 0, 255);
        t[7] = RgbColor.White;
        t[8] = new RgbColor(128, 128, 128);
        t[9] = new RgbColor(192, 192, 192);
        // 10 + 10·hue + shade: hue in steps of 15°; even shades full colour, odd ones half saturated; the brightness
        // falls in five steps.
        double[] value = [255, 204, 153, 127, 76];
        for (var hue = 0; hue < 24; hue++)
        for (var shade = 0; shade < 10; shade++)
            t[10 + 10 * hue + shade] = Hsv(hue * 15, shade % 2 == 0 ? 1 : 0.5, value[shade / 2]);
        byte[] greys = [51, 91, 132, 173, 214, 255];
        for (var i = 0; i < 6; i++) t[250 + i] = new RgbColor(greys[i], greys[i], greys[i]);
        return t;
    }

    private static RgbColor Hsv(double hue, double saturation, double value)
    {
        var c = value * saturation;
        var x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
        var m = value - c;
        var (r, g, b) = (hue / 60) switch
        {
            < 1 => (c, x, 0.0),
            < 2 => (x, c, 0.0),
            < 3 => (0.0, c, x),
            < 4 => (0.0, x, c),
            < 5 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        // Rounded down, as in AutoCAD's table (index 11 is 255, 127, 127).
        static byte B(double v) => (byte)Math.Clamp(Math.Floor(v + 1e-9), 0, 255);
        return new RgbColor(B(r + m), B(g + m), B(b + m));
    }

    /// <summary>The colour of an index (negative: a layer switched off, same colour); 0 and 256 and others: white.</summary>
    public static RgbColor FromIndex(int aci)
    {
        aci = Math.Abs(aci);
        return aci is >= 1 and <= 255 ? Table[aci] : RgbColor.White;
    }

    /// <summary>The index of the table colour nearest to a colour (white for white).</summary>
    public static int NearestIndex(RgbColor color)
    {
        var best = 7;
        var bestDistance = double.MaxValue;
        for (var i = 1; i <= 255; i++)
        {
            var t = Table[i];
            double dr = t.R - color.R, dg = t.G - color.G, db = t.B - color.B;
            var d = dr * dr + dg * dg + db * db;
            if (d >= bestDistance) continue;
            bestDistance = d;
            best = i;
        }
        return best;
    }

    /// <summary>A true colour (group code 420): 0x00RRGGBB.</summary>
    public static RgbColor FromTrueColor(int rgb) => new((byte)(rgb >> 16 & 255), (byte)(rgb >> 8 & 255), (byte)(rgb & 255));

    public static int ToTrueColor(RgbColor c) => c.R << 16 | c.G << 8 | c.B;
}
