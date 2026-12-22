using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cad;

/// <summary>Drawing edit operations. Each returns the entities to add; callers remove sources when appropriate.</summary>
public static class CadOps
{
    /// <summary>Converts any entity to polylines (one per path).</summary>
    public static List<PolylineEntity> ToPolylines(Entity e) =>
        e.ToPaths().Where(p => p.Count >= 2).Select(p => new PolylineEntity(p)).ToList();

    /// <summary>Splits entities into their parts: polylines → lines/arcs, point lists → points, regions, texts and splines → polylines.</summary>
    /// <summary>
    /// Splits lines, arcs, circles, rectangles, polylines and splines where they cross or touch each other (and
    /// themselves). Returns, for each object that was split, its pieces as polylines; objects without a crossing
    /// are not listed.
    /// </summary>
    public static List<(Entity Source, List<PolylineEntity> Pieces)> BreakAtIntersections(IReadOnlyList<Entity> entities)
    {
        var breakable = Breakable(entities);
        var result = new List<(Entity, List<PolylineEntity>)>();
        foreach (var (entity, path) in breakable)
        {
            var others = breakable.Where(x => x.Entity != entity).Select(x => x.Path).ToList();
            if (TrimExtend.Break(path, others) is { Count: > 0 } pieces &&
                !(pieces.Count == 1 && !path.Closed))
                result.Add((entity, pieces.Select(p => new PolylineEntity(p)).ToList()));
        }
        return result;
    }

    public static List<Entity> Explode(Entity e)
    {
        // Turned in space: the parts as in the plane, each turned like it, so that arcs stay arcs.
        if (!e.Transform.KeepsArcs && e is (CircleEntity or ArcEntity or PolylineEntity or RectEntity))
        {
            var flat = e.CloneEntity();
            flat.Transform = Matrix4.Identity;
            var parts = Explode(flat);
            Transform(parts, e.Transform);
            return parts;
        }
        var result = new List<Entity>();
        switch (e)
        {
            case PointListEntity pl:
                foreach (var p in pl.WorldPoints())
                {
                    var single = new PointListEntity();
                    single.Points.Add(p);
                    result.Add(single);
                }
                break;
            case RegionEntity or TextEntity or SplineEntity or ParametricEntity:
                result.AddRange(ToPolylines(e));
                break;
            default:
                foreach (var path in e.ToPaths())
                foreach (var s in path.Segments())
                {
                    if (s.IsArc)
                    {
                        var a = s.ToArc();
                        result.Add(new ArcEntity
                        {
                            Center = a.Center.ToPoint3(s.Start.Z), Radius = a.Radius,
                            StartAngle = Angles.ToDegrees(a.StartAngle), Sweep = Angles.ToDegrees(a.Sweep),
                        });
                    }
                    else
                    {
                        var line = new LineEntity();
                        line.Points.Add(s.Start);
                        line.Points.Add(s.End);
                        result.Add(line);
                    }
                }
                break;
        }
        return result;
    }

    /// <summary>Joins open shapes whose end points are within <paramref name="tolerance"/>.</summary>
    public static List<PolylineEntity> Join(IEnumerable<Entity> entities, double tolerance)
    {
        var open = new List<Path2>();
        var closed = new List<Path2>();
        foreach (var e in entities)
        foreach (var p in e.ToPaths())
        {
            if (p.Count < 2) continue;
            (p.Closed ? closed : open).Add(p);
        }

        var chains = new List<Path2>();
        while (open.Count > 0)
        {
            var chain = open[0];
            open.RemoveAt(0);
            var grew = true;
            while (grew)
            {
                grew = false;
                for (var i = 0; i < open.Count; i++)
                {
                    var o = open[i];
                    Path2? merged = null;
                    if (Near(chain.EndPoint, o.StartPoint, tolerance)) merged = Concat(chain, o);
                    else if (Near(chain.EndPoint, o.EndPoint, tolerance)) merged = Concat(chain, o.Reversed());
                    else if (Near(chain.StartPoint, o.EndPoint, tolerance)) merged = Concat(o, chain);
                    else if (Near(chain.StartPoint, o.StartPoint, tolerance)) merged = Concat(o.Reversed(), chain);
                    if (merged == null) continue;
                    chain = merged;
                    open.RemoveAt(i);
                    grew = true;
                    break;
                }
            }
            if (chain.Count > 2 && Near(chain.StartPoint, chain.EndPoint, tolerance))
            {
                chain.Vertices.RemoveAt(chain.Count - 1);
                chain.Closed = true;
            }
            chains.Add(chain);
        }
        return chains.Concat(closed).Select(p => new PolylineEntity(p)).ToList();
    }

    private static bool Near(Point3 a, Point3 b, double tol) => Point2.Distance(a.XY, b.XY) <= tol;

    private static Path2 Concat(Path2 a, Path2 b)
    {
        var verts = new List<Vertex>(a.Vertices);
        // The end vertex of a carries no outgoing bulge; replace it with b's first vertex (which carries b's first bulge).
        verts[^1] = b.Vertices[0] with { Point = verts[^1].Point };
        verts.AddRange(b.Vertices.Skip(1));
        return new Path2(verts, false);
    }

    /// <summary>Offsets closed shapes (positive = outside). Open shapes are offset as an outline around the path when <paramref name="openOutline"/>.</summary>
    public static List<PolylineEntity> Offset(IEnumerable<Entity> entities, double distance, bool openOutline = false)
    {
        var result = new List<PolylineEntity>();
        foreach (var e in entities)
        foreach (var p in e.ToPaths())
        {
            if (p.Count < 2) continue;
            var paths = p.Closed
                ? Polygons.Offset([p], distance)
                : openOutline ? Polygons.OffsetOpen(p, Math.Abs(distance)) : OffsetOpenSide(p, distance);
            result.AddRange(paths.Select(x => new PolylineEntity(ArcFitter.Fit(x, 0.005))));
        }
        return result;
    }

    /// <summary>One-sided offset of an open path (positive = right side of travel direction).</summary>
    private static List<Path2> OffsetOpenSide(Path2 p, double distance)
    {
        var pts = p.Flatten();
        if (pts.Count < 2) return [];
        var result = new List<Point2>();
        for (var i = 0; i < pts.Count; i++)
        {
            var dPrev = i > 0 ? (pts[i] - pts[i - 1]).Normalized() : (pts[1] - pts[0]).Normalized();
            var dNext = i < pts.Count - 1 ? (pts[i + 1] - pts[i]).Normalized() : dPrev;
            var nPrev = new Point2(dPrev.Y, -dPrev.X);
            var nNext = new Point2(dNext.Y, -dNext.X);
            var bis = (nPrev + nNext).Normalized();
            var cos = Point2.Dot(bis, nNext);
            var len = Math.Abs(cos) < 0.2 ? distance : distance / cos;
            result.Add(pts[i] + bis * len);
        }
        return [ArcFitter.Fit(Path2.FromPoints(result, false), 0.005)];
    }

    public static List<PolylineEntity> Union(IEnumerable<Entity> entities) =>
        Polygons.Union(ClosedPaths(entities)).Select(p => new PolylineEntity(ArcFitter.Fit(p, 0.005))).ToList();

    /// <summary>First entity minus all others.</summary>
    public static List<PolylineEntity> Subtract(IReadOnlyList<Entity> entities)
    {
        if (entities.Count < 2) return [];
        return Polygons.Difference(ClosedPaths([entities[0]]), ClosedPaths(entities.Skip(1)))
            .Select(p => new PolylineEntity(ArcFitter.Fit(p, 0.005))).ToList();
    }

    /// <summary>Intersection of the first two shapes.</summary>
    public static List<PolylineEntity> Intersect(IReadOnlyList<Entity> entities)
    {
        if (entities.Count < 2) return [];
        return Polygons.Intersection(ClosedPaths([entities[0]]), ClosedPaths([entities[1]]))
            .Select(p => new PolylineEntity(ArcFitter.Fit(p, 0.005))).ToList();
    }

    private static List<Path2> ClosedPaths(IEnumerable<Entity> entities) =>
        entities.SelectMany(e => e.ToPaths()).Where(p => p.Closed && p.Count >= 2).ToList();

    /// <summary>Builds regions (outer shape + holes) from closed shapes.</summary>
    public static List<RegionEntity> ToRegions(IEnumerable<Entity> entities)
    {
        var shapes = Polygons.BuildShapes(ClosedPaths(entities));
        return shapes.Select(s =>
        {
            var r = new RegionEntity { Outer = new PolylineEntity(ArcFitter.Fit(s.Outer, 0.005)) };
            r.Holes.AddRange(s.Holes.Select(h => new PolylineEntity(ArcFitter.Fit(h, 0.005))));
            return r;
        }).ToList();
    }

    public static void Reverse(PolylineEntity p)
    {
        var r = p.LocalPath.Reversed();
        p.Points.Clear();
        p.Points.AddRange(r.Vertices);
    }

    /// <summary>Removes consecutive duplicate points.</summary>
    public static void Clean(PolylineEntity p, double tol = 1e-6)
    {
        var src = p.Points.ToList();
        p.Points.Clear();
        foreach (var v in src)
            if (p.Points.Count == 0 || Point3.Distance(p.Points[^1].Point, v.Point) > tol) p.Points.Add(v);
        if (p.Closed && p.Points.Count > 1 && Point3.Distance(p.Points[^1].Point, p.Points[0].Point) <= tol)
            p.Points.RemoveAt(p.Points.Count - 1);
    }

    /// <summary>The shapes Break at Intersections and Break at Points can split: one path each.</summary>
    private static List<(Entity Entity, Path2 Path)> Breakable(IEnumerable<Entity> entities) => entities
        .Where(e => e is PolylineEntity or LineEntity or ArcEntity or CircleEntity or RectEntity or SplineEntity)
        .Select(e => (Entity: e, Paths: e.ToPaths().ToList()))
        .Where(x => x.Paths.Count == 1)
        .Select(x => (x.Entity, x.Paths[0]))
        .ToList();

    /// <summary>
    /// Polyline ▸ Break at Points: splits the selected shapes at the points of the point lists among
    /// <paramref name="entities"/> that lie on them (within <paramref name="tolerance"/>). Returns, for each shape
    /// that was split, its pieces; a closed shape with one point on it becomes one open piece starting there.
    /// </summary>
    public static List<(Entity Source, List<PolylineEntity> Pieces)> BreakAtPoints(IReadOnlyList<Entity> entities, double tolerance)
    {
        var points = entities.OfType<PointListEntity>().SelectMany(p => p.WorldPoints()).Select(p => p.XY).ToList();
        var result = new List<(Entity, List<PolylineEntity>)>();
        if (points.Count == 0) return result;
        foreach (var (entity, path) in Breakable(entities))
            if (TrimExtend.BreakAt(path, points, tolerance) is { Count: > 0 } pieces &&
                !(pieces.Count == 1 && !path.Closed))
                result.Add((entity, pieces.Select(p => new PolylineEntity(p)).ToList()));
        return result;
    }

    /// <summary>
    /// Edit ▸ Intersection Points: the points where the shapes among <paramref name="entities"/> cross or touch each
    /// other or themselves, each place once.
    /// </summary>
    public static List<Point3> IntersectionPoints(IEnumerable<Entity> entities)
    {
        var paths = entities.Where(e => e is not (PointListEntity or TextEntity))
            .SelectMany(e => e.ToPaths()).Where(p => p.SegmentCount > 0).ToList();
        var segments = paths.Select(p => p.Segments().ToList()).ToList();
        var found = new List<Point3>();
        void Add(Point2 p, double z)
        {
            if (!found.Any(f => Point2.Distance(f.XY, p) < 1e-6)) found.Add(p.ToPoint3(z));
        }
        for (var a = 0; a < segments.Count; a++)
        {
            var sa = segments[a];
            for (var i = 0; i < sa.Count; i++)
            {
                // With itself: all but the neighbouring segments, whose joints are not crossings.
                for (var j = i + 2; j < sa.Count; j++)
                {
                    if (paths[a].Closed && i == 0 && j == sa.Count - 1) continue;
                    foreach (var p in ObjectSnap.Intersections(sa[i], sa[j])) Add(p, sa[i].Start.Z);
                }
                for (var b = a + 1; b < segments.Count; b++)
                foreach (var s in segments[b])
                foreach (var p in ObjectSnap.Intersections(sa[i], s)) Add(p, sa[i].Start.Z);
            }
        }
        return found;
    }

    /// <summary>
    /// Polyline ▸ Set Start Point: the closed polyline starts at the point of it nearest to <paramref name="world"/>
    /// (a vertex within <paramref name="tolerance"/>, else a new vertex there). False for an open polyline.
    /// </summary>
    public static bool SetStartPoint(PolylineEntity p, Point2 world, double tolerance)
    {
        if (!p.Closed) return false;
        if (TrimExtend.StartAt(p.ToPaths().First(), world, tolerance) is not { } path) return false;
        p.Points.Clear();
        p.Points.AddRange(path.Vertices);
        p.Transform = Matrix4.Identity;
        return true;
    }

    /// <summary>
    /// Polyline ▸ Arc Fit: runs of straight segments that lie on a circle within <paramref name="tolerance"/> become
    /// arcs; arcs already in the polyline stay. Returns the segment count before and after.
    /// </summary>
    public static (int Before, int After) ArcFit(PolylineEntity p, double tolerance)
    {
        var path = p.LocalPath;
        var before = path.SegmentCount;
        var fitted = ArcFitRuns(path, tolerance);
        if (fitted.SegmentCount >= before) return (before, before);
        p.Points.Clear();
        p.Points.AddRange(fitted.Vertices);
        return (before, fitted.SegmentCount);
    }

    /// <summary>Fits arcs to each run of straight segments between the arcs of the path.</summary>
    private static Path2 ArcFitRuns(Path2 path, double tolerance)
    {
        if (path.Vertices.All(v => Math.Abs(v.Bulge) < 1e-12)) return ArcFitter.Fit(path, tolerance);
        var v = path.Vertices.ToList();
        if (path.Closed)
        {
            // Start at an arc and walk once round to it: every run of lines lies between two arcs.
            var k = v.FindIndex(x => Math.Abs(x.Bulge) >= 1e-12);
            v = [.. v.Skip(k), .. v.Take(k), v[k] with { Bulge = 0 }];
        }
        var result = new List<Vertex>();
        var i = 0;
        while (i < v.Count - 1)
        {
            if (Math.Abs(v[i].Bulge) >= 1e-12)
            {
                result.Add(v[i]);
                i++;
                continue;
            }
            var j = i;
            while (j < v.Count - 1 && Math.Abs(v[j].Bulge) < 1e-12) j++;
            var run = ArcFitter.Fit(new Path2(v.Skip(i).Take(j - i + 1).ToList(), false), tolerance);
            result.AddRange(run.Vertices.Take(run.Count - 1));
            i = j;
        }
        if (!path.Closed) result.Add(v[^1]);
        return new Path2(result, path.Closed);
    }

    /// <summary>
    /// Polyline ▸ Remove Overlaps: the path without the places where it runs back over itself (a straight segment
    /// followed by one going back along the same line, the "Z" glitches of some exports). Returns the number of
    /// points removed; 0 leaves the path as it is.
    /// </summary>
    public static (Path2 Path, int Removed) RemoveOverlaps(Path2 path, double tolerance)
    {
        var v = WithoutRepeats(path.Vertices.ToList(), path.Closed, tolerance);
        var removed = path.Count - v.Count;
        var changed = true;
        while (changed && v.Count > (path.Closed ? 3 : 2))
        {
            changed = false;
            var n = v.Count;
            for (var i = path.Closed ? 0 : 1; i < (path.Closed ? n : n - 1); i++)
            {
                var prev = v[(i - 1 + n) % n];
                var cur = v[i];
                var next = v[(i + 1) % n];
                if (Math.Abs(prev.Bulge) > 1e-12 || Math.Abs(cur.Bulge) > 1e-12) continue;
                var d1 = cur.XY - prev.XY;
                var d2 = next.XY - cur.XY;
                var l1 = d1.Length;
                var l2 = d2.Length;
                if (l1 < tolerance || l2 < tolerance) continue;
                // Back along the same line: opposite direction and the next point within tolerance of the line.
                if (Point2.Dot(d1, d2) >= 0) continue;
                if (Math.Abs(d1.X * d2.Y - d1.Y * d2.X) / Math.Max(l1, l2) > tolerance) continue;
                v.RemoveAt(i);
                removed++;
                v = WithoutRepeats(v, path.Closed, tolerance, ref removed);
                changed = true;
                break;
            }
        }
        return (removed == 0 ? path : new Path2(v, path.Closed), removed);
    }

    private static List<Vertex> WithoutRepeats(List<Vertex> v, bool closed, double tolerance)
    {
        var removed = 0;
        return WithoutRepeats(v, closed, tolerance, ref removed);
    }

    private static List<Vertex> WithoutRepeats(List<Vertex> v, bool closed, double tolerance, ref int removed)
    {
        var result = new List<Vertex>();
        foreach (var x in v)
        {
            if (result.Count > 0 && Point2.Distance(result[^1].XY, x.XY) <= tolerance) { removed++; continue; }
            result.Add(x);
        }
        if (closed && result.Count > 1 && Point2.Distance(result[^1].XY, result[0].XY) <= tolerance)
        {
            result.RemoveAt(result.Count - 1);
            removed++;
        }
        return result;
    }

    /// <summary>Bounding box of a set of entities.</summary>
    public static BoundingBox Bounds(IEnumerable<Entity> entities)
    {
        var b = BoundingBox.Empty;
        foreach (var e in entities) b = b.Union(e.Bounds());
        return b;
    }

    /// <summary>Applies a transform to entities (baking it into geometry where possible).</summary>
    public static void Transform(IEnumerable<Entity> entities, Matrix4 m)
    {
        foreach (var e in entities) e.ApplyTransform(m);
    }

    /// <summary>Evenly spaced points along shapes (Point List ▸ Divide Geometry).</summary>
    public static PointListEntity Divide(IEnumerable<Entity> entities, int count)
    {
        var result = new PointListEntity();
        foreach (var e in entities)
        foreach (var p in e.ToPaths())
        {
            var n = p.Closed ? count : Math.Max(count - 1, 1);
            for (var i = 0; i < count; i++)
                result.Points.Add(PointAt(p, (double)i / n).ToPoint3());
        }
        return result;
    }

    private static Point2 PointAt(Path2 path, double t)
    {
        var pts = path.Flatten(0.001);
        if (path.Closed) pts.Add(pts[0]);
        double total = 0;
        for (var i = 1; i < pts.Count; i++) total += Point2.Distance(pts[i - 1], pts[i]);
        var target = t * total;
        double acc = 0;
        for (var i = 1; i < pts.Count; i++)
        {
            var s = Point2.Distance(pts[i - 1], pts[i]);
            if (acc + s >= target) return s < 1e-12 ? pts[i] : Point2.Lerp(pts[i - 1], pts[i], (target - acc) / s);
            acc += s;
        }
        return pts[^1];
    }
}
