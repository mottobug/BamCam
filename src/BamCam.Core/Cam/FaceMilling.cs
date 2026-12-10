using System.ComponentModel;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;

namespace BamCam.Core.Cam;

/// <summary>How face milling covers the area.</summary>
public enum FacePattern
{
    /// <summary>Parallel lines, back and forth.</summary>
    [Description("Zigzag")] ZigZag,
    /// <summary>One path from the outside inwards.</summary>
    Spiral,
}

/// <summary>
/// Face milling (reported in the cnc-aus-holz.at forum): levels a face in zigzag lines or in a spiral from the outside
/// inwards. The tool goes beyond the edge of the area by <see cref="Overhang"/>, so that it enters and turns in the
/// air and leaves no ridge at the edge (a pocket keeps the tool inside its outline). The area is the selected closed
/// shapes, or the stock when none are (then it follows the stock when that changes). The start point of the operation
/// picks where it begins.
/// </summary>
public sealed class FaceMillingOp : DepthOp
{
    public override string XmlName => "BamCamFaceMilling";
    public override string DisplayType => "Face Milling";

    [Param(50, "Cutting"), DisplayName("Pattern"),
     Description("Zigzag: parallel lines back and forth at the angle; Spiral: one path from the outside inwards.")]
    public CamParam<FacePattern> Pattern { get; set; } = new(FacePattern.ZigZag);

    [Param(52, "Cutting"), DisplayName("Step Over"), Description("Distance between the lines or the turns of the spiral, as a part of the tool diameter.")]
    public CamParam<double> StepOver { get; set; } = new(0.6);

    [Param(53, "Cutting"), Description("Direction of the zigzag lines in degrees (0: along X, 90: along Y).")]
    public CamParam<double> Angle { get; set; } = new(0);

    [Param(54, "Cutting"),
     Description("How far the cut goes beyond the edge of the area, as a part of the tool diameter: along the lines and for the spiral the tool centre, across the lines the edge of the tool. From 0.5 on the tool enters and turns beside the material; negative values stay inside the edge.")]
    public CamParam<double> Overhang { get; set; } = new(0.6);

    [Param(55, "Cutting"), DisplayName("Milling Direction"), Description("Spiral: the direction it turns (conventional or climb).")]
    public CamParam<MillingDirection> MillingDirection { get; set; } = new(Cam.MillingDirection.Conventional);
}

internal static class FaceMillingGenerator
{
    public static void Generate(GenContext ctx, FaceMillingOp op, Toolpath tp)
    {
        var dia = ctx.ToolDiameter;
        var r = dia / 2;
        var step = Math.Clamp(op.StepOver.Value, 0.01, 1) * dia;
        var overhang = op.Overhang.Value * dia;

        var area = Area(ctx, op);
        if (area.Count == 0)
        {
            ctx.Warnings.Add(Tr.F("{0}: select closed shapes or set the stock to face.", op.Name));
            ctx.Finish(tp);
            return;
        }

        var passes = op.Pattern.Value == FacePattern.Spiral
            ? Spiral(area, overhang, step, r, op.MillingDirection.Value == MillingDirection.Climb, op.StartXY)
            : ZigZag(area, overhang, step, r, Angles.ToRadians(op.Angle.Value), op.StartXY);
        if (passes.Count == 0)
        {
            ctx.Warnings.Add(Tr.F("{0}: the overhang leaves nothing to face.", op.Name));
            ctx.Finish(tp);
            return;
        }

        var mb = new MoveBuilder(tp, ctx.Clearance, ctx.FastPlunge);
        var cutter = new LoopCutter(ctx, mb) { AwayNormal = ProfileGenerator.AwayNormal };
        var maxCross = op.MaxCrossoverDistance.Value * dia;
        var prev = ctx.StockSurface;
        foreach (var z in ctx.Levels(op))
        {
            for (var i = 0; i < passes.Count; i++)
            {
                var loop = passes[i];
                double? link = null;
                if (i > 0 && mb.Position is { } q && Math.Abs(q.Z - z) < 1e-9 && Point2.Distance(q.XY, loop.Start) <= maxCross + 1e-9)
                    link = ctx.CutFeed;
                cutter.Cut(loop, z, prev, [], link);
            }
            // The next level starts beside the material again.
            mb.Retract();
            prev = z;
        }
        mb.Retract();
        ctx.Finish(tp);
    }

    /// <summary>The outlines of the area (counter-clockwise, holes left out: the whole face inside is milled).</summary>
    internal static List<Path2> Area(GenContext ctx, FaceMillingOp op)
    {
        if (op.PrimitiveIds.Count > 0)
        {
            var closed = ctx.SourcePaths().Where(s => s.Path.Closed && s.Path.Count >= 2).Select(s => s.Path).ToList();
            return Polygons.BuildShapes(closed, ToolpathGenerator.ChordTolerance)
                .Select(s => Polygons.EnsureOrientation(Path2.FromPoints(s.Outer.Flatten(ToolpathGenerator.ChordTolerance), true), ccw: true))
                .ToList();
        }
        if (ctx.Stock.IsEmpty) return [];
        var (a, b) = (ctx.Stock.PMin, ctx.Stock.PMax);
        return [Path2.FromPoints([new(a.X, a.Y), new(b.X, a.Y), new(b.X, b.Y), new(a.X, b.Y)], true)];
    }

    /// <summary>
    /// Lines at <paramref name="angle"/>, from one side of the area to the other: the outer ones so that the edge of
    /// the tool goes the overhang beyond the area (a tool radius inside its edge with none), the others evenly between at
    /// most a stepover apart, each with its centre reaching the overhang beyond the area. Back and forth; joined into one
    /// pass where each line crosses the area once. It begins at the corner nearest to <paramref name="start"/>.
    /// </summary>
    internal static List<Loop> ZigZag(List<Path2> area, double overhang, double step, double r, double angle, Point2? start = null)
    {
        // Turned so that the lines run along X.
        var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
        Point2 Turn(Point2 p) => new(p.X * cos + p.Y * sin, -p.X * sin + p.Y * cos);
        Point2 Back(Point2 p) => new(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos);
        var turned = area.Select(p => p.Flatten().Select(Turn).ToList()).ToList();
        var grown = (Math.Abs(overhang) < 1e-12
                ? turned.Select(p => Path2.FromPoints(p, true)).ToList()
                : Polygons.Offset(turned.Select(p => Path2.FromPoints(p, true)), overhang))
            .Select(p => p.Flatten()).ToList();
        var (minY, maxY) = (turned.Min(p => p.Min(q => q.Y)), turned.Max(p => p.Max(q => q.Y)));
        // Where the outer lines run: the tool's edge the overhang beyond the area.
        var (low, high) = (minY + r - overhang, maxY - r + overhang);
        var count = high - low <= 1e-9 ? 1 : (int)Math.Ceiling((high - low) / step - 1e-9) + 1;
        var lines = new List<List<(double A, double B)>>();
        var ys = new List<double>();
        for (var k = 0; k < count; k++)
        {
            var y = count == 1 ? (minY + maxY) / 2 : low + (high - low) * k / (count - 1);
            var xs = new List<double>();
            foreach (var poly in grown)
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                var (a, b) = (poly[j], poly[i]);
                if ((a.Y > y) == (b.Y > y)) continue;
                xs.Add(a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y));
            }
            xs.Sort();
            var segs = new List<(double, double)>();
            for (var i = 0; i + 1 < xs.Count; i += 2) segs.Add((xs[i], xs[i + 1]));
            if (segs.Count == 0) continue;
            lines.Add(segs);
            ys.Add(y);
        }
        if (lines.Count == 0) return [];

        // Four ways to run them (from the first or the last line, the first one forwards or backwards): the one that
        // begins nearest to the start point.
        List<Loop> Build(bool fromLast, bool backwards)
        {
            var order = Enumerable.Range(0, lines.Count).ToList();
            if (fromLast) order.Reverse();
            var single = lines.All(l => l.Count == 1);
            var loops = new List<Loop>();
            var chain = new List<Point2>();
            for (var n = 0; n < order.Count; n++)
            {
                var k = order[n];
                var reverse = (n % 2 == 1) ^ backwards;
                var segs = reverse ? lines[k].AsEnumerable().Reverse().ToList() : lines[k];
                foreach (var (a, b) in segs)
                {
                    var (s, e) = reverse ? (b, a) : (a, b);
                    var pts = new[] { Back(new Point2(s, ys[k])), Back(new Point2(e, ys[k])) };
                    if (single) chain.AddRange(pts);
                    else loops.Add(new Loop { Points = [.. pts], Closed = false });
                }
            }
            if (single) loops.Add(new Loop { Points = chain, Closed = false });
            return loops;
        }
        if (start is not { } target) return Build(false, false);
        return new[] { (false, false), (false, true), (true, false), (true, true) }
            .Select(v => Build(v.Item1, v.Item2))
            .MinBy(l => Point2.Distance(l[0].Start, target))!;
    }

    /// <summary>
    /// Rings from the overhang outside the edge inwards, a stepover apart; the last one so close to the middle that the
    /// tool covers what is left inside it.
    /// </summary>
    internal static List<List<Path2>> RingSteps(List<Path2> area, double overhang, double step, double r)
    {
        var steps = new List<List<Path2>>();
        var ring = Math.Abs(overhang) < 1e-12 ? area.ToList() : Polygons.Offset(area, overhang);
        // What is left inside a ring is covered when no inset by 0.9 of the tool radius is left.
        var last = Math.Min(step, 0.9 * r);
        for (var guard = 0; ring.Count > 0 && guard < 100000; guard++)
        {
            steps.Add(ring.Where(p => !p.IsClockwise).ToList());
            var next = Polygons.Offset(ring, -step);
            if (next.Count == 0 && step > last) next = Polygons.Offset(ring, -last);
            ring = next;
        }
        return steps.Where(s => s.Count > 0).ToList();
    }

    /// <summary>
    /// One path from the overhang outside the edge inwards: a whole turn on the outer ring, then on each ring inside it
    /// a turn that goes over to the next one shortly before it closes, and a whole turn on the inner ring, with sides
    /// parallel to the edge as a rectangular spiral (reported in the cnc-aus-holz.at forum). Where the rings part (a
    /// waisted area) it is the rings one after another. It begins nearest to <paramref name="start"/>.
    /// </summary>
    internal static List<Loop> Spiral(List<Path2> area, double overhang, double step, double r, bool climb, Point2? start = null)
    {
        var steps = RingSteps(area, overhang, step, r);
        if (steps.Count == 0) return [];
        var rings = new List<Loop>();
        var at = start;
        foreach (var level in steps)
        foreach (var p in level)
        {
            var loop = new Loop { Points = LoopTools.Clean(p.Flatten()), Closed = true, IsOutside = true }.Oriented(ccw: !climb);
            if (at is { } target) loop = loop.StartNearest(target);
            rings.Add(loop);
            at = loop.Start;
        }
        if (steps.Any(s => s.Count != 1) || rings.Count < 2) return rings;

        // A whole turn on the outer ring; each further turn runs on its ring until half a stepover before where it
        // began and goes over to the next ring there, beside its start (so the sides stay parallel to the edge, as
        // a rectangular spiral); a whole turn on the last ring.
        var start0 = rings[0].Points[0];
        var path = new List<Point2>(rings[0].Points) { start0 };
        var from = start0;
        for (var k = 1; k < rings.Count; k++)
        {
            var ring = RotateTo(rings[k].Points, Nearest(rings[k].Points, from));
            var closed = new List<Point2>(ring) { ring[0] };
            var keep = k == rings.Count - 1 ? double.MaxValue : Length(closed) - step / 2;
            path.AddRange(keep <= 0 ? closed : Walk(closed, keep));
            from = ring[0];
        }
        return [new Loop { Points = LoopTools.Clean(path), Closed = false, IsOutside = true }];
    }

    /// <summary>The closed ring starting at <paramref name="p"/> (a point on it).</summary>
    private static List<Point2> RotateTo(IReadOnlyList<Point2> ring, Point2 p)
    {
        var (best, at) = (double.MaxValue, 0);
        for (var i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            var d = b - a;
            var t = d.LengthSquared < 1e-18 ? 0 : Math.Clamp(Point2.Dot(p - a, d) / d.LengthSquared, 0, 1);
            var distance = Point2.Distance(p, a + d * t);
            if (distance < best) (best, at) = (distance, i);
        }
        var result = new List<Point2> { p };
        for (var j = 1; j <= ring.Count; j++)
        {
            var q = ring[(at + j) % ring.Count];
            if (Point2.Distance(q, p) > 1e-9) result.Add(q);
        }
        return result;
    }

    /// <summary>The first <paramref name="length"/> of a line.</summary>
    private static List<Point2> Walk(IReadOnlyList<Point2> line, double length)
    {
        var result = new List<Point2> { line[0] };
        var run = 0.0;
        for (var i = 1; i < line.Count; i++)
        {
            var d = Point2.Distance(line[i - 1], line[i]);
            if (run + d >= length)
            {
                if (d > 1e-12) result.Add(line[i - 1] + (line[i] - line[i - 1]) * ((length - run) / d));
                return result;
            }
            result.Add(line[i]);
            run += d;
        }
        return result;
    }

    private static double Length(IReadOnlyList<Point2> line)
    {
        var length = 0.0;
        for (var i = 1; i < line.Count; i++) length += Point2.Distance(line[i - 1], line[i]);
        return length;
    }

    /// <summary>The point of the closed ring nearest to <paramref name="p"/>.</summary>
    private static Point2 Nearest(IReadOnlyList<Point2> ring, Point2 p)
    {
        var (best, result) = (double.MaxValue, ring[0]);
        for (var i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            var d = b - a;
            var t = d.LengthSquared < 1e-18 ? 0 : Math.Clamp(Point2.Dot(p - a, d) / d.LengthSquared, 0, 1);
            var q = a + d * t;
            var distance = Point2.Distance(p, q);
            if (distance < best) (best, result) = (distance, q);
        }
        return result;
    }
}
