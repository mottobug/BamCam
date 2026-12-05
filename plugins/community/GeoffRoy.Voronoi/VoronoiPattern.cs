using BamCam.Core.Geometry;

namespace GeoffRoy.Voronoi;

/// <summary>What <see cref="VoronoiPattern.Build"/> made.</summary>
internal sealed class PatternResult
{
    /// <summary>
    /// The closed outlines of the cells (drawing coordinates): counter-clockwise, and clockwise for the outline of a
    /// hole of the region that lies wholly inside a cell.
    /// </summary>
    public List<Path2> Cells { get; } = [];

    /// <summary>Number of cells made (an enclosed hole outline belongs to its cell).</summary>
    public int Count { get; set; }

    /// <summary>Number of seed points used.</summary>
    public int Seeds { get; set; }

    /// <summary>Cells left out because they were narrower than the minimum size.</summary>
    public int Dropped { get; set; }
}

/// <summary>Seed points → Voronoi diagram → cells inside the closed shape or region (inset by half the border thickness).</summary>
internal static class VoronoiPattern
{
    /// <summary>Most seed points accepted (beyond this the pattern is unusable in a drawing anyway).</summary>
    public const int MaxSeeds = 200_000;

    /// <summary>Chord tolerance for flattening arcs of the shape (circles, rounded rectangles, splines).</summary>
    private const double Chord = Tolerance.Chord;

    /// <summary>
    /// The seed points: the grid (or the user's points), perturbed with random numbers from <paramref name="seed"/>.
    /// Null when there would be more than <paramref name="maxSeeds"/>.
    /// </summary>
    public static List<Point2>? Seeds(VoronoiValues v, BoundingBox shapeBounds, IReadOnlyList<Point2> userPoints,
        int seed, int maxSeeds = MaxSeeds)
    {
        var random = new Random(seed);
        List<Point2> points;
        if (v.Grid == GridType.UserPoints)
        {
            if (userPoints.Count > maxSeeds) return null;
            points = userPoints.ToList();
        }
        else
        {
            // Over the extent of the shape and two spacings beyond, so that the cells along the outline are complete.
            var margin = 2 * v.Spacing;
            var min = new Point2(shapeBounds.Min.X - margin, shapeBounds.Min.Y - margin);
            var max = new Point2(shapeBounds.Max.X + margin, shapeBounds.Max.Y + margin);
            if (SeedGrid.Estimate(v.Grid, v.Spacing, min, max) > maxSeeds * 1.2) return null;
            var centre = new Point2(shapeBounds.Center.X, shapeBounds.Center.Y);
            points = SeedGrid.Regular(v.Grid, v.Spacing, centre, min, max);
            if (points.Count > maxSeeds) return null;
        }
        return SeedGrid.Perturb(points, Math.Clamp(v.Perturbation, 0, 1), v.Spacing, random);
    }

    /// <summary>
    /// The cells of the Voronoi diagram of <paramref name="seeds"/> inside the shape. <paramref name="shape"/> is the
    /// outline of the shape followed by its holes (a region); the holes count as outside. With a border thickness each
    /// cell is first inset by half of it (so neighbouring cells are the thickness apart) and then cut with the shape,
    /// so that cells along the outline and around the holes still follow them; cells narrower than the minimum size
    /// are then left out. A cell that encloses a whole hole gives its outline and the outline of the hole.
    /// </summary>
    public static PatternResult Build(IReadOnlyList<Path2> shape, IReadOnlyList<Point2> seeds, VoronoiValues v,
        CancellationToken cancel = default)
    {
        var result = new PatternResult { Seeds = seeds.Count };
        if (seeds.Count == 0 || shape.Count == 0) return result;

        var z = shape[0].StartPoint.Z;
        var outline = Path2.FromPoints(shape[0].Flatten(Chord), closed: true);
        var bounds = outline.Bounds();
        var outlineList = new[] { outline };
        // All holes the same way round, so that overlapping holes add up (the booleans use the non-zero rule).
        var holes = shape.Skip(1)
            .Select(h => Polygons.EnsureOrientation(Path2.FromPoints(h.Flatten(Chord), closed: true), ccw: true))
            .Where(h => Math.Abs(h.SignedArea()) > 1e-12)
            .ToList();

        // The frame holds the shape and all seeds with room to spare; it only limits the outer cells, outside the shape.
        var frame = BoundingBox.FromPoints(seeds.Select(p => new Point3(p.X, p.Y, 0))).Union(bounds);
        var pad = Math.Max(Math.Max(frame.Width, frame.Height), v.Spacing) * 0.25 + v.Spacing;
        var frameMin = new Point2(frame.Min.X - pad, frame.Min.Y - pad);
        var frameMax = new Point2(frame.Max.X + pad, frame.Max.Y + pad);

        var cells = VoronoiCells.Compute(seeds, frameMin, frameMax, cancel);
        var half = Math.Max(v.Thickness, 0) / 2;
        var minArea = 1e-8 * Math.Max(v.Spacing * v.Spacing, 1e-6);

        for (var i = 0; i < cells.Length; i++)
        {
            if ((i & 63) == 0) cancel.ThrowIfCancellationRequested();
            if (cells[i] is not { } cell) continue;
            if (!Overlaps(cell, bounds)) continue;

            IEnumerable<Path2> source = [Path2.FromPoints(cell, closed: true)];
            if (half > 0)
            {
                // A Voronoi cell is convex: a mitred inward offset keeps its corners sharp.
                source = Polygons.Offset(source, -half, JoinStyle.Miter);
                if (!source.Any()) continue;
            }

            var pieces = Polygons.Intersection(source, outlineList);
            if (pieces.Count == 0) continue;

            // Cut away the holes. A convex cell cut by a simple outline has no holes of its own; once the region's
            // holes are cut away it may, so the pieces are grouped into outline + holes.
            List<Shape> parts;
            if (holes.Count == 0)
                parts = pieces.Select(p => new Shape(p)).ToList();
            else
            {
                pieces = Polygons.Difference(pieces, holes);
                if (pieces.Count == 0) continue;
                parts = Polygons.BuildShapes(pieces);
            }

            foreach (var part in parts)
            {
                var outer = part.Outer;
                if (outer.Count < 3 || Math.Abs(outer.SignedArea()) < minArea) continue;
                if (half > 0 && v.MinimumSize > 0 && MinimumWidth(outer) < v.MinimumSize)
                {
                    result.Dropped++;
                    continue;
                }
                result.Count++;
                result.Cells.Add(Polygons.EnsureOrientation(outer, ccw: true).WithZ(z));
                foreach (var hole in part.Holes)
                    if (hole.Count >= 3 && Math.Abs(hole.SignedArea()) >= minArea)
                        result.Cells.Add(Polygons.EnsureOrientation(hole, ccw: false).WithZ(z));
            }
        }
        return result;
    }

    private static bool Overlaps(List<Point2> cell, BoundingBox b)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var p in cell)
        {
            x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y);
            x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y);
        }
        return x1 >= b.Min.X && x0 <= b.Max.X && y1 >= b.Min.Y && y0 <= b.Max.Y;
    }

    /// <summary>
    /// Smallest width of the outline: the least distance between two parallel lines that enclose it (rotating calipers
    /// on its convex hull). For a triangle the smallest height, for a rectangle its shorter side.
    /// </summary>
    public static double MinimumWidth(Path2 path)
    {
        var hull = ConvexHull(path.Flatten(Chord));
        if (hull.Count < 3) return 0;
        var best = double.MaxValue;
        for (var k = 0; k < hull.Count; k++)
        {
            var a = hull[k];
            var edge = hull[(k + 1) % hull.Count] - a;
            var length = edge.Length;
            if (length < 1e-12) continue;
            var far = 0.0;
            foreach (var p in hull) far = Math.Max(far, Math.Abs(Point2.Cross(edge, p - a)) / length);
            best = Math.Min(best, far);
        }
        return best == double.MaxValue ? 0 : best;
    }

    /// <summary>Convex hull, counter-clockwise (Andrew's monotone chain).</summary>
    private static List<Point2> ConvexHull(List<Point2> points)
    {
        var p = points.Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
        if (p.Count < 3) return p;
        var hull = new Point2[2 * p.Count];
        var k = 0;
        foreach (var q in p)
        {
            while (k >= 2 && Point2.Cross(hull[k - 1] - hull[k - 2], q - hull[k - 2]) <= 0) k--;
            hull[k++] = q;
        }
        for (int i = p.Count - 2, lower = k + 1; i >= 0; i--)
        {
            while (k >= lower && Point2.Cross(hull[k - 1] - hull[k - 2], p[i] - hull[k - 2]) <= 0) k--;
            hull[k++] = p[i];
        }
        return hull.Take(k - 1).ToList();
    }
}
