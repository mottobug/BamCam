using BamCam.Core.Geometry;

namespace TimingPulley;

/// <summary>
/// A line or a circle that bounds the groove, with the side where the air (the groove) is. Signed distance
/// <see cref="Air"/> is positive in the air and negative in the material.
/// </summary>
public abstract record Curve
{
    public abstract double Air(Point2 p);

    /// <summary>The curve moved by <paramref name="k"/> into the air (negative: into the material).</summary>
    public abstract Curve Offset(double k);

    /// <summary>The nearest point on the curve.</summary>
    public abstract Point2 Foot(Point2 p);

    /// <summary>The circle of the curve, or null for a line.</summary>
    public abstract (Point2 Centre, double Radius)? Circle { get; }
}

/// <summary>A straight line through <see cref="Point"/>; <see cref="Normal"/> (unit length) points into the air.</summary>
public sealed record LineCurve(Point2 Point, Point2 Normal) : Curve
{
    public override double Air(Point2 p) => Point2.Dot(Normal, p - Point);
    public override Curve Offset(double k) => this with { Point = Point + Normal * k };
    public override Point2 Foot(Point2 p) => p - Normal * Air(p);
    public override (Point2 Centre, double Radius)? Circle => null;
    public Point2 Direction => new(Normal.Y, -Normal.X);
}

/// <summary>A circle; the air is inside it (a groove bottom) or outside it (the outside of the pulley).</summary>
public sealed record CircleCurve(Point2 Centre, double Radius, bool AirInside) : Curve
{
    public override double Air(Point2 p) => AirInside ? Radius - Point2.Distance(p, Centre) : Point2.Distance(p, Centre) - Radius;
    public override Curve Offset(double k) => this with { Radius = AirInside ? Radius - k : Radius + k };

    public override Point2 Foot(Point2 p)
    {
        var d = p - Centre;
        return d.Length < 1e-15 ? Centre + new Point2(Radius, 0) : Centre + d * (Radius / d.Length);
    }

    public override (Point2 Centre, double Radius)? Circle => (Centre, Radius);
}

/// <summary>
/// One half of a groove, centred on the positive X axis with its other half below it: curves from the bottom of the
/// groove (on the X axis) out to the outside circle of the pulley, each two joined by a rounding (or a sharp corner).
/// The roundings are tangent to both curves: a root rounding has its centre in the air (the material corner is
/// concave), a tip rounding in the material.
/// </summary>
public static class GrooveChain
{
    /// <summary>Joint between two curves: radius 0 for a sharp corner, positive for a root, negative for a tip rounding.</summary>
    public readonly record struct Joint(double Radius);

    /// <summary>
    /// The half groove as polyline vertices from <paramref name="start"/> on the first curve to the last curve, with the
    /// bulge of each segment to the next vertex. Null if the curves do not meet as described.
    /// </summary>
    public static List<(Point2 Point, double Bulge)>? Build(Point2 start, IReadOnlyList<Curve> curves, IReadOnlyList<Joint> joints)
    {
        if (joints.Count != curves.Count - 1) throw new ArgumentException("one joint between each two curves");
        var points = new List<(Point2 Point, double Bulge)>();
        var at = start;
        for (var i = 0; i < joints.Count; i++)
        {
            var a = curves[i];
            var b = curves[i + 1];
            var corner = Nearest(Crossings(a, b), at);
            if (corner is not { } sharp) return null;
            var r = joints[i].Radius;
            if (Math.Abs(r) < 1e-12)
            {
                points.Add((at, BulgeAlong(a, at, sharp)));
                at = sharp;
                continue;
            }
            // The centre lies at the distance |r| from both curves, on the air side for a root, in the material for a tip.
            var centre = Nearest(Crossings(a.Offset(r), b.Offset(r)), sharp);
            if (centre is not { } c) return null;
            var t1 = a.Foot(c);
            var t2 = b.Foot(c);
            points.Add((at, BulgeAlong(a, at, t1)));
            points.Add((t1, Bulge(c, t1, t2)));
            at = t2;
        }
        points.Add((at, 0));
        return points;
    }

    private static Point2? Nearest(IEnumerable<Point2> candidates, Point2 to)
    {
        Point2? best = null;
        foreach (var p in candidates)
            if (p.Y > -1e-9 && (best is not { } b || Point2.Distance(p, to) < Point2.Distance(b, to)))
                best = p;
        return best;
    }

    /// <summary>The bulge of the piece of a curve from one point to another: 0 on a line, the shorter arc on a circle.</summary>
    private static double BulgeAlong(Curve curve, Point2 from, Point2 to) =>
        curve.Circle is { } circle ? Bulge(circle.Centre, from, to) : 0;

    private static double Bulge(Point2 centre, Point2 from, Point2 to)
    {
        var u = from - centre;
        var v = to - centre;
        var sweep = Math.Atan2(Point2.Cross(u, v), Point2.Dot(u, v));
        return Math.Tan(sweep / 4);
    }

    /// <summary>Where two curves cross; a touching point counts once.</summary>
    public static IEnumerable<Point2> Crossings(Curve a, Curve b)
    {
        switch (a, b)
        {
            case (LineCurve l, LineCurve m):
            {
                var d1 = l.Direction;
                var d2 = m.Direction;
                var cross = Point2.Cross(d1, d2);
                if (Math.Abs(cross) < 1e-15) yield break;
                var t = Point2.Cross(m.Point - l.Point, d2) / cross;
                yield return l.Point + d1 * t;
                yield break;
            }
            case (LineCurve l, CircleCurve c):
                foreach (var p in LineCircle(l, c)) yield return p;
                yield break;
            case (CircleCurve c, LineCurve l):
                foreach (var p in LineCircle(l, c)) yield return p;
                yield break;
            case (CircleCurve c1, CircleCurve c2):
            {
                var d = Point2.Distance(c1.Centre, c2.Centre);
                var r1 = c1.Radius;
                var r2 = c2.Radius;
                var touch = 1e-9 * Math.Max(1, Math.Max(r1, r2));
                if (d < 1e-15 || d > r1 + r2 + touch || d < Math.Abs(r1 - r2) - touch) yield break;
                var x = (r1 * r1 - r2 * r2 + d * d) / (2 * d);
                var h = Math.Sqrt(Math.Max(0, r1 * r1 - x * x));
                var u = (c2.Centre - c1.Centre) / d;
                var m = c1.Centre + u * x;
                yield return m + u.Perp * h;
                if (h > touch) yield return m - u.Perp * h;
                yield break;
            }
        }
    }

    private static IEnumerable<Point2> LineCircle(LineCurve l, CircleCurve c)
    {
        var foot = l.Foot(c.Centre);
        var gap = Point2.Distance(foot, c.Centre);
        var touch = 1e-9 * Math.Max(1, c.Radius);
        if (gap > c.Radius + touch) yield break;
        var h = Math.Sqrt(Math.Max(0, c.Radius * c.Radius - gap * gap));
        yield return foot + l.Direction * h;
        if (h > touch) yield return foot - l.Direction * h;
    }
}
