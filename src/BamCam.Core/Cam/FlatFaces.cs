using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>
/// The flat faces of a mesh: triangles next to each other in one plane. Edit ▸ Surface ▸ Find Outlines draws the outlines
/// of those looking up (as the STEP import does from the exact faces), Turn Face Up turns a body by one of them.
/// </summary>
public sealed class FlatFaces
{
    /// <summary>How far the corners of a face may be off its plane (mm).</summary>
    private const double Flatness = 0.005;

    /// <summary>How far the corners of an arc may be off its circle (mm).</summary>
    private const double Roundness = 0.002;

    /// <summary>Largest turn from one side to the next that is still a circle drawn in pieces, not a polygon.</summary>
    private static readonly double MaxStep = Angles.ToRadians(31);

    private readonly List<Point3> _points = [];
    private readonly (int A, int B, int C)[] _corners;
    private readonly Point3[] _normals;
    private readonly double[] _areas;
    /// <summary>Too thin for a direction of its own: it belongs to the face beside it.</summary>
    private readonly bool[] _sliver;
    private readonly Dictionary<(int, int), List<int>> _edges = [];
    private readonly double _unit;

    /// <param name="triangles">Of one body.</param>
    /// <param name="unit">A millimetre in the units of the drawing.</param>
    public FlatFaces(IReadOnlyList<Triangle> triangles, double unit = 1)
    {
        _unit = unit;
        _corners = new (int, int, int)[triangles.Count];
        _normals = new Point3[triangles.Count];
        _areas = new double[triangles.Count];
        _sliver = new bool[triangles.Count];
        var index = new Dictionary<(long, long, long), int>();
        int Id(Point3 p)
        {
            var key = ((long)Math.Round(p.X * 1e6), (long)Math.Round(p.Y * 1e6), (long)Math.Round(p.Z * 1e6));
            if (index.TryGetValue(key, out var id)) return id;
            index[key] = _points.Count;
            _points.Add(p);
            return _points.Count - 1;
        }
        for (var i = 0; i < triangles.Count; i++)
        {
            var t = triangles[i];
            var (a, b, c) = _corners[i] = (Id(t.A), Id(t.B), Id(t.C));
            var n = Point3.Cross(t.B - t.A, t.C - t.A);
            var longest = Math.Max(Point3.Distance(t.A, t.B), Math.Max(Point3.Distance(t.B, t.C), Point3.Distance(t.C, t.A)));
            _areas[i] = n.Length / 2;
            _sliver[i] = longest <= 0 || n.Length / longest < 1e-4 * unit;
            _normals[i] = n.Length > 0 ? n * (1 / n.Length) : Point3.Zero;
            if (a == b || b == c || c == a) continue;
            foreach (var (p, q) in Sides(i))
            {
                var key = Key(p, q);
                if (!_edges.TryGetValue(key, out var list)) _edges[key] = list = new List<int>(2);
                list.Add(i);
            }
        }
    }

    private static (int, int) Key(int p, int q) => p < q ? (p, q) : (q, p);

    private (int, int)[] Sides(int triangle)
    {
        var (a, b, c) = _corners[triangle];
        return a == b || b == c || c == a ? [] : [(a, b), (b, c), (c, a)];
    }

    private IEnumerable<int> Neighbours(int triangle)
    {
        foreach (var (p, q) in Sides(triangle))
            foreach (var other in _edges[Key(p, q)])
                if (other != triangle) yield return other;
    }

    /// <summary>The triangles of the flat face a triangle belongs to.</summary>
    public List<int> FaceOf(int triangle) => Grow(triangle, _normals[triangle], cos: Math.Cos(Angles.ToRadians(0.3)));

    /// <summary>The direction a face looks in, from all its triangles.</summary>
    public Point3 NormalOf(IEnumerable<int> face) => face.Aggregate(Point3.Zero, (n, t) => n + _normals[t] * _areas[t]).Normalized();

    private List<int> Grow(int seed, Point3 normal, double cos, bool[]? taken = null)
    {
        var level = Point3.Dot(_points[_corners[seed].A], normal);
        bool InPlane(int t)
        {
            if (!_sliver[t] && Point3.Dot(_normals[t], normal) < cos) return false;
            var (a, b, c) = _corners[t];
            return Math.Abs(Point3.Dot(_points[a], normal) - level) <= Flatness * _unit
                   && Math.Abs(Point3.Dot(_points[b], normal) - level) <= Flatness * _unit
                   && Math.Abs(Point3.Dot(_points[c], normal) - level) <= Flatness * _unit;
        }
        var face = new List<int>();
        if (!InPlane(seed)) return face;
        var seen = new HashSet<int> { seed };
        face.Add(seed);
        for (var i = 0; i < face.Count; i++)
            foreach (var other in Neighbours(face[i]))
                if (taken?[other] != true && InPlane(other) && seen.Add(other)) face.Add(other);
        return face;
    }

    /// <summary>
    /// The outlines of the flat faces that look straight up, each at its height: closed polylines whose arcs are arcs
    /// again, and circles.
    /// </summary>
    public List<Entity> OutlinesUp()
    {
        var up = new Point3(0, 0, 1);
        var taken = new bool[_corners.Length];
        var faces = new List<(double Z, List<int> Face)>();
        for (var t = 0; t < _corners.Length; t++)
        {
            if (taken[t] || _sliver[t] || _normals[t].Z < 0.9999) continue;
            var face = Grow(t, up, 0.9999, taken);
            foreach (var i in face) taken[i] = true;
            if (face.Count == 0 || face.Sum(i => _areas[i]) < 1e-4 * _unit * _unit || IsPieceOfCurve(face)) continue;
            faces.Add((face.Average(i => (_points[_corners[i].A].Z + _points[_corners[i].B].Z + _points[_corners[i].C].Z) / 3), face));
        }
        // What lies at the same height together: a face can fall into pieces where a corner lies on the side of the next
        // triangle.
        var result = new List<Entity>();
        faces = faces.OrderBy(p => p.Z).ToList();
        for (var i = 0; i < faces.Count;)
        {
            var level = new List<int>(faces[i].Face);
            var z = Math.Round(faces[i].Z, 6) + 0.0;
            for (i++; i < faces.Count && faces[i].Z - z < 1e-4 * _unit; i++) level.AddRange(faces[i].Face);
            foreach (var loop in Boundary(level, up))
                if (Outline(loop.Select(p => p.XY).ToList(), z, _unit) is { } outline) result.Add(outline);
        }
        return result;
    }

    /// <summary>The closed borders of a face, its inside on their left seen against <paramref name="normal"/>.</summary>
    public List<List<Point3>> Boundary(IReadOnlyCollection<int> face, Point3 normal)
    {
        var inside = face.ToHashSet();
        var open = face.SelectMany(Sides).Where(s => _edges[Key(s.Item1, s.Item2)].Count(inside.Contains) == 1).ToList();
        var next = new Dictionary<int, List<int>>();
        foreach (var (p, q) in SplitAtCorners(open))
        {
            // There and back again: a slit without width.
            if (next.TryGetValue(q, out var back) && back.Remove(p)) continue;
            if (!next.TryGetValue(p, out var list)) next[p] = list = new List<int>(1);
            list.Add(q);
        }
        var loops = new List<List<Point3>>();
        foreach (var start in next.Keys.ToList())
            while (next[start].Count > 0)
            {
                var ids = new List<int> { start };
                var at = Take(start, 0);
                while (at != start)
                {
                    ids.Add(at);
                    if (!next.TryGetValue(at, out var ways) || ways.Count == 0) break;
                    at = Take(at, ways.Count == 1 ? 0 : MostRight(ids[^2], at, ways));
                }
                if (at == start && ids.Count > 2) loops.Add(ids.Select(i => _points[i]).ToList());
            }
        return loops;

        int Take(int from, int way)
        {
            var to = next[from][way];
            next[from].RemoveAt(way);
            return to;
        }

        // Where two holes touch in a point each keeps an outline of its own.
        int MostRight(int from, int at, List<int> ways)
        {
            var d = _points[at] - _points[from];
            return Enumerable.Range(0, ways.Count).MinBy(i =>
            {
                var e = _points[ways[i]] - _points[at];
                return Math.Atan2(Point3.Dot(Point3.Cross(d, e), normal), Point3.Dot(d, e));
            });
        }
    }

    /// <summary>
    /// The sides split where corners of other sides lie on them (meshes do not always end a triangle where the next one
    /// has a corner).
    /// </summary>
    private IEnumerable<(int, int)> SplitAtCorners(List<(int P, int Q)> sides)
    {
        var tolerance = 1e-4 * _unit;
        var corners = sides.Select(s => s.P).Distinct().OrderBy(i => _points[i].X).ToArray();
        var xs = corners.Select(i => _points[i].X).ToArray();
        foreach (var (p, q) in sides)
        {
            var (a, b) = (_points[p], _points[q]);
            var d = b - a;
            var length = d.Length;
            var from = Array.BinarySearch(xs, Math.Min(a.X, b.X) - tolerance);
            if (from < 0) from = ~from;
            while (from > 0 && xs[from - 1] >= Math.Min(a.X, b.X) - tolerance) from--;
            List<(double At, int Corner)>? on = null;
            for (var i = from; i < xs.Length && xs[i] <= Math.Max(a.X, b.X) + tolerance; i++)
            {
                var c = corners[i];
                if (c == p || c == q) continue;
                var e = _points[c] - a;
                var at = Point3.Dot(e, d) / length;
                if (at > tolerance && at < length - tolerance && Point3.Cross(d, e).Length / length < tolerance) (on ??= []).Add((at, c));
            }
            if (on == null)
            {
                yield return (p, q);
                continue;
            }
            var last = p;
            foreach (var (_, corner) in on.OrderBy(o => o.At))
            {
                yield return (last, corner);
                last = corner;
            }
            yield return (last, q);
        }
    }

    private static double Angle(Point3 a, Point3 b) => Math.Atan2(Point3.Cross(a, b).Length, Point3.Dot(a, b));

    /// <summary>
    /// Whether the face is only one of the strips a curved surface is drawn with (the uppermost one of a cylinder lying
    /// on its side). A flat face that goes over into a curve meets its first strip at half the angle between two strips;
    /// a strip meets the next one at the whole angle, and is about as large.
    /// </summary>
    private bool IsPieceOfCurve(List<int> face)
    {
        var inside = face.ToHashSet();
        var normal = NormalOf(face);
        var area = face.Sum(t => _areas[t]);
        double curved = 0, flat = 0;
        foreach (var t in face)
            foreach (var (p, q) in Sides(t))
                foreach (var other in _edges[Key(p, q)])
                {
                    if (inside.Contains(other) || _sliver[other]) continue;
                    var turn = Angle(normal, _normals[other]);
                    if (turn < Angles.ToRadians(0.5) || turn > MaxStep) continue;
                    var length = Point3.Distance(_points[p], _points[q]);
                    if (GoesOn(other, turn)) curved += length;
                    else flat += length;
                }
        return curved > flat;

        bool GoesOn(int strip, double turn)
        {
            // Over the strip to what turns further away from the face.
            var seen = new HashSet<int> { strip };
            var queue = new List<int> { strip };
            var further = double.MaxValue;
            double stripArea = 0;
            for (var i = 0; i < queue.Count && i < 500; i++)
            {
                stripArea += _areas[queue[i]];
                foreach (var other in Neighbours(queue[i]))
                {
                    if (inside.Contains(other) || _sliver[other] || seen.Contains(other)) continue;
                    var angle = Angle(normal, _normals[other]);
                    if (angle >= turn * 1.3) further = Math.Min(further, angle);
                    else if (Angle(_normals[strip], _normals[other]) < turn * 0.3)
                    {
                        seen.Add(other);
                        queue.Add(other);
                    }
                }
            }
            var step = further - turn;
            return step <= MaxStep && turn > 0.75 * step && area < 4 * stripArea;
        }
    }

    // ---- Outlines from the corners of a mesh ----

    /// <summary>A closed run of points as a circle or a polyline, its pieces of circles as arcs; null when nothing is left.</summary>
    public static Entity? Outline(List<Point2> points, double z, double unit = 1)
    {
        var tolerance = Roundness * unit;
        if (points.Count < 3) return null;
        if (Circle(points, 0, points.Count, tolerance) is { } whole)
            return new CircleEntity { Center = new Point3(Round(whole.Center.X), Round(whole.Center.Y), z), Diameter = Round(whole.Radius * 2) };

        // From the longest side on, so that no arc is cut in two; where there are only arcs, from the start of the last one.
        var n = points.Count;
        var start = Enumerable.Range(0, n).MaxBy(i => Point2.Distance(points[i], points[(i + 1) % n]));
        var pieces = Pieces(start);
        if (pieces is [{ Arc: not null }, .., { Arc: not null } last]) pieces = Pieces((start + last.From) % n);

        var vertices = new List<Vertex>();
        foreach (var (from, to, arc) in pieces)
        {
            var p = At(start, from);
            if (arc is not var (center, radius, sweep))
            {
                vertices.Add(new Vertex(ToPoint(p)));
                continue;
            }
            var count = (int)Math.Ceiling(Math.Abs(sweep) / Math.PI - 1e-3);
            var bulge = Math.Tan(sweep / count / 4);
            var a = (p - center).Angle;
            for (var k = 0; k < count; k++)
                vertices.Add(new Vertex(ToPoint(k == 0 ? p : center + Point2.FromAngle(a + sweep * k / count, radius)), bulge));
        }
        // Points in the middle of a straight side.
        for (var i = vertices.Count - 1; i >= 0 && vertices.Count > 2; i--)
        {
            var before = vertices[(i + vertices.Count - 1) % vertices.Count];
            var after = vertices[(i + 1) % vertices.Count];
            if (vertices[i].Bulge != 0 || before.Bulge != 0) continue;
            var side = after.Point.XY - before.Point.XY;
            var d = vertices[i].Point.XY - before.Point.XY;
            if (side.Length > 1e-9 && Math.Abs(Point2.Cross(side, d)) / side.Length < tolerance / 4 && Point2.Dot(side, d) >= 0 && Point2.Dot(side, d) <= Point2.Dot(side, side))
                vertices.RemoveAt(i);
        }
        return vertices.Count < 2 || vertices.Count == 2 && vertices.All(v => v.Bulge == 0) ? null : new PolylineEntity(new Path2(vertices, true));

        Point2 At(int first, int i) => points[(first + i) % n];
        Point3 ToPoint(Point2 p) => new(Round(p.X), Round(p.Y), z);

        List<(int From, int To, (Point2 Center, double Radius, double Sweep)? Arc)> Pieces(int first)
        {
            start = first;
            var list = new List<(int, int, (Point2, double, double)?)>();
            for (var i = 0; i < n;)
            {
                (Point2 Center, double Radius, double Sweep)? best = null;
                var end = i + 1;
                for (var j = i + 3; j <= n; j++)
                {
                    if (Circle(points, (first + i) % n, j - i + 1, tolerance, closed: false) is not { } arc) break;
                    (best, end) = (arc, j);
                }
                list.Add((i, end, best));
                i = end;
            }
            return list;
        }
    }

    /// <summary>
    /// The circle through <paramref name="count"/> points from <paramref name="first"/> on, when all lie on it, one after
    /// the other in the same direction and close enough for a circle drawn in pieces.
    /// </summary>
    private static (Point2 Center, double Radius, double Sweep)? Circle(List<Point2> points, int first, int count, double tolerance, bool closed = true)
    {
        var n = points.Count;
        Point2 At(int i) => points[(first + i) % n];
        var last = closed ? count * 2 / 3 : count - 1;
        var (a, b, c) = (At(0), At(last / 2), At(last));
        var (ab, ac) = (b - a, c - a);
        var d = 2 * Point2.Cross(ab, ac);
        if (Math.Abs(d) < 1e-12) return null;
        var (bb, cc) = (Point2.Dot(ab, ab), Point2.Dot(ac, ac));
        var center = a + new Point2(ac.Y * bb - ab.Y * cc, ab.X * cc - ac.X * bb) * (1 / d);
        var radius = Point2.Distance(center, a);
        // All but straight: not an arc.
        if (radius > 1e7 * tolerance) return null;
        double sweep = 0;
        for (var i = 0; i < count; i++)
        {
            var p = At(i) - center;
            if (Math.Abs(p.Length - radius) > tolerance) return null;
            if (!closed && i == count - 1) break;
            var q = At(i + 1) - center;
            var step = Math.Atan2(Point2.Cross(p, q), Point2.Dot(p, q));
            if (Math.Abs(step) > MaxStep || step * d < 0) return null;
            sweep += step;
        }
        if (closed) return Math.Abs(Math.Abs(sweep) - Angles.TwoPi) < 1e-3 ? (center, radius, sweep) : null;
        return radius * (1 - Math.Cos(Math.Min(Math.Abs(sweep) / 2, Math.PI))) > 1.5 * tolerance && Math.Abs(sweep) < Angles.TwoPi - 1e-6 ? (center, radius, sweep) : null;
    }

    private static double Round(double v) => Math.Round(v, 6) + 0.0;

    // ---- Turning ----

    /// <summary>The shortest turn that makes a direction look straight up.</summary>
    public static Matrix4 TurnUp(Point3 normal)
    {
        // What is off an axis only by rounding: exactly on it, so that a quarter turn is one.
        static double Clean(double v) => Math.Abs(v) < 1e-6 ? 0 : v;
        var (x, y, z) = new Point3(Clean(normal.X), Clean(normal.Y), Clean(normal.Z)).Normalized();
        if (z < -1 + 1e-12) return Matrix4.Identity with { M22 = -1, M33 = -1 };
        var k = 1 / (1 + z);
        return Matrix4.Identity with
        {
            M11 = 1 - x * x * k, M21 = -x * y * k, M31 = -x,
            M12 = -x * y * k, M22 = 1 - y * y * k, M32 = -y,
            M13 = x, M23 = y, M33 = z,
        };
    }

    /// <summary>
    /// Turns objects as one block so that <paramref name="normal"/> looks up. The block stays where it is: its middle
    /// seen from above and its lowest point.
    /// </summary>
    public static void TurnUp(IReadOnlyCollection<Entity> objects, Point3 normal)
    {
        BoundingBox Box() => objects.Aggregate(BoundingBox.Empty, (b, e) => b.Union(e.Bounds()));
        var before = Box();
        var turn = TurnUp(normal);
        foreach (var e in objects) e.ApplyTransform(turn);
        var after = Box();
        var move = Matrix4.Translation((before.Min.X + before.Max.X - after.Min.X - after.Max.X) / 2,
            (before.Min.Y + before.Max.Y - after.Min.Y - after.Max.Y) / 2, before.Min.Z - after.Min.Z);
        foreach (var e in objects) e.ApplyTransform(move);
    }
}
