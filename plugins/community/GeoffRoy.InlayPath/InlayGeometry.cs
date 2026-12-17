// The geometry of an inlay path: the outline closest to the original shape that an end mill of the given diameter
// can cut exactly, both from the inside (the pocket) and from the outside (the plug).
//
// An end mill of radius r cannot make a sharp corner. Cutting on the inside, every convex corner of the shape comes
// out rounded with radius r; cutting on the outside, every concave corner does. A pocket and a plug cut from the same
// sharp-cornered shape therefore do not fit. The inlay path rounds every corner of both kinds with radius r (an arc
// inserted at each vertex), so that the cutter follows it exactly on either side and pocket and plug match.
//
// In terms of shapes: an inside cut produces the morphological "opening" of the shape (offset in by r, then out by r)
// and an outside cut its "closing" (offset out by r, then in by r). The inlay path is the closing of the opening: a
// shape that both leave unchanged, so neither cut leaves material standing or cuts past it.
//
// Each of the four offsets is made exact the way BamCam makes its own profile toolpaths exact: the offset polygon is
// turned back into lines and arcs (ArcFitter) and every element is snapped onto the element it was offset from
// (OffsetSnapper), so corner arcs come out with exactly the cutter radius and straight edges exactly on the original.

using BamCam.Core.Geometry;

namespace GeoffRoy.InlayPath;

/// <summary>The inlay outlines of one shape, with the number of outlines and the area before and after.</summary>
internal sealed record InlayResult(List<Path2> Paths, int OutlinesIn, int OutlinesOut, double AreaIn, double AreaOut)
{
    /// <summary>Change of area (more than this fraction) that only parts or gaps narrower than the cutter cause.</summary>
    public const double NoticeableAreaChange = 0.03;

    /// <summary>
    /// True when the inlay path differs from the shape by more than rounded corners: an outline disappeared or was
    /// added, or the area changed by more than <see cref="NoticeableAreaChange"/> (a narrow part removed, a narrow gap
    /// or slot filled, or very sharp points).
    /// </summary>
    public bool ChangedNoticeably => Paths.Count > 0 &&
        (OutlinesOut != OutlinesIn || Math.Abs(AreaOut - AreaIn) > NoticeableAreaChange * AreaIn);
}

internal static class InlayGeometry
{
    /// <summary>Points closer than this to a circle or line become part of that arc or line (as BamCam's plasma cut).</summary>
    private const double FitTolerance = 0.001;

    /// <summary>
    /// The chord tolerance of the offsets: a small fraction of the radius, at most BamCam's usual 0.005 and not below
    /// a tenth of a micrometre.
    /// </summary>
    public static double ToleranceFor(double radius) => Math.Clamp(radius * 0.001, 1e-4, Tolerance.Chord);

    /// <summary>
    /// Groups closed outlines into shapes (an outer boundary with its holes) by nesting, as BamCam's pockets read nested
    /// outlines: an outline inside another one is a hole, an outline inside a hole is a new shape, and so on. The
    /// outlines keep their arcs. Outer boundaries come out counter-clockwise, holes clockwise.
    /// </summary>
    public static List<Shape> Shapes(IEnumerable<Path2> outlines)
    {
        var list = outlines.Where(o => o.Closed && o.Count >= 2 && Math.Abs(o.SignedArea()) > 1e-12).ToList();
        // Depth = how many other outlines contain this one (tested with a point of it; outlines that cross each other
        // are not supported, as in a pocket).
        var depth = new int[list.Count];
        var parent = new int[list.Count];
        for (var i = 0; i < list.Count; i++)
        {
            parent[i] = -1;
            var probe = list[i].Vertices[0].XY;
            var area = double.MaxValue;
            for (var j = 0; j < list.Count; j++)
            {
                if (i == j || !list[j].Contains(probe)) continue;
                var aj = Math.Abs(list[j].SignedArea());
                if (aj <= Math.Abs(list[i].SignedArea())) continue;   // only a larger outline can contain it
                depth[i]++;
                if (aj < area) { area = aj; parent[i] = j; }        // the smallest one around it is its parent
            }
        }

        var shapes = new Dictionary<int, Shape>();
        for (var i = 0; i < list.Count; i++)
            if (depth[i] % 2 == 0) shapes[i] = new Shape(Polygons.EnsureOrientation(list[i], ccw: true));
        for (var i = 0; i < list.Count; i++)
            if (depth[i] % 2 == 1 && parent[i] >= 0 && shapes.TryGetValue(parent[i], out var s))
                s.Holes.Add(Polygons.EnsureOrientation(list[i], ccw: false));
        return [.. shapes.Values];
    }

    /// <summary>
    /// The inlay outlines of <paramref name="shape"/> for an end mill of <paramref name="diameter"/>: outer boundaries
    /// counter-clockwise, holes clockwise, corner roundings as arcs (bulges). Empty when the shape is too small or too
    /// narrow for the cutter.
    /// </summary>
    public static InlayResult Build(Shape shape, double diameter)
    {
        if (!(diameter > 0) || !double.IsFinite(diameter))
            throw new ArgumentOutOfRangeException(nameof(diameter), diameter, "The diameter must be a number greater than 0.");

        var r = diameter / 2;
        var tol = ToleranceFor(r);
        var source = shape.AllPaths().ToList();

        var inner = ExactOffset(source, -r, r, tol);    // centre of the cutter cutting inside
        var opened = ExactOffset(inner, r, r, tol);     // what the inside cut leaves: convex corners rounded
        var outer = ExactOffset(opened, r, r, tol);     // centre of the cutter cutting outside that
        var closed = ExactOffset(outer, -r, r, tol);    // what the outside cut leaves: concave corners rounded too

        return new InlayResult(closed, source.Count, closed.Count, NetArea(source), NetArea(closed));
    }

    /// <summary>Area enclosed: outer boundaries (counter-clockwise) minus holes (clockwise).</summary>
    private static double NetArea(IEnumerable<Path2> paths) => Math.Abs(paths.Sum(p => p.SignedArea()));

    /// <summary>Offsets closed paths by <paramref name="delta"/> and makes the result exact lines and arcs.</summary>
    private static List<Path2> ExactOffset(List<Path2> paths, double delta, double r, double tol)
    {
        if (paths.Count == 0) return [];
        var minArea = Math.Max(tol * tol * 100, r * r * 1e-6);
        var snapTol = Math.Min(0.005, r * 0.05);
        var result = new List<Path2>();
        foreach (var p in Polygons.Offset(paths, delta, JoinStyle.Round, tol))
        {
            if (Math.Abs(p.SignedArea()) <= minArea) continue;   // slivers left where the cutter just fits
            var exact = OffsetSnapper.Snap(FitClosed(p, Math.Min(FitTolerance, tol)), paths, delta, snapTol);
            if (exact.Count >= 2) result.Add(exact);
        }
        return result;
    }

    /// <summary>
    /// Lines and arcs of a closed polygon from an offset. ArcFitter starts a closed loop at its sharpest turn, but an
    /// inlay path has no sharp turns, so it could start inside a corner arc and split it; here the loop starts at the
    /// beginning of its longest segment (a straight edge where there is one) and is fitted as an open run.
    /// </summary>
    private static Path2 FitClosed(Path2 polygon, double tolerance)
    {
        var pts = polygon.Vertices.Select(v => v.XY).ToList();
        if (pts.Count < 4 || ArcFitter.TryCircle(pts, tolerance, out _, out _)) return ArcFitter.Fit(polygon, tolerance);
        var start = 0;
        var longest = -1.0;
        for (var i = 0; i < pts.Count; i++)
        {
            var len = Point2.Distance(pts[i], pts[(i + 1) % pts.Count]);
            if (len > longest) { longest = len; start = i; }
        }
        var run = pts.Skip(start).Concat(pts.Take(start)).Append(pts[start]);
        var fitted = ArcFitter.Fit(Path2.FromPoints(run, closed: false), tolerance);
        return new Path2(fitted.Vertices.Take(fitted.Count - 1), closed: true);
    }
}
