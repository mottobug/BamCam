using System.Globalization;
using BamCam.Core.Geometry;
using static BamCam.Core.Localization.Tr;

namespace BamCam.Core.Sketching;

/// <summary>
/// Constraints and dimensions made from what is selected in a sketch (ids of points, geometry and constraints), with
/// the side and direction data they need taken from the current positions.
/// </summary>
public static class SketchCommands
{
    private static bool IsLine(Sketch s, int id) => s.Geo(id) is { Kind: SketchGeometryKind.Line };
    private static bool IsRound(Sketch s, int id) => s.Geo(id) is { Kind: SketchGeometryKind.Circle or SketchGeometryKind.Arc };
    private static bool IsPointLike(Sketch s, int id) => s.IsPoint(id) || s.Geo(id) is { Kind: SketchGeometryKind.Point };

    /// <summary>
    /// How a selection fits a constraint or dimension: not at all, not yet (more points or geometry to pick, also an
    /// empty selection) or completely (it can be added now).
    /// </summary>
    public enum Fit { No, Partial, Complete }

    /// <summary>
    /// Whether the selection fits <paramref name="kind"/> (a constraint, or with <paramref name="dimension"/> a
    /// dimension; its kind null = any dimension, or a horizontal / vertical distance, radius or diameter). Used to offer
    /// only the fitting constraints and, when a constraint is chosen first, to know when enough has been picked.
    /// </summary>
    public static Fit FitOf(Sketch s, ConstraintKind? kind, bool dimension, IReadOnlyList<int> selection)
    {
        var p = selection.Where(id => IsPointLike(s, id)).Select(s.PointOf).Distinct().Count();
        var l = selection.Count(id => IsLine(s, id));
        var r = selection.Count(id => IsRound(s, id));
        var g = l + r;
        if (p + g == 0) return Fit.Partial;
        Fit F(bool complete, bool partial) => complete ? Fit.Complete : partial ? Fit.Partial : Fit.No;
        if (dimension)
            return kind switch
            {
                ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance =>
                    F(p == 2 && g == 0 || l == 1 && p == 0 && r == 0, p == 1 && g == 0),
                ConstraintKind.Radius or ConstraintKind.Diameter => F(r == 1 && p == 0 && l == 0, false),
                _ => F(r == 1 && p == 0 && l == 0 || l == 1 && p == 0 && r == 0 || p == 2 && g == 0 || p == 1 && l == 1 && r == 0
                       || l == 2 && p == 0 && r == 0 || ArcWithEnds(s, selection) != null, p == 1 && g == 0 || r == 1 && p == 1 && l == 0),
            };
        return kind switch
        {
            ConstraintKind.Coincident => F(p >= 2 && g == 0 || p >= 1 && g == 1, p == 1 && g == 0 || p == 0 && g == 1),
            ConstraintKind.Horizontal or ConstraintKind.Vertical => F(l > 0 && p == 0 && r == 0 || p == 2 && g == 0, p == 1 && g == 0),
            ConstraintKind.Parallel or ConstraintKind.Perpendicular => F(l >= 2 && r == 0 && p == 0, l == 1 && r == 0 && p == 0),
            ConstraintKind.Tangent => F(g == 2 && r >= 1 && p == 0, g == 1 && p == 0),
            ConstraintKind.Equal => F(p == 0 && (l >= 2 && r == 0 || r >= 2 && l == 0), p == 0 && g == 1),
            ConstraintKind.Fix => Fit.Complete,
            ConstraintKind.Midpoint => F(p == 1 && l == 1 && r == 0, p == 1 && g == 0 || p == 0 && l == 1 && r == 0),
            ConstraintKind.Symmetric => F(p == 2 && l == 1 && r == 0, p <= 2 && l <= 1 && r == 0),
            ConstraintKind.PointOnObject => F(p >= 1 && g == 1, p >= 1 && g == 0 || p == 0 && g == 1),
            ConstraintKind.Concentric => F(r >= 2 && l == 0 && p == 0 || p == 1 && r == 1 && l == 0, g == 0 && p == 1 || r == 1 && l == 0 && p == 0),
            ConstraintKind.Collinear => F(l >= 2 && r == 0 && p == 0, l == 1 && r == 0 && p == 0),
            _ => Fit.No,
        };
    }

    /// <summary>An arc selected with its two end points (for its arc length), else null.</summary>
    public static SketchGeometry? ArcWithEnds(Sketch s, IReadOnlyList<int> selection)
    {
        var points = selection.Where(id => IsPointLike(s, id)).Select(s.PointOf).Distinct().ToList();
        var geometry = selection.Select(s.Geo).Where(g => g is { Kind: not SketchGeometryKind.Point }).ToList();
        return geometry is [{ Kind: SketchGeometryKind.Arc } arc] && points.Count == 2 && points.Contains(arc.Points[1]) && points.Contains(arc.Points[2])
            ? arc : null;
    }

    /// <summary>What to pick for a constraint or dimension, as the message shown when the selection does not fit.</summary>
    public static string WhatToPick(ConstraintKind? kind, bool dimension)
    {
        var s = Sketch.CreateNew();
        string? error;
        if (dimension) AddDimension(s, [], kind, out error);
        else AddConstraint(s, kind ?? ConstraintKind.Coincident, [], out error);
        return error ?? "";
    }

    /// <summary>
    /// Adds the constraints of <paramref name="kind"/> for the selection (no dimensions). Returns the new constraint
    /// ids, or an empty list and the reason in <paramref name="error"/> when the selection does not fit.
    /// </summary>
    public static List<int> AddConstraint(Sketch s, ConstraintKind kind, IReadOnlyList<int> selection, out string? error)
    {
        error = null;
        var points = selection.Where(id => IsPointLike(s, id)).Select(s.PointOf).Distinct().ToList();
        var lines = selection.Where(id => IsLine(s, id)).ToList();
        var rounds = selection.Where(id => IsRound(s, id)).ToList();
        var geometry = selection.Where(id => s.Geo(id) is { Kind: not SketchGeometryKind.Point }).ToList();
        var made = new List<int>();
        int Add(ConstraintKind k, int[] refs, double[]? data = null) { var c = s.AddConstraint(k, refs, data); made.Add(c.Id); return c.Id; }

        switch (kind)
        {
            case ConstraintKind.Coincident:
                if (points.Count >= 2 && geometry.Count == 0)
                    for (var i = 1; i < points.Count; i++) Add(ConstraintKind.Coincident, [points[0], points[i]]);
                else if (points.Count >= 1 && geometry.Count == 1)
                    foreach (var p in points) Add(ConstraintKind.PointOnObject, [p, geometry[0]]);
                else error = T("Coincident: select two or more points, or points and one line, circle or arc.");
                break;
            case ConstraintKind.Horizontal or ConstraintKind.Vertical:
                if (lines.Count > 0 && points.Count == 0)
                    foreach (var l in lines) Add(kind, [l]);
                else if (points.Count == 2 && geometry.Count == 0)
                    Add(kind, [points[0], points[1]]);
                else error = kind == ConstraintKind.Horizontal ? T("Horizontal: select lines or two points.") : T("Vertical: select lines or two points.");
                break;
            case ConstraintKind.Parallel or ConstraintKind.Perpendicular:
                if (lines.Count >= 2 && lines.Count == geometry.Count && points.Count == 0)
                    for (var i = 1; i < lines.Count; i++) Add(kind, [lines[kind == ConstraintKind.Parallel ? 0 : i - 1], lines[i]]);
                else error = kind == ConstraintKind.Parallel ? T("Parallel: select two or more lines.") : T("Perpendicular: select two lines.");
                break;
            case ConstraintKind.Tangent:
                if (geometry.Count == 2 && rounds.Count >= 1 && points.Count == 0)
                {
                    var first = lines.Count == 1 ? lines[0] : rounds[0];
                    var second = lines.Count == 1 ? rounds[0] : rounds[1];
                    Add(ConstraintKind.Tangent, [first, second], TangentData(s, first, second));
                }
                else error = T("Tangent: select a line and a circle or arc, or two circles or arcs.");
                break;
            case ConstraintKind.Equal:
                if (lines.Count >= 2 && rounds.Count == 0)
                    for (var i = 1; i < lines.Count; i++) Add(ConstraintKind.Equal, [lines[0], lines[i]]);
                else if (rounds.Count >= 2 && lines.Count == 0)
                    for (var i = 1; i < rounds.Count; i++) Add(ConstraintKind.Equal, [rounds[0], rounds[i]]);
                else error = T("Equal: select two or more lines, or two or more circles and arcs.");
                break;
            case ConstraintKind.Fix:
            {
                var all = points.Concat(geometry.SelectMany(g => s.Geo(g)!.Points)).Distinct().Where(p => s.Point(p) is { Locked: false }).ToList();
                foreach (var p in all)
                {
                    var pos = s.P(p);
                    Add(ConstraintKind.Fix, [p], [pos.X, pos.Y]);
                }
                if (all.Count == 0) error = T("Fix: select points or geometry.");
                break;
            }
            case ConstraintKind.Midpoint:
                if (points.Count == 1 && lines.Count == 1 && geometry.Count == 1) Add(ConstraintKind.Midpoint, [points[0], lines[0]]);
                else error = T("Midpoint: select a point and a line.");
                break;
            case ConstraintKind.Symmetric:
                if (points.Count == 2 && lines.Count == 1 && geometry.Count == 1) Add(ConstraintKind.Symmetric, [points[0], points[1], lines[0]]);
                else error = T("Symmetric: select two points and the line of symmetry.");
                break;
            case ConstraintKind.PointOnObject:
                if (points.Count >= 1 && geometry.Count == 1)
                    foreach (var p in points) Add(ConstraintKind.PointOnObject, [p, geometry[0]]);
                else error = T("Point on object: select points and one line, circle or arc.");
                break;
            case ConstraintKind.Concentric:
                if (rounds.Count >= 2 && lines.Count == 0 && points.Count == 0)
                    for (var i = 1; i < rounds.Count; i++) Add(ConstraintKind.Concentric, [rounds[0], rounds[i]]);
                else if (points.Count == 1 && rounds.Count == 1 && lines.Count == 0)
                    Add(ConstraintKind.Concentric, [points[0], rounds[0]]);
                else error = T("Concentric: select two or more circles and arcs, or a point and a circle or arc.");
                break;
            case ConstraintKind.Collinear:
                if (lines.Count >= 2 && rounds.Count == 0 && points.Count == 0)
                    for (var i = 1; i < lines.Count; i++) Add(ConstraintKind.Collinear, [lines[0], lines[i]]);
                else error = T("Collinear: select two or more lines.");
                break;
            default:
                error = T("Use Dimension for dimensions.");
                break;
        }
        return made;
    }

    /// <summary>
    /// External or internal tangency and the side, from the current positions; when they touch at an end point of an
    /// arc that lies on the other geometry's end (a fillet, a line going on into an arc), also which end points touch
    /// (index into the points of the geometry), so that the solver can use the well-conditioned form there.
    /// </summary>
    public static double[] TangentData(Sketch s, int first, int second)
    {
        var g2 = s.Geo(second)!;
        var (c2, r2) = s.CircleOf(g2);
        var g1 = s.Geo(first)!;
        // Arc end points touching an end of the other geometry: [index in first, index in second].
        int Touch(SketchGeometry g, SketchGeometry other, out int otherIndex)
        {
            otherIndex = 0;
            int[] mine = g.Kind == SketchGeometryKind.Arc ? [1, 2] : g.Kind == SketchGeometryKind.Line ? [0, 1] : [];
            int[] theirs = other.Kind == SketchGeometryKind.Arc ? [1, 2] : other.Kind == SketchGeometryKind.Line ? [0, 1] : [];
            foreach (var i in mine)
            foreach (var j in theirs)
                if (Point2.Distance(s.P(g.Points[i]), s.P(other.Points[j])) < 1e-6)
                {
                    otherIndex = j;
                    return i;
                }
            return -1;
        }
        var i1 = Touch(g1, g2, out var i2);
        if (g1.Kind == SketchGeometryKind.Line)
        {
            var side = Sketch.SignedDistance(c2, s.P(g1.Points[0]), s.P(g1.Points[1]));
            return g2.Kind == SketchGeometryKind.Arc && i1 >= 0 ? [side < 0 ? -1 : 1, i2] : [side < 0 ? -1 : 1];
        }
        var (c1, r1) = s.CircleOf(g1);
        var dist = Point2.Distance(c1, c2);
        var external = Math.Abs(dist - (r1 + r2)) <= Math.Abs(dist - Math.Abs(r1 - r2));
        return i1 >= 0 && g1.Kind == SketchGeometryKind.Arc && g2.Kind == SketchGeometryKind.Arc
            ? [external ? 1 : -1, r1 >= r2 ? 1 : -1, i1, i2]
            : [external ? 1 : -1, r1 >= r2 ? 1 : -1];
    }

    /// <summary>
    /// A dimension for the selection, with its measured value as the expression: one line → its length, two points →
    /// their distance, a point and a line → the distance between them, a circle → its diameter, an arc → its radius,
    /// two lines → the angle between them (or their distance when they are parallel). <paramref name="kind"/> may ask
    /// for a horizontal or vertical distance, a radius or a diameter instead. Null and the reason when it does not fit.
    /// </summary>
    public static SketchConstraint? AddDimension(Sketch s, IReadOnlyList<int> selection, ConstraintKind? kind, out string? error)
    {
        error = null;
        var points = selection.Where(id => IsPointLike(s, id)).Select(s.PointOf).Distinct().ToList();
        var lines = selection.Where(id => IsLine(s, id)).ToList();
        var rounds = selection.Where(id => IsRound(s, id)).ToList();
        SketchConstraint? c = null;

        if (kind is ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance)
        {
            int[]? refs = points.Count == 2 && lines.Count == 0 && rounds.Count == 0 ? [points[0], points[1]]
                : lines.Count == 1 && points.Count == 0 && rounds.Count == 0 ? [lines[0]] : null;
            if (refs == null)
            {
                error = T("Horizontal / vertical distance: select two points or one line.");
                return null;
            }
            var (a, b) = s.Ends(refs);
            var d = kind == ConstraintKind.HorizontalDistance ? b.X - a.X : b.Y - a.Y;
            c = s.AddConstraint(kind.Value, refs, [d < 0 ? -1 : 1]);
        }
        else if (kind == ConstraintKind.ArcLength || ArcWithEnds(s, selection) != null)
        {
            var arc = ArcWithEnds(s, selection) ?? (rounds.Count == 1 && points.Count == 0 && lines.Count == 0 && s.Geo(rounds[0]) is { Kind: SketchGeometryKind.Arc } only ? only : null);
            if (arc == null)
            {
                error = T("Arc length: select an arc, or an arc and its two end points.");
                return null;
            }
            c = s.AddConstraint(ConstraintKind.ArcLength, [arc.Id]);
        }
        else if (rounds.Count == 1 && points.Count == 0 && lines.Count == 0)
        {
            var g = s.Geo(rounds[0])!;
            var k = kind is ConstraintKind.Radius or ConstraintKind.Diameter ? kind.Value
                : g.Kind == SketchGeometryKind.Circle ? ConstraintKind.Diameter : ConstraintKind.Radius;
            c = s.AddConstraint(k, [g.Id]);
        }
        else if (lines.Count == 1 && points.Count == 0 && rounds.Count == 0)
            c = s.AddConstraint(ConstraintKind.Distance, [lines[0]]);
        else if (points.Count == 2 && lines.Count == 0 && rounds.Count == 0)
            c = s.AddConstraint(ConstraintKind.Distance, [points[0], points[1]]);
        else if (points.Count == 1 && lines.Count == 1 && rounds.Count == 0)
        {
            var l = s.Geo(lines[0])!;
            var side = Sketch.SignedDistance(s.P(points[0]), s.P(l.Points[0]), s.P(l.Points[1]));
            c = s.AddConstraint(ConstraintKind.Distance, [points[0], lines[0]], [side < 0 ? -1 : 1]);
        }
        else if (lines.Count == 2 && points.Count == 0 && rounds.Count == 0)
        {
            var l1 = s.Geo(lines[0])!;
            var l2 = s.Geo(lines[1])!;
            var d1 = s.P(l1.Points[1]) - s.P(l1.Points[0]);
            var d2 = s.P(l2.Points[1]) - s.P(l2.Points[0]);
            var cross = d1.X * d2.Y - d1.Y * d2.X;
            if (Math.Abs(cross) < 1e-9 * d1.Length * d2.Length)
            {
                // Parallel: the distance of an end of one line from the other line. The end whose foot lies on the
                // other line (where the lines overlap), else the end nearest to the other line, so that the dimension
                // sits between the lines and not out on their prolongation.
                var (point, other) = ParallelEnd(s, l1, l2);
                var side = Sketch.SignedDistance(s.P(point), s.P(other.Points[0]), s.P(other.Points[1]));
                c = s.AddConstraint(ConstraintKind.Distance, [point, other.Id], [side < 0 ? -1 : 1]);
            }
            else
                c = s.AddConstraint(ConstraintKind.Angle, [l1.Id, l2.Id], [cross < 0 ? -1 : 1]);
        }
        if (c == null)
        {
            error = T("Dimension: select a line, two points, a point and a line, a circle or arc, an arc and its two ends, or two lines.");
            return null;
        }
        c.Expression = Format(s.Measure(c));
        return c;
    }

    /// <summary>
    /// For the distance of two parallel lines: an end of one of them and the other line. First the second line's ends,
    /// then the first line's, the first whose foot falls on the other line; when the lines do not overlap, the end
    /// nearest to the other line.
    /// </summary>
    private static (int Point, SketchGeometry Line) ParallelEnd(Sketch s, SketchGeometry l1, SketchGeometry l2)
    {
        (int, SketchGeometry, double Along, double Gap) Candidate(int p, SketchGeometry line)
        {
            var a = s.P(line.Points[0]);
            var d = s.P(line.Points[1]) - a;
            var len2 = Math.Max(Point2.Dot(d, d), 1e-24);
            var t = Point2.Dot(s.P(p) - a, d) / len2;
            var outside = t < 0 ? -t : t > 1 ? t - 1 : 0;
            return (p, line, t, outside * Math.Sqrt(len2));
        }
        var candidates = l2.Points.Select(p => Candidate(p, l1)).Concat(l1.Points.Select(p => Candidate(p, l2))).ToList();
        var best = candidates.FirstOrDefault(c => c.Gap <= 1e-9);
        if (best.Item2 == null) best = candidates.MinBy(c => c.Gap);
        return (best.Item1, best.Item2);
    }

    /// <summary>A corner where two lines or arcs meet: the two and their end points there.</summary>
    private readonly record struct Corner(SketchGeometry A, int PointA, SketchGeometry B, int PointB);

    /// <summary>
    /// The corners in the selection: selected points where two lines or arcs meet, or two selected lines or arcs that
    /// meet.
    /// </summary>
    private static List<Corner> Corners(Sketch s, IReadOnlyList<int> selection)
    {
        const double tol = 1e-6;
        var lines = s.Geometry.Where(g => g.Kind is SketchGeometryKind.Line or SketchGeometryKind.Arc).ToList();
        // The end points: of a line both, of an arc its start and end (not its centre).
        IEnumerable<(SketchGeometry Line, int Point)> Ends(SketchGeometry l) =>
            l.Kind == SketchGeometryKind.Arc ? [(l, l.Points[1]), (l, l.Points[2])] : [(l, l.Points[0]), (l, l.Points[1])];
        Corner? At(int point)
        {
            var here = lines.SelectMany(Ends).Where(e => Point2.Distance(s.P(e.Point), s.P(point)) <= tol).ToList();
            var a = here.FirstOrDefault(e => e.Point == point);
            if (a.Line == null) a = here.FirstOrDefault();
            var b = here.FirstOrDefault(e => e.Line != a.Line);
            return a.Line != null && b.Line != null && here.Count == 2 ? new Corner(a.Line, a.Point, b.Line, b.Point) : null;
        }
        var result = new List<Corner>();
        var selectedLines = selection.Select(s.Geo).Where(g => g is { Kind: SketchGeometryKind.Line or SketchGeometryKind.Arc }).Cast<SketchGeometry>().ToList();
        if (selectedLines.Count == 2)
        {
            foreach (var ea in Ends(selectedLines[0]))
            foreach (var eb in Ends(selectedLines[1]))
                if (Point2.Distance(s.P(ea.Point), s.P(eb.Point)) <= tol) result.Add(new Corner(ea.Line, ea.Point, eb.Line, eb.Point));
            return result;
        }
        foreach (var id in selection.Where(id => s.IsPoint(id) || s.Geo(id) is { Kind: SketchGeometryKind.Point }).Select(s.PointOf).Distinct())
            if (At(id) is { } c) result.Add(c);
        return result;
    }

    /// <summary>
    /// Rounds (<paramref name="chamfer"/> false) or chamfers the corners in the selection with <paramref name="size"/>
    /// (a number or formula: the radius, or the length cut off along each line). The lines are shortened, a tangent arc
    /// or a straight chamfer joins them, and the size becomes a driving dimension. The old corner stays as a
    /// construction point on both lines, and the constraints and dimensions that held the corner now hold it.
    /// Returns the ids of the new constraints; none and the reason when a corner cannot be rounded.
    /// </summary>
    public static List<int> RoundCorners(Sketch s, IReadOnlyList<int> selection, string size, bool chamfer, out string? error)
    {
        error = null;
        var corners = Corners(s, selection);
        if (corners.Count == 0)
        {
            error = T("Select corners: points where two lines or arcs meet, or two lines or arcs that meet.");
            return [];
        }
        double value;
        try
        {
            var variables = s.NamedValues(out _);
            value = SketchExpression.Evaluate(size, n => variables.TryGetValue(n, out var v) ? v : null);
        }
        catch (FormatException ex)
        {
            error = ex.Message;
            return [];
        }
        if (value <= 0)
        {
            error = T("The size must be greater than 0.");
            return [];
        }

        var made = new List<int>();
        foreach (var (a, pa, b, pb) in corners)
        {
            var c = s.P(pa);
            Point2 u, v, ta, tb;
            // Centre of the round (two lines: from the angle further down).
            Point2? roundCenter = null;
            if (a.Kind == SketchGeometryKind.Line && b.Kind == SketchGeometryKind.Line)
            {
                var farA = s.P(a.Points[0] == pa ? a.Points[1] : a.Points[0]);
                var farB = s.P(b.Points[0] == pb ? b.Points[1] : b.Points[0]);
                u = farA - c;
                v = farB - c;
                if (u.Length < 1e-9 || v.Length < 1e-9) continue;
                var lenA = u.Length;
                var lenB = v.Length;
                u = u.Normalized();
                v = v.Normalized();
                var lineAngle = Math.Acos(Math.Clamp(Point2.Dot(u, v), -1, 1));
                if (lineAngle < 1e-6 || lineAngle > Math.PI - 1e-6)
                {
                    error = T("The lines at the corner are in line: nothing to round.");
                    continue;
                }
                // Distance from the corner along each line to where the round or chamfer starts.
                var t = chamfer ? value : value / Math.Tan(lineAngle / 2);
                if (t >= lenA - 1e-9 || t >= lenB - 1e-9)
                {
                    error = T("The radius or chamfer is too large for the lines at the corner.");
                    continue;
                }
                ta = c + u * t;
                tb = c + v * t;
            }
            else
            {
                // A line and an arc or two arcs: the directions in which they leave the corner.
                u = Away(s, a, pa);
                v = Away(s, b, pb);
                var cross = Point2.Cross(u, v);
                if (Math.Abs(cross) < 1e-9)
                {
                    error = Point2.Dot(u, v) < 0
                        ? T("The lines or arcs at the corner run on into each other smoothly: nothing to round.")
                        : T("The lines or arcs at the corner leave it in the same direction: nothing to round.");
                    continue;
                }
                if (chamfer)
                {
                    // Cut off at the given distance from the corner (straight, as the chamfer dimension measures it).
                    if (ChamferPoint(s, a, pa, value) is not { } ca || ChamferPoint(s, b, pb, value) is not { } cb)
                    {
                        error = T("The radius or chamfer is too large for the lines or arcs at the corner.");
                        continue;
                    }
                    (ta, tb) = (ca, cb);
                }
                else
                {
                    if (RoundTouches(s, a, pa, b, pb, u, v, value) is not var (center, touchA, touchB))
                    {
                        error = T("The radius or chamfer is too large for the lines or arcs at the corner.");
                        continue;
                    }
                    (ta, tb, roundCenter) = (touchA, touchB, center);
                }
            }
            var angle = Math.Acos(Math.Clamp(Point2.Dot(u, v), -1, 1));

            // The old corner as a construction point on both lines; constraints of the corner go to it.
            var corner = s.AddPointGeometry(c, construction: true);
            var cp = corner.Points[0];
            // A length of a shortened line is measured from the old corner on: to the far end.
            foreach (var k in s.Constraints.Where(k => k.Kind is ConstraintKind.Distance or ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance && k.Refs.Length == 1))
            {
                foreach (var (line, end) in new[] { (a, pa), (b, pb) })
                {
                    if (k.Refs[0] != line.Id || line.Kind != SketchGeometryKind.Line) continue;
                    var far = line.Points[0] == end ? line.Points[1] : line.Points[0];
                    k.Refs = [end, far];
                    // Horizontal / vertical distances keep their direction: from the line's first point to its second.
                    if (line.Points[1] == end && k.Data.Length > 0) k.Data = [-k.Data[0]];
                    break;
                }
            }
            foreach (var k in s.Constraints)
            {
                if (k.Kind == ConstraintKind.Coincident && k.Refs.Select(s.PointOf).ToHashSet().SetEquals([pa, pb])) continue;
                k.Refs = k.Refs.Select(r => r == pa || r == pb ? cp : r).ToArray();
            }
            s.Constraints.RemoveAll(k => k.Kind == ConstraintKind.Coincident && k.Refs.Select(s.PointOf).ToHashSet().SetEquals([pa, pb]));
            // Coincident with itself after the redirection (both ends were tied to the same point): gone.
            s.Constraints.RemoveAll(k => k.Kind == ConstraintKind.Coincident && k.Refs.Select(s.PointOf).Distinct().Count() < 2);
            made.Add(s.AddConstraint(ConstraintKind.PointOnObject, [cp, a.Id]).Id);
            made.Add(s.AddConstraint(ConstraintKind.PointOnObject, [cp, b.Id]).Id);

            s.Point(pa)!.Position = ta;
            s.Point(pb)!.Position = tb;
            if (chamfer)
            {
                var line = s.AddLine(ta, tb, a.Construction && b.Construction);
                made.Add(s.AddConstraint(ConstraintKind.Coincident, [line.Points[0], pa]).Id);
                made.Add(s.AddConstraint(ConstraintKind.Coincident, [line.Points[1], pb]).Id);
                var da = s.AddConstraint(ConstraintKind.Distance, [cp, pa], expression: size);
                var db = s.AddConstraint(ConstraintKind.Distance, [cp, pb], expression: size);
                // The labels outside the corner, each beside its own line.
                (da.LabelX, da.LabelY) = (-v.X * value * 1.5, -v.Y * value * 1.5);
                (db.LabelX, db.LabelY) = (-u.X * value * 1.5, -u.Y * value * 1.5);
                made.Add(da.Id);
                made.Add(db.Id);
            }
            else
            {
                var bis = (u + v).Normalized();
                var center = roundCenter ?? c + bis * (value / Math.Sin(angle / 2));
                // Counter-clockwise the short way round.
                var (start, end, ps, pe) = Sketch.ArcSweep(center, ta, tb) <= Math.PI ? (ta, tb, pa, pb) : (tb, ta, pb, pa);
                var arc = s.AddArc(center, start, end, a.Construction && b.Construction);
                made.Add(s.AddConstraint(ConstraintKind.Coincident, [arc.Points[1], ps]).Id);
                made.Add(s.AddConstraint(ConstraintKind.Coincident, [arc.Points[2], pe]).Id);
                made.Add(s.AddConstraint(ConstraintKind.Tangent, [a.Id, arc.Id], TangentData(s, a.Id, arc.Id)).Id);
                made.Add(s.AddConstraint(ConstraintKind.Tangent, [b.Id, arc.Id], TangentData(s, b.Id, arc.Id)).Id);
                var radius = s.AddConstraint(ConstraintKind.Radius, [arc.Id], expression: size);
                // The label outside the corner, beyond the arc.
                (radius.LabelX, radius.LabelY) = (-bis.X * value * 2.5, -bis.Y * value * 2.5);
                made.Add(radius.Id);
            }
        }
        if (made.Count > 0) error = null;
        return made;
    }

    /// <summary>The direction in which a line or arc leaves the corner at its end point <paramref name="end"/>.</summary>
    private static Point2 Away(Sketch s, SketchGeometry g, int end)
    {
        var c = s.P(end);
        if (g.Kind == SketchGeometryKind.Line) return (s.P(g.Points[0] == end ? g.Points[1] : g.Points[0]) - c).Normalized();
        // An arc runs counter-clockwise from its start: onwards from the start, backwards from the end.
        var radial = (c - s.P(g.Points[0])).Normalized();
        return end == g.Points[1] ? radial.Perp : -radial.Perp;
    }

    /// <summary>Whether <paramref name="p"/> lies on the line or arc between its end <paramref name="end"/> and its other end.</summary>
    private static bool OnElement(Sketch s, SketchGeometry g, int end, Point2 p)
    {
        if (g.Kind == SketchGeometryKind.Line)
        {
            var c = s.P(end);
            var d = s.P(g.Points[0] == end ? g.Points[1] : g.Points[0]) - c;
            var k = Point2.Dot(p - c, d) / Math.Max(d.LengthSquared, 1e-24);
            return k > 1e-9 && k < 1 - 1e-9;
        }
        var (o, start, stop) = (s.P(g.Points[0]), s.P(g.Points[1]), s.P(g.Points[2]));
        var total = Sketch.ArcSweep(o, start, stop);
        var part = end == g.Points[1] ? Sketch.ArcSweep(o, start, p) : Sketch.ArcSweep(o, p, stop);
        return part > 1e-9 && part < total - 1e-9;
    }

    /// <summary>The point of a line or arc at the straight distance <paramref name="distance"/> from its end <paramref name="end"/>, or null.</summary>
    private static Point2? ChamferPoint(Sketch s, SketchGeometry g, int end, double distance)
    {
        var c = s.P(end);
        if (g.Kind == SketchGeometryKind.Line)
        {
            var p = c + Away(s, g, end) * distance;
            return OnElement(s, g, end, p) ? p : null;
        }
        var (o, r) = s.CircleOf(g);
        return CircleCircle(o, r, c, distance).Where(p => OnElement(s, g, end, p)).Cast<Point2?>().FirstOrDefault();
    }

    /// <summary>
    /// The round of radius <paramref name="r"/> in the corner between two lines or arcs that leave it in the directions
    /// <paramref name="u"/> and <paramref name="v"/>: its centre and where it touches each of them, or null when it does
    /// not fit. Its centre lies on the curves at distance r beside both (a parallel line, a circle r larger or smaller),
    /// on the side of the corner between u and v.
    /// </summary>
    private static (Point2 Center, Point2 TouchA, Point2 TouchB)? RoundTouches(Sketch s, SketchGeometry a, int pa, SketchGeometry b, int pb,
        Point2 u, Point2 v, double r)
    {
        var c = s.P(pa);
        var turn = Math.Sign(Point2.Cross(u, v));
        // Into the corner, square to each of them at the corner.
        var nA = u.Perp * turn;
        var nB = v.Perp * -turn;
        // Each one as the curve at distance r beside it: (point and direction of a line) or (centre and radius of a circle).
        (Point2 P, Point2 D, double R, bool Circle)? Beside(SketchGeometry g, Point2 dir, Point2 n)
        {
            if (g.Kind == SketchGeometryKind.Line) return (c + n * r, dir, 0, false);
            var (o, radius) = s.CircleOf(g);
            // The round lies inside the arc's circle where the corner opens towards its centre.
            var inside = Point2.Dot(n, o - c) > 0;
            var rr = inside ? radius - r : radius + r;
            return rr > 1e-9 ? (o, default, rr, true) : null;
        }
        if (Beside(a, u, nA) is not { } ca || Beside(b, v, nB) is not { } cb) return null;
        var candidates = (ca.Circle, cb.Circle) switch
        {
            (true, true) => CircleCircle(ca.P, ca.R, cb.P, cb.R),
            (false, true) => LineCircle(ca.P, ca.D, cb.P, cb.R),
            (true, false) => LineCircle(cb.P, cb.D, ca.P, ca.R),
            _ => [],
        };
        Point2 Touch(SketchGeometry g, Point2 center, Point2 n)
        {
            if (g.Kind == SketchGeometryKind.Line) return center - n * r;
            var (o, radius) = s.CircleOf(g);
            return o + (center - o).Normalized() * radius;
        }
        // Nearest first to where it would be between two lines in these directions.
        var angle = Math.Acos(Math.Clamp(Point2.Dot(u, v), -1, 1));
        var guess = c + (u + v).Normalized() * (r / Math.Sin(angle / 2));
        foreach (var center in candidates.OrderBy(p => Point2.Distance(p, guess)))
        {
            var ta = Touch(a, center, nA);
            var tb = Touch(b, center, nB);
            if (OnElement(s, a, pa, ta) && OnElement(s, b, pb, tb)) return (center, ta, tb);
        }
        return null;
    }

    /// <summary>Where the line through <paramref name="p"/> in the direction <paramref name="d"/> (unit) crosses a circle.</summary>
    private static List<Point2> LineCircle(Point2 p, Point2 d, Point2 o, double r)
    {
        var f = p - o;
        var b = Point2.Dot(f, d);
        var disc = b * b - (f.LengthSquared - r * r);
        if (disc < -1e-12) return [];
        var root = Math.Sqrt(Math.Max(disc, 0));
        return [p + d * (-b - root), p + d * (-b + root)];
    }

    /// <summary>Where two circles cross (one point twice where they touch).</summary>
    private static List<Point2> CircleCircle(Point2 o1, double r1, Point2 o2, double r2)
    {
        var d = o2 - o1;
        var dist = d.Length;
        if (dist < 1e-12 || dist > r1 + r2 + 1e-9 || dist < Math.Abs(r1 - r2) - 1e-9) return [];
        var a = (r1 * r1 - r2 * r2 + dist * dist) / (2 * dist);
        var h = Math.Sqrt(Math.Max(r1 * r1 - a * a, 0));
        var m = o1 + d * (a / dist);
        var n = d.Perp / dist * h;
        return [m + n, m - n];
    }

    /// <summary>
    /// Mirrors the geometry in <paramref name="selection"/> about the line <paramref name="axis"/> (as Mirror Entities in
    /// SolidWorks): every point gets a copy on the other side, held there by a Symmetric constraint, so that the copy
    /// follows when the original or the axis changes; a point on the axis is joined to its copy (Coincident), a circle's
    /// copy keeps its radius (Equal). Constraints and dimensions of the originals are not copied: the copy needs none.
    /// Returns the ids of the new geometry and constraints; none and the reason when nothing can be mirrored.
    /// </summary>
    public static List<int> Mirror(Sketch s, IReadOnlyList<int> selection, int axis, out string? error)
    {
        error = null;
        if (s.Geo(axis) is not { Kind: SketchGeometryKind.Line } axisLine)
        {
            error = T("Mirror: the line to mirror about must be a line.");
            return [];
        }
        var a = s.P(axisLine.Points[0]);
        var d = s.P(axisLine.Points[1]) - a;
        if (d.Length < 1e-9)
        {
            error = T("Mirror: the line to mirror about has no length.");
            return [];
        }
        d = d.Normalized();
        Point2 Reflect(Point2 p)
        {
            var foot = a + d * Point2.Dot(p - a, d);
            return foot * 2 - p;
        }

        // Selected points that are not geometry of their own (ends of lines) bring the geometry they belong to.
        var geometry = selection
            .SelectMany(id => s.Geo(id) is { } g ? [g] : s.IsPoint(id) ? s.GeometryOf(id) : [])
            .Where(g => g.Id != axis && !g.Points.Contains(Sketch.OriginId)).Distinct().ToList();
        if (geometry.Count == 0)
        {
            error = T("Mirror: select the geometry to mirror (not only the line to mirror about).");
            return [];
        }

        var made = new List<int>();
        bool OnAxis(int point) => Math.Abs(Sketch.SignedDistance(s.P(point), a, a + d)) < 1e-6;
        int CopyOf(int point)
        {
            var onAxis = OnAxis(point);
            var created = s.AddPoint(onAxis ? s.P(point) : Reflect(s.P(point))).Id;
            made.Add(s.AddConstraint(onAxis ? ConstraintKind.Coincident : ConstraintKind.Symmetric,
                onAxis ? [point, created] : [point, created, axis]).Id);
            return created;
        }
        foreach (var g in geometry)
        {
            int[] points;
            if (g.Kind == SketchGeometryKind.Arc)
            {
                // An arc runs the other way round in the mirror: counter-clockwise from the copy of its end to that of
                // its start. Its radius ties its three points together already, so one of them takes only half of the
                // symmetry: an end off the axis, with the half that the circle crosses most steeply (or the centre, when
                // both ends are on the axis: it can then only move at right angles to the axis).
                var (c, start, end) = (g.Points[0], g.Points[1], g.Points[2]);
                var reduced = !OnAxis(start) ? start : !OnAxis(end) ? end : c;
                int Copy(int point)
                {
                    if (point != reduced) return CopyOf(point);
                    var created = s.AddPoint(OnAxis(point) ? s.P(point) : Reflect(s.P(point))).Id;
                    if (OnAxis(point))
                        made.Add(s.AddConstraint(ConstraintKind.PointOnObject, [created, axis]).Id);
                    else
                    {
                        var u = (s.P(point) - s.P(c)).Normalized();
                        var half = point == c || Math.Abs(Point2.Dot(d, u)) >= Math.Abs(d.X * u.Y - d.Y * u.X) ? 1 : 2;
                        made.Add(s.AddConstraint(ConstraintKind.Symmetric, [point, created, axis], [half]).Id);
                    }
                    return created;
                }
                points = [Copy(c), Copy(end), Copy(start)];
            }
            else points = g.Points.Select(CopyOf).ToArray();
            var copy = new SketchGeometry { Id = s.NextId++, Kind = g.Kind, Points = points, Radius = g.Radius, Construction = g.Construction };
            s.Geometry.Add(copy);
            made.Add(copy.Id);
            if (g.Kind == SketchGeometryKind.Circle) made.Add(s.AddConstraint(ConstraintKind.Equal, [g.Id, copy.Id]).Id);
        }
        return made;
    }

    /// <summary>A value as a dimension shows it: up to 4 decimals, invariant.</summary>
    public static string Format(double v)
    {
        var t = Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);
        return t == "-0" ? "0" : t;
    }

    /// <summary>
    /// Adds constraints and keeps only those that the sketch can satisfy without repeating others: a constraint that
    /// contradicts or adds nothing is removed again (its reason in <paramref name="error"/>). A dimension that would
    /// over-constrain becomes a reference dimension instead. Returns the solve result.
    /// </summary>
    public static SketchSolveResult Settle(Sketch s, IReadOnlyCollection<int> added, out string? error)
    {
        error = null;
        var backup = s.Clone();
        var r = SketchSolver.Solve(s);
        var bad = added.Where(id => r.Conflicting.Contains(id) || r.Redundant.Contains(id)).ToList();
        if (bad.Count == 0) return r;

        // A new constraint that repeats an older "point on object" it includes (a midpoint of that line, a coincidence
        // with an end of it) replaces that one instead of being refused.
        var superseded = bad.Where(id => !r.Conflicting.Contains(id))
            .SelectMany(id => Superseded(s, s.Constraint(id)!)).Where(id => !added.Contains(id)).Distinct().ToList();
        if (superseded.Count > 0)
        {
            s.Constraints.RemoveAll(c => superseded.Contains(c.Id));
            var replaced = SketchSolver.Solve(s);
            if (!added.Any(id => replaced.Conflicting.Contains(id) || replaced.Redundant.Contains(id))) return replaced;
            s.Constraints = backup.Clone().Constraints;
        }

        // A new constraint that adds something but repeats part of older ones (collinear for two horizontal lines:
        // being parallel is given already) is taken; the older constraints it then makes needless go instead.
        if (bad.All(id => !r.Conflicting.Contains(id)) && Needless(backup, added) is { Count: > 0 } needless)
        {
            Restore(s, backup);
            var names = needless.Select(id => T(s.Constraint(id)!.Kind.ToString())).Distinct().ToList();
            s.Constraints.RemoveAll(c => needless.Contains(c.Id));
            var taken = SketchSolver.Solve(s);
            if (!added.Any(id => taken.Conflicting.Contains(id) || taken.Redundant.Contains(id)))
            {
                error = F("Now given by the new constraint, removed: {0}", string.Join(", ", names));
                return taken;
            }
            s.Constraints = backup.Clone().Constraints;
        }

        // Back to the positions before, then drop or turn into reference what did not fit.
        Restore(s, backup);
        var dims = bad.Select(s.Constraint).Where(c => c is { IsDimension: true }).Cast<SketchConstraint>().ToList();
        foreach (var d in dims) d.Reference = true;
        var dropped = bad.Except(dims.Select(d => d.Id)).ToList();
        s.Constraints.RemoveAll(c => dropped.Contains(c.Id));
        error = dims.Count > 0 && dropped.Count == 0
            ? T("The dimension would over-constrain the sketch: it is shown as a reference dimension.")
            : T("The constraint contradicts the others or is already given by them: it was not added.");
        return SketchSolver.Solve(s);
    }

    /// <summary>
    /// The older constraints (not dimensions) that the added ones make needless, when the added ones determine more than
    /// the sketch without them: solved with the added constraints first, the older ones that then repeat them. Empty
    /// when the added ones add nothing, contradict, or would make a dimension needless.
    /// </summary>
    private static List<int> Needless(Sketch withAdded, IReadOnlyCollection<int> added)
    {
        var without = withAdded.Clone();
        without.Constraints.RemoveAll(c => added.Contains(c.Id));
        var before = SketchSolver.Solve(without);

        var first = withAdded.Clone();
        first.Constraints = first.Constraints.Where(c => added.Contains(c.Id)).Concat(first.Constraints.Where(c => !added.Contains(c.Id))).ToList();
        var after = SketchSolver.Solve(first);
        if (after.Conflicting.Count > 0 || added.Any(after.Redundant.Contains) || after.DegreesOfFreedom >= before.DegreesOfFreedom) return [];
        var needless = after.Redundant.Except(before.Redundant).ToList();
        return needless.Any(id => first.Constraint(id) is not { IsDimension: false }) ? [] : needless;
    }

    /// <summary>
    /// The "point on object" constraints that <paramref name="c"/> includes: a midpoint puts the point on its line, a
    /// coincidence with an end of a line or arc (or with a point already on it) puts the other point there too.
    /// </summary>
    private static IEnumerable<int> Superseded(Sketch s, SketchConstraint c)
    {
        var onObject = s.Constraints.Where(o => o.Kind == ConstraintKind.PointOnObject && o.Refs.Length == 2 && o.Id != c.Id).ToList();
        if (c.Kind == ConstraintKind.Midpoint && c.Refs.Length == 2)
            return onObject.Where(o => o.Refs[0] == c.Refs[0] && o.Refs[1] == c.Refs[1]).Select(o => o.Id);
        if (c.Kind != ConstraintKind.Coincident || c.Refs.Length != 2) return [];
        bool EndOf(int point, int geo) => s.Geo(geo) is { } g
            && (g.Kind == SketchGeometryKind.Line && g.Points.Contains(point) || g.Kind == SketchGeometryKind.Arc && g.Points.Skip(1).Contains(point));
        var (a, b) = (c.Refs[0], c.Refs[1]);
        // The second point on an object the first one is an end of or lies on; the first point on an object the
        // second one is an end of (when both lie on the same object, only the second one's goes).
        return onObject.Where(o => o.Refs[0] == b && (EndOf(a, o.Refs[1]) || onObject.Any(q => q.Refs[0] == a && q.Refs[1] == o.Refs[1]))
                                   || o.Refs[0] == a && EndOf(b, o.Refs[1]))
            .Select(o => o.Id);
    }

    /// <summary>Puts the positions, radii and constraints of <paramref name="from"/> back into <paramref name="s"/>.</summary>
    public static void Restore(Sketch s, Sketch from)
    {
        s.Points = from.Clone().Points;
        foreach (var g in s.Geometry)
            if (from.Geo(g.Id) is { } old) g.Radius = old.Radius;
    }
}
