namespace BamCam.Core.Geometry;

/// <summary>Changes to the vertices of a polyline while editing it.</summary>
public static class PathEditing
{
    /// <summary>
    /// The point of the polyline <paramref name="vertices"/> nearest to <paramref name="at"/>, within
    /// <paramref name="tolerance"/> and not at a vertex: the segment (from vertex <c>Segment</c> to the next) and the
    /// fraction along it. Null when no segment passes that near.
    /// </summary>
    public static (int Segment, double T, Point3 Point)? NearestOnSegment(IReadOnlyList<Vertex> vertices, bool closed, Point2 at, double tolerance)
    {
        (int, double, Point3)? best = null;
        var bestDistance = tolerance;
        var n = vertices.Count;
        var segments = n < 2 ? 0 : closed ? n : n - 1;
        for (var i = 0; i < segments; i++)
        {
            var s = new Segment(vertices[i].Point, vertices[(i + 1) % n].Point, vertices[i].Bulge);
            double t;
            Point2 p;
            if (s.IsArc)
            {
                var arc = s.ToArc();
                var turned = arc.Sweep > 0
                    ? Angles.Normalize((at - arc.Center).Angle - arc.StartAngle)
                    : Angles.Normalize(arc.StartAngle - (at - arc.Center).Angle);
                t = turned / Math.Abs(arc.Sweep);
                if (t >= 1) continue;
                p = arc.PointAt(t);
            }
            else
            {
                var a = s.Start.XY;
                var d = s.End.XY - a;
                var len2 = Point2.Dot(d, d);
                if (len2 < 1e-24) continue;
                t = Point2.Dot(at - a, d) / len2;
                if (t <= 0 || t >= 1) continue;
                p = a + d * t;
            }
            var distance = Point2.Distance(p, at);
            if (distance > bestDistance) continue;
            // Not on a vertex: those are dragged, not split.
            if (Point2.Distance(p, s.Start.XY) <= tolerance || Point2.Distance(p, s.End.XY) <= tolerance) continue;
            bestDistance = distance;
            best = (i, t, p.ToPoint3(s.Start.Z + (s.End.Z - s.Start.Z) * t));
        }
        return best;
    }

    /// <summary>
    /// Splits a segment of a polyline at the point nearest to <paramref name="at"/> (see <see cref="NearestOnSegment"/>):
    /// a new vertex there, an arc segment becomes two arcs of the same circle. Returns the index of the new vertex, or
    /// −1 when no segment passes that near.
    /// </summary>
    public static int InsertVertex(List<Vertex> vertices, bool closed, Point2 at, double tolerance)
    {
        if (NearestOnSegment(vertices, closed, at, tolerance) is not var (i, t, point)) return -1;
        var bulge = vertices[i].Bulge;
        var s = new Segment(vertices[i].Point, vertices[(i + 1) % vertices.Count].Point, bulge);
        double first = 0, second = 0;
        if (s.IsArc)
        {
            var sweep = s.ToArc().Sweep;
            first = Math.Tan(sweep * t / 4);
            second = Math.Tan(sweep * (1 - t) / 4);
        }
        vertices[i] = vertices[i] with { Bulge = first };
        vertices.Insert(i + 1, new Vertex(point, second));
        return i + 1;
    }

    /// <summary>
    /// Removes a vertex. Its two segments become one: an arc again when both were arcs of the same circle turning
    /// the same way (as after <see cref="InsertVertex"/>), otherwise a straight line. At the end of an open polyline
    /// the last segment goes. False when too few vertices would be left (2 for an open, 3 for a closed polyline).
    /// </summary>
    public static bool RemoveVertex(List<Vertex> vertices, bool closed, int index)
    {
        var n = vertices.Count;
        if (index < 0 || index >= n || n <= (closed ? 3 : 2)) return false;
        var hasBefore = closed || index > 0;
        var hasAfter = closed || index < n - 1;
        if (hasBefore && hasAfter)
        {
            var before = (index - 1 + n) % n;
            var after = (index + 1) % n;
            var s1 = new Segment(vertices[before].Point, vertices[index].Point, vertices[before].Bulge);
            var s2 = new Segment(vertices[index].Point, vertices[after].Point, vertices[index].Bulge);
            var bulge = 0.0;
            if (s1.IsArc && s2.IsArc)
            {
                var a1 = s1.ToArc();
                var a2 = s2.ToArc();
                var sweep = a1.Sweep + a2.Sweep;
                var tolerance = 1e-6 * Math.Max(1, a1.Radius);
                if (Math.Sign(a1.Sweep) == Math.Sign(a2.Sweep) && Point2.Distance(a1.Center, a2.Center) < tolerance
                    && Math.Abs(a1.Radius - a2.Radius) < tolerance && Math.Abs(sweep) < 2 * Math.PI - 1e-9)
                    bulge = Math.Tan(sweep / 4);
            }
            vertices[before] = vertices[before] with { Bulge = bulge };
        }
        else if (hasBefore)
        {
            // The last point of an open polyline: the one before it ends it now.
            vertices[index - 1] = vertices[index - 1] with { Bulge = 0 };
        }
        vertices.RemoveAt(index);
        return true;
    }
}
