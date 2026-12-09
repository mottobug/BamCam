using System.ComponentModel;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;

namespace BamCam.Core.Cam;

/// <summary>How face milling covers the area.</summary>
public enum FacePattern
{
    /// <summary>Parallel lines, back and forth.</summary>
    [Description("Zigzag")] ZigZag,
    /// <summary>Rings from the outside inwards.</summary>
    Spiral,
}

/// <summary>
/// Face milling (reported in the cnc-aus-holz.at forum): levels a face in zigzag lines or in rings from the outside
/// inwards. The tool goes beyond the edge of the area by <see cref="Overhang"/>, so that it enters and turns in the
/// air and leaves no ridge at the edge (a pocket keeps the tool inside its outline). The area is the selected closed
/// shapes, or the stock when none are (then it follows the stock when that changes).
/// </summary>
public sealed class FaceMillingOp : DepthOp
{
    public override string XmlName => "BamCamFaceMilling";
    public override string DisplayType => "Face Milling";

    [Param(50, "Cutting"), DisplayName("Pattern"),
     Description("Zigzag: parallel lines back and forth at the angle; Spiral: rings from the outside inwards.")]
    public CamParam<FacePattern> Pattern { get; set; } = new(FacePattern.ZigZag);

    [Param(52, "Cutting"), DisplayName("Step Over"), Description("Distance between the lines or rings, as a part of the tool diameter.")]
    public CamParam<double> StepOver { get; set; } = new(0.6);

    [Param(53, "Cutting"), Description("Direction of the zigzag lines in degrees (0: along X, 90: along Y).")]
    public CamParam<double> Angle { get; set; } = new(0);

    [Param(54, "Cutting"),
     Description("How far the tool centre goes beyond the edge of the area, as a part of the tool diameter. From 0.5 on the tool enters and turns beside the material.")]
    public CamParam<double> Overhang { get; set; } = new(0.6);

    [Param(55, "Cutting"), DisplayName("Milling Direction"), Description("Spiral: the direction of the rings (conventional or climb).")]
    public CamParam<MillingDirection> MillingDirection { get; set; } = new(Cam.MillingDirection.Conventional);
}

internal static class FaceMillingGenerator
{
    public static void Generate(GenContext ctx, FaceMillingOp op, Toolpath tp)
    {
        var dia = ctx.ToolDiameter;
        var r = dia / 2;
        var step = Math.Clamp(op.StepOver.Value, 0.01, 1) * dia;
        var overhang = Math.Max(0, op.Overhang.Value) * dia;

        var area = Area(ctx, op);
        if (area.Count == 0)
        {
            ctx.Warnings.Add(Tr.F("{0}: select closed shapes or set the stock to face.", op.Name));
            ctx.Finish(tp);
            return;
        }

        var passes = op.Pattern.Value == FacePattern.Spiral
            ? Rings(area, overhang, step, r, op.MillingDirection.Value == MillingDirection.Climb)
            : ZigZag(area, overhang, step, r, Angles.ToRadians(op.Angle.Value));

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
    /// Lines at <paramref name="angle"/>, from one side of the area to the other: the outer ones a tool radius inside
    /// its edges (so the edge is cut), the others evenly between at most a stepover apart, each reaching beyond the
    /// area by the overhang. Back and forth; joined into one pass where each line crosses the area once.
    /// </summary>
    internal static List<Loop> ZigZag(List<Path2> area, double overhang, double step, double r, double angle)
    {
        // Turned so that the lines run along X.
        var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
        Point2 Turn(Point2 p) => new(p.X * cos + p.Y * sin, -p.X * sin + p.Y * cos);
        Point2 Back(Point2 p) => new(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos);
        var turned = area.Select(p => p.Flatten().Select(Turn).ToList()).ToList();
        var grown = Polygons.Offset(turned.Select(p => Path2.FromPoints(p, true)), overhang)
            .Select(p => p.Flatten()).ToList();
        var minY = turned.Min(p => p.Min(q => q.Y));
        var maxY = turned.Max(p => p.Max(q => q.Y));
        var height = maxY - minY;
        var count = height <= 2 * r ? 1 : (int)Math.Ceiling((height - 2 * r) / step - 1e-9) + 1;
        var lines = new List<List<(double A, double B)>>();
        var ys = new List<double>();
        for (var k = 0; k < count; k++)
        {
            var y = count == 1 ? (minY + maxY) / 2 : minY + r + (height - 2 * r) * k / (count - 1);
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
        var loops = new List<Loop>();
        if (lines.Count == 0) return loops;
        var single = lines.All(l => l.Count == 1);
        var chain = new List<Point2>();
        for (var k = 0; k < lines.Count; k++)
        {
            var segs = k % 2 == 0 ? lines[k] : lines[k].AsEnumerable().Reverse().ToList();
            foreach (var (a, b) in segs)
            {
                var (s, e) = k % 2 == 0 ? (a, b) : (b, a);
                var pts = new[] { Back(new Point2(s, ys[k])), Back(new Point2(e, ys[k])) };
                if (single) chain.AddRange(pts);
                else loops.Add(new Loop { Points = [.. pts], Closed = false });
            }
        }
        if (single) loops.Add(new Loop { Points = chain, Closed = false });
        return loops;
    }

    /// <summary>
    /// Rings from the overhang outside the edge inwards, a stepover apart; the last one so close to the middle that the
    /// tool covers what is left inside it.
    /// </summary>
    internal static List<Loop> Rings(List<Path2> area, double overhang, double step, double r, bool climb)
    {
        var loops = new List<Loop>();
        var ring = Polygons.Offset(area, overhang);
        // What is left inside a ring is covered when no inset by 0.9 of the tool radius is left.
        var last = Math.Min(step, 0.9 * r);
        for (var guard = 0; ring.Count > 0 && guard < 100000; guard++)
        {
            foreach (var p in ring.Where(p => !p.IsClockwise))
                loops.Add(new Loop { Points = LoopTools.Clean(p.Flatten()), Closed = true, IsOutside = true }.Oriented(ccw: !climb));
            var next = Polygons.Offset(ring, -step);
            if (next.Count == 0 && step > last) next = Polygons.Offset(ring, -last);
            ring = next;
        }
        return loops;
    }
}
