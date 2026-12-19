using System.Globalization;
using System.Text;
using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Simulation;
using SkiaSharp;

namespace BamCam.Tests;

/// <summary>
/// How well a photo engraving gives a picture back: test pictures are engraved, simulated finely, and the result is
/// measured as it would look with the grooves filled dark on a light board. Only with BAMCAM_PHOTO_REPORT set to a folder:
/// writes report.md and pictures there.
/// </summary>
public class PhotoEngraveQualityTests
{
    private const double Cell = 0.05;           // simulation cell, mm
    private const double PixelSize = 0.1;       // mm per pixel of the test pictures
    private const double FilledDepth = 0.02;    // deeper than this a cell counts as a filled (dark) groove

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Settings of one run; MaxDepth null = Auto.</summary>
    private sealed record Setup(string Name, PhotoPattern Pattern, double Spacing = 1.5, double? MaxDepth = null, double Angle = 60,
        double Gamma = 1, double LineAngle = 0, bool Tone = true);

    [Fact]
    public void Report()
    {
        var dir = Environment.GetEnvironmentVariable("BAMCAM_PHOTO_REPORT");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        ImageEntity.Decoder = ImageImport.DecodeGray;
        var md = new StringBuilder();
        md.AppendLine("# Photo engraving: measurements").AppendLine();
        md.AppendLine($"Simulation cell {Cell} mm; a cell deeper than {FilledDepth} mm counts as dark (filled groove). " +
                      "Coverage = share of dark cells. Seen from a distance, the coverage is how dark a place looks.").AppendLine();

        // Default: maximum depth Auto (widest groove = spacing) and tone correction; "linear": as before both, 1 mm deep.
        Wedge(dir, md, [
            new Setup("Lines, default", PhotoPattern.Lines),
            new Setup("Lines, linear, 1 mm deep", PhotoPattern.Lines, MaxDepth: 1, Tone: false),
            new Setup("Lines, linear, Auto depth", PhotoPattern.Lines, Tone: false),
            new Setup("Lines, default, gamma 1.2", PhotoPattern.Lines, Gamma: 1.2),
        ]);
        Details(dir, md, [
            new Setup("Lines 1.5", PhotoPattern.Lines),
            new Setup("Lines 1.0", PhotoPattern.Lines, Spacing: 1.0),
            new Setup("Lines 1.5 at 45°", PhotoPattern.Lines, LineAngle: 45),
            new Setup("Waves 1.5", PhotoPattern.Waves),
            new Setup("Circles 1.5", PhotoPattern.Circles),
            new Setup("Spiral 1.5", PhotoPattern.Spiral),
        ]);
        Photo(dir, md, [
            new Setup("Lines", PhotoPattern.Lines),
            new Setup("Lines, linear, 1 mm deep", PhotoPattern.Lines, MaxDepth: 1, Tone: false),
            new Setup("Waves", PhotoPattern.Waves),
            new Setup("Circles", PhotoPattern.Circles),
            new Setup("Spiral", PhotoPattern.Spiral),
        ]);
        File.WriteAllText(Path.Combine(dir, "report.md"), md.ToString().Replace("\r\n", "\n"), new UTF8Encoding(false));
    }

    // ---------- the three tests ----------

    /// <summary>Grey wedge: 11 bands from white to black; the coverage of each band against its darkness.</summary>
    private static void Wedge(string dir, StringBuilder md, Setup[] setups)
    {
        const int Bands = 11;
        const double BandWidth = 10, Height = 40;
        var png = Picture(BandWidth * Bands, Height, (canvas, scale) =>
        {
            for (var k = 0; k < Bands; k++)
            {
                var v = (byte)Math.Round(255 * (1 - k / 10.0));
                using var paint = new SKPaint { Color = new SKColor(v, v, v) };
                canvas.DrawRect((float)(k * BandWidth * scale), 0, (float)(BandWidth * scale), (float)(Height * scale), paint);
            }
        });
        md.AppendLine("## 1. Grey wedge").AppendLine();
        md.AppendLine("Darkness = 1 − grey value of the picture (as BamCam takes it). Light share = how dark the band really is " +
                      "for the eye: 1 − linear luminance of the grey (sRGB). A faithful engraving has the coverage of the light share.").AppendLine();
        var header = "| Band | Grey | Darkness | Light share |";
        var rule = "|---|---|---|---|";
        var columns = new List<double[]>();
        foreach (var s in setups)
        {
            var run = Run(png, BandWidth * Bands, s);
            var cover = new double[Bands];
            for (var k = 0; k < Bands; k++)
                cover[k] = run.Coverage(k * BandWidth + 1.5, 5, (k + 1) * BandWidth - 1.5, Height - 5);
            columns.Add(cover);
            header += $" {s.Name} |";
            rule += "---|";
            SaveCoverage(run, Path.Combine(dir, $"wedge-{Slug(s.Name)}.png"));
            md.AppendLine($"- {s.Name}: {Stats(run)}");
        }
        md.AppendLine().AppendLine(header).AppendLine(rule);
        for (var k = 0; k < Bands; k++)
        {
            var grey = 1 - k / 10.0;
            var line = $"| {k} | {Math.Round(255 * grey)} | {1 - grey:0.00} | {1 - Linear(grey):0.00} |";
            foreach (var c in columns) line += $" {c[k]:0.00} |";
            md.AppendLine(line);
        }
        md.AppendLine();
    }

    /// <summary>Checkerboards of falling square sizes: how much of their contrast is left, seen from a distance.</summary>
    private static void Details(string dir, StringBuilder md, Setup[] setups)
    {
        double[] sizes = [5, 3, 2, 1.5, 1, 0.5];
        const double Block = 15, Gap = 3;
        var width = sizes.Length * (Block + Gap);
        var png = Picture(width, Block, (canvas, scale) =>
        {
            canvas.Clear(SKColors.White);
            using var black = new SKPaint { Color = SKColors.Black };
            for (var b = 0; b < sizes.Length; b++)
            {
                var x0 = b * (Block + Gap);
                var n = (int)Math.Round(Block / sizes[b]);
                for (var i = 0; i < n; i++)
                for (var j = 0; j < n; j++)
                    if ((i + j) % 2 == 0)
                        canvas.DrawRect((float)((x0 + i * sizes[b]) * scale), (float)(j * sizes[b] * scale),
                            (float)(sizes[b] * scale), (float)(sizes[b] * scale), black);
            }
        });
        md.AppendLine("## 2. Details (checkerboards)").AppendLine();
        md.AppendLine("Both the engraving and the picture are seen from a distance (Gaussian blur of half the square size, so the " +
                      "squares themselves stay apart). Kept = how well the blurred engraving follows the blurred picture " +
                      "(correlation, 1 = fully, 0 = not at all).").AppendLine();
        var header = "| Pattern |" + string.Concat(sizes.Select(s => $" {s.ToString(Inv)} mm |"));
        md.AppendLine(header).AppendLine("|---|" + string.Concat(sizes.Select(_ => "---|")));
        foreach (var s in setups)
        {
            var run = Run(png, width, s);
            var line = $"| {s.Name} |";
            for (var b = 0; b < sizes.Length; b++)
            {
                var x0 = b * (Block + Gap);
                line += $" {run.Correlation(x0 + 1, 1, x0 + Block - 1, Block - 1, sizes[b] / 2):0.00} |";
            }
            md.AppendLine(line);
            SaveCoverage(run, Path.Combine(dir, $"details-{Slug(s.Name)}.png"));
        }
        md.AppendLine();
    }

    /// <summary>A picture with a shaded ball, a gradient and text (made here, no third-party content).</summary>
    private static void Photo(string dir, StringBuilder md, Setup[] setups)
    {
        const double W = 120, H = 80;
        var png = Picture(W, H, (canvas, scale) =>
        {
            var (w, h) = ((float)(W * scale), (float)(H * scale));
            using (var bg = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(w, 0), [new SKColor(235, 235, 235), new SKColor(120, 120, 120)], SKShaderTileMode.Clamp) })
                canvas.DrawRect(0, 0, w, h, bg);
            using (var ball = new SKPaint { Shader = SKShader.CreateRadialGradient(new SKPoint(w * 0.27f, h * 0.38f), h * 0.42f, [SKColors.White, new SKColor(20, 20, 20)], SKShaderTileMode.Clamp) })
                canvas.DrawCircle(w * 0.33f, h * 0.5f, h * 0.35f, ball);
            using var font = new SKFont(SKTypeface.FromFamilyName("Arial", SKFontStyle.Bold), h * 0.13f);
            using var ink = new SKPaint { Color = new SKColor(25, 25, 25), IsAntialias = true };
            canvas.DrawText("BamCam", w * 0.6f, h * 0.55f, font, ink);
            using var small = new SKFont(SKTypeface.FromFamilyName("Arial"), h * 0.06f);
            canvas.DrawText("Photo engraving", w * 0.6f, h * 0.7f, small, ink);
        });
        File.WriteAllBytes(Path.Combine(dir, "photo-original.png"), png);
        md.AppendLine("## 3. Picture").AppendLine();
        md.AppendLine("Seen from a distance (blur 1 mm). Correlation: follows the picture (1 = fully). Tone error: mean difference " +
                      "between the coverage and the light share of the picture (0 = exact, positive = too dark).").AppendLine();
        md.AppendLine("| Pattern | Correlation | Tone error | Moves | Length (mm) | Time |").AppendLine("|---|---|---|---|---|---|");
        foreach (var s in setups)
        {
            var run = Run(png, W, s);
            var (corr, bias) = run.Compare(0, 0, W, H, 1, linear: true);
            md.AppendLine($"| {s.Name} | {corr:0.000} | {bias:+0.000;-0.000} | {run.Moves} | {run.Length:0} | {TimeSpan.FromSeconds(run.Seconds):hh\\:mm\\:ss} |");
            SaveCoverage(run, Path.Combine(dir, $"photo-{Slug(s.Name)}.png"));
            SaveBlurred(run, 1, Path.Combine(dir, $"photo-{Slug(s.Name)}-distance.png"));
        }
        md.AppendLine();
    }

    // ---------- engraving and measuring ----------

    private sealed class Result
    {
        public required HeightField Field;
        public required ImageEntity Image;
        public int Moves;
        public double Length, Seconds;

        public bool Dark(int i, int j) => Field[i, j] < -FilledDepth;

        /// <summary>Darkness of the picture (1 − grey) at a cell; linear: as the eye sees it, 1 − luminance.</summary>
        public double Target(int i, int j, bool linear)
        {
            var c = Field.CellCentre(i, j);
            var grey = Image.BrightnessAt(new Point2(c.X, c.Y));
            return 1 - (linear ? Linear(grey) : grey);
        }

        private (int I0, int J0, int I1, int J1) Cells(double x0, double y0, double x1, double y1) =>
            ((int)Math.Ceiling(x0 / Cell), (int)Math.Ceiling(y0 / Cell), Math.Min(Field.Nx, (int)(x1 / Cell)), Math.Min(Field.Ny, (int)(y1 / Cell)));

        public double Coverage(double x0, double y0, double x1, double y1)
        {
            var (i0, j0, i1, j1) = Cells(x0, y0, x1, y1);
            int dark = 0, all = 0;
            for (var j = j0; j < j1; j++)
            for (var i = i0; i < i1; i++)
            {
                all++;
                if (Dark(i, j)) dark++;
            }
            return all == 0 ? 0 : (double)dark / all;
        }

        public float[,] DarkMap()
        {
            var m = new float[Field.Nx, Field.Ny];
            for (var j = 0; j < Field.Ny; j++)
            for (var i = 0; i < Field.Nx; i++)
                m[i, j] = Dark(i, j) ? 1 : 0;
            return m;
        }

        public float[,] TargetMap(bool linear)
        {
            var m = new float[Field.Nx, Field.Ny];
            for (var j = 0; j < Field.Ny; j++)
            for (var i = 0; i < Field.Nx; i++)
                m[i, j] = (float)Target(i, j, linear);
            return m;
        }

        public double Correlation(double x0, double y0, double x1, double y1, double blur) => Compare(x0, y0, x1, y1, blur, linear: false).Corr;

        /// <summary>Both blurred: their correlation and the mean of engraving − picture in the rectangle.</summary>
        public (double Corr, double Bias) Compare(double x0, double y0, double x1, double y1, double blur, bool linear)
        {
            var a = Blur(DarkMap(), blur / Cell);
            var b = Blur(TargetMap(linear), blur / Cell);
            var (i0, j0, i1, j1) = Cells(x0, y0, x1, y1);
            double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
            var n = 0;
            for (var j = j0; j < j1; j++)
            for (var i = i0; i < i1; i++)
            {
                double p = a[i, j], q = b[i, j];
                sa += p; sb += q; saa += p * p; sbb += q * q; sab += p * q; n++;
            }
            if (n == 0) return (0, 0);
            var cov = sab / n - sa / n * (sb / n);
            var va = saa / n - sa / n * (sa / n);
            var vb = sbb / n - sb / n * (sb / n);
            var corr = va <= 1e-12 || vb <= 1e-12 ? 0 : cov / Math.Sqrt(va * vb);
            return (corr, (sa - sb) / n);
        }
    }

    private static Result Run(byte[] png, double width, Setup s)
    {
        var doc = CadDocument.CreateNew();
        var (pw, ph) = PngSize(png);
        var image = new ImageEntity { Width = width, PixelWidth = pw, PixelHeight = ph, ImageData = Convert.ToBase64String(png) };
        doc.AddEntity(image);
        doc.Machining.Stock = new Stock { PMin = new Point3(0, 0, -5), PMax = new Point3(width, image.Height, 0) };
        var op = new PhotoEngraveOp { Name = "Photo" };
        op.PrimitiveIds.Add(image.Id);
        op.Pattern.Set(s.Pattern);
        op.LineSpacing.Set(s.Spacing);
        if (s.MaxDepth is { } depth) op.MaxDepth.Set(depth);
        op.ToneCorrection.Set(s.Tone);
        op.VBitAngle.Set(s.Angle);
        op.Gamma.Set(s.Gamma);
        op.Angle.Set(s.LineAngle);
        op.Resolution.Set(0.1);
        op.StockSurface.Set(0);
        op.ClearancePlane.Set(3);
        doc.ActivePart.Operations.Add(op);
        var tp = ToolpathGenerator.Generate(doc, op);
        var jobs = new List<(MachineOp, Toolpath)> { (op, tp) };
        var field = MillingSimulation.Create(doc, jobs, Cell);
        foreach (var m in MillingSimulation.Moves(doc, jobs, 0.01)) MillingSimulation.Cut(field, m);
        var length = 0.0;
        Point3? pos = null;
        foreach (var m in tp.Moves.Where(m => m.IsMotion))
        {
            if (pos is { } p) length += Toolpath.MoveLength(p, m);
            pos = m.To;
        }
        return new Result { Field = field, Image = image, Moves = tp.Moves.Count, Length = length, Seconds = tp.EstimateSeconds() };
    }

    private static string Stats(Result r) =>
        $"{r.Moves} moves, length {r.Length:0} mm, est. time {TimeSpan.FromSeconds(r.Seconds):hh\\:mm\\:ss}";

    /// <summary>sRGB grey value (0 … 1) to linear luminance.</summary>
    private static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);

    /// <summary>Gaussian blur with sigma in cells (separable).</summary>
    private static float[,] Blur(float[,] m, double sigma)
    {
        if (sigma < 0.5) return m;
        var r = (int)Math.Ceiling(3 * sigma);
        var k = new double[2 * r + 1];
        for (var i = -r; i <= r; i++) k[i + r] = Math.Exp(-i * i / (2 * sigma * sigma));
        var (nx, ny) = (m.GetLength(0), m.GetLength(1));
        var tmp = new float[nx, ny];
        var res = new float[nx, ny];
        Parallel.For(0, ny, j =>
        {
            for (var i = 0; i < nx; i++)
            {
                double s = 0, w = 0;
                for (var d = -r; d <= r; d++)
                {
                    var x = i + d;
                    if (x < 0 || x >= nx) continue;
                    s += m[x, j] * k[d + r];
                    w += k[d + r];
                }
                tmp[i, j] = (float)(s / w);
            }
        });
        Parallel.For(0, nx, i =>
        {
            for (var j = 0; j < ny; j++)
            {
                double s = 0, w = 0;
                for (var d = -r; d <= r; d++)
                {
                    var y = j + d;
                    if (y < 0 || y >= ny) continue;
                    s += tmp[i, y] * k[d + r];
                    w += k[d + r];
                }
                res[i, j] = (float)(s / w);
            }
        });
        return res;
    }

    // ---------- pictures ----------

    private static byte[] Picture(double width, double height, Action<SKCanvas, double> draw)
    {
        var scale = 1 / PixelSize;
        using var bitmap = new SKBitmap((int)Math.Round(width * scale), (int)Math.Round(height * scale));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            draw(canvas, scale);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static (int W, int H) PngSize(byte[] png)
    {
        using var bitmap = SKBitmap.Decode(png);
        return (bitmap.Width, bitmap.Height);
    }

    private static void SaveCoverage(Result r, string path) => SaveMap(r.DarkMap(), path);

    /// <summary>As seen from a distance: the light the board sends back (1 − coverage) averaged, shown as sRGB.</summary>
    private static void SaveBlurred(Result r, double blur, string path) => SaveMap(Blur(r.DarkMap(), blur / Cell), path, light: true);

    /// <summary>A map of darkness (0 … 1) as a picture, top up; 1 = black. Light: the darkness is a share of the area,
    /// so the light left (1 − darkness) is turned into an sRGB grey.</summary>
    private static void SaveMap(float[,] m, string path, bool light = false)
    {
        var (nx, ny) = (m.GetLength(0), m.GetLength(1));
        using var bitmap = new SKBitmap(nx, ny);
        for (var j = 0; j < ny; j++)
        for (var i = 0; i < nx; i++)
        {
            var l = 1 - m[i, j];
            var v = light ? (l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055) : l;
            var g = (byte)Math.Clamp(Math.Round(255 * v), 0, 255);
            bitmap.SetPixel(i, ny - 1 - j, new SKColor(g, g, g));
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    private static string Slug(string name) =>
        System.Text.RegularExpressions.Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
}
