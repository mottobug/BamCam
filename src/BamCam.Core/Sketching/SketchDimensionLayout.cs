using BamCam.Core.Geometry;

namespace BamCam.Core.Sketching;

/// <summary>
/// The lines of a dimension of a sketch and where its label sits, in the sketch's coordinates: the same on the screen and
/// on paper.
/// </summary>
/// <param name="Lines">Dimension line, extension lines, leaders; arcs as short lines.</param>
/// <param name="Ends">Ends of the dimension line, for arrows or dots, and the direction an arrow points there.</param>
/// <param name="LabelAt">Middle of the label.</param>
/// <param name="ZeroAt">Where an ordinate dimension marks its zero point with "0".</param>
/// <param name="Dotted">The lines only connect the label (an angle between lines that do not meet).</param>
public sealed record SketchDimensionLayout(IReadOnlyList<(Point2 A, Point2 B)> Lines, IReadOnlyList<(Point2 At, Point2 Direction)> Ends,
    Point2 LabelAt, Point2? ZeroAt = null, bool Dotted = false)
{
    /// <param name="minRadius">Smallest radius of the arc of an angle, also while its label sits on the vertex.</param>
    /// <param name="tiny">Extension lines shorter than this are left out.</param>
    public static SketchDimensionLayout Of(Sketch s, SketchConstraint c, double minRadius, double tiny)
    {
        var lines = new List<(Point2, Point2)>();
        var ends = new List<(Point2, Point2)>();
        var label = new Point2(c.LabelX, c.LabelY);
        switch (c.Kind)
        {
            case ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance when c.Ordinate && c.Refs.Length == 2:
            {
                // Ordinate: a leader from the point across to the row of values, the zero point marked 0 in the row.
                var (zero, p) = s.Ends(c.Refs);
                var at = p + label;
                var horizontal = c.Kind == ConstraintKind.HorizontalDistance;
                var bend = horizontal ? new Point2(p.X, at.Y) : new Point2(at.X, p.Y);
                var zeroAt = horizontal ? new Point2(zero.X, at.Y) : new Point2(at.X, zero.Y);
                return new([(p, bend), (bend, at), (zero, zeroAt)], [], at, zeroAt);
            }
            case ConstraintKind.Radius or ConstraintKind.Diameter when s.Geo(c.Refs[0]) is { } g:
            {
                var (center, r) = s.CircleOf(g);
                var dir = label.Length < 1e-12 ? new Point2(1, 0) : label.Normalized();
                var from = c.Kind == ConstraintKind.Diameter ? center - dir * r : center;
                var to = center + dir * r;
                if (c.Kind == ConstraintKind.Diameter) ends.Add((from, dir * -1));
                ends.Add((to, dir));
                return new([(from, to), (to, center + label)], ends, center + label);
            }
            case ConstraintKind.ArcLength when s.Geo(c.Refs[0]) is { Kind: SketchGeometryKind.Arc } arc:
            {
                // A dimension arc round the same centre through the label, with lines out to it from the ends.
                var centre = s.P(arc.Points[0]);
                var at = ArcMiddle(s, arc).At + label;
                var r = Math.Max(Point2.Distance(centre, at), 1e-9);
                var (p1, p2) = (s.P(arc.Points[1]), s.P(arc.Points[2]));
                var start = (p1 - centre).Angle;
                var sweep = Sketch.ArcSweep(centre, p1, p2);
                AddArc(lines, centre, r, start, 0, sweep);
                lines.Add((p1, centre + Point2.FromAngle(start, r)));
                lines.Add((p2, centre + Point2.FromAngle(start + sweep, r)));
                ends.Add((centre + Point2.FromAngle(start, r), Point2.FromAngle(start - Math.PI / 2, 1)));
                ends.Add((centre + Point2.FromAngle(start + sweep, r), Point2.FromAngle(start + sweep + Math.PI / 2, 1)));
                return new(lines, ends, at);
            }
            case ConstraintKind.Angle when s.Geo(c.Refs[0]) is { } l1 && s.Geo(c.Refs[1]) is { } l2:
            {
                var vertex = Intersection(s.P(l1.Points[0]), s.P(l1.Points[1]), s.P(l2.Points[0]), s.P(l2.Points[1]));
                var a = vertex ?? (s.P(l1.Points[0]) + s.P(l2.Points[0])) * 0.5;
                return (vertex == null ? null : Angle(s, a, a + label, l1, l2, minRadius, tiny)) ?? new([(a, a + label)], [], a + label, Dotted: true);
            }
            default:
            {
                Point2 a, b;
                // A distance to a line is measured to the line itself, beyond its ends too: the extension line on that
                // side then starts at the nearer end of the line, not at the foot out on its prolongation.
                (Point2 A, Point2 B)? measuredLine = null;
                if (c.Kind == ConstraintKind.Offset)
                    (a, b) = s.OffsetEnds(c);
                else if (c.Refs.Length == 2 && s.Geo(c.Refs[1]) is { Kind: SketchGeometryKind.Line } line)
                {
                    a = s.P(s.PointOf(c.Refs[0]));
                    b = Project(s, line, a);
                    measuredLine = (s.P(line.Points[0]), s.P(line.Points[1]));
                }
                else
                {
                    (a, b) = s.Ends(c.Refs);
                }
                var mid = (a + b) * 0.5;
                // Dimension line through the label, parallel to what is measured; extension lines to it.
                var d = c.Kind == ConstraintKind.HorizontalDistance ? new Point2(1, 0)
                    : c.Kind == ConstraintKind.VerticalDistance ? new Point2(0, 1)
                    : (b - a).Length < 1e-12 ? new Point2(1, 0) : (b - a).Normalized();
                var n = new Point2(-d.Y, d.X);
                var offset = Point2.Dot(label, n);
                var a2 = mid + d * Point2.Dot(a - mid, d) + n * offset;
                var b2 = mid + d * Point2.Dot(b - mid, d) + n * offset;
                lines.Add((a, a2));
                lines.Add((measuredLine is { } m ? Nearest(m.A, m.B, b2) : b, b2));
                lines.Add((a2, b2));
                // A label beyond the ends (a short distance such as an offset): the dimension line goes on to it, so that
                // it is clear what it belongs to.
                var along = Point2.Dot(label, d);
                var half = Math.Abs(Point2.Dot(b - a, d)) / 2;
                if (Math.Abs(along) > half)
                    lines.Add((Point2.Dot(a2 - mid, d) * along > 0 ? a2 : b2, mid + d * along + n * offset));
                var towardsB = Point2.Dot(b - a, d) >= 0 ? d : d * -1;
                ends.Add((a2, towardsB * -1));
                ends.Add((b2, towardsB));
                return new(lines, ends, mid + label);
            }
        }
    }

    /// <summary>
    /// The dimension arc of an angle: round the vertex through the label, between the two lines (on the side of the
    /// vertex where the label is, as the angle of the line directions or its opposite, which is the same angle), with
    /// extension lines from the lines out to the arc where they do not reach it. Null when the lines have no length.
    /// </summary>
    private static SketchDimensionLayout? Angle(Sketch s, Point2 vertex, Point2 labelAt, SketchGeometry l1, SketchGeometry l2, double minRadius, double tiny)
    {
        var d1 = s.P(l1.Points[1]) - s.P(l1.Points[0]);
        var d2 = s.P(l2.Points[1]) - s.P(l2.Points[0]);
        if (d1.Length < 1e-12 || d2.Length < 1e-12) return null;
        var u1 = d1.Normalized();
        var u2 = d2.Normalized();
        var r = Math.Max(Point2.Distance(vertex, labelAt), minRadius);
        var toLabel = Point2.Distance(vertex, labelAt) < 1e-12 ? u1 + u2 : (labelAt - vertex) * (1 / Point2.Distance(vertex, labelAt));
        var bisector = u1 + u2;
        if (bisector.Length < 1e-9) bisector = new Point2(-u1.Y, u1.X);
        if (Point2.Dot(bisector, toLabel) < 0)
        {
            u1 = u1 * -1;
            u2 = u2 * -1;
        }
        static double Turn(Point2 from, Point2 to) => Math.Atan2(from.X * to.Y - from.Y * to.X, Point2.Dot(from, to));
        var start = Math.Atan2(u1.Y, u1.X);
        var sweep = Turn(u1, u2);
        // A label beside the angle: the arc goes on to it.
        var t = toLabel.Length < 1e-12 ? sweep / 2 : Turn(u1, toLabel);
        var lines = new List<(Point2, Point2)>();
        AddArc(lines, vertex, r, start, Math.Min(Math.Min(0, sweep), t), Math.Max(Math.Max(0, sweep), t));
        var ends = new List<(Point2, Point2)>();
        var turn = sweep < 0 ? -1 : 1;
        foreach (var (line, angle, way) in new[] { (l1, 0.0, -turn), (l2, sweep, turn) })
        {
            var end = vertex + Point2.FromAngle(start + angle, r);
            var nearest = Nearest(s.P(line.Points[0]), s.P(line.Points[1]), end);
            if (Point2.Distance(nearest, end) > tiny) lines.Add((nearest, end));
            ends.Add((end, Point2.FromAngle(start + angle + way * Math.PI / 2, 1)));
        }
        return new(lines, ends, labelAt);
    }

    private static void AddArc(List<(Point2, Point2)> lines, Point2 centre, double r, double start, double from, double to)
    {
        Point2 At(double angle) => centre + Point2.FromAngle(start + angle, r);
        var steps = Math.Max(2, (int)Math.Ceiling((to - from) / (Math.PI / 60)));
        for (var k = 0; k < steps; k++)
            lines.Add((At(from + (to - from) * k / steps), At(from + (to - from) * (k + 1) / steps)));
    }

    /// <summary>The middle of an arc and the direction there from its centre.</summary>
    public static (Point2 At, Point2 Direction) ArcMiddle(Sketch s, SketchGeometry arc)
    {
        var c = s.P(arc.Points[0]);
        var start = s.P(arc.Points[1]);
        var dir = Point2.FromAngle((start - c).Angle + Sketch.ArcSweep(c, start, s.P(arc.Points[2])) / 2, 1);
        return (c + dir * Point2.Distance(c, start), dir);
    }

    /// <summary>The foot of a point on a line, beyond its ends too.</summary>
    public static Point2 Project(Sketch s, SketchGeometry line, Point2 p)
    {
        var a = s.P(line.Points[0]);
        var d = s.P(line.Points[1]) - a;
        var len2 = Point2.Dot(d, d);
        return len2 < 1e-24 ? a : a + d * (Point2.Dot(p - a, d) / len2);
    }

    private static Point2 Nearest(Point2 p0, Point2 p1, Point2 p)
    {
        var d = p1 - p0;
        var len2 = Point2.Dot(d, d);
        return len2 < 1e-24 ? p0 : p0 + d * Math.Clamp(Point2.Dot(p - p0, d) / len2, 0, 1);
    }

    /// <summary>Where two lines meet, beyond their ends too; null when they are parallel.</summary>
    public static Point2? Intersection(Point2 a, Point2 b, Point2 c, Point2 d)
    {
        var r = b - a;
        var s = d - c;
        var den = r.X * s.Y - r.Y * s.X;
        if (Math.Abs(den) < 1e-12) return null;
        var t = ((c.X - a.X) * s.Y - (c.Y - a.Y) * s.X) / den;
        return a + r * t;
    }
}
