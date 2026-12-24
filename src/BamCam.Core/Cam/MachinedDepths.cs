using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>A depth from the top of the material, and whether it reaches the bottom of the stock.</summary>
public readonly record struct MachinedDepth(double Depth, bool Through);

/// <summary>
/// How deep the operations of a drawing machine its outlines, circles and points, for the dimensions of a printed drawing:
/// the deepest of the pockets, profiles, holes and threads on each. Not of operations whose depth changes along the way (3D
/// profile, V-engraving), of engravings, face milling and turning, nor of other sides of a rotary axis.
/// </summary>
public sealed class MachinedDepths
{
    private readonly List<(Point2 Center, double Radius, MachinedDepth Depth)> _circles = [];
    private readonly List<(BoundingBox Box, double Length, MachinedDepth Depth)> _outlines = [];
    private readonly List<(Point2 At, double Diameter, MachinedDepth Depth)> _points = [];

    private const double Near = 1e-5;

    /// <param name="only">Only the operations of this part; null for all enabled parts.</param>
    public static MachinedDepths Of(CadDocument doc, Part? only = null)
    {
        var result = new MachinedDepths();
        foreach (var part in only != null ? [only] : doc.Parts.Where(p => p.Enabled))
        {
            var ops = part.Operations.OfType<DepthOp>()
                .Where(o => o.Enabled && o is not (Profile3DOp or FaceMillingOp or VEngraveOp or EngraveOp or DragKnifeOp)
                            && !o.RotaryIndex.Value && o.WorkPlane.Value == WorkPlane.XY && o.MOPTransform.Value.IsIdentity)
                .Select(o => (Op: o, Context: new GenContext(doc, o))).ToList();
            if (ops.Count == 0) continue;
            var stock = ops[0].Context.Stock;
            var top = stock.IsEmpty ? ops.Max(o => o.Context.StockSurface) : stock.SurfaceZ;
            foreach (var (op, context) in ops)
            {
                var depth = new MachinedDepth(top - context.TargetDepth, !stock.IsEmpty && context.TargetDepth <= stock.PMin.Z + Near);
                if (depth.Depth <= Near) continue;
                foreach (var list in op.PrimitiveIds.Select(doc.FindEntity).OfType<PointListEntity>())
                {
                    // A point is as wide as what drills it.
                    var diameter = op is DrillOp { HoleDiameter.Value: > 0 } wide ? Math.Max(wide.HoleDiameter.Value, context.ToolDiameter) : context.ToolDiameter;
                    result._points.AddRange(list.WorldPoints().Select(p => (p.XY, diameter, depth)));
                }
                foreach (var (entity, path) in op.SourcePaths(doc))
                {
                    if (entity is PointListEntity || path.SegmentCount == 0) continue;
                    if (CircleOf(path) is { } c) result._circles.Add((c.Center, c.Radius, depth));
                    else result._outlines.Add((path.Bounds(), path.Length, depth));
                }
            }
        }
        return result;
    }

    /// <summary>Centre and radius of a closed path that is one full circle, else null.</summary>
    public static (Point2 Center, double Radius)? CircleOf(Path2 path)
    {
        if (!path.Closed || path.SegmentCount == 0) return null;
        (Point2 Center, double Radius)? circle = null;
        var sweep = 0.0;
        foreach (var s in path.Segments())
        {
            if (!s.IsArc) return null;
            var arc = s.ToArc();
            circle ??= (arc.Center, arc.Radius);
            if (Point2.Distance(arc.Center, circle.Value.Center) > 1e-4 * arc.Radius || Math.Abs(arc.Radius - circle.Value.Radius) > 1e-4 * arc.Radius) return null;
            sweep += arc.Sweep;
        }
        return Math.Abs(Math.Abs(sweep) - Angles.TwoPi) < 1e-6 ? circle : null;
    }

    public MachinedDepth? OfCircle(Point2 center, double radius) =>
        Deepest(_circles.Where(c => Point2.Distance(c.Center, center) < Near && Math.Abs(c.Radius - radius) < Near).Select(c => c.Depth));

    public MachinedDepth? OfOutline(Path2 path)
    {
        var (box, length) = (path.Bounds(), path.Length);
        return Deepest(_outlines.Where(o => Math.Abs(o.Length - length) < Near && Point3.Distance(o.Box.Min, box.Min) < Near && Point3.Distance(o.Box.Max, box.Max) < Near).Select(o => o.Depth));
    }

    /// <summary>The hole drilled at a point, with its diameter: the widest and the deepest of what is drilled there.</summary>
    public (double Diameter, MachinedDepth Depth)? OfPoint(Point2 at)
    {
        var here = _points.Where(p => Point2.Distance(p.At, at) < Near).ToList();
        return here.Count == 0 ? null : (here.Max(p => p.Diameter), Deepest(here.Select(p => p.Depth))!.Value);
    }

    private static MachinedDepth? Deepest(IEnumerable<MachinedDepth> depths)
    {
        MachinedDepth? best = null;
        foreach (var d in depths)
            if (best is not { } b || d.Depth > b.Depth) best = d;
        return best;
    }
}
