using BamCam.Core.Geometry;
using static BamCam.Core.Localization.Tr;

namespace BamCam.Core.Sketching;

/// <summary>
/// Sketch tools that change or add geometry with the constraints that keep it in shape (as in SolidWorks): trim and
/// extend, offset, linear and circular patterns, slot, polygon and the tangent arc.
/// </summary>
public static class SketchEditing
{
    private const double Eps = 1e-9;

    // ================================================================== curves

    private static double Cross(Point2 a, Point2 b) => a.X * b.Y - a.Y * b.X;

    private static Point2 Perp(Point2 d) => new(-d.Y, d.X);

    /// <summary>
    /// Where along a geometry a point lies: a line from 0 (start) to 1 (end), unbounded; an arc or circle the angle
    /// counter-clockwise from the start of the arc (from the +X axis for a circle), in [0, 2π).
    /// </summary>
    public static double ParamOf(Sketch s, SketchGeometry g, Point2 p)
    {
        switch (g.Kind)
        {
            case SketchGeometryKind.Line:
            {
                var a = s.P(g.Points[0]);
                var d = s.P(g.Points[1]) - a;
                var len2 = Point2.Dot(d, d);
                return len2 < 1e-24 ? 0 : Point2.Dot(p - a, d) / len2;
            }
            case SketchGeometryKind.Arc:
            {
                var c = s.P(g.Points[0]);
                return Angles.Normalize((p - c).Angle - (s.P(g.Points[1]) - c).Angle);
            }
            case SketchGeometryKind.Circle:
                return Angles.Normalize((p - s.P(g.Points[0])).Angle);
        }
        return 0;
    }

    /// <summary>The point at a <see cref="ParamOf"/> value.</summary>
    public static Point2 PointAt(Sketch s, SketchGeometry g, double t)
    {
        switch (g.Kind)
        {
            case SketchGeometryKind.Line:
            {
                var a = s.P(g.Points[0]);
                return a + (s.P(g.Points[1]) - a) * t;
            }
            case SketchGeometryKind.Arc:
            {
                var (c, r) = s.CircleOf(g);
                return c + Point2.FromAngle((s.P(g.Points[1]) - c).Angle + t, r);
            }
            case SketchGeometryKind.Circle:
                return s.P(g.Points[0]) + Point2.FromAngle(t, g.Radius);
        }
        return s.P(g.Points[0]);
    }

    /// <summary>The end of the parameter range: 1 for a line, the sweep of an arc, 2π for a circle.</summary>
    private static double EndParam(Sketch s, SketchGeometry g) => g.Kind switch
    {
        SketchGeometryKind.Line => 1,
        SketchGeometryKind.Arc => Sketch.ArcSweep(s.P(g.Points[0]), s.P(g.Points[1]), s.P(g.Points[2])),
        _ => 2 * Math.PI,
    };

    /// <summary>A line and a circle or arc that touch (the line is tangent to it); null for any other pair.</summary>
    private static (SketchGeometry Line, SketchGeometry Round)? TangentPair(Sketch s, SketchGeometry g, SketchGeometry h)
    {
        bool round(SketchGeometry x) => x.Kind is SketchGeometryKind.Circle or SketchGeometryKind.Arc;
        var (line, circle) = g.Kind == SketchGeometryKind.Line && round(h) ? (g, h)
            : round(g) && h.Kind == SketchGeometryKind.Line ? (h, g) : (null, null);
        if (line == null || circle == null) return null;
        var a = s.P(line.Points[0]);
        var d = s.P(line.Points[1]) - a;
        if (d.Length < 1e-12) return null;
        var (c, r) = s.CircleOf(circle);
        var dist = Math.Abs(Cross(c - a, d)) / d.Length;
        return Math.Abs(dist - r) <= TouchTolerance(r) ? (line, circle) : null;
    }

    /// <summary>A size of the sketch for tolerances.</summary>
    private static double Scale(Sketch s) =>
        Math.Max(1, s.Points.Count == 0 ? 1 : s.Points.Max(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y))));

    /// <summary>Where the infinite line or the full circle of two geometries cross (not limited to their extent).</summary>
    private static List<Point2> CarrierIntersections(Sketch s, SketchGeometry g, SketchGeometry h)
    {
        var result = new List<Point2>();
        bool round(SketchGeometry x) => x.Kind is SketchGeometryKind.Circle or SketchGeometryKind.Arc;
        if (g.Kind == SketchGeometryKind.Line && h.Kind == SketchGeometryKind.Line)
        {
            var a = s.P(g.Points[0]);
            var r = s.P(g.Points[1]) - a;
            var c = s.P(h.Points[0]);
            var d = s.P(h.Points[1]) - c;
            var den = Cross(r, d);
            if (Math.Abs(den) < 1e-12 * Math.Max(1, r.Length * d.Length)) return result;
            result.Add(a + r * (Cross(c - a, d) / den));
        }
        else if (g.Kind == SketchGeometryKind.Line && round(h) || round(g) && h.Kind == SketchGeometryKind.Line)
        {
            var line = g.Kind == SketchGeometryKind.Line ? g : h;
            var circle = g.Kind == SketchGeometryKind.Line ? h : g;
            result.AddRange(LineCircle(s.P(line.Points[0]), s.P(line.Points[1]), s.CircleOf(circle).Center, s.CircleOf(circle).Radius));
        }
        else if (round(g) && round(h))
        {
            var (c1, r1) = s.CircleOf(g);
            var (c2, r2) = s.CircleOf(h);
            result.AddRange(CircleCircle(c1, r1, c2, r2));
        }
        return result;
    }

    /// <summary>
    /// How far a line may miss a circle (or two circles each other) and still touch it: a line drawn tangent to a circle
    /// lies a rounding error beside it (e.g. 6e-12 mm), and the touching point must count as a cut.
    /// </summary>
    private static double TouchTolerance(double r) => 1e-7 * Math.Max(1, r);

    private static IEnumerable<Point2> LineCircle(Point2 a, Point2 b, Point2 c, double r)
    {
        var d = b - a;
        var len = d.Length;
        if (len < 1e-12) yield break;
        var u = d / len;
        var foot = a + u * Point2.Dot(c - a, u);
        var dist = Point2.Distance(foot, c);
        var tol = TouchTolerance(r);
        if (dist > r + tol) yield break;
        // Touching (tangent): one point, the foot of the centre on the line.
        if (dist >= r - tol)
        {
            yield return foot;
            yield break;
        }
        var h = Math.Sqrt(r * r - dist * dist);
        yield return foot - u * h;
        yield return foot + u * h;
    }

    private static IEnumerable<Point2> CircleCircle(Point2 c1, double r1, Point2 c2, double r2)
    {
        var d = c2 - c1;
        var dist = d.Length;
        var tol = TouchTolerance(Math.Max(r1, r2));
        if (dist < 1e-12 || dist > r1 + r2 + tol || dist < Math.Abs(r1 - r2) - tol) yield break;
        var u = d / dist;
        // Touching from outside or inside: one point on the line of the centres.
        if (dist >= r1 + r2 - tol)
        {
            yield return c1 + u * r1;
            yield break;
        }
        if (dist <= Math.Abs(r1 - r2) + tol)
        {
            yield return c1 + u * (r1 >= r2 ? r1 : -r1);
            yield break;
        }
        var a = (r1 * r1 - r2 * r2 + dist * dist) / (2 * dist);
        var h = Math.Sqrt(Math.Max(0, r1 * r1 - a * a));
        var m = c1 + u * a;
        yield return m - Perp(u) * h;
        yield return m + Perp(u) * h;
    }

    /// <summary>Whether a point of the carrier lies on the geometry itself (within its ends).</summary>
    private static bool OnExtent(Sketch s, SketchGeometry g, Point2 p, double tol)
    {
        var t = ParamOf(s, g, p);
        return g.Kind switch
        {
            SketchGeometryKind.Line => t >= -tol / Math.Max(Point2.Distance(s.P(g.Points[0]), s.P(g.Points[1])), 1e-12)
                                       && t <= 1 + tol / Math.Max(Point2.Distance(s.P(g.Points[0]), s.P(g.Points[1])), 1e-12),
            SketchGeometryKind.Arc => t <= EndParam(s, g) + tol / Math.Max(s.CircleOf(g).Radius, 1e-12)
                                      || t >= 2 * Math.PI - tol / Math.Max(s.CircleOf(g).Radius, 1e-12),
            _ => true,
        };
    }

    /// <summary>A cut of a geometry by another one: where along it (<see cref="ParamOf"/>) and by which.</summary>
    public readonly record struct Cut(double T, int Cutter, Point2 At);

    /// <summary>Where the other geometry (lines, circles and arcs, also construction geometry) crosses a geometry.</summary>
    public static List<Cut> Cuts(Sketch s, SketchGeometry g, bool beyondEnds = false)
    {
        var tol = 1e-7 * Scale(s);
        var cuts = new List<Cut>();
        foreach (var h in s.Geometry)
        {
            if (h.Id == g.Id || h.Kind == SketchGeometryKind.Point) continue;
            foreach (var p in CarrierIntersections(s, g, h))
            {
                if (!OnExtent(s, h, p, tol) && !EndAt(h, p)) continue;
                if (!beyondEnds && !OnExtent(s, g, p, tol)) continue;
                cuts.Add(new Cut(ParamOf(s, g, p), h.Id, p));
            }
        }
        return cuts;

        // An end of the other geometry that lies on this one, beside the crossing: where a line touches a circle, its
        // end held on the circle sits a little along the tangent from the touching point (e.g. 3e-5 mm), because along
        // the tangent the distance from the circle hardly changes. It ends there all the same.
        bool EndAt(SketchGeometry h, Point2 p)
        {
            if (h.Kind is not (SketchGeometryKind.Line or SketchGeometryKind.Arc)) return false;
            var ends = h.Kind == SketchGeometryKind.Line ? new[] { h.Points[0], h.Points[1] } : [h.Points[1], h.Points[2]];
            return ends.Any(e => Point2.Distance(s.P(e), p) <= 1e-3 * Scale(s) && DistanceTo(s, g, s.P(e)) <= 10 * tol);
        }
    }

    /// <summary>Distance of a point from the line or circle that carries a geometry.</summary>
    private static double DistanceTo(Sketch s, SketchGeometry g, Point2 p)
    {
        if (g.Kind == SketchGeometryKind.Line)
        {
            var a = s.P(g.Points[0]);
            var d = s.P(g.Points[1]) - a;
            return d.Length < 1e-15 ? Point2.Distance(p, a) : Math.Abs(Point2.Cross(d, p - a)) / d.Length;
        }
        var (c, r) = s.CircleOf(g);
        return Math.Abs(Point2.Distance(p, c) - r);
    }

    /// <summary>A circular arc as a path: centre, radius, start angle and counter-clockwise sweep.</summary>
    public static Path2 ArcPath(Point2 c, double r, double start, double sweep)
    {
        var parts = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2)));
        var v = new List<Vertex>();
        for (var k = 0; k < parts; k++)
            v.Add(new Vertex((c + Point2.FromAngle(start + sweep * k / parts, r)).ToPoint3(), Math.Tan(sweep / parts / 4)));
        v.Add(new Vertex((c + Point2.FromAngle(start + sweep, r)).ToPoint3()));
        return new Path2(v, false);
    }

    /// <summary>The part of a geometry between two <see cref="ParamOf"/> values, as a path.</summary>
    public static Path2 PartPath(Sketch s, SketchGeometry g, double from, double to)
    {
        if (g.Kind == SketchGeometryKind.Line) return Path2.FromPoints([PointAt(s, g, from), PointAt(s, g, to)], false);
        var (c, r) = s.CircleOf(g);
        var start = g.Kind == SketchGeometryKind.Arc ? (s.P(g.Points[1]) - c).Angle : 0;
        return ArcPath(c, r, start + from, to - from);
    }

    // ================================================================== trim and extend

    /// <summary>
    /// A piece of a geometry that a trim removes: from <see cref="From"/> to <see cref="To"/> (see <see cref="ParamOf"/>),
    /// cut there by the geometry <see cref="FromCutter"/> and <see cref="ToCutter"/> (none: an end of the geometry).
    /// <see cref="Whole"/>: no cuts, the geometry goes.
    /// </summary>
    public sealed record TrimPiece(int Geo, double From, double To, int? FromCutter, int? ToCutter, bool Whole);

    /// <summary>
    /// The piece a trim at <paramref name="at"/> removes: between the cuts on either side of it. Null when it cannot be
    /// trimmed (a circle cut only once).
    /// </summary>
    public static TrimPiece? PieceAt(Sketch s, int geoId, Point2 at)
    {
        if (s.Geo(geoId) is not { Kind: not SketchGeometryKind.Point } g || g.Points.Contains(Sketch.OriginId)) return null;
        var end = EndParam(s, g);
        var tc = ParamOf(s, g, at);
        var tolT = g.Kind == SketchGeometryKind.Line ? 1e-7 : 1e-7;
        var cuts = Cuts(s, g).Where(c => g.Kind == SketchGeometryKind.Circle || c.T > tolT && c.T < end - tolT)
            .GroupBy(c => Math.Round(c.T, 7)).Select(grp => grp.First()).OrderBy(c => c.T).ToList();
        if (g.Kind == SketchGeometryKind.Circle)
        {
            if (cuts.Count == 0) return new TrimPiece(g.Id, 0, 2 * Math.PI, null, null, true);
            if (cuts.Count == 1) return null;
            // The cuts on either side of the click, going round.
            var next = cuts.FirstOrDefault(c => c.T > tc);
            var prev = cuts.LastOrDefault(c => c.T < tc);
            if (next == default) next = cuts[0] with { T = cuts[0].T + 2 * Math.PI };
            if (prev == default) prev = cuts[^1] with { T = cuts[^1].T - 2 * Math.PI };
            return new TrimPiece(g.Id, prev.T, next.T, prev.Cutter, next.Cutter, false);
        }
        if (g.Kind == SketchGeometryKind.Arc && tc > end) tc = tc - end < 2 * Math.PI - tc ? end : 0;
        var lo = cuts.LastOrDefault(c => c.T < tc);
        var hi = cuts.FirstOrDefault(c => c.T > tc);
        bool none(Cut c) => c == default;
        if (none(lo) && none(hi)) return new TrimPiece(g.Id, 0, end, null, null, true);
        return new TrimPiece(g.Id, none(lo) ? 0 : lo.T, none(hi) ? end : hi.T, none(lo) ? null : lo.Cutter, none(hi) ? null : hi.Cutter, false);
    }

    /// <summary>The removed piece as a path (for the preview).</summary>
    public static Path2 PiecePath(Sketch s, TrimPiece piece) =>
        s.Geo(piece.Geo) is { } g ? PartPath(s, g, piece.From, piece.To) : new Path2([], false);

    /// <summary>Constraints that hold a point (it moves away from them).</summary>
    private static void DropConstraintsOf(Sketch s, int point) =>
        s.Constraints.RemoveAll(c => c.Refs.Contains(point) || c.Refs.Any(r => s.Geo(r) is { Kind: SketchGeometryKind.Point } pg && pg.Points[0] == point));

    /// <summary>Length dimensions of a line (they no longer hold when it is cut or extended).</summary>
    private static void DropLength(Sketch s, SketchGeometry g) =>
        s.Constraints.RemoveAll(c => c.Refs.Length == 1 && c.Refs[0] == g.Id
                                     && c.Kind is ConstraintKind.Distance or ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance);

    /// <summary>
    /// Points held at the middle or at a share of a line or arc (Midpoint, Segment): cut, it is shorter, and kept they
    /// would pull what hangs on them along or refuse the trim. Returns how many went.
    /// </summary>
    private static int DropShares(Sketch s, SketchGeometry g) =>
        s.Constraints.RemoveAll(c => c.Kind is ConstraintKind.Midpoint or ConstraintKind.Fraction && c.Refs.Length == 2 && c.Refs[1] == g.Id);

    /// <summary>
    /// Removes the piece of a geometry (see <see cref="PieceAt"/>). The new ends stay on the geometry that cut them
    /// (Point on object); a piece out of the middle leaves two parts, held in line (Collinear) or on one circle
    /// (Concentric, Equal). Returns the new constraints.
    /// </summary>
    public static List<int> Trim(Sketch s, TrimPiece piece) => Trim(s, piece, out _);

    /// <inheritdoc cref="Trim(Sketch, TrimPiece)"/>
    /// <param name="note">What else changed (constraints removed with the cut part), or null.</param>
    public static List<int> Trim(Sketch s, TrimPiece piece, out string? note)
    {
        note = null;
        var made = new List<int>();
        if (s.Geo(piece.Geo) is not { } g) return made;
        if (piece.Whole)
        {
            s.Remove([g.Id]);
            return made;
        }
        void Hold(int point, int? cutter)
        {
            if (cutter is not { } c || s.Geo(c) is not { } h) return;
            // Cut where the cutter ends (a corner): joined to that end, so that the outline closes exactly there.
            if (h.Kind is SketchGeometryKind.Line or SketchGeometryKind.Arc)
            {
                var ends = h.Kind == SketchGeometryKind.Line ? new[] { h.Points[0], h.Points[1] } : [h.Points[1], h.Points[2]];
                var at = s.P(point);
                var end = ends.Where(e => Point2.Distance(s.P(e), at) <= 1e-3 * Scale(s)).OrderBy(e => Point2.Distance(s.P(e), at)).Cast<int?>().FirstOrDefault();
                if (end is { } joined)
                {
                    s.Point(point)!.Position = s.P(joined);
                    made.Add(s.AddConstraint(ConstraintKind.Coincident, [point, joined]).Id);
                    return;
                }
            }
            if (TangentPair(s, g, h) is var (line, round))
            {
                HoldAtTouch(point, line, round);
                return;
            }
            made.Add(s.AddConstraint(ConstraintKind.PointOnObject, [point, c]).Id);
        }
        // Where a line touches a circle, "point on the circle" cannot be solved well (the line and the circle meet in
        // a double point): the end is held at the foot of the centre on the line instead.
        void HoldAtTouch(int point, SketchGeometry line, SketchGeometry round)
        {
            var centre = round.Points[0];
            var dir = s.P(line.Points[1]) - s.P(line.Points[0]);
            if (Math.Abs(dir.X) <= 1e-9 * dir.Length)
                made.Add(s.AddConstraint(ConstraintKind.Horizontal, [point, centre]).Id); // a vertical line: level with the centre
            else if (Math.Abs(dir.Y) <= 1e-9 * dir.Length)
                made.Add(s.AddConstraint(ConstraintKind.Vertical, [point, centre]).Id); // a horizontal line: above or below it
            else
            {
                // Otherwise a construction line from the centre to the end, square to the line.
                var radius = s.AddLine(s.P(centre), s.P(point), construction: true);
                made.Add(s.AddConstraint(ConstraintKind.Coincident, [radius.Points[0], centre]).Id);
                made.Add(s.AddConstraint(ConstraintKind.Coincident, [radius.Points[1], point]).Id);
                made.Add(s.AddConstraint(ConstraintKind.Perpendicular, [radius.Id, line.Id]).Id);
            }
        }
        var end = EndParam(s, g);
        var from = PointAt(s, g, piece.From);
        var to = PointAt(s, g, piece.To);
        switch (g.Kind)
        {
            case SketchGeometryKind.Circle:
            {
                // What is left is the arc from the end of the piece round to its start.
                var centre = g.Points[0];
                var start = s.AddPoint(to).Id;
                var stop = s.AddPoint(from).Id;
                g.Kind = SketchGeometryKind.Arc;
                g.Points = [centre, start, stop];
                Hold(start, piece.ToCutter);
                Hold(stop, piece.FromCutter);
                break;
            }
            case SketchGeometryKind.Line or SketchGeometryKind.Arc:
            {
                // Line: points [a, b]; arc: [centre, a, b].
                var ia = g.Kind == SketchGeometryKind.Line ? 0 : 1;
                var a = g.Points[ia];
                var b = g.Points[ia + 1];
                var atStart = piece.From <= 1e-9;
                var atEnd = piece.To >= end - 1e-9;
                if (g.Kind == SketchGeometryKind.Line) DropLength(s, g);
                if (DropShares(s, g) > 0)
                    note = T("Trim: the midpoint or division points on the trimmed geometry were removed, as its length changed.");
                if (atStart)
                {
                    DropConstraintsOf(s, a);
                    s.Point(a)!.Position = to;
                    Hold(a, piece.ToCutter);
                }
                else if (atEnd)
                {
                    DropConstraintsOf(s, b);
                    s.Point(b)!.Position = from;
                    Hold(b, piece.FromCutter);
                }
                else
                {
                    // Out of the middle: the far part becomes a new geometry that takes over the end b.
                    var bPos = s.P(b);
                    var part = g.Kind == SketchGeometryKind.Line
                        ? s.AddLine(to, bPos, g.Construction)
                        : s.AddArc(s.P(g.Points[0]), to, bPos, g.Construction);
                    var ib = g.Kind == SketchGeometryKind.Line ? 1 : 2;
                    var newEnd = part.Points[ib];
                    foreach (var c in s.Constraints)
                        c.Refs = c.Refs.Select(r => r == b ? newEnd : r).ToArray();
                    s.Point(b)!.Position = from;
                    Hold(b, piece.FromCutter);
                    Hold(part.Points[ib - 1], piece.ToCutter);
                    if (g.Kind == SketchGeometryKind.Line)
                        made.Add(s.AddConstraint(ConstraintKind.Collinear, [g.Id, part.Id]).Id);
                    else
                    {
                        made.Add(s.AddConstraint(ConstraintKind.Concentric, [g.Id, part.Id]).Id);
                        made.Add(s.AddConstraint(ConstraintKind.Equal, [g.Id, part.Id]).Id);
                    }
                }
                break;
            }
        }
        return made;
    }

    // ================================================================== split and segment

    /// <summary>
    /// Splits a line, arc or circle at the point of it nearest to <paramref name="at"/> (as Split Entities in
    /// SolidWorks): a line or arc becomes two, joined there and held in line (Collinear) or on one circle (Concentric,
    /// Equal); a circle becomes an arc starting and ending there, which further splits divide. Returns the new geometry
    /// and constraints; empty and the reason when it cannot be split there.
    /// </summary>
    public static List<int> Split(Sketch s, int geoId, Point2 at, out string? error)
    {
        error = null;
        var made = new List<int>();
        if (s.Geo(geoId) is not { Kind: not SketchGeometryKind.Point } g || g.Points.Contains(Sketch.OriginId))
        {
            error = T("Split: click a line, arc or circle.");
            return made;
        }
        var t = ParamOf(s, g, at);
        var end = EndParam(s, g);
        if (g.Kind == SketchGeometryKind.Line) t = Math.Clamp(t, 0, 1);
        var p = PointAt(s, g, t);
        if (g.Kind == SketchGeometryKind.Circle)
        {
            // Round from the point back to it.
            var start = s.AddPoint(p).Id;
            var stop = s.AddPoint(p).Id;
            g.Kind = SketchGeometryKind.Arc;
            g.Points = [g.Points[0], start, stop];
            made.Add(s.AddConstraint(ConstraintKind.Coincident, [start, stop]).Id);
            return made;
        }
        var tol = 1e-6;
        var nearEnd = g.Kind == SketchGeometryKind.Line ? t < tol || t > 1 - tol
            : (t < tol || t > end - tol) && Point2.Distance(s.P(g.Points[1]), s.P(g.Points[2])) > 1e-9;
        if (nearEnd)
        {
            error = T("Split: click between the ends, not on one.");
            return made;
        }
        var ia = g.Kind == SketchGeometryKind.Line ? 0 : 1;
        var b = g.Points[ia + 1];
        var bPos = s.P(b);
        var part = g.Kind == SketchGeometryKind.Line
            ? s.AddLine(p, bPos, g.Construction)
            : s.AddArc(s.P(g.Points[0]), p, bPos, g.Construction);
        made.Add(part.Id);
        // The far end goes to the new part with what holds it; the old geometry ends at the split.
        var newEnd = part.Points[ia + 1];
        foreach (var c in s.Constraints)
            c.Refs = c.Refs.Select(r => r == b ? newEnd : r).ToArray();
        if (g.Kind == SketchGeometryKind.Line) DropLength(s, g);
        s.Point(b)!.Position = p;
        made.Add(s.AddConstraint(ConstraintKind.Coincident, [b, part.Points[ia]]).Id);
        if (g.Kind == SketchGeometryKind.Line)
            made.Add(s.AddConstraint(ConstraintKind.Collinear, [g.Id, part.Id]).Id);
        else
        {
            made.Add(s.AddConstraint(ConstraintKind.Concentric, [g.Id, part.Id]).Id);
            made.Add(s.AddConstraint(ConstraintKind.Equal, [g.Id, part.Id]).Id);
        }
        return made;
    }

    /// <summary>
    /// Segment (as in SolidWorks): <paramref name="count"/> − 1 points dividing a line or arc into equal parts, held
    /// there when it changes (Fraction). Returns the new points and constraints; empty and the reason when it does not fit.
    /// </summary>
    public static List<int> Segment(Sketch s, int geoId, int count, out string? error)
    {
        error = null;
        var made = new List<int>();
        if (s.Geo(geoId) is not { Kind: SketchGeometryKind.Line or SketchGeometryKind.Arc } g)
        {
            error = T("Segment: select a line or an arc.");
            return made;
        }
        if (count < 2)
        {
            error = T("Segment: the number of parts must be at least 2.");
            return made;
        }
        var end = EndParam(s, g);
        for (var k = 1; k < count; k++)
        {
            var share = (double)k / count;
            var point = s.AddPointGeometry(PointAt(s, g, share * end));
            made.Add(point.Id);
            made.Add(s.AddConstraint(ConstraintKind.Fraction, [point.Points[0], g.Id], [share]).Id);
        }
        return made;
    }

    /// <summary>
    /// Where an extend at <paramref name="at"/> goes: the end of the line or arc nearer to it, to the next geometry
    /// beyond it. Null when nothing lies in the way.
    /// </summary>
    public static (int Point, Point2 To, int Cutter, Path2 Path)? ExtendTarget(Sketch s, int geoId, Point2 at)
    {
        if (s.Geo(geoId) is not { Kind: SketchGeometryKind.Line or SketchGeometryKind.Arc } g) return null;
        var end = EndParam(s, g);
        var tc = ParamOf(s, g, at);
        var cuts = Cuts(s, g, beyondEnds: true);
        if (g.Kind == SketchGeometryKind.Line)
        {
            var atStart = tc < 0.5;
            var len = Point2.Distance(s.P(g.Points[0]), s.P(g.Points[1]));
            var tol = 1e-7 * Scale(s) / Math.Max(len, 1e-12);
            var beyond = atStart ? cuts.Where(c => c.T < -tol).OrderByDescending(c => c.T) : cuts.Where(c => c.T > 1 + tol).OrderBy(c => c.T);
            if (!beyond.Any()) return null;
            var cut = beyond.First();
            var from = atStart ? 0.0 : 1.0;
            return (g.Points[atStart ? 0 : 1], cut.At, cut.Cutter, Path2.FromPoints([PointAt(s, g, from), cut.At], false));
        }
        else
        {
            // Arc: the end nearer to the click, on round beyond it (the angles past the sweep).
            if (tc > end) tc = tc - end < 2 * Math.PI - tc ? end : 0;
            var atStart = tc < end / 2;
            var tol = 1e-7;
            var free = cuts.Where(c => c.T > end + tol && c.T < 2 * Math.PI - tol).ToList();
            if (free.Count == 0) return null;
            // Past the end: the smallest angle beyond the sweep; before the start: the largest one.
            var cut = atStart ? free.OrderByDescending(c => c.T).First() : free.OrderBy(c => c.T).First();
            var path = atStart ? PartPath(s, g, cut.T - 2 * Math.PI, 0) : PartPath(s, g, end, cut.T);
            return (g.Points[atStart ? 1 : 2], cut.At, cut.Cutter, path);
        }
    }

    /// <summary>Extends a line or arc to the next geometry (see <see cref="ExtendTarget"/>); its end stays on it.</summary>
    public static List<int> Extend(Sketch s, int geoId, Point2 at, out string? error)
    {
        error = null;
        if (ExtendTarget(s, geoId, at) is not { } target)
        {
            error = T("Extend: nothing to extend to beyond that end.");
            return [];
        }
        var g = s.Geo(geoId)!;
        if (g.Kind == SketchGeometryKind.Line) DropLength(s, g);
        DropConstraintsOf(s, target.Point);
        s.Point(target.Point)!.Position = target.To;
        return [s.AddConstraint(ConstraintKind.PointOnObject, [target.Point, target.Cutter]).Id];
    }

    // ================================================================== offset

    /// <summary>A geometry of a chain and whether the chain runs through it backwards.</summary>
    private readonly record struct Link(SketchGeometry G, bool Reversed);

    /// <summary>The end points of a line or arc in its own direction: line [a, b], arc [start, end].</summary>
    private static (int A, int B) EndsOf(SketchGeometry g) =>
        g.Kind == SketchGeometryKind.Line ? (g.Points[0], g.Points[1]) : (g.Points[1], g.Points[2]);

    /// <summary>The selected lines and arcs joined end to end into chains (circles each on their own).</summary>
    private static List<(List<Link> Links, bool Closed)> Chains(Sketch s, List<SketchGeometry> geometry)
    {
        var tol = 1e-6 * Scale(s);
        var chains = new List<(List<Link>, bool)>();
        foreach (var c in geometry.Where(g => g.Kind == SketchGeometryKind.Circle)) chains.Add(([new Link(c, false)], true));
        var open = geometry.Where(g => g.Kind is SketchGeometryKind.Line or SketchGeometryKind.Arc).ToList();
        int? Neighbour(SketchGeometry g, Point2 at, List<SketchGeometry> among) =>
            among.FindIndex(h => h != g && (Point2.Distance(s.P(EndsOf(h).A), at) < tol || Point2.Distance(s.P(EndsOf(h).B), at) < tol)) is var i and >= 0 ? i : null;
        while (open.Count > 0)
        {
            // Start at a geometry with a free end, so that an open chain is walked from one end.
            var first = open.FirstOrDefault(g => Neighbour(g, s.P(EndsOf(g).A), open) == null) ?? open[0];
            open.Remove(first);
            var links = new List<Link> { new(first, false) };
            var tip = s.P(EndsOf(first).B);
            while (Neighbour(first, tip, open) is { } i)
            {
                var next = open[i];
                open.RemoveAt(i);
                var reversed = Point2.Distance(s.P(EndsOf(next).B), tip) < tol;
                links.Add(new Link(next, reversed));
                tip = s.P(reversed ? EndsOf(next).A : EndsOf(next).B);
                first = next;
            }
            var startPoint = s.P(EndsOf(links[0].G).A);
            chains.Add((links, links.Count > 1 && Point2.Distance(tip, startPoint) < tol));
        }
        return chains;
    }

    /// <summary>The offset carrier of one geometry: a line (point and direction) or a circle (centre and radius).</summary>
    private readonly record struct Carrier(bool IsLine, Point2 P, Point2 D, double R);

    /// <summary>
    /// Offsets the selected lines, arcs and circles by <paramref name="distance"/> (a value or formula) to the side
    /// of <paramref name="side"/> (as Offset Entities in SolidWorks). Lines and arcs that join end to end are offset
    /// as one chain whose copies join again (at a corner they are made to meet). One Offset dimension holds all
    /// copies: lines parallel at the distance, circles and arcs concentric with the radius changed by it.
    /// </summary>
    public static List<int> Offset(Sketch s, IReadOnlyList<int> selection, string distance, Point2 side, out string? error)
    {
        error = null;
        double d;
        try
        {
            var variables = s.NamedValues(out _);
            d = SketchExpression.Evaluate(distance, n => variables.TryGetValue(n, out var v) ? v : null);
        }
        catch (FormatException ex)
        {
            error = ex.Message;
            return [];
        }
        if (d <= 0)
        {
            error = T("The distance must be greater than 0.");
            return [];
        }
        var geometry = selection
            .SelectMany(id => s.Geo(id) is { } g ? [g] : s.IsPoint(id) ? s.GeometryOf(id) : [])
            .Where(g => g.Kind != SketchGeometryKind.Point && !g.Points.Contains(Sketch.OriginId)).Distinct().ToList();
        if (geometry.Count == 0)
        {
            error = T("Offset: select lines, arcs or circles.");
            return [];
        }

        var refs = new List<int>();
        var data = new List<double>();
        var made = new List<int>();
        var tol = 1e-6 * Scale(s);
        foreach (var (links, closed) in Chains(s, geometry))
        {
            // The side: left (+1) or right (−1) of the chain where it comes nearest to the side point.
            var nearest = links.MinBy(l => s.DistanceTo(l.G, side));
            var sign = SideOf(s, nearest, side);

            // Carriers of the copies.
            var carriers = new List<Carrier>();
            foreach (var (g, reversed) in links)
            {
                if (g.Kind == SketchGeometryKind.Line)
                {
                    var a = s.P(g.Points[0]);
                    var dir = (s.P(g.Points[1]) - a).Normalized();
                    var left = Perp(dir) * (reversed ? -1 : 1);
                    carriers.Add(new Carrier(true, a + left * (sign * d), dir, 0));
                }
                else
                {
                    var (c, r) = s.CircleOf(g);
                    // Travelling counter-clockwise the centre is on the left.
                    var r2 = r - sign * d * (reversed ? -1 : 1);
                    if (r2 <= tol)
                    {
                        error = T("Offset: the distance is larger than the radius of an arc or circle.");
                        return [];
                    }
                    carriers.Add(new Carrier(false, c, default, r2));
                }
            }
            // The copy of a point of the chain on a carrier: straight across (a line) or along the radius.
            Point2 Across(int i, Point2 p) => carriers[i].IsLine
                ? carriers[i].P + carriers[i].D * Point2.Dot(p - carriers[i].P, carriers[i].D)
                : carriers[i].P + (p - carriers[i].P).Normalized() * carriers[i].R;

            // Joints: where the copies of neighbours meet; tangent joints need no corner.
            var n = links.Count;
            var isCircle = links[0].G.Kind == SketchGeometryKind.Circle;
            var joints = isCircle ? 0 : closed ? n : n - 1;
            var corner = new Point2[n + 1];
            var tangent = new bool[n + 1];
            for (var j = 0; j < joints; j++)
            {
                var i1 = j;
                var i2 = (j + 1) % n;
                var at = s.P(links[i1].Reversed ? EndsOf(links[i1].G).A : EndsOf(links[i1].G).B);
                var p1 = Across(i1, at);
                var p2 = Across(i2, at);
                if (Point2.Distance(p1, p2) < tol)
                {
                    tangent[j] = true;
                    corner[j] = p1;
                    continue;
                }
                var meets = Meet(carriers[i1], carriers[i2]);
                if (meets.Count == 0)
                {
                    error = T("Offset: the copies of two joined pieces do not meet; try a smaller distance.");
                    return [];
                }
                var mid = (p1 + p2) * 0.5;
                corner[j] = meets.MinBy(m => Point2.Distance(m, mid));
            }

            // The copies, in the direction of their originals.
            var copies = new List<SketchGeometry>();
            for (var i = 0; i < n; i++)
            {
                var (g, reversed) = links[i];
                if (g.Kind == SketchGeometryKind.Circle)
                {
                    var circle = s.AddCircle(carriers[i].P, carriers[i].R, g.Construction);
                    copies.Add(circle);
                    made.Add(circle.Id);
                    continue;
                }
                var (a, b) = EndsOf(g);
                // Start of the travel through this piece: the joint before it (or the free end); end: the joint after.
                Point2 travelStart = i > 0 || closed ? corner[(i - 1 + n) % n] : Across(i, s.P(reversed ? b : a));
                Point2 travelEnd = i < n - 1 || closed ? corner[i] : Across(i, s.P(reversed ? a : b));
                var (pa, pb) = reversed ? (travelEnd, travelStart) : (travelStart, travelEnd);
                SketchGeometry copy;
                if (g.Kind == SketchGeometryKind.Line) copy = s.AddLine(pa, pb, g.Construction);
                else
                {
                    copy = new SketchGeometry
                    {
                        Id = s.NextId++, Kind = SketchGeometryKind.Arc, Construction = g.Construction,
                        Points = [s.AddPoint(carriers[i].P).Id, s.AddPoint(pa).Id, s.AddPoint(pb).Id],
                    };
                    s.Geometry.Add(copy);
                    var oc = s.P(g.Points[0]);
                    var sweep = Sketch.ArcSweep(oc, s.P(g.Points[1]), s.P(g.Points[2]));
                    var copySweep = Sketch.ArcSweep(carriers[i].P, pa, pb);
                    if (Math.Abs(copySweep - sweep) > Math.PI * 0.9)
                    {
                        error = T("Offset: an arc vanishes at this distance; try a smaller distance.");
                        return [];
                    }
                }
                copies.Add(copy);
                made.Add(copy.Id);
            }

            for (var i = 0; i < n; i++)
            {
                var (g, reversed) = links[i];
                var copy = copies[i];
                double sideOf;
                if (g.Kind == SketchGeometryKind.Line)
                    sideOf = Sketch.SignedDistance(s.P(copy.Points[0]), s.P(g.Points[0]), s.P(g.Points[1])) < 0 ? -1 : 1;
                else
                    sideOf = s.CircleOf(copy).Radius > s.CircleOf(g).Radius ? 1 : -1;
                // Ends held opposite the original's: free ends of an open chain and tangent joints.
                var ends = 0;
                if (g.Kind != SketchGeometryKind.Circle)
                {
                    var beforeFree = i == 0 && !closed;
                    var afterFree = i == n - 1 && !closed;
                    var before = beforeFree || tangent[(i - 1 + n) % n];
                    var after = afterFree || tangent[i];
                    // Bit 0: the geometry's own first end (line start, arc start).
                    var (first, second) = reversed ? (after, before) : (before, after);
                    ends = (first ? 1 : 0) | (second ? 2 : 0);
                }
                refs.Add(copy.Id);
                refs.Add(g.Id);
                data.Add(sideOf);
                data.Add(ends);
            }
            // Corners: the copies joined.
            for (var j = 0; j < joints; j++)
            {
                if (tangent[j]) continue;
                var i1 = j;
                var i2 = (j + 1) % n;
                var e1 = links[i1].Reversed ? EndsOf(copies[i1]).A : EndsOf(copies[i1]).B;
                var e2 = links[i2].Reversed ? EndsOf(copies[i2]).B : EndsOf(copies[i2]).A;
                made.Add(s.AddConstraint(ConstraintKind.Coincident, [e1, e2]).Id);
            }
        }
        var dim = s.AddConstraint(ConstraintKind.Offset, [.. refs], [.. data], distance);
        made.Add(dim.Id);
        return made;
    }

    /// <summary>+1 when <paramref name="p"/> is left of the chain where it passes the link, else −1.</summary>
    private static int SideOf(Sketch s, Link link, Point2 p)
    {
        var g = link.G;
        if (g.Kind == SketchGeometryKind.Circle) return Point2.Distance(p, s.P(g.Points[0])) < g.Radius ? 1 : -1;
        if (g.Kind == SketchGeometryKind.Line)
        {
            var side = Sketch.SignedDistance(p, s.P(g.Points[0]), s.P(g.Points[1]));
            return (side >= 0 ? 1 : -1) * (link.Reversed ? -1 : 1);
        }
        // Arc: counter-clockwise the inside is on the left.
        var (c, r) = s.CircleOf(g);
        var inside = Point2.Distance(p, c) < r;
        return (inside ? 1 : -1) * (link.Reversed ? -1 : 1);
    }

    private static List<Point2> Meet(Carrier a, Carrier b)
    {
        if (a.IsLine && b.IsLine)
        {
            var den = Cross(a.D, b.D);
            if (Math.Abs(den) < 1e-12) return [];
            return [a.P + a.D * (Cross(b.P - a.P, b.D) / den)];
        }
        if (a.IsLine != b.IsLine)
        {
            var (l, c) = a.IsLine ? (a, b) : (b, a);
            return [.. LineCircle(l.P, l.P + l.D, c.P, c.R)];
        }
        return [.. CircleCircle(a.P, a.R, b.P, b.R)];
    }

    // ================================================================== patterns

    private static List<SketchGeometry> PatternGeometry(Sketch s, IReadOnlyList<int> selection) => selection
        .SelectMany(id => s.Geo(id) is { } g ? [g] : s.IsPoint(id) ? s.GeometryOf(id) : [])
        .Where(g => !g.Points.Contains(Sketch.OriginId)).Distinct().ToList();

    /// <summary>
    /// Copies a geometry with its points moved by <paramref name="move"/>; each point is held by the constraint that
    /// <paramref name="hold"/> makes (point, copy, half: 0 both coordinates, 1 X only, 2 Y only). An arc's end takes
    /// only the coordinate along which the arc runs there more steeply, as its radius ties it already.
    /// </summary>
    private static SketchGeometry CopyGeometry(Sketch s, SketchGeometry g, Func<Point2, Point2> move, Action<int, int, int> hold, List<int> made)
    {
        var points = new int[g.Points.Length];
        for (var i = 0; i < g.Points.Length; i++)
        {
            var p = g.Points[i];
            var q = s.AddPoint(move(s.P(p))).Id;
            points[i] = q;
            var half = 0;
            if (g.Kind == SketchGeometryKind.Arc && i == 2)
            {
                var u = (s.P(q) - s.P(points[0])).Normalized();
                var tangent = Perp(u);
                half = Math.Abs(tangent.X) >= Math.Abs(tangent.Y) ? 1 : 2;
            }
            hold(p, q, half);
        }
        var copy = new SketchGeometry { Id = s.NextId++, Kind = g.Kind, Points = points, Radius = g.Radius, Construction = g.Construction };
        s.Geometry.Add(copy);
        made.Add(copy.Id);
        if (g.Kind == SketchGeometryKind.Circle) made.Add(s.AddConstraint(ConstraintKind.Equal, [g.Id, copy.Id]).Id);
        return copy;
    }

    /// <summary>
    /// A linear pattern: <paramref name="count"/> − 1 copies of the selected geometry, each <paramref name="spacing"/>
    /// (a value or formula) further in the direction <paramref name="angle"/> (degrees from X). A construction line
    /// from the first point of the first geometry to its first copy gives direction and spacing (its length is a
    /// dimension; along X or Y it is horizontal or vertical); the copies follow it and the originals.
    /// </summary>
    public static List<int> LinearPattern(Sketch s, IReadOnlyList<int> selection, int count, string spacing, double angle, out string? error)
    {
        error = null;
        var geometry = PatternGeometry(s, selection);
        if (geometry.Count == 0)
        {
            error = T("Pattern: select the geometry to copy.");
            return [];
        }
        if (count < 2)
        {
            error = T("Pattern: the number must be at least 2.");
            return [];
        }
        double step;
        try
        {
            var variables = s.NamedValues(out _);
            step = SketchExpression.Evaluate(spacing, n => variables.TryGetValue(n, out var v) ? v : null);
        }
        catch (FormatException ex)
        {
            error = ex.Message;
            return [];
        }
        if (step <= 0)
        {
            error = T("The spacing must be greater than 0.");
            return [];
        }
        var made = new List<int>();
        var origin = geometry[0].Points[0];
        var dir = Point2.FromAngle(angle * Math.PI / 180, 1);
        var v = dir * step;
        var axis = s.AddLine(s.P(origin), s.P(origin) + v, construction: true);
        made.Add(axis.Id);
        made.Add(s.AddConstraint(ConstraintKind.Coincident, [axis.Points[0], origin]).Id);
        var normalized = Angles.Normalize(angle * Math.PI / 180);
        if (Math.Abs(Math.Sin(normalized)) < 1e-9) made.Add(s.AddConstraint(ConstraintKind.Horizontal, [axis.Id]).Id);
        else if (Math.Abs(Math.Cos(normalized)) < 1e-9) made.Add(s.AddConstraint(ConstraintKind.Vertical, [axis.Id]).Id);
        made.Add(s.AddConstraint(ConstraintKind.Distance, [axis.Id], expression: spacing).Id);
        for (var k = 1; k < count; k++)
        {
            var kk = k;
            foreach (var g in geometry)
                CopyGeometry(s, g, p => p + v * kk,
                    (p, q, half) => made.Add(s.AddConstraint(ConstraintKind.LinearCopy, [p, q, axis.Id], half == 0 ? [kk] : [kk, half]).Id), made);
        }
        return made;
    }

    /// <summary>
    /// A circular pattern: <paramref name="count"/> copies in all (the original included) round
    /// <paramref name="centre"/> over <paramref name="total"/> degrees (a value or formula; 360 spaces them evenly
    /// round, less puts the last one at that angle). Two construction lines from the centre, to a point of the
    /// geometry and to its first copy, give the step as an angle dimension; the copies follow them and the originals.
    /// <paramref name="centrePoint"/>: the sketch point the centre was clicked on, if any.
    /// </summary>
    public static List<int> CircularPattern(Sketch s, IReadOnlyList<int> selection, int count, string total, Point2 centre, int? centrePoint, out string? error)
    {
        error = null;
        var geometry = PatternGeometry(s, selection);
        if (geometry.Count == 0)
        {
            error = T("Pattern: select the geometry to copy.");
            return [];
        }
        if (count < 2)
        {
            error = T("Pattern: the number must be at least 2.");
            return [];
        }
        double totalValue;
        try
        {
            var variables = s.NamedValues(out _);
            totalValue = SketchExpression.Evaluate(total, n => variables.TryGetValue(n, out var v) ? v : null);
        }
        catch (FormatException ex)
        {
            error = ex.Message;
            return [];
        }
        var full = Math.Abs(Math.Abs(totalValue) - 360) < 1e-9;
        var stepDegrees = full ? totalValue / count : totalValue / (count - 1);
        if (Math.Abs(stepDegrees) < 1e-6)
        {
            error = T("Pattern: the angle must not be 0.");
            return [];
        }
        // The point of the geometry farthest from the centre carries the first construction line.
        var reference = geometry.SelectMany(g => g.Points).MaxBy(p => Point2.Distance(s.P(p), centre));
        if (Point2.Distance(s.P(reference), centre) < 1e-9)
        {
            error = T("Pattern: the geometry lies on the centre.");
            return [];
        }
        var step = stepDegrees * Math.PI / 180;
        Point2 Turn(Point2 p, double a)
        {
            var (sin, cos) = Math.SinCos(a);
            var v = p - centre;
            return centre + new Point2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
        }
        var made = new List<int>();
        var first = s.AddLine(centre, s.P(reference), construction: true);
        var second = s.AddLine(centre, Turn(s.P(reference), step), construction: true);
        made.Add(first.Id);
        made.Add(second.Id);
        if (centrePoint is { } cp) made.Add(s.AddConstraint(ConstraintKind.Coincident, [first.Points[0], cp]).Id);
        made.Add(s.AddConstraint(ConstraintKind.Coincident, [first.Points[1], reference]).Id);
        made.Add(s.AddConstraint(ConstraintKind.Coincident, [second.Points[0], first.Points[0]]).Id);
        made.Add(s.AddConstraint(ConstraintKind.Equal, [first.Id, second.Id]).Id);
        var plain = double.TryParse(total.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);
        var divisor = full ? count : count - 1;
        var stepText = plain ? SketchCommands.Format(Math.Abs(stepDegrees)) : $"({total.Trim()}) / {divisor}";
        made.Add(s.AddConstraint(ConstraintKind.Angle, [first.Id, second.Id], [stepDegrees < 0 ? -1 : 1], stepText).Id);
        for (var k = 1; k < count; k++)
        {
            var kk = k;
            foreach (var g in geometry)
                CopyGeometry(s, g, p => Turn(p, step * kk),
                    (p, q, half) => made.Add(s.AddConstraint(ConstraintKind.CircularCopy, [p, q, first.Id, second.Id], half == 0 ? [kk] : [kk, half]).Id), made);
        }
        return made;
    }

    // ================================================================== shapes

    /// <summary>
    /// A straight slot between the centres <paramref name="a"/> and <paramref name="b"/> with the half width
    /// <paramref name="radius"/>: two half circles joined by two lines, tangent where they meet, of equal radius, their
    /// centres on the ends of a construction line between them. Returns the geometry made: [line, line, arc, arc,
    /// centre line]; the constraints are added to <paramref name="added"/>.
    /// </summary>
    public static SketchGeometry[] AddSlot(Sketch s, Point2 a, Point2 b, double radius, bool construction, List<int> added)
    {
        var d = (b - a).Normalized();
        var n = Perp(d);
        var axis = s.AddLine(a, b, construction: true);
        var top = s.AddLine(a + n * radius, b + n * radius, construction);
        var bottom = s.AddLine(b - n * radius, a - n * radius, construction);
        var arcB = s.AddArc(b, b - n * radius, b + n * radius, construction);
        var arcA = s.AddArc(a, a + n * radius, a - n * radius, construction);
        void Add(ConstraintKind kind, int[] refs, double[]? data = null) => added.Add(s.AddConstraint(kind, refs, data).Id);
        Add(ConstraintKind.Coincident, [arcA.Points[0], axis.Points[0]]);
        Add(ConstraintKind.Coincident, [arcB.Points[0], axis.Points[1]]);
        Add(ConstraintKind.Coincident, [top.Points[0], arcA.Points[1]]);
        Add(ConstraintKind.Coincident, [top.Points[1], arcB.Points[2]]);
        Add(ConstraintKind.Coincident, [bottom.Points[0], arcB.Points[1]]);
        Add(ConstraintKind.Coincident, [bottom.Points[1], arcA.Points[2]]);
        Add(ConstraintKind.Tangent, [top.Id, arcA.Id], SketchCommands.TangentData(s, top.Id, arcA.Id));
        Add(ConstraintKind.Tangent, [top.Id, arcB.Id], SketchCommands.TangentData(s, top.Id, arcB.Id));
        Add(ConstraintKind.Tangent, [bottom.Id, arcA.Id], SketchCommands.TangentData(s, bottom.Id, arcA.Id));
        Add(ConstraintKind.Tangent, [bottom.Id, arcB.Id], SketchCommands.TangentData(s, bottom.Id, arcB.Id));
        Add(ConstraintKind.Equal, [arcA.Id, arcB.Id]);
        return [top, bottom, arcA, arcB, axis];
    }

    /// <summary>
    /// A rectangle through four corners (in order round it): four lines joined at the corners, with horizontal and
    /// vertical sides when <paramref name="axisAligned"/>, else turned (opposite sides parallel, the first two sides at
    /// right angles). With <paramref name="centre"/> a construction diagonal and a construction point in its middle
    /// (the centre of the rectangle). Returns the lines (line i starts at corner i) and the centre point;
    /// the constraints are added to <paramref name="added"/>.
    /// </summary>
    public static (SketchGeometry[] Lines, int? Centre) AddRectangle(Sketch s, IReadOnlyList<Point2> corners, bool axisAligned, bool centre,
        bool construction, List<int> added)
    {
        var lines = Enumerable.Range(0, 4).Select(i => s.AddLine(corners[i], corners[(i + 1) % 4], construction)).ToArray();
        for (var i = 0; i < 4; i++)
            added.Add(s.AddConstraint(ConstraintKind.Coincident, [lines[i].Points[1], lines[(i + 1) % 4].Points[0]]).Id);
        if (axisAligned)
        {
            var d = corners[1] - corners[0];
            var (first, second) = Math.Abs(d.Y) <= Math.Abs(d.X) ? (ConstraintKind.Horizontal, ConstraintKind.Vertical) : (ConstraintKind.Vertical, ConstraintKind.Horizontal);
            for (var i = 0; i < 4; i++) added.Add(s.AddConstraint(i % 2 == 0 ? first : second, [lines[i].Id]).Id);
        }
        else
        {
            added.Add(s.AddConstraint(ConstraintKind.Parallel, [lines[0].Id, lines[2].Id]).Id);
            added.Add(s.AddConstraint(ConstraintKind.Parallel, [lines[1].Id, lines[3].Id]).Id);
            added.Add(s.AddConstraint(ConstraintKind.Perpendicular, [lines[0].Id, lines[1].Id]).Id);
        }
        if (!centre) return (lines, null);
        var diagonal = s.AddLine(corners[0], corners[2], construction: true);
        added.Add(s.AddConstraint(ConstraintKind.Coincident, [diagonal.Points[0], lines[0].Points[0]]).Id);
        added.Add(s.AddConstraint(ConstraintKind.Coincident, [diagonal.Points[1], lines[2].Points[0]]).Id);
        var middle = s.AddPointGeometry((corners[0] + corners[2]) * 0.5, construction: true);
        added.Add(s.AddConstraint(ConstraintKind.Midpoint, [middle.Points[0], diagonal.Id]).Id);
        return (lines, middle.Points[0]);
    }

    /// <summary>
    /// A regular polygon with <paramref name="sides"/> sides round <paramref name="centre"/>, a corner at
    /// <paramref name="corner"/>: lines joined at the corners, all of the same length, the corners on a construction
    /// circle. Returns the circle; the constraints are added to <paramref name="added"/>.
    /// </summary>
    public static SketchGeometry AddPolygon(Sketch s, Point2 centre, Point2 corner, int sides, bool construction, List<int> added)
    {
        var r = Point2.Distance(centre, corner);
        var a0 = (corner - centre).Angle;
        var circle = s.AddCircle(centre, r, construction: true);
        var corners = Enumerable.Range(0, sides).Select(i => centre + Point2.FromAngle(a0 + 2 * Math.PI * i / sides, r)).ToArray();
        var lines = Enumerable.Range(0, sides).Select(i => s.AddLine(corners[i], corners[(i + 1) % sides], construction)).ToArray();
        for (var i = 0; i < sides; i++)
        {
            added.Add(s.AddConstraint(ConstraintKind.Coincident, [lines[i].Points[1], lines[(i + 1) % sides].Points[0]]).Id);
            added.Add(s.AddConstraint(ConstraintKind.PointOnObject, [lines[i].Points[0], circle.Id]).Id);
            if (i > 0) added.Add(s.AddConstraint(ConstraintKind.Equal, [lines[0].Id, lines[i].Id]).Id);
        }
        return circle;
    }

    /// <summary>
    /// The direction in which a line or arc goes on beyond its end point <paramref name="point"/> (unit vector), or
    /// null when the point is not the end of a line or arc.
    /// </summary>
    public static (Point2 Direction, SketchGeometry From)? TangentAt(Sketch s, int point)
    {
        foreach (var g in s.GeometryOf(point))
        {
            if (g.Kind == SketchGeometryKind.Line)
            {
                var other = g.Points[0] == point ? g.Points[1] : g.Points[0];
                var d = s.P(point) - s.P(other);
                if (d.Length > 1e-12) return (d.Normalized(), g);
            }
            else if (g.Kind == SketchGeometryKind.Arc && g.Points[0] != point)
            {
                var radius = (s.P(point) - s.P(g.Points[0])).Normalized();
                // Counter-clockwise on at the end, backwards (clockwise) at the start.
                return (g.Points[2] == point ? Perp(radius) : Perp(radius) * -1, g);
            }
        }
        return null;
    }

    /// <summary>
    /// The arc that leaves <paramref name="from"/> in the direction <paramref name="direction"/> and ends at
    /// <paramref name="to"/>: its centre, and whether it turns left (counter-clockwise). Null when the end lies
    /// straight ahead (no arc).
    /// </summary>
    public static (Point2 Centre, bool Left)? TangentArc(Point2 from, Point2 direction, Point2 to)
    {
        var n = Perp(direction);
        var w = to - from;
        var dn = Point2.Dot(w, n);
        if (Math.Abs(dn) < 1e-9 * Math.Max(1, w.Length)) return null;
        var k = Point2.Dot(w, w) / (2 * dn);
        return (from + n * k, k > 0);
    }

    /// <summary>
    /// A tangent arc from the end point <paramref name="from"/> of a line or arc to <paramref name="to"/>, joined to
    /// it and tangent there. Returns the arc and its far end point; null when the point is no such end or the arc
    /// would be a straight line.
    /// </summary>
    public static (SketchGeometry Arc, int FarEnd)? AddTangentArc(Sketch s, int from, Point2 to, bool construction, List<int> added)
    {
        if (TangentAt(s, from) is not var (direction, owner)) return null;
        var p = s.P(from);
        if (TangentArc(p, direction, to) is not var (centre, left)) return null;
        var arc = left ? s.AddArc(centre, p, to, construction) : s.AddArc(centre, to, p, construction);
        var near = left ? arc.Points[1] : arc.Points[2];
        var far = left ? arc.Points[2] : arc.Points[1];
        added.Add(s.AddConstraint(ConstraintKind.Coincident, [near, from]).Id);
        added.Add(s.AddConstraint(ConstraintKind.Tangent, [owner.Id, arc.Id], SketchCommands.TangentData(s, owner.Id, arc.Id)).Id);
        return (arc, far);
    }
}
