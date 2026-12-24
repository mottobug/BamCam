using BamCam.Core.Geometry;

namespace BamCam.Core.Cad;

public enum PaperSize { A4, A3, A2, A1, A0, Letter, Legal, Tabloid }

public enum PaperOrientation { Auto, Portrait, Landscape }

public enum PrintScale
{
    /// <summary>The drawing fills one page.</summary>
    FitToPage,
    /// <summary>True size (1:1); larger drawings are split over several pages.</summary>
    TrueSize,
    /// <summary>A given factor (e.g. 0.5 for 1:2); larger drawings are split over several pages.</summary>
    Custom,
}

/// <summary>One printed page: the drawing window it shows (drawing millimetres) and its place in the page grid.</summary>
public sealed record PrintPage(BoundingBox Window, int Row, int Column);

/// <summary>
/// A cross on two neighbouring pages at the same place of the drawing, for gluing them together.
/// </summary>
/// <param name="At">Drawing millimetres.</param>
/// <param name="Name">A letter, the same on both pages.</param>
/// <param name="First">The left or upper page (from 0).</param>
/// <param name="Second">The right or lower page.</param>
/// <param name="Beside">The pages lie side by side, else one above the other.</param>
public readonly record struct PrintMark(Point2 At, string Name, int First, int Second, bool Beside);

/// <summary>Page layout of a printout: paper, scale and the pages (tiles) the drawing needs.</summary>
public sealed record PrintLayout(double PaperWidth, double PaperHeight, double Margin, double Scale, IReadOnlyList<PrintPage> Pages)
{
    /// <summary>Printable width and height on the paper (millimetres).</summary>
    public double AreaWidth => PaperWidth - 2 * Margin;
    public double AreaHeight => PaperHeight - 2 * Margin;

    /// <summary>Paper size in millimetres, portrait.</summary>
    public static (double Width, double Height) Paper(PaperSize size) => size switch
    {
        PaperSize.A4 => (210, 297),
        PaperSize.A3 => (297, 420),
        PaperSize.A2 => (420, 594),
        PaperSize.A1 => (594, 841),
        PaperSize.A0 => (841, 1189),
        PaperSize.Letter => (215.9, 279.4),
        PaperSize.Legal => (215.9, 355.6),
        _ => (279.4, 431.8),
    };

    /// <summary>
    /// Layout for drawing extents <paramref name="extents"/> given in millimetres. <paramref name="reserved"/> is
    /// kept free at the bottom of each page for the caption. Auto orientation chooses the one that fits the
    /// drawing better (fewer pages, or a larger fit scale). Neighbouring pages share a strip of <paramref name="overlap"/>
    /// paper millimetres.
    /// </summary>
    public static PrintLayout Create(BoundingBox extents, PaperSize paper, PaperOrientation orientation, PrintScale mode,
        double factor, double margin, double reserved, double overlap = 0)
    {
        if (orientation == PaperOrientation.Auto)
        {
            var portrait = Create(extents, paper, PaperOrientation.Portrait, mode, factor, margin, reserved, overlap);
            var landscape = Create(extents, paper, PaperOrientation.Landscape, mode, factor, margin, reserved, overlap);
            if (mode == PrintScale.FitToPage) return landscape.Scale > portrait.Scale + 1e-12 ? landscape : portrait;
            return landscape.Pages.Count < portrait.Pages.Count ? landscape : portrait;
        }
        var (w, h) = Paper(paper);
        if (orientation == PaperOrientation.Landscape) (w, h) = (h, w);
        margin = Math.Clamp(margin, 0, Math.Min(w, h) / 3);
        var areaW = w - 2 * margin;
        var areaH = h - 2 * margin - reserved;
        var width = Math.Max(extents.Width, 1e-6);
        var height = Math.Max(extents.Height, 1e-6);

        var scale = mode switch
        {
            PrintScale.FitToPage => Math.Min(areaW / width, areaH / height),
            PrintScale.TrueSize => 1,
            _ => factor > 0 ? factor : 1,
        };
        // Drawing millimetres per page, then as many pages as the drawing needs (centred on the grid).
        var tileW = areaW / scale;
        var tileH = areaH / scale;
        var shared = mode == PrintScale.FitToPage ? 0 : Math.Clamp(overlap, 0, Math.Min(areaW, areaH) / 3) / scale;
        int Count(double size, double tile) =>
            mode == PrintScale.FitToPage || size <= tile + 1e-9 ? 1 : Math.Max(2, (int)Math.Ceiling((size - shared) / (tile - shared) - 1e-9));
        var columns = Count(width, tileW);
        var rows = Count(height, tileH);
        var (stepX, stepY) = (tileW - shared, tileH - shared);
        var x0 = extents.Center.X - (columns * stepX + shared) / 2;
        var y0 = extents.Center.Y + (rows * stepY + shared) / 2;
        var pages = new List<PrintPage>();
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < columns; c++)
        {
            var min = new Point3(x0 + c * stepX, y0 - r * stepY - tileH, 0);
            var max = new Point3(x0 + c * stepX + tileW, y0 - r * stepY, 0);
            pages.Add(new PrintPage(new BoundingBox(min, max), r, c));
        }
        return new PrintLayout(w, h, margin, scale, pages);
    }

    /// <summary>Two marks in the middle of each strip that neighbouring pages share, named A, B, C ... AA.</summary>
    public List<PrintMark> Marks()
    {
        var result = new List<PrintMark>();
        for (var i = 0; i < Pages.Count; i++)
            foreach (var beside in new[] { true, false })
            {
                var page = Pages[i];
                var j = Enumerable.Range(0, Pages.Count).FirstOrDefault(k => Pages[k].Row == page.Row + (beside ? 0 : 1) && Pages[k].Column == page.Column + (beside ? 1 : 0), -1);
                if (j < 0) continue;
                var (a, b) = (page.Window, Pages[j].Window);
                foreach (var t in new[] { 0.25, 0.75 })
                    result.Add(new PrintMark(beside
                        ? new Point2((a.Max.X + b.Min.X) / 2, a.Max.Y - a.Height * t)
                        : new Point2(a.Min.X + a.Width * t, (a.Min.Y + b.Max.Y) / 2), Name(result.Count), i, j, beside));
            }
        return result;

        static string Name(int n) => (n >= 26 ? Name(n / 26 - 1) : "") + (char)('A' + n % 26);
    }
}
