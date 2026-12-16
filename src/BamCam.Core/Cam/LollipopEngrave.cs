using System.ComponentModel;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>From where the lines of a 3D engraving are laid onto the surfaces.</summary>
public enum EngraveDirection
{
    /// <summary>From above: the X and Y of the lines.</summary>
    [Description("From Above")] Above,
    /// <summary>From the front (looking along +Y): the X of the lines is X, their Y the height.</summary>
    [Description("From the Front")] Front,
    /// <summary>From the back (looking along −Y): the X of the lines runs along −X, their Y is the height.</summary>
    [Description("From the Back")] Back,
    /// <summary>From the left (looking along +X): the X of the lines runs along −Y, their Y is the height.</summary>
    [Description("From the Left")] Left,
    /// <summary>From the right (looking along −X): the X of the lines runs along +Y, their Y is the height.</summary>
    [Description("From the Right")] Right,
}

/// <summary>
/// 3D engraving with a lollipop cutter (a ball on a thin neck, issue 16): the lines are laid onto the surfaces from
/// above or from a side, and the ball follows them with its side, the engrave depth measured square to the surface, so
/// steep and vertical faces and small undercuts can be engraved on a 3-axis machine. Points where the ball, the neck
/// or the shank would hit the model are left out.
/// </summary>
public sealed class LollipopEngraveOp : MachineOp
{
    public override string XmlName => "BamCamLollipopEngrave";
    public override string DisplayType => "3D Engrave (Lollipop)";

    public LollipopEngraveOp()
    {
        // Set values, not defaults: a CAM style with an end mill must not turn them.
        ToolProfile = new(Cam.ToolProfile.BallNose, ParamState.Value);
        RoughingFinishing = new(Cam.RoughingFinishing.Finishing, ParamState.Value);
    }

    public override bool NeedsToolDiameter => true;

    public override IReadOnlySet<string> HiddenParameters => Hidden;

    private static readonly HashSet<string> Hidden = [nameof(StockSurface), nameof(RoughingClearance), nameof(RoughingFinishing), nameof(JoinShapes)];

    [Param(60, "Lollipop"), DisplayName("Engrave Depth"),
     Description("How deep the ball cuts into the surface, measured square to the surface.")]
    public CamParam<double> EngraveDepth { get; set; } = new(0.3);

    [Param(61, "Lollipop"), DisplayName("Depth Increment"),
     Description("Depth of each pass, square to the surface; 0 = the whole depth in one pass.")]
    public CamParam<double> DepthIncrement { get; set; } = new(0);

    [Param(62, "Lollipop"), DisplayName("Direction"),
     Description("From where the lines are laid onto the surfaces: from above (X and Y of the lines), or from a side for steep and vertical faces (the X of the lines across, their Y the height, as seen from that side).")]
    public CamParam<EngraveDirection> Direction { get; set; } = new(EngraveDirection.Above);

    [Param(63, "Lollipop"), DisplayName("Resolution"),
     Description("Distance between the points along the lines.")]
    public CamParam<double> Resolution { get; set; } = new(0.2);

    [Param(64, "Lollipop"), DisplayName("Neck Diameter"),
     Description("Diameter of the thin neck above the ball (smaller than the tool diameter, the ball).")]
    public CamParam<double> NeckDiameter { get; set; } = new(2);

    [Param(65, "Lollipop"), DisplayName("Neck Length"),
     Description("Length of the neck from the ball up to the shank.")]
    public CamParam<double> NeckLength { get; set; } = new(10);

    [Param(66, "Lollipop"), DisplayName("Shank Diameter"),
     Description("Diameter of the shank above the neck.")]
    public CamParam<double> ShankDiameter { get; set; } = new(6);
}

/// <summary>Toolpaths of the lollipop engraving.</summary>
internal static class LollipopEngraveGenerator
{
    /// <summary>A point of a line on the surface: where it lies and the direction square to the surface (outwards).</summary>
    private readonly record struct OnSurface(Point3 P, Point3 N);

    public static void Generate(GenContext ctx, LollipopEngraveOp op, Toolpath tp)
    {
        var mt = op.MOPTransform.Value;
        var tris = new List<Triangle>();
        var lines = new List<Path2>();
        foreach (var id in op.PrimitiveIds)
        {
            switch (ctx.Doc.FindEntity(id))
            {
                case SurfaceEntity s:
                {
                    var v = s.WorldVertices().Select(p => mt.IsIdentity ? p : mt.Transform(p)).ToList();
                    for (var i = 0; i + 2 < s.Faces.Count; i += 3) tris.Add(new Triangle(v[s.Faces[i]], v[s.Faces[i + 1]], v[s.Faces[i + 2]]));
                    break;
                }
                case { } e:
                    lines.AddRange(e.ToPaths().Where(p => p.Count >= 2).Select(p => mt.IsIdentity ? p : p.Transformed(mt)));
                    break;
            }
        }
        var R = ctx.ToolRadius;
        var rn = op.NeckDiameter.Value / 2;
        var rs = op.ShankDiameter.Value / 2;
        var depth = op.EngraveDepth.Value;
        string? problem = null;
        if (tris.Count == 0 || lines.Count == 0)
            problem = Tr.F("{0}: select the surfaces (meshes) together with the lines or texts to engrave.", op.Name);
        else if (depth <= 0)
            problem = Tr.F("{0}: the engrave depth must be larger than 0.", op.Name);
        else if (rn <= 0 || rn >= R)
            problem = Tr.F("{0}: the neck must be thinner than the ball (Neck Diameter smaller than the tool diameter).", op.Name);
        else if (depth >= R - 1e-6)
            problem = Tr.F("{0}: the engrave depth must be smaller than the radius of the ball.", op.Name);
        if (problem != null)
        {
            ctx.Warnings.Add(problem);
            ctx.Finish(tp);
            return;
        }
        if (op.ToolProfile.Value != ToolProfile.BallNose)
            ctx.Warnings.Add(Tr.F("{0}: the lollipop engraving is computed for a ball (Tool Profile Ball Nose).", op.Name));
        if (depth > R - rn + 1e-9)
            ctx.Warnings.Add(Tr.F("{0}: deeper than the ball reaches beside the neck; on steep faces the neck would touch.", op.Name));

        var probe = new MeshProbe(tris, Math.Max(R, 1));
        var top = ctx.Clearance;
        if (top < probe.MaxZ + R)
        {
            top = Math.Ceiling(probe.MaxZ + R + 1);
            ctx.Warnings.Add(Tr.F("{0}: the clearance plane lies below the model; it is raised to {1}.", op.Name, top.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
        }
        var direction = op.Direction.Value;
        var resolution = Math.Max(op.Resolution.Value, 0.01);
        var neckStart = Math.Sqrt(R * R - rn * rn); // where the ball is as thin as the neck, above its centre
        var neckLength = Math.Max(op.NeckLength.Value, 0);
        var tolerance = 0.05 * R + 0.01;
        var increment = op.DepthIncrement.Value;
        var passes = new List<double>();
        if (increment > 1e-9)
            for (var d = increment; d < depth - 1e-9; d += increment) passes.Add(d);
        passes.Add(depth);

        bool PointFree(Point3 c, double d) =>
            probe.SphereFree(c, R - d - tolerance) &&
            probe.CylinderFree(c.XY, rn, c.Z + neckStart, c.Z + neckStart + neckLength) &&
            probe.CylinderFree(c.XY, rs, c.Z + neckStart + neckLength, top + R);
        bool ColumnFree(Point3 q) =>
            probe.SphereFree(q, R - 0.01) &&
            probe.CylinderFree(q.XY, R, q.Z, top + R) &&
            (rs <= R || probe.CylinderFree(q.XY, rs, q.Z + neckStart + neckLength, top + R));

        // The way from the cutting position out to where the tool can go straight up: square off the surface until
        // the ball is clear of it, then sideways (away from the face) until nothing is above it; null when there is none.
        List<Point3>? Escape(Point3 c, Point3 n, double d)
        {
            var q0 = c + n * (d + 0.05);
            if (!probe.SphereFree(q0, R - 0.01)) return null;
            if (ColumnFree(q0)) return [q0];
            var side = new Point2(n.X, n.Y);
            if (side.Length < 0.05) return null;
            side = side * (1 / side.Length);
            var step = R / 4;
            for (var s = step; s <= 10 * R + 2 * rs; s += step)
            {
                var q = new Point3(q0.X + side.X * s, q0.Y + side.Y * s, q0.Z);
                if (!probe.SphereFree(q, R - 0.01)) return null;
                if (ColumnFree(q)) return [q0, q];
            }
            return null;
        }

        // The moves are the tip of the tool, the ball centre a radius below.
        Point3 Tip(Point3 centre) => centre with { Z = centre.Z - R };
        var mb = new MoveBuilder(tp, top, ctx.FastPlunge);
        int missed = 0, hit = 0, noWay = 0;
        foreach (var line in lines)
        {
            ctx.Cancel.ThrowIfCancellationRequested();
            var points = Dense(line, resolution);
            var closed = line.Closed && points.Count > 2;
            var onSurface = points.Select(p => probe.Lay(p, direction)).ToList();
            var free = new bool[points.Count];
            for (var i = 0; i < points.Count; i++)
            {
                if (onSurface[i] is not { } o) { missed++; continue; }
                if (PointFree(o.P + o.N * (R - depth), depth)) free[i] = true;
                else hit++;
            }
            foreach (var piece in Pieces(free, closed))
            {
                var at = piece.Select(i => onSurface[i]!.Value).ToList();
                foreach (var d in passes)
                {
                    var centres = at.Select(o => o.P + o.N * (R - d)).ToList();
                    var into = Escape(centres[0], at[0].N, d);
                    var outOf = Escape(centres[^1], at[^1].N, d);
                    if (into == null || outOf == null)
                    {
                        noWay++;
                        break;
                    }
                    mb.Retract();
                    var entry = into[^1];
                    mb.MoveToAndPlunge(Tip(entry), ctx.PlungeFeed, Tip(entry).Z);
                    for (var k = into.Count - 2; k >= 0; k--) mb.Line(Tip(into[k]), ctx.CutFeed);
                    mb.Line(Tip(centres[0]), ctx.PlungeFeed);
                    foreach (var c in centres.Skip(1)) mb.Line(Tip(c), ctx.CutFeed);
                    foreach (var q in outOf) mb.Line(Tip(q), ctx.CutFeed);
                    mb.Retract();
                }
            }
        }
        mb.Retract();
        if (missed > 0) ctx.Warnings.Add(Tr.F("{0}: {1} point(s) of the lines do not lie over the surfaces and are left out.", op.Name, missed));
        if (hit > 0) ctx.Warnings.Add(Tr.F("{0}: {1} point(s) left out: the ball, the neck or the shank would hit the model there.", op.Name, hit));
        if (noWay > 0) ctx.Warnings.Add(Tr.F("{0}: {1} piece(s) left out: the tool cannot get there and away again without hitting the model.", op.Name, noWay));
        ctx.Finish(tp);
    }

    /// <summary>The points of a line (its X and Y) at most <paramref name="resolution"/> apart; a closed line without its last point again.</summary>
    private static List<Point2> Dense(Path2 path, double resolution)
    {
        var flat = path.Flatten(Math.Min(0.01, resolution / 4));
        if (path.Closed && flat.Count > 1 && Point2.Distance(flat[0], flat[^1]) > 1e-12) flat.Add(flat[0]);
        var dense = new List<Point2>();
        for (var i = 0; i < flat.Count; i++)
        {
            if (i > 0)
            {
                var a = flat[i - 1];
                var b = flat[i];
                var n = (int)Math.Ceiling(Point2.Distance(a, b) / resolution);
                for (var k = 1; k < n; k++) dense.Add(a + (b - a) * ((double)k / n));
            }
            if (dense.Count == 0 || Point2.Distance(dense[^1], flat[i]) > 1e-9) dense.Add(flat[i]);
        }
        if (path.Closed && dense.Count > 2 && Point2.Distance(dense[0], dense[^1]) <= 1e-9) dense.RemoveAt(dense.Count - 1);
        return dense;
    }

    /// <summary>
    /// The runs of free points (indices), at least two long. A closed line free all round is one run back to its first
    /// point; otherwise the runs of a closed line may go on over its start.
    /// </summary>
    private static List<List<int>> Pieces(bool[] free, bool closed)
    {
        var n = free.Length;
        var result = new List<List<int>>();
        if (n == 0) return result;
        if (closed && free.All(f => f))
        {
            result.Add([.. Enumerable.Range(0, n), 0]);
            return result;
        }
        var start = 0;
        if (closed)
            while (free[start]) start++; // a point that is not free: the runs start after it
        List<int>? run = null;
        for (var k = 0; k < n; k++)
        {
            var i = closed ? (start + k) % n : k;
            if (free[i])
            {
                (run ??= []).Add(i);
                continue;
            }
            if (run is { Count: >= 2 }) result.Add(run);
            run = null;
        }
        if (run is { Count: >= 2 }) result.Add(run);
        return result;
    }
}

/// <summary>
/// Questions to a triangle mesh for the lollipop engraving: where a line laid on from a direction meets it (with a
/// smoothed normal), and whether a sphere or an upright cylinder is free of it.
/// </summary>
internal sealed class MeshProbe
{
    private readonly List<Triangle> _tris;
    private readonly Point3[] _corners; // smoothed normal at each corner, three per triangle
    private readonly Point3[] _faceNormals;
    private readonly Grid _world;
    private readonly Dictionary<EngraveDirection, Grid> _views = [];
    private readonly double _cell;

    public double MaxZ { get; }

    public MeshProbe(List<Triangle> triangles, double cell)
    {
        _tris = triangles.Where(t => Point3.Cross(t.B - t.A, t.C - t.A).Length > 1e-12).ToList();
        _cell = cell;
        _faceNormals = _tris.Select(t => t.Normal).ToArray();
        MaxZ = _tris.Count == 0 ? 0 : _tris.Max(t => t.MaxZ);
        _world = new Grid(_tris.Select(t => (t.A, t.B, t.C)).ToList(), cell);
        _corners = SmoothNormals();
    }

    /// <summary>
    /// The normal at each corner: the faces at that corner averaged by their area, only those within 45° of the face
    /// itself, so that sharp edges stay sharp.
    /// </summary>
    private Point3[] SmoothNormals()
    {
        var index = new Dictionary<(long, long, long), List<int>>();
        static (long, long, long) Key(Point3 p) => ((long)Math.Round(p.X * 1e5), (long)Math.Round(p.Y * 1e5), (long)Math.Round(p.Z * 1e5));
        for (var f = 0; f < _tris.Count; f++)
            foreach (var p in new[] { _tris[f].A, _tris[f].B, _tris[f].C })
            {
                if (!index.TryGetValue(Key(p), out var list)) index[Key(p)] = list = [];
                list.Add(f);
            }
        var cos = Math.Cos(Math.PI / 4);
        var result = new Point3[_tris.Count * 3];
        for (var f = 0; f < _tris.Count; f++)
        {
            var t = _tris[f];
            var corners = new[] { t.A, t.B, t.C };
            for (var k = 0; k < 3; k++)
            {
                var sum = new Point3(0, 0, 0);
                foreach (var g in index[Key(corners[k])])
                    if (Point3.Dot(_faceNormals[f], _faceNormals[g]) >= cos)
                    {
                        var u = _tris[g];
                        sum = sum + Point3.Cross(u.B - u.A, u.C - u.A); // its length is twice the area
                    }
                result[f * 3 + k] = sum.Length > 1e-15 ? sum.Normalized() : _faceNormals[f];
            }
        }
        return result;
    }

    /// <summary>A point in the coordinates of a view: X and Y as the lines are drawn, Z towards the viewer.</summary>
    private static Point3 ToView(Point3 p, EngraveDirection d) => d switch
    {
        EngraveDirection.Front => new Point3(p.X, p.Z, -p.Y),
        EngraveDirection.Back => new Point3(-p.X, p.Z, p.Y),
        EngraveDirection.Left => new Point3(-p.Y, p.Z, -p.X),
        EngraveDirection.Right => new Point3(p.Y, p.Z, p.X),
        _ => p,
    };

    /// <summary>The direction towards the viewer, in drawing coordinates.</summary>
    private static Point3 Towards(EngraveDirection d) => d switch
    {
        EngraveDirection.Front => new Point3(0, -1, 0),
        EngraveDirection.Back => new Point3(0, 1, 0),
        EngraveDirection.Left => new Point3(-1, 0, 0),
        EngraveDirection.Right => new Point3(1, 0, 0),
        _ => new Point3(0, 0, 1),
    };

    /// <summary>
    /// Where a point of a line, laid on from the direction, first meets the mesh, with the smoothed normal turned
    /// towards the viewer; null where it misses.
    /// </summary>
    public (Point3 P, Point3 N)? Lay(Point2 at, EngraveDirection direction)
    {
        if (!_views.TryGetValue(direction, out var grid))
            _views[direction] = grid = direction == EngraveDirection.Above
                ? _world
                : new Grid(_tris.Select(t => (ToView(t.A, direction), ToView(t.B, direction), ToView(t.C, direction))).ToList(), _cell);
        var best = double.NegativeInfinity;
        (int F, double U, double V, double W)? found = null;
        foreach (var f in grid.Near(at, 0))
        {
            var (a, b, c) = grid.Triangles[f];
            var det = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
            if (Math.Abs(det) < 1e-15) continue;
            var u = ((b.Y - c.Y) * (at.X - c.X) + (c.X - b.X) * (at.Y - c.Y)) / det;
            var v = ((c.Y - a.Y) * (at.X - c.X) + (a.X - c.X) * (at.Y - c.Y)) / det;
            var w = 1 - u - v;
            if (u < -1e-9 || v < -1e-9 || w < -1e-9) continue;
            var height = u * a.Z + v * b.Z + w * c.Z;
            if (height <= best) continue;
            best = height;
            found = (f, u, v, w);
        }
        if (found is not { } h) return null;
        var t = _tris[h.F];
        var p = t.A * h.U + t.B * h.V + t.C * h.W;
        var n = (_corners[h.F * 3] * h.U + _corners[h.F * 3 + 1] * h.V + _corners[h.F * 3 + 2] * h.W).Normalized();
        if (Point3.Dot(_faceNormals[h.F], Towards(direction)) < 0) n = n * -1;
        return (p, n);
    }

    /// <summary>Whether no face comes nearer to <paramref name="centre"/> than <paramref name="radius"/>.</summary>
    public bool SphereFree(Point3 centre, double radius)
    {
        if (radius <= 0) return true;
        foreach (var f in _world.Near(centre.XY, radius))
        {
            var t = _tris[f];
            if (t.MaxZ < centre.Z - radius || t.MinZ > centre.Z + radius) continue;
            if (Point3.Distance(Closest(centre, t.A, t.B, t.C), centre) < radius) return false;
        }
        return true;
    }

    /// <summary>Whether no face enters the upright cylinder round <paramref name="axis"/> from <paramref name="z0"/> to <paramref name="z1"/>.</summary>
    public bool CylinderFree(Point2 axis, double radius, double z0, double z1)
    {
        if (radius <= 0 || z1 <= z0) return true;
        foreach (var f in _world.Near(axis, radius))
        {
            var t = _tris[f];
            if (t.MaxZ < z0 || t.MinZ > z1) continue;
            var piece = ClipZ(ClipZ([t.A, t.B, t.C], z0, true), z1, false);
            if (piece.Count == 0) continue;
            if (piece.Count >= 3 && Inside(axis, piece)) return false;
            for (var i = 0; i < piece.Count; i++)
                if (Path2.DistanceToSegment(axis, piece[i].XY, piece[(i + 1) % piece.Count].XY) < radius) return false;
        }
        return true;
    }

    /// <summary>The part of a convex polygon above (or below) a height.</summary>
    private static List<Point3> ClipZ(List<Point3> poly, double z, bool keepAbove)
    {
        var result = new List<Point3>(poly.Count + 1);
        bool In(Point3 p) => keepAbove ? p.Z >= z : p.Z <= z;
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            if (In(a)) result.Add(a);
            if (In(a) != In(b) && Math.Abs(b.Z - a.Z) > 1e-15)
                result.Add(a + (b - a) * ((z - a.Z) / (b.Z - a.Z)));
        }
        return result;
    }

    /// <summary>Whether a point lies inside a convex polygon seen from above (either way round).</summary>
    private static bool Inside(Point2 p, List<Point3> poly)
    {
        var sign = 0;
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i].XY;
            var b = poly[(i + 1) % poly.Count].XY;
            var cross = Point2.Cross(b - a, p - a);
            if (Math.Abs(cross) < 1e-15) continue;
            var s = Math.Sign(cross);
            if (sign == 0) sign = s;
            else if (s != sign) return false;
        }
        return sign != 0;
    }

    /// <summary>The point of a triangle nearest to <paramref name="p"/> (Ericson, Real-Time Collision Detection 5.1.5).</summary>
    private static Point3 Closest(Point3 p, Point3 a, Point3 b, Point3 c)
    {
        var ab = b - a;
        var ac = c - a;
        var ap = p - a;
        double d1 = Point3.Dot(ab, ap), d2 = Point3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b;
        double d3 = Point3.Dot(ab, bp), d4 = Point3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return b;
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        double d5 = Point3.Dot(ab, cp), d6 = Point3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return c;
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
        var va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
        var denom = 1 / (va + vb + vc);
        return a + ab * (vb * denom) + ac * (vc * denom);
    }

    /// <summary>Triangles sorted into square cells by their extent seen from above.</summary>
    private sealed class Grid
    {
        private readonly Dictionary<(int, int), List<int>> _cells = [];
        private readonly double _cell;
        private int[] _stamp;
        private int _query;

        public List<(Point3 A, Point3 B, Point3 C)> Triangles { get; }

        public Grid(List<(Point3 A, Point3 B, Point3 C)> triangles, double cell)
        {
            Triangles = triangles;
            _cell = cell;
            _stamp = new int[triangles.Count];
            for (var f = 0; f < triangles.Count; f++)
            {
                var (a, b, c) = triangles[f];
                var (x0, y0) = Cell(Math.Min(a.X, Math.Min(b.X, c.X)), Math.Min(a.Y, Math.Min(b.Y, c.Y)));
                var (x1, y1) = Cell(Math.Max(a.X, Math.Max(b.X, c.X)), Math.Max(a.Y, Math.Max(b.Y, c.Y)));
                for (var x = x0; x <= x1; x++)
                for (var y = y0; y <= y1; y++)
                {
                    if (!_cells.TryGetValue((x, y), out var list)) _cells[(x, y)] = list = [];
                    list.Add(f);
                }
            }
        }

        private (int, int) Cell(double x, double y) => ((int)Math.Floor(x / _cell), (int)Math.Floor(y / _cell));

        /// <summary>The triangles in the cells within <paramref name="radius"/> of a point, each once.</summary>
        public IEnumerable<int> Near(Point2 p, double radius)
        {
            var query = ++_query;
            var (x0, y0) = Cell(p.X - radius, p.Y - radius);
            var (x1, y1) = Cell(p.X + radius, p.Y + radius);
            for (var x = x0; x <= x1; x++)
            for (var y = y0; y <= y1; y++)
            {
                if (!_cells.TryGetValue((x, y), out var list)) continue;
                foreach (var f in list)
                {
                    if (_stamp[f] == query) continue;
                    _stamp[f] = query;
                    yield return f;
                }
            }
        }
    }
}
