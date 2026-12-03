using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cad;

/// <summary>The geometry of the measure tool: nearest segments, shortest distances, angles between lines.</summary>
public static class Measure
{
    /// <summary>The segment of an object nearest to a point, with its path.</summary>
    public static (Path2 Path, Segment Segment)? NearestSegment(Entity entity, Point2 p)
    {
        (Path2, Segment)? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var path in entity.ToPaths())
        foreach (var s in path.Segments())
        {
            var d = Point2.Distance(p, Closest(s, p));
            if (d < bestDistance)
            {
                bestDistance = d;
                best = (path, s);
            }
        }
        return best;
    }

    /// <summary>The point of a line or arc segment nearest to <paramref name="p"/>.</summary>
    public static Point2 Closest(Segment s, Point2 p)
    {
        if (!s.IsArc)
        {
            var (a, b) = (s.Start.XY, s.End.XY);
            var ab = b - a;
            var len2 = ab.LengthSquared;
            if (len2 < Tolerance.Epsilon) return a;
            return a + ab * Math.Clamp(Point2.Dot(p - a, ab) / len2, 0, 1);
        }
        var arc = s.ToArc();
        var dir = p - arc.Center;
        if (dir.Length > Tolerance.Epsilon && arc.ContainsAngle(dir.Angle)) return arc.Center + dir.Normalized() * arc.Radius;
        return Point2.Distance(p, arc.Start) <= Point2.Distance(p, arc.End) ? arc.Start : arc.End;
    }

    /// <summary>The point of a path nearest to <paramref name="p"/>.</summary>
    public static Point2 Closest(Path2 path, Point2 p)
    {
        if (path.SegmentCount == 0) return path.Count > 0 ? path.Vertices[0].XY : p;
        return path.Segments().Select(s => Closest(s, p)).MinBy(q => Point2.Distance(p, q));
    }

    /// <summary>
    /// The shortest distance between two paths and the two points where it is (the same point where they cross).
    /// </summary>
    public static (double Distance, Point2 A, Point2 B) Between(Path2 a, Path2 b)
    {
        var best = (Distance: double.PositiveInfinity, A: Point2.Zero, B: Point2.Zero);
        void Try(Point2 p, Point2 q)
        {
            var d = Point2.Distance(p, q);
            if (d < best.Distance) best = (d, p, q);
        }
        var sa = a.Segments().ToList();
        var sb = b.Segments().ToList();
        if (sa.Count == 0 && a.Count > 0) sa.Add(new Segment(a.Vertices[0].Point, a.Vertices[0].Point, 0));
        if (sb.Count == 0 && b.Count > 0) sb.Add(new Segment(b.Vertices[0].Point, b.Vertices[0].Point, 0));
        foreach (var s in sa)
        foreach (var t in sb)
        {
            foreach (var x in ObjectSnap.Intersections(s, t))
            {
                best = (0, x, x);
                return best;
            }
            // Otherwise the shortest distance is at an end of one of them, or where the connecting line is normal to both
            // (an arc: through its centre).
            Try(s.Start.XY, Closest(t, s.Start.XY));
            Try(s.End.XY, Closest(t, s.End.XY));
            Try(Closest(s, t.Start.XY), t.Start.XY);
            Try(Closest(s, t.End.XY), t.End.XY);
            if (s.IsArc) Normals(s.ToArc(), t, flip: false);
            if (t.IsArc) Normals(t.ToArc(), s, flip: true);
        }
        return best;

        void Normals(Arc2 arc, Segment other, bool flip)
        {
            // The points of the other segment nearest to the centre and, for an arc, farthest along the centre line.
            var targets = new List<Point2> { Closest(other, arc.Center) };
            if (other.IsArc)
            {
                var o = other.ToArc();
                var dir = o.Center - arc.Center;
                if (dir.Length > Tolerance.Epsilon)
                    foreach (var sign in new[] { 1.0, -1.0 })
                    {
                        var q = o.Center + dir.Normalized() * (sign * o.Radius);
                        if (o.ContainsAngle((q - o.Center).Angle)) targets.Add(q);
                    }
            }
            foreach (var q in targets)
            {
                var d = q - arc.Center;
                if (d.Length < Tolerance.Epsilon) continue;
                foreach (var sign in new[] { 1.0, -1.0 })
                {
                    var p = arc.Center + d.Normalized() * (sign * arc.Radius);
                    if (!arc.ContainsAngle((p - arc.Center).Angle)) continue;
                    var onOther = Closest(other, p);
                    if (flip) Try(onOther, p);
                    else Try(p, onOther);
                }
            }
        }
    }

    /// <summary>
    /// The angle between two straight segments in degrees (0 to 90; the other one is 180 minus it); null when one of
    /// them is an arc or has no length.
    /// </summary>
    public static double? Angle(Segment a, Segment b)
    {
        if (a.IsArc || b.IsArc) return null;
        var u = a.End.XY - a.Start.XY;
        var v = b.End.XY - b.Start.XY;
        if (u.Length < Tolerance.Epsilon || v.Length < Tolerance.Epsilon) return null;
        var cos = Math.Abs(Point2.Dot(u, v)) / (u.Length * v.Length);
        return Angles.ToDegrees(Math.Acos(Math.Clamp(cos, 0, 1)));
    }

    /// <summary>The distance between the lines through two parallel straight segments.</summary>
    public static double ParallelDistance(Segment a, Segment b)
    {
        var u = (a.End.XY - a.Start.XY).Normalized();
        var n = new Point2(-u.Y, u.X);
        return Math.Abs(Point2.Dot(b.Start.XY - a.Start.XY, n));
    }
}
