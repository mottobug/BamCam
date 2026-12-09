using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>
/// 2D rest machining (reported in the cnc-aus-holz.at forum): with <c>Previous Tool Diameter</c> set, a pocket or a
/// profile cuts only the material a larger tool of that diameter left: the corners and narrow places it could not
/// reach. The previous operation is assumed to have cut the same outlines with the same roughing clearance.
/// </summary>
internal static class RestMachining2D
{
    /// <summary>Gaps narrower than this between what the larger tool reached and the wall are not worth a pass.</summary>
    private const double Sliver = 0.005;

    /// <summary>The previous tool's diameter when rest machining applies; a warning when it is not larger than the tool.</summary>
    public static double? Previous(GenContext ctx, MachineOp op, double previous)
    {
        if (previous <= 1e-9) return null;
        if (previous > ctx.ToolDiameter + 1e-9) return previous;
        ctx.Warnings.Add(Tr.F("{0}: Previous Tool Diameter is not larger than the tool; the whole outline is cut.", op.Name));
        return null;
    }

    /// <summary>A pocket's rest: rings in the places the larger tool did not clear.</summary>
    public static void Pocket(GenContext ctx, PocketOp op, double previous, Toolpath tp)
    {
        var r = ctx.ToolRadius;
        var clear = op.RoughingClearance.Value;
        var step = Math.Max(op.StepOver.Value, 0.01) * ctx.ToolDiameter;
        var climb = op.MillingDirection.Value == MillingDirection.Climb;
        var closed = ctx.SourcePaths().Where(s => s.Path.Closed && s.Path.Count >= 2).Select(s => s.Path).ToList();
        var passes = new List<List<Loop>>();
        foreach (var shape in Polygons.BuildShapes(closed, ToolpathGenerator.ChordTolerance))
        {
            var target = Polygons.InsetShape(shape, clear).SelectMany(s => s.AllPaths()).ToList();
            var swept = Polygons.Offset(Polygons.InsetShape(shape, previous / 2 + clear).SelectMany(s => s.AllPaths()), previous / 2);
            var rest = Clean(Polygons.Difference(target, swept));
            if (rest.Count == 0) continue;
            // Where the tool centre may go and touches the rest.
            var centres = Polygons.InsetShape(shape, r + clear).SelectMany(s => s.AllPaths()).ToList();
            var reach = Polygons.Intersection(centres, Polygons.Offset(rest, r - Sliver));
            foreach (var region in Polygons.BuildShapes(reach))
                passes.Add(PocketGenerator.OffsetSequence(region, step, climb));
        }
        Cut(ctx, op, passes, tp);
    }

    /// <summary>A profile's rest: the pieces of the tool's path along the outline near the corners the larger tool left.</summary>
    public static void Profile(GenContext ctx, ProfileOp op, double previous, Toolpath tp)
    {
        var r = ctx.ToolRadius;
        var clear = op.RoughingClearance.Value;
        var climb = op.MillingDirection.Value == MillingDirection.Climb;
        var sources = ctx.SourcePaths().Where(s => s.Path.Closed && s.Path.Count >= 2).ToList();
        var passes = new List<List<Loop>>();
        foreach (var (entity, path) in sources)
        {
            // A closed outline inside another of the same parametric object is a hole: cut on the other side.
            var at = path.Vertices[0].XY;
            var hole = entity is ParametricEntity
                       && sources.Count(s => ReferenceEquals(s.Entity, entity) && !ReferenceEquals(s.Path, path) && s.Path.Contains(at)) % 2 == 1;
            var outside = (op.InsideOutside.Value == InsideOutside.Outside) ^ hole;
            var sign = outside ? 1 : -1;
            var outline = new[] { Polygons.EnsureOrientation(path, ccw: true) };
            // The larger tool's path, and what it left between itself and the wall (concave corners).
            var wall = Polygons.Offset(outline, sign * clear);
            var previousPath = Polygons.Offset(outline, sign * (previous / 2 + clear));
            var reached = Polygons.Offset(previousPath, -sign * previous / 2);
            var rest = Clean(outside ? Polygons.Difference(reached, wall) : Polygons.Difference(wall, reached));
            if (rest.Count == 0) continue;
            var zone = Polygons.Offset(rest, r + Sliver);
            var ccw = outside ^ climb;
            foreach (var own in Polygons.Offset(outline, sign * (r + clear)))
            {
                var ring = Polygons.EnsureOrientation(own, ccw).Flatten(ToolpathGenerator.ChordTolerance);
                foreach (var piece in Polygons.ClipOpen([[.. ring, ring[0]]], zone))
                    if (piece.Count >= 2) passes.Add([new Loop { Points = piece, Closed = false, IsOutside = outside }]);
            }
        }
        Cut(ctx, op, passes, tp);
    }

    /// <summary>Removes slivers of numerical noise along walls the larger tool did reach.</summary>
    private static List<Path2> Clean(List<Path2> rest) =>
        rest.Count == 0 ? rest : Polygons.Offset(Polygons.Offset(rest, -Sliver), Sliver);

    /// <summary>Each group (the rings of one corner region, or one piece along the outline) to the full depth, nearest next.</summary>
    private static void Cut(GenContext ctx, AreaOp op, List<List<Loop>> groups, Toolpath tp)
    {
        groups = groups.Where(g => g.Count > 0).ToList();
        if (groups.Count == 0)
        {
            ctx.Warnings.Add(Tr.F("{0}: the larger tool left nothing this tool can reach.", op.Name));
            ctx.Finish(tp);
            return;
        }
        var mb = new MoveBuilder(tp, ctx.Clearance, ctx.FastPlunge);
        var cutter = new LoopCutter(ctx, mb) { AwayNormal = ProfileGenerator.AwayNormal };
        var maxCross = op.MaxCrossoverDistance.Value * ctx.ToolDiameter;
        var stepFeed = op.StepoverFeedrate.Value == StepoverFeedrate.CutFeedrate ? ctx.CutFeed : ctx.PlungeFeed;
        var levels = ctx.Levels(op);
        var pos = groups[0][0].Start;
        while (groups.Count > 0)
        {
            var group = groups.MinBy(g => Point2.Distance(g[0].Start, pos))!;
            groups.Remove(group);
            var prev = ctx.StockSurface;
            foreach (var z in levels)
            {
                for (var i = 0; i < group.Count; i++)
                {
                    var loop = group[i].Closed ? LoopTools.StartAt(group[i], mb.Position?.XY ?? group[i].Start) : group[i];
                    double? link = null;
                    if (i > 0 && mb.Position is { } q && Math.Abs(q.Z - z) < 1e-9 && Point2.Distance(q.XY, loop.Start) <= maxCross + 1e-9)
                        link = stepFeed;
                    cutter.Cut(loop, z, prev, [], link);
                }
                // An open piece starts again at its beginning on the next level.
                if (!group[^1].Closed) mb.Retract();
                prev = z;
            }
            mb.Retract();
            pos = mb.Position?.XY ?? pos;
        }
        ctx.Finish(tp);
    }
}
