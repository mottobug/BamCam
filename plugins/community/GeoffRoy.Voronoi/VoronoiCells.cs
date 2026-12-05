using BamCam.Core.Geometry;

namespace GeoffRoy.Voronoi;

/// <summary>
/// Voronoi cells of a set of points, each as a convex polygon (counter-clockwise) clipped to a frame rectangle.
/// Each cell starts as the frame and is cut by the perpendicular bisector to the nearer points one after the other,
/// found ring by ring in a bucket grid. A point further than twice the farthest corner of the cell cannot cut it any
/// more, which ends the search. Robust for any arrangement (also collinear and coincident points) and about linear
/// in the number of points for evenly spread points.
/// </summary>
internal static class VoronoiCells
{
    /// <summary>
    /// One cell per site (null for a site that coincides with an earlier one). The frame must contain all sites.
    /// </summary>
    public static List<Point2>?[] Compute(IReadOnlyList<Point2> sites, Point2 frameMin, Point2 frameMax,
        CancellationToken cancel = default)
    {
        var n = sites.Count;
        var cells = new List<Point2>?[n];
        if (n == 0) return cells;

        var width = Math.Max(frameMax.X - frameMin.X, 1e-9);
        var height = Math.Max(frameMax.Y - frameMin.Y, 1e-9);
        // About one site per bucket.
        var bucket = Math.Max(Math.Sqrt(width * height / n), Math.Max(width, height) / 4096);
        var nx = Math.Max(1, (int)Math.Ceiling(width / bucket));
        var ny = Math.Max(1, (int)Math.Ceiling(height / bucket));
        var buckets = new List<int>?[nx * ny];
        int Bx(Point2 p) => Math.Clamp((int)((p.X - frameMin.X) / bucket), 0, nx - 1);
        int By(Point2 p) => Math.Clamp((int)((p.Y - frameMin.Y) / bucket), 0, ny - 1);
        for (var i = 0; i < n; i++)
            (buckets[By(sites[i]) * nx + Bx(sites[i])] ??= []).Add(i);

        var same = 1e-9 * Math.Max(width, height);
        var maxRing = Math.Max(nx, ny);
        var candidates = new List<(double D2, int Index)>();

        for (var i = 0; i < n; i++)
        {
            if ((i & 255) == 0) cancel.ThrowIfCancellationRequested();
            var s = sites[i];
            var cell = new List<Point2>
            {
                new(frameMin.X, frameMin.Y), new(frameMax.X, frameMin.Y),
                new(frameMax.X, frameMax.Y), new(frameMin.X, frameMax.Y),
            };
            var reach2 = FarthestSquared(cell, s);
            var bx = Bx(s);
            var by = By(s);
            var duplicate = false;

            for (var ring = 0; ring <= maxRing && !duplicate; ring++)
            {
                // Sites of this ring are at least (ring - 1) buckets away; they cut only when nearer than 2·reach.
                var nearest = (ring - 1) * bucket;
                if (ring > 1 && nearest * nearest > 4 * reach2) break;

                candidates.Clear();
                for (var y = by - ring; y <= by + ring; y++)
                {
                    if (y < 0 || y >= ny) continue;
                    var edgeRow = y == by - ring || y == by + ring;
                    for (var x = bx - ring; x <= bx + ring; x += edgeRow ? 1 : 2 * Math.Max(ring, 1))
                    {
                        if (x < 0 || x >= nx || buckets[y * nx + x] is not { } list) continue;
                        foreach (var j in list)
                            if (j != i) candidates.Add(((sites[j] - s).LengthSquared, j));
                    }
                }
                candidates.Sort((p, q) => p.D2.CompareTo(q.D2));

                foreach (var (d2, j) in candidates)
                {
                    if (d2 > 4 * reach2) break;
                    if (d2 <= same * same)
                    {
                        // Coincident points: the first keeps the cell, the later ones get none.
                        if (j < i) { duplicate = true; break; }
                        continue;
                    }
                    cell = ClipHalfPlane(cell, s, sites[j]);
                    if (cell.Count < 3) { duplicate = true; break; }   // nothing left (cannot happen for distinct sites)
                    reach2 = FarthestSquared(cell, s);
                }
            }
            cells[i] = duplicate ? null : cell;
        }
        return cells;
    }

    private static double FarthestSquared(List<Point2> cell, Point2 s)
    {
        var max = 0.0;
        foreach (var p in cell) max = Math.Max(max, (p - s).LengthSquared);
        return max;
    }

    /// <summary>The part of the convex polygon that is nearer to <paramref name="s"/> than to <paramref name="q"/>.</summary>
    private static List<Point2> ClipHalfPlane(List<Point2> poly, Point2 s, Point2 q)
    {
        var normal = q - s;                  // points away from the kept side
        var mid = (s + q) * 0.5;
        var limit = Point2.Dot(mid, normal);
        var result = new List<Point2>(poly.Count + 1);
        for (var k = 0; k < poly.Count; k++)
        {
            var a = poly[k];
            var b = poly[(k + 1) % poly.Count];
            var da = Point2.Dot(a, normal) - limit;   // <= 0: kept
            var db = Point2.Dot(b, normal) - limit;
            if (da <= 0) result.Add(a);
            if ((da < 0 && db > 0) || (da > 0 && db < 0))
                result.Add(Point2.Lerp(a, b, da / (da - db)));
        }
        return result;
    }
}
