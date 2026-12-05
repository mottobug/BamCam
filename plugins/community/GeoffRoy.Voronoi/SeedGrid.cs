using BamCam.Core.Geometry;

namespace GeoffRoy.Voronoi;

/// <summary>The seed points of the Voronoi diagram: a regular grid (or the user's points), perturbed at random.</summary>
internal static class SeedGrid
{
    /// <summary>
    /// The points of a regular grid with spacing <paramref name="s"/> (distance between neighbouring points) that lie
    /// inside <paramref name="min"/>..<paramref name="max"/>. Each grid is named after the shape of its Voronoi cells.
    /// The grid is centred on <paramref name="centre"/>: a cell is centred there (square, hexagonal and diamond grid),
    /// or six triangular cells meet there (triangular grid).
    /// </summary>
    public static List<Point2> Regular(GridType type, double s, Point2 centre, Point2 min, Point2 max)
    {
        var points = new List<Point2>();
        switch (type)
        {
            case GridType.Square:
                Lattice(points, new(s, 0), new(0, s), [Point2.Zero], centre, min, max);
                break;
            case GridType.Triangular:
                // Triangular cells come from points on the corners of a honeycomb: a triangular lattice without every
                // third point ((i - j) divisible by 3). The removed point at the centre is where six cells meet.
                Lattice(points, new(s, 0), new(s / 2, s * Math.Sqrt(3) / 2), [Point2.Zero], centre, min, max,
                    (i, j) => ((i - j) % 3 + 3) % 3 != 0);
                break;
            case GridType.Hexagonal:
                // Hexagonal cells come from points on the corners of equilateral triangles (a triangular lattice).
                Lattice(points, new(s, 0), new(s / 2, s * Math.Sqrt(3) / 2), [Point2.Zero], centre, min, max);
                break;
            case GridType.Diamond:
            {
                // Diamond cells come from a square lattice turned by 45° (neighbours s apart, rows s·√2 apart).
                var d = s * Math.Sqrt(2);
                Lattice(points, new(d, 0), new(d / 2, d / 2), [Point2.Zero], centre, min, max);
                break;
            }
        }
        return points;
    }

    /// <summary>
    /// Adds centre + i·a + j·b + motif for all i, j whose points fall inside the box. <paramref name="a"/> must be
    /// horizontal (b.Y > 0).
    /// </summary>
    private static void Lattice(List<Point2> points, Point2 a, Point2 b, Point2[] motif, Point2 centre, Point2 min,
        Point2 max, Func<int, int, bool>? keep = null)
    {
        var reach = motif.Max(m => m.Length) + a.Length + b.Length;
        var j0 = (int)Math.Floor((min.Y - centre.Y - reach) / b.Y);
        var j1 = (int)Math.Ceiling((max.Y - centre.Y + reach) / b.Y);
        for (var j = j0; j <= j1; j++)
        {
            var rowX = centre.X + j * b.X;
            var rowY = centre.Y + j * b.Y;
            var i0 = (int)Math.Floor((min.X - rowX - reach) / a.X);
            var i1 = (int)Math.Ceiling((max.X - rowX + reach) / a.X);
            for (var i = i0; i <= i1; i++)
            {
                if (keep != null && !keep(i, j)) continue;
                foreach (var m in motif)
                {
                    var p = new Point2(rowX + i * a.X + m.X, rowY + m.Y);
                    if (p.X >= min.X && p.X <= max.X && p.Y >= min.Y && p.Y <= max.Y) points.Add(p);
                }
            }
        }
    }

    /// <summary>Estimated number of points of a regular grid over the box (to refuse far too many before making them).</summary>
    public static double Estimate(GridType type, double s, Point2 min, Point2 max)
    {
        var area = Math.Max(max.X - min.X, 0) * Math.Max(max.Y - min.Y, 0);
        var perPoint = type switch
        {
            GridType.Triangular => s * s * Math.Sqrt(3) * 3 / 4,
            GridType.Hexagonal => s * s * Math.Sqrt(3) / 2,
            _ => s * s,
        };
        return area / perPoint;
    }

    /// <summary>
    /// Shifts every point at random in X and Y by up to ±fraction·spacing/2 each. A fraction of 0 leaves the points
    /// unchanged.
    /// </summary>
    public static List<Point2> Perturb(IReadOnlyList<Point2> points, double fraction, double spacing, Random random)
    {
        if (fraction <= 0) return points.ToList();
        var amount = fraction * spacing;
        return points.Select(p => new Point2(
            p.X + (random.NextDouble() - 0.5) * amount,
            p.Y + (random.NextDouble() - 0.5) * amount)).ToList();
    }
}
