using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>
/// 2D rest machining (reported in the cnc-aus-holz.at forum): with <c>Previous Tool Diameter</c> set, a pocket or a
/// profile cuts only the material a larger tool of that diameter left: the corners and narrow places it could not
/// reach. The previous operation is assumed to have cut the same outlines with the same roughing clearance.
/// <c>Rest Overlap</c> widens the cut into what the larger tool cleared, so that the cuts of both tools overlap.
/// </summary>
internal static class RestMachining2D
{
    private const double Sliver = RestRegions.Sliver;

    /// <summary>The previous tool's diameter when rest machining applies; a warning when it is not larger than the tool.</summary>
    public static double? Previous(GenContext ctx, MachineOp op, double previous)
    {
        if (previous <= 1e-9) return null;
        if (previous > ctx.ToolDiameter + 1e-9) return previous;
        ctx.Warnings.Add(Tr.F("{0}: Previous Tool Diameter is not larger than the tool; the whole outline is cut.", op.Name));
        return null;
    }

    /// <summary>
    /// A pocket's rest: rings from the outside of each place the larger tool did not clear inwards, so that the tool
    /// goes down where the larger one cleared already and then works into the rest.
    /// </summary>
    public static void Pocket(GenContext ctx, PocketOp op, double previous, Toolpath tp)
    {
        var r = ctx.ToolRadius;
        var clear = op.RoughingClearance.Value;
        var step = Math.Max(op.StepOver.Value, 0.01) * ctx.ToolDiameter;
        var overlap = Math.Max(0, op.RestOverlap.Value) * ctx.ToolDiameter;
        var climb = op.MillingDirection.Value == MillingDirection.Climb;
        var closed = ctx.SourcePaths().Where(s => s.Path.Closed && s.Path.Count >= 2).Select(s => s.Path).ToList();
        var passes = new List<List<Loop>>();
        var rests = new List<Path2>();
        foreach (var shape in Polygons.BuildShapes(closed, ToolpathGenerator.ChordTolerance))
        {
            var rest = RestRegions.PocketRest(shape, previous, clear);
            if (rest.Count == 0) continue;
            rests.AddRange(rest);
            // Where the tool centre may go and touches the rest (or comes within the overlap of it).
            var centres = Polygons.InsetShape(shape, r + clear).SelectMany(s => s.AllPaths()).ToList();
            var reach = Polygons.Intersection(centres, Polygons.Offset(rest, r - Sliver + overlap));
            foreach (var region in Polygons.BuildShapes(reach))
            {
                var rings = PocketGenerator.OffsetSequence(region, step, climb);
                rings.Reverse();
                passes.Add(rings);
            }
        }
        Cut(ctx, op, passes, tp, rests);
    }

    /// <summary>
    /// A profile's rest: the pieces of the tool's paths along the outline (one, or more for a wider cut) near the
    /// places the larger tool left, the outer ones first. Closed and open outlines.
    /// </summary>
    public static void Profile(GenContext ctx, ProfileOp op, double previous, Toolpath tp)
    {
        var dia = ctx.ToolDiameter;
        var r = dia / 2;
        var clear = op.RoughingClearance.Value;
        var climb = op.MillingDirection.Value == MillingDirection.Climb;
        var overlap = Math.Max(0, op.RestOverlap.Value) * dia;
        var stepOver = Math.Max(op.StepOver.Value, 0.01) * dia;
        var cutWidth = Math.Max(op.CutWidth.Value, dia);
        var count = cutWidth > dia + 1e-9 ? (int)Math.Ceiling((cutWidth - dia) / stepOver - 1e-9) + 1 : 1;
        // Beyond the wall pass, the outermost first.
        var extras = Enumerable.Range(0, count).Select(k => count == 1 ? 0 : (cutWidth - dia) * (count - 1 - k) / (count - 1)).ToList();

        var sources = ctx.SourcePaths().Where(s => s.Path.Count >= 2).ToList();
        var passes = new List<List<Loop>>();
        foreach (var (entity, path) in sources)
        {
            List<Path2> rest;
            bool outside;
            // The tool's paths per extra, in the direction they are cut; closed ones as rings.
            var lines = new List<(List<Point2> Points, bool Ring)>();
            if (path.Closed)
            {
                // A closed outline inside another of the same parametric object is a hole: cut on the other side.
                var at = path.Vertices[0].XY;
                var hole = entity is ParametricEntity
                           && sources.Count(s => ReferenceEquals(s.Entity, entity) && !ReferenceEquals(s.Path, path) && s.Path.Closed && s.Path.Contains(at)) % 2 == 1;
                outside = (op.InsideOutside.Value == InsideOutside.Outside) ^ hole;
                rest = RestRegions.ProfileRest(path, outside, previous, clear);
                if (rest.Count == 0) continue;
                var sign = outside ? 1 : -1;
                var outline = new[] { Polygons.EnsureOrientation(path, ccw: true) };
                foreach (var e in extras)
                foreach (var own in Polygons.Offset(outline, sign * (r + clear + e)))
                {
                    var ring = Polygons.EnsureOrientation(own, outside ^ climb).Flatten(ToolpathGenerator.ChordTolerance);
                    if (ring.Count >= 3) lines.Add(([.. ring, ring[0]], true));
                }
            }
            else
            {
                // As an open profile: Outside is to the right of the point order, Inside to the left.
                outside = op.InsideOutside.Value == InsideOutside.Outside;
                rest = RestRegions.OpenProfileRest(path, outside, previous, dia, clear);
                if (rest.Count == 0) continue;
                foreach (var e in extras)
                {
                    var line = Polygons.OffsetOpenSide(path, r + clear + e, outside, ToolpathGenerator.ChordTolerance);
                    if (outside == climb) line.Reverse();
                    if (line.Count >= 2) lines.Add((line, false));
                }
            }

            // One group per place: the pieces of all paths that come near its rest.
            foreach (var zone in Polygons.BuildShapes(Polygons.Offset(rest, r + Sliver + overlap)))
            {
                var group = new List<Loop>();
                foreach (var (points, ring) in lines)
                foreach (var piece in Pieces(points, ring, zone.AllPaths()))
                    if (piece.Count >= 2) group.Add(new Loop { Points = piece, Closed = false, IsOutside = outside });
                if (group.Count > 0) passes.Add(group);
            }
        }
        Cut(ctx, op, passes, tp, null);
    }

    /// <summary>
    /// The parts of a path inside <paramref name="zone"/>. A ring is given closed (its first point repeated at the end):
    /// a part running over its seam comes as one piece, not two.
    /// </summary>
    internal static List<List<Point2>> Pieces(List<Point2> points, bool ring, IEnumerable<Path2> zone)
    {
        var clip = zone.ToList();
        if (ring)
        {
            // The seam moved to a point outside the zone, so that no piece runs over it.
            var outside = points.FindIndex(p => !Inside(p));
            if (outside < 0) return [points];
            if (outside > 0) points = [.. points.Skip(outside).Take(points.Count - 1 - outside), .. points.Take(outside + 1)];
        }
        var pieces = Polygons.ClipOpen([points], clip);
        // In the direction of the path (the cutting direction).
        foreach (var piece in pieces)
            if (piece.Count >= 2 && Along(points, piece[0]) > Along(points, piece[^1]))
                piece.Reverse();
        return pieces;

        bool Inside(Point2 p) => clip.Count(c => c.Contains(p)) % 2 == 1;
    }

    /// <summary>How far along <paramref name="line"/> the point nearest to <paramref name="p"/> lies.</summary>
    private static double Along(IReadOnlyList<Point2> line, Point2 p)
    {
        var (best, at, run) = (double.MaxValue, 0.0, 0.0);
        for (var i = 0; i + 1 < line.Count; i++)
        {
            var (a, b) = (line[i], line[i + 1]);
            var d = b - a;
            var length = d.Length;
            var t = length < 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * d.X + (p.Y - a.Y) * d.Y) / (length * length), 0, 1);
            var distance = Point2.Distance(p, a + d * t);
            if (distance < best - 1e-9) (best, at) = (distance, run + t * length);
            run += length;
        }
        return at;
    }

    /// <summary>
    /// Each group (the rings of one place, or the pieces along the outline near it) to the full depth, nearest next.
    /// A ring the tool goes down on starts where it does not touch <paramref name="rests"/> (the material left).
    /// </summary>
    private static void Cut(GenContext ctx, AreaOp op, List<List<Loop>> groups, Toolpath tp, List<Path2>? rests)
    {
        groups = groups.Where(g => g.Count > 0).ToList();
        if (groups.Count == 0)
        {
            ctx.Warnings.Add(Tr.F("{0}: the larger tool left nothing this tool can reach.", op.Name));
            ctx.Finish(tp);
            return;
        }
        // Tool centres closer than this to the rest would go down into it.
        var touching = rests is { Count: > 0 } ? Polygons.Offset(rests, ctx.ToolRadius - 2 * Sliver) : [];
        bool Free(Point2 p) => !touching.Any(t => t.Contains(p));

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
                Loop? last = null;
                for (var i = 0; i < group.Count; i++)
                {
                    var near = mb.Position?.XY ?? group[i].Start;
                    var loop = group[i].Closed ? LoopTools.StartAt(group[i], near) : group[i];
                    double? link = null;
                    if (i > 0 && mb.Position is { } q && Math.Abs(q.Z - z) < 1e-9 && Point2.Distance(q.XY, loop.Start) <= maxCross + 1e-9)
                        link = stepFeed;
                    // Going down: on a ring, at the nearest point clear of the rest.
                    if (link == null && loop.Closed && touching.Count > 0 && !Free(loop.Start))
                    {
                        var free = loop.Points.Where(Free).ToList();
                        if (free.Count > 0) loop = LoopTools.StartAt(group[i], free.MinBy(p => Point2.Distance(p, near)));
                        // A ring wholly in the rest (reported in the cnc-aus-holz.at forum: it went down into the rest):
                        // along the ring just cut, at depth, to where this one comes nearest, and over to it from there.
                        else if (last is { Closed: true } && mb.Position is { } at && Math.Abs(at.Z - z) < 1e-9
                                 && WalkTo(mb, last, group[i], z, maxCross, ctx.CutFeed) is { } over)
                        {
                            loop = LoopTools.StartAt(group[i], over);
                            link = stepFeed;
                        }
                    }
                    cutter.Cut(loop, z, prev, [], link);
                    last = loop;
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

    /// <summary>
    /// From the start of the ring <paramref name="cut"/> (just cut, where the tool is) along it to the point nearest to
    /// <paramref name="next"/>, at <paramref name="z"/>. Returns the point of <paramref name="next"/> to go over to, or
    /// null (nothing moved) when the rings come no nearer than <paramref name="maxCross"/>.
    /// </summary>
    private static Point2? WalkTo(MoveBuilder mb, Loop cut, Loop next, double z, double maxCross, double feed)
    {
        var (best, from, to) = (double.MaxValue, -1, default(Point2));
        for (var j = 0; j < cut.Points.Count; j++)
        foreach (var p in next.Points)
        {
            var d = Point2.Distance(cut.Points[j], p);
            if (d < best - 1e-9) (best, from, to) = (d, j, p);
        }
        if (from < 0 || best > maxCross + 1e-9) return null;
        // The shorter way round the ring.
        var n = cut.Points.Count;
        var forward = Enumerable.Range(1, from).Select(k => cut.Points[k]);
        var backward = Enumerable.Range(1, n - from).Select(k => cut.Points[(n - k) % n]);
        foreach (var p in from <= n - from ? forward : backward) mb.Line(p.ToPoint3(z), feed);
        return to;
    }
}
