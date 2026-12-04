using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>
/// Molds with a parting line that is not flat (issue 50): the parting line of a body, where its faces looking up meet
/// those looking down, and the parting surface, which runs from a parting line outwards at the height of its nearest
/// point. A 3D profile with Mold Half then cuts the lower half (underside of the body and parting surface) or the upper
/// one (top side and parting surface, turned over).
/// </summary>
public static class PartingSurfaces
{
    /// <summary>
    /// The parting lines of the bodies as closed 3D polylines: the edges between faces looking up and faces looking down
    /// (or sideways), seen from above the widest outline at its own heights. Only the outermost lines, largest first; lines
    /// inside them (of overhangs or holes) are left out.
    /// </summary>
    public static List<Path2> Lines(IReadOnlyList<Triangle> triangles, double weld = 1e-6)
    {
        var (points, edges, normals) = MeshOutlines.Topology(triangles, weld);
        bool Up(int face) => normals[face].Z > 1e-9;
        var horizon = edges.Where(e => e.Value.Count == 2 && Up(e.Value[0]) != Up(e.Value[1])).Select(e => e.Key).ToList();
        var loops = MeshOutlines.Chain(horizon, points).Where(p => p.Closed && p.Count >= 3)
            .OrderByDescending(p => Math.Abs(p.SignedArea())).ToList();
        var result = new List<Path2>();
        foreach (var loop in loops)
            if (!result.Any(o => o.Contains(loop.Vertices[0].XY)))
                result.Add(loop);
        return result;
    }

    /// <summary>
    /// The parting surface around a closed parting line: from the line outwards by <paramref name="width"/> (seen from
    /// above), each point at the height of the nearest point of the line, so the surface continues the line straight out
    /// to the sides. It ends in the rectangle around the line <paramref name="width"/> away (the mold block), so it covers
    /// the whole block. Its faces look up; it is marked as a parting surface.
    /// </summary>
    public static SurfaceEntity Build(Path2 line, double width)
    {
        var surface = new SurfaceEntity { PartingSurface = true };
        var inner = new List<Point3>();
        foreach (var v in line.Vertices)
            if (inner.Count == 0 || Point2.Distance(inner[^1].XY, v.XY) > 1e-9) inner.Add(v.Point);
        if (inner.Count > 1 && Point2.Distance(inner[0].XY, inner[^1].XY) <= 1e-9) inner.RemoveAt(inner.Count - 1);
        if (inner.Count < 3 || width <= 0) return surface;
        var flat = Path2.FromPoints(inner.Select(p => p.XY), true);
        if (Math.Abs(flat.SignedArea()) < 1e-12) return surface;
        if (flat.IsClockwise)
        {
            inner.Reverse();
            flat = flat.Reversed();
        }

        var nearest = new NearestOnLine(inner, Math.Max(width / 8, 0.5));
        var count = Math.Clamp((int)Math.Ceiling(width), 2, 60);
        var vertices = new List<Point3>();
        var faces = new List<int>();
        var previous = Add(vertices, inner);
        var previousPoints = inner;
        for (var k = 1; k <= count; k++)
        {
            var d = width * k / count;
            List<Point2> xy;
            if (k < count)
            {
                var ring = Polygons.Offset([flat], d, JoinStyle.Round, tolerance: 0.02, simplify: 0.01)
                    .Where(p => p.Count >= 3).MaxBy(p => Math.Abs(p.SignedArea()));
                if (ring == null) continue;
                if (ring.IsClockwise) ring = ring.Reversed();
                xy = ring.Vertices.Select(v => v.XY).ToList();
            }
            else
            {
                // The last ring is the rectangle around the line, the width away: the surface covers the whole block.
                var b = flat.Bounds();
                xy = Rectangle(new Point2(b.Min.X - width, b.Min.Y - width), new Point2(b.Max.X + width, b.Max.Y + width), previousPoints.Count);
            }
            var points = xy.Select(p => new Point3(p.X, p.Y, nearest.Z(p, d))).ToList();
            var indices = Add(vertices, points);
            Zip(previousPoints, previous, points, indices, vertices, faces);
            previous = indices;
            previousPoints = points;
        }
        surface.ShareMesh(vertices, faces);
        return surface;
    }

    /// <summary>A rectangle counter-clockwise from its lower left corner, with about <paramref name="count"/> points along it.</summary>
    private static List<Point2> Rectangle(Point2 min, Point2 max, int count)
    {
        var corners = new[] { min, new Point2(max.X, min.Y), max, new Point2(min.X, max.Y) };
        var perimeter = 2 * (max.X - min.X + max.Y - min.Y);
        var step = Math.Max(perimeter / Math.Max(count, 4), 0.25);
        var result = new List<Point2>();
        for (var c = 0; c < 4; c++)
        {
            var a = corners[c];
            var b = corners[(c + 1) % 4];
            var n = Math.Max(1, (int)Math.Ceiling(Point2.Distance(a, b) / step));
            for (var i = 0; i < n; i++) result.Add(a + (b - a) * ((double)i / n));
        }
        return result;
    }

    private static List<int> Add(List<Point3> vertices, List<Point3> points)
    {
        var indices = new List<int>(points.Count);
        foreach (var p in points)
        {
            indices.Add(vertices.Count);
            vertices.Add(p);
        }
        return indices;
    }

    /// <summary>
    /// Triangles between two closed rings (both counter-clockwise, the outer one around the inner one): along both by
    /// the share of their length, from the points nearest each other. Each triangle looks up.
    /// </summary>
    private static void Zip(List<Point3> a, List<int> ai, List<Point3> b, List<int> bi, List<Point3> vertices, List<int> faces)
    {
        var start = Enumerable.Range(0, b.Count).MinBy(j => Point2.Distance(b[j].XY, a[0].XY));
        var ta = Shares(a, 0);
        var tb = Shares(b, start);
        int n = a.Count, m = b.Count, i = 0, j = 0;
        void Triangle(int p, int q, int r)
        {
            var cross = Point2.Cross(vertices[q].XY - vertices[p].XY, vertices[r].XY - vertices[p].XY);
            if (Math.Abs(cross) < 1e-14) return;
            faces.AddRange(cross > 0 ? [p, q, r] : [p, r, q]);
        }
        while (i < n || j < m)
        {
            int A(int k) => ai[k % n];
            int B(int k) => bi[(start + k) % m];
            if (j >= m || (i < n && ta[i + 1] <= tb[j + 1]))
            {
                Triangle(A(i), B(j), A(i + 1));
                i++;
            }
            else
            {
                Triangle(A(i), B(j), B(j + 1));
                j++;
            }
        }
    }

    /// <summary>The share of the length of a closed ring up to each point, from <paramref name="start"/> on (one more value: 1).</summary>
    private static double[] Shares(List<Point3> ring, int start)
    {
        var n = ring.Count;
        var t = new double[n + 1];
        for (var k = 1; k <= n; k++)
            t[k] = t[k - 1] + Point2.Distance(ring[(start + k - 1) % n].XY, ring[(start + k) % n].XY);
        var total = t[n] > 0 ? t[n] : 1;
        for (var k = 0; k <= n; k++) t[k] /= total;
        return t;
    }

    /// <summary>The height of the nearest point of a closed 3D line seen from above, with a grid of its segments.</summary>
    private sealed class NearestOnLine
    {
        private readonly List<Point3> _line;
        private readonly double _cell;
        private readonly Dictionary<(int, int), List<int>> _grid = [];

        public NearestOnLine(List<Point3> line, double cell)
        {
            _line = line;
            _cell = cell;
            for (var s = 0; s < line.Count; s++)
            {
                var a = line[s].XY;
                var b = line[(s + 1) % line.Count].XY;
                var (x0, y0) = Cell(new Point2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)));
                var (x1, y1) = Cell(new Point2(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
                for (var x = x0; x <= x1; x++)
                for (var y = y0; y <= y1; y++)
                {
                    if (!_grid.TryGetValue((x, y), out var list)) _grid[(x, y)] = list = [];
                    list.Add(s);
                }
            }
        }

        private (int, int) Cell(Point2 p) => ((int)Math.Floor(p.X / _cell), (int)Math.Floor(p.Y / _cell));

        /// <summary>The height at the nearest point of the line; <paramref name="distance"/> is about how far it is.</summary>
        public double Z(Point2 p, double distance)
        {
            var best = double.PositiveInfinity;
            var z = _line[0].Z;
            // Look further out until a segment is found and no nearer one can be in the cells not looked at.
            for (var reach = distance * 1.05 + _cell; ; reach *= 2)
            {
                var (x0, y0) = Cell(new Point2(p.X - reach, p.Y - reach));
                var (x1, y1) = Cell(new Point2(p.X + reach, p.Y + reach));
                var seen = new HashSet<int>();
                for (var x = x0; x <= x1; x++)
                for (var y = y0; y <= y1; y++)
                {
                    if (!_grid.TryGetValue((x, y), out var list)) continue;
                    foreach (var s in list)
                    {
                        if (!seen.Add(s)) continue;
                        var a = _line[s];
                        var b = _line[(s + 1) % _line.Count];
                        var ab = b.XY - a.XY;
                        var len2 = Point2.Dot(ab, ab);
                        var t = len2 < 1e-24 ? 0 : Math.Clamp(Point2.Dot(p - a.XY, ab) / len2, 0, 1);
                        var d = Point2.Distance(p, a.XY + ab * t);
                        if (d >= best) continue;
                        best = d;
                        z = a.Z + (b.Z - a.Z) * t;
                    }
                }
                if (best <= reach || seen.Count == _line.Count) return z;
            }
        }
    }
}
