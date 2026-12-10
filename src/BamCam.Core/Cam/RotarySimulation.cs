using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Simulation;

/// <summary>
/// Simulation on a rotary (4th) axis (issue 54): the stock is a cylinder round the axis, held as its radius per angle
/// and position along the axis in a <see cref="HeightField"/> (X the angle as an arc on the stock radius, from 0 to one
/// turn; Y the position along the axis; Z the radius). Operations of wrapped parts cut it in angle and length;
/// operations of indexed parts cut it with the tool upright while the part is turned by their index angle. All parts
/// that use the rotary axis are one workpiece. Material behind a cut on a ray from the axis (an undercut) is not kept.
/// <para>
/// The machine frame of the simulation has its origin on the axis: X across it, Y along it, Z up. A point of the part at
/// the angle θ lies at the machine angle θ + A (from Z towards X) while the rotary axis stands at A.
/// </para>
/// </summary>
public static class RotarySimulation
{
    /// <summary>Whether a part uses the rotary axis: wrapped, or with operations at an index angle.</summary>
    public static bool IsRotary(Part part) => part.Rotary.Wrap || part.Operations.Any(o => o.RotaryIndex.Value);

    /// <summary>The radius of the stock of a field (one turn is the width of the field).</summary>
    public static double RadiusOf(HeightField f) => f.Nx * f.Cell / (2 * Math.PI);

    /// <summary>A part's frame: its machining origin and the axis of rotation.</summary>
    private sealed record Frame(Part Part, Point2 Origin, double AxisZ, bool AlongY, RotaryMap? Wrap)
    {
        /// <summary>Drawing point to the machine frame on the axis (across, along, up).</summary>
        public Point3 Machine(Point3 p)
        {
            var (x, y) = (p.X - Origin.X, p.Y - Origin.Y);
            return AlongY ? new Point3(x, y, p.Z - AxisZ) : new Point3(y, x, p.Z - AxisZ);
        }

        /// <summary>Position along the axis of a drawing point.</summary>
        public double Along(Point3 p) => AlongY ? p.Y - Origin.Y : p.X - Origin.X;
    }

    private static Frame FrameOf(CadDocument doc, Part part, IReadOnlyDictionary<MachineOp, Toolpath> toolpaths)
    {
        var origin = part.MachiningOrigin.Point?.XY ?? doc.Machining.MachiningOrigin.Point?.XY ?? Point2.Zero;
        var wrap = RotaryMap.Of(doc, part, part.Operations.Where(toolpaths.ContainsKey).Select(o => toolpaths[o]), out _);
        return new Frame(part, origin, part.Rotary.AxisZ, part.Rotary.WrappedAxis == WrappedAxis.X, wrap);
    }

    /// <summary>
    /// The cylinder for the jobs (all in rotary parts): as thick as the largest stock round the axis, as long as the
    /// stocks (or the cuts) along it; cells of about <paramref name="cell"/> (0: about 600 round the stock).
    /// </summary>
    public static HeightField Create(CadDocument doc, IReadOnlyList<(MachineOp Op, Toolpath Toolpath)> jobs,
        IReadOnlyDictionary<MachineOp, Toolpath> toolpaths, double cell = 0)
    {
        var frames = jobs.Select(j => PartOf(doc, j.Op)).Where(p => p != null).Distinct().Select(p => FrameOf(doc, p!, toolpaths)).ToList();
        double radius = 0, from = double.MaxValue, to = double.MinValue;
        foreach (var f in frames)
        {
            var stock = !f.Part.Stock.IsEmpty ? f.Part.Stock : doc.Machining.Stock;
            if (f.Wrap is { StockDiameter: > 0 } w) radius = Math.Max(radius, w.StockDiameter / 2);
            else if (!stock.IsEmpty) radius = Math.Max(radius, Math.Max(stock.PMax.Z - f.AxisZ, f.AxisZ - stock.PMin.Z));
            radius = Math.Max(radius, f.Part.Operations.Select(o => o.StockSurface.Value - f.AxisZ).DefaultIfEmpty(0).Max());
            if (!stock.IsEmpty)
            {
                from = Math.Min(from, Math.Min(f.Along(stock.PMin), f.Along(stock.PMax)));
                to = Math.Max(to, Math.Max(f.Along(stock.PMin), f.Along(stock.PMax)));
            }
        }
        if (from > to)
        {
            foreach (var (op, tp) in jobs)
            {
                if (PartOf(doc, op) is not { } part) continue;
                var f = frames.First(x => x.Part == part);
                var r = MillingSimulation.ToolOf(doc, op).Radius;
                foreach (var m in tp.Moves.Where(m => m.IsMotion))
                {
                    from = Math.Min(from, f.Along(m.To) - r);
                    to = Math.Max(to, f.Along(m.To) + r);
                }
            }
        }
        if (from > to) (from, to) = (0, 10);
        if (radius <= 1e-6) radius = 10;
        var round = 2 * Math.PI * radius;
        if (cell <= 0) cell = round / 600;
        var nx = Math.Clamp((int)Math.Ceiling(round / cell), 16, MillingSimulation.MaxCells);
        cell = round / nx;
        var ny = Math.Clamp((int)Math.Ceiling((to - from) / cell), 2, MillingSimulation.MaxCells);
        return new HeightField(0, from, cell, nx, ny, radius, 0);
    }

    /// <summary>
    /// The moves of the jobs in order, with the angle of the rotary axis and the tool tip in the machine frame for showing
    /// them. The rotary axis starts at 0 and keeps the angle of the last index until another one turns it.
    /// </summary>
    public static List<MillingSimulation.SimMove> Moves(CadDocument doc, HeightField field, IReadOnlyList<(MachineOp Op, Toolpath Toolpath)> jobs,
        IReadOnlyDictionary<MachineOp, Toolpath> toolpaths, double tolerance)
    {
        var frames = new Dictionary<Part, Frame>();
        var radius = RadiusOf(field);
        var round = field.Nx * field.Cell;
        var moves = new List<MillingSimulation.SimMove>();
        var angle = 0.0;
        foreach (var (op, toolpath) in jobs)
        {
            if (PartOf(doc, op) is not { } part) continue;
            if (!frames.TryGetValue(part, out var frame)) frames[part] = frame = FrameOf(doc, part, toolpaths);
            var tool = MillingSimulation.ToolOf(doc, op);
            var index = op.RotaryIndex.Value ? op.IndexAngle.Value : 0;
            if (frame.Wrap == null && op.RotaryIndex.Value) angle = index;
            Point3? pos = toolpath.StartPosition;
            var n = 0;
            foreach (var m in toolpath.Moves)
            {
                if (!m.IsMotion && m.Kind is not (MoveKind.DrillCycle or MoveKind.ThreadCycle)) continue;
                n++;
                var single = new Toolpath { StartPosition = pos };
                single.Moves.Add(m);
                var pieces = new List<MillingSimulation.Step>();
                var start = pos ?? m.To;
                var end = m.To;
                Point3 tip;
                if (frame.Wrap is { } wrap)
                {
                    // Wrapped: the tool stands over the axis, the part turns to the angle of the position along the
                    // wrapped axis; the cut lands at the part angle −A.
                    double A(Point3 p) => wrap.Angle(wrap.Wrapped == 'X' ? p.X : p.Y) + index;
                    Point3 Field(Point3 p) => new(-Angles.ToRadians(A(p)) * radius, frame.Along(p), p.Z - frame.AxisZ);
                    foreach (var s in single.DisplaySegments(tolerance).Where(s => s.Kind != MoveKind.Rapid))
                        foreach (var shifted in Seam(Field(s.From), Field(s.To), round, tool.Radius))
                            pieces.Add(new MillingSimulation.Step(shifted.From, shifted.To, tool, op));
                    angle = A(end);
                    tip = new Point3(0, frame.Along(end), end.Z - frame.AxisZ);
                }
                else
                {
                    foreach (var s in single.DisplaySegments(tolerance).Where(s => s.Kind != MoveKind.Rapid))
                        pieces.Add(new MillingSimulation.Step(frame.Machine(s.From), frame.Machine(s.To), tool, op) { IndexAngle = angle });
                    tip = frame.Machine(end);
                }
                moves.Add(new MillingSimulation.SimMove(op, m, n, start, pieces) { Angle = angle, Tip = tip });
                pos = m.Kind == MoveKind.DrillCycle ? start with { X = m.To.X, Y = m.To.Y } : m.To;
            }
        }
        return moves;
    }

    /// <summary>A step in field coordinates moved into the turn, and copies one turn over where it reaches past its ends.</summary>
    private static IEnumerable<(Point3 From, Point3 To)> Seam(Point3 a, Point3 b, double round, double reach)
    {
        var shift = Math.Floor(Math.Min(a.X, b.X) / round) * round;
        (a, b) = (a with { X = a.X - shift }, b with { X = b.X - shift });
        yield return (a, b);
        if (Math.Min(a.X, b.X) - reach < 0) yield return (a with { X = a.X + round }, b with { X = b.X + round });
        for (var k = 1; Math.Max(a.X, b.X) + reach > k * round; k++)
            yield return (a with { X = a.X - k * round }, b with { X = b.X - k * round });
    }

    /// <summary>
    /// One step of an indexed operation (machine frame, the part at <see cref="MillingSimulation.Step.IndexAngle"/>):
    /// the upright tool, sampled along the step, takes the material on every ray from the axis that runs into it and
    /// stays in it up to the surface. The tool is taken as flat ended.
    /// </summary>
    internal static void CutIndexed(HeightField f, MillingSimulation.Step step)
    {
        var radius = RadiusOf(f);
        var a = Angles.ToRadians(step.IndexAngle);
        var rt = Math.Max(step.Tool.Radius, f.Cell * 0.71);
        var length = Point3.Distance(step.From, step.To);
        var n = Math.Max(1, (int)Math.Ceiling(length / (f.Cell * 0.5)));
        for (var k = 0; k <= n; k++)
        {
            var p = step.From + (step.To - step.From) * ((double)k / n);
            if (p.Z >= radius) continue;
            // The angles the tool can reach (from Z towards X): the corners of its box above its tip, inside the stock.
            var (x0, x1, z0, z1) = (p.X - rt, p.X + rt, Math.Max(p.Z, -radius), radius);
            double lo, hi;
            if (x0 <= 0 && x1 >= 0 && z0 <= 0) (lo, hi) = (-Math.PI, Math.PI);
            else
            {
                var corners = new[] { Math.Atan2(x0, z0), Math.Atan2(x1, z0), Math.Atan2(x0, z1), Math.Atan2(x1, z1) };
                (lo, hi) = (corners.Min(), corners.Max());
                // Across the −Z direction the angles jump: take the whole turn there.
                if (hi - lo > Math.PI) (lo, hi) = (-Math.PI, Math.PI);
            }
            var j0 = Math.Max(0, (int)Math.Floor((p.Y - rt - f.Y0) / f.Cell));
            var j1 = Math.Min(f.Ny - 1, (int)Math.Floor((p.Y + rt - f.Y0) / f.Cell));
            // Part angles θ = φ − A of the reachable machine angles φ, as cells (the turn wraps).
            var i0 = (int)Math.Floor((lo - a) * radius / f.Cell - 0.5);
            var i1 = (int)Math.Ceiling((hi - a) * radius / f.Cell - 0.5);
            for (var j = j0; j <= j1; j++)
            {
                var dy = f.Y0 + (j + 0.5) * f.Cell - p.Y;
                if (Math.Abs(dy) > rt) continue;
                var w = Math.Sqrt(rt * rt - dy * dy);
                for (var ii = i0; ii <= i1; ii++)
                {
                    var i = ((ii % f.Nx) + f.Nx) % f.Nx;
                    var phi = (i + 0.5) * f.Cell / radius + a;
                    var (sp, cp) = (Math.Sin(phi), Math.Cos(phi));
                    // The part of the ray r·(sin φ, cos φ) inside the tool: |X − tip| ≤ w and Z ≥ tip.
                    double rLo = 0, rHi = double.MaxValue;
                    if (Math.Abs(sp) < 1e-12)
                    {
                        if (Math.Abs(p.X) > w) continue;
                    }
                    else
                    {
                        var (u, v) = ((p.X - w) / sp, (p.X + w) / sp);
                        rLo = Math.Max(rLo, Math.Min(u, v));
                        rHi = Math.Min(rHi, Math.Max(u, v));
                    }
                    if (Math.Abs(cp) < 1e-12)
                    {
                        if (p.Z > 0) continue;
                    }
                    else if (cp > 0) rLo = Math.Max(rLo, p.Z / cp);
                    else rHi = Math.Min(rHi, p.Z / cp);
                    var idx = j * f.Nx + i;
                    // Only where the cut is open to the outside of the material on this ray.
                    if (rLo < rHi && rHi >= f.Z[idx] - 1e-6 && rLo < f.Z[idx]) f.Z[idx] = (float)Math.Max(rLo, f.Bottom);
                }
            }
        }
    }

    /// <summary>
    /// The material as a closed triangle mesh in the drawing frame of <paramref name="part"/> (the axis where the part has
    /// it), with the rotary axis at <paramref name="angle"/>: the surface round the axis and the two ends. At most about
    /// <paramref name="maxNodes"/> nodes round and along.
    /// </summary>
    public static SurfaceEntity ToSurface(HeightField f, CadDocument doc, Part part, double angle = 0, int maxNodes = 400)
    {
        var origin = part.MachiningOrigin.Point?.XY ?? doc.Machining.MachiningOrigin.Point?.XY ?? Point2.Zero;
        var alongY = part.Rotary.WrappedAxis == WrappedAxis.X;
        var axisZ = part.Rotary.AxisZ;
        return Mesh(f, angle, maxNodes, (x, y, z) => alongY
            ? new Point3(origin.X + x, origin.Y + y, axisZ + z)
            : new Point3(origin.X + y, origin.Y + x, axisZ + z));
    }

    /// <summary>The mesh in the machine frame on the axis, with the rotary axis at <paramref name="angle"/> (for showing it).</summary>
    public static SurfaceEntity Mesh(HeightField f, double angle, int maxNodes, Func<double, double, double, Point3>? place = null)
    {
        place ??= (x, y, z) => new Point3(x, y, z);
        var radius = RadiusOf(f);
        var a = Angles.ToRadians(angle);
        var step = Math.Max(1, (int)Math.Ceiling(Math.Max(f.Nx, f.Ny) / (double)maxNodes));
        var xs = Enumerable.Range(0, (f.Nx + step - 1) / step).Select(i => i * step).ToList();
        var ys = Enumerable.Range(0, (f.Ny - 1) / step + 1).Select(j => Math.Min(j * step, f.Ny - 1)).ToList();
        if (ys[^1] != f.Ny - 1) ys.Add(f.Ny - 1);
        var (nx, ny) = (xs.Count, ys.Count);
        var s = new SurfaceEntity();
        for (var j = 0; j < ny; j++)
        for (var i = 0; i < nx; i++)
        {
            // The lowest radius of the block, so that narrow grooves stay visible.
            var r = float.MaxValue;
            for (var bj = ys[j]; bj < Math.Min(f.Ny, ys[j] + step); bj++)
            for (var bi = xs[i]; bi < Math.Min(f.Nx, xs[i] + step); bi++)
                r = Math.Min(r, f[bi, bj]);
            var phi = (xs[i] + 0.5) * f.Cell / radius + a;
            var y = f.Y0 + (ys[j] + 0.5) * f.Cell;
            s.Vertices.Add(place(r * Math.Sin(phi), y, r * Math.Cos(phi)));
        }
        var ends = s.Vertices.Count;
        foreach (var j in new[] { 0, ny - 1 }) s.Vertices.Add(place(0, f.Y0 + (ys[j] + 0.5) * f.Cell, 0));
        for (var j = 0; j + 1 < ny; j++)
        for (var i = 0; i < nx; i++)
        {
            var (p, q) = (j * nx + i, j * nx + (i + 1) % nx);
            s.Faces.AddRange([p, q, q + nx]);
            s.Faces.AddRange([p, q + nx, p + nx]);
        }
        for (var i = 0; i < nx; i++)
        {
            s.Faces.AddRange([ends, (i + 1) % nx, i]);
            var last = (ny - 1) * nx;
            s.Faces.AddRange([ends + 1, last + i, last + (i + 1) % nx]);
        }
        return s;
    }

    private static Part? PartOf(CadDocument doc, MachineOp op) => doc.Parts.FirstOrDefault(p => p.Operations.Contains(op));
}
