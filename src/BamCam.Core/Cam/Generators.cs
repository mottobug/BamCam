using System.Globalization;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

internal static class ProfileGenerator
{
    public static void Generate(GenContext ctx, ProfileOp op, Toolpath tp)
    {
        // On The Line: the tool centre on the drawn line, one pass, no offset (as an engraving).
        var onLine = op.OnTheLine.Value;
        if (!onLine && RestMachining2D.Previous(ctx, op, op.PreviousToolDiameter.Value) is { } previousTool)
        {
            RestMachining2D.Profile(ctx, op, previousTool, tp);
            return;
        }
        var dia = ctx.ToolDiameter;
        var r = dia / 2;
        var outside = op.InsideOutside.Value == InsideOutside.Outside;
        var sign = outside ? 1 : -1;
        var baseOffset = onLine ? 0 : r + op.RoughingClearance.Value;
        var cutWidth = Math.Max(op.CutWidth.Value, dia);
        var stepOver = Math.Max(op.StepOver.Value, 0.01) * dia;
        var passes = !onLine && cutWidth > dia + 1e-9 ? (int)Math.Ceiling((cutWidth - dia) / stepOver - 1e-9) + 1 : 1;
        // Conventional milling with a CW spindle: outside profiles travel CCW, inside profiles CW.
        var climb = op.MillingDirection.Value == MillingDirection.Climb;
        var ccw = outside ^ climb;

        var sources = ctx.SourcePaths().ToList();
        // Clamps to go round; chosen in the operation as well, they are no outlines to cut.
        var aroundClamps = !onLine && op.GoAroundClamps.Value;
        if (aroundClamps) sources.RemoveAll(s => s.Entity.Layer is { IsClamp: true });
        var clampRoom = ctx.Doc.Units == DrawingUnits.Inches ? ToolpathGenerator.ClampRoom / 25.4 : ToolpathGenerator.ClampRoom;
        var keepOuts = new Dictionary<double, List<Path2>>();
        var underClamps = false;
        // With several passes the far ones keep that much more room, so that the way round a clamp gets as wide as the cut.
        List<Path2> KeepOut(double extra)
        {
            extra = Math.Max(0, extra);
            if (!keepOuts.TryGetValue(extra, out var paths)) keepOuts[extra] = paths = Clamps.KeepOut(ctx.Doc, ctx.TargetDepth, r + clampRoom + extra);
            return paths;
        }

        // The outlines of a sketch or of another parametric object (a gear with its bore, a plugin's or a script's object)
        // are one part: a closed outline inside an odd number of others of the same object is a hole, cut on the other
        // side (an outside profile cuts the plate outside and its holes inside, as a pocket sees them).
        var hole = new bool[sources.Count];
        for (var i = 0; i < sources.Count; i++)
        {
            var (entity, path) = sources[i];
            if (entity is not ParametricEntity || !path.Closed || path.Count == 0) continue;
            var at = path.Vertices[0].XY;
            var around = 0;
            for (var j = 0; j < sources.Count; j++)
                if (j != i && ReferenceEquals(sources[j].Entity, entity) && sources[j].Path.Closed && sources[j].Path.Contains(at))
                    around++;
            hole[i] = around % 2 == 1;
        }
        // Which closed outline of its object each source is (for holding tabs on objects with several outlines).
        var outline = new int[sources.Count];
        var counted = new Dictionary<Entity, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < sources.Count; i++)
        {
            var (entity, path) = sources[i];
            if (!path.Closed || path.Count < 2) continue;
            outline[i] = counted.GetValueOrDefault(entity);
            counted[entity] = outline[i] + 1;
        }
        int SignOf(int i) => hole[i] ? -sign : sign;
        bool OutsideOf(int i) => outside ^ hole[i];
        bool CcwOf(int i) => OutsideOf(i) ^ climb;

        // Raw offsets per (source index, extra distance), filled in one incremental series per source.
        var offsetCache = new Dictionary<(int, double), List<Path2>>();
        void PrepareOffsets(IEnumerable<double> extras)
        {
            var list = extras.Distinct().ToList();
            for (var s = 0; s < sources.Count; s++)
            {
                var src = sources[s].Path;
                if (!src.Closed || src.Count < 2) continue;
                var missing = list.Where(e => !offsetCache.ContainsKey((s, e))).ToList();
                if (missing.Count == 0) continue;
                var series = Polygons.OffsetSeries([src], missing.Select(e => SignOf(s) * (baseOffset + e)).ToList(), JoinStyle.Round, ToolpathGenerator.ChordTolerance);
                for (var k = 0; k < missing.Count; k++) offsetCache[(s, missing[k])] = series[k];
            }
        }

        var wallExtras = new HashSet<double> { 0 };
        if (!onLine && op.SideProfile.Value.Method != SideProfileMethod.None)
            foreach (var z in ctx.Levels(op))
                wallExtras.Add(SideProfileExtra(op.SideProfile.Value, z, ctx.StockSurface, ctx.TargetDepth, baseOffset));

        // Loops for all source shapes at one offset distance (beyond tool radius + clearance).
        List<Loop> BuildLoops(double extra)
        {
            var passLoops = new List<Loop>();
            for (var si = 0; si < sources.Count; si++)
            {
                var (entity, src) = sources[si];
                if (src.Count < 2) continue;
                var startTarget = op.StartXY
                                  ?? (src.Closed ? DefaultStart(src, CcwOf(si), SignOf(si) * (baseOffset + extra)) : src.StartPoint.XY);
                if (!src.Closed && onLine)
                {
                    // On the line: along the drawn line in its point order.
                    passLoops.Add(new Loop
                    {
                        Points = LoopTools.Clean(src.Flatten()),
                        Closed = false, SourceId = entity.Id, Source = src, IsOutside = outside, SnapSources = [src], SnapOffset = 0,
                    });
                    continue;
                }
                if (!src.Closed)
                {
                    // As in the reference output, an open shape is cut beside the line: Outside is to the right of its
                    // point order, Inside to the left. The direction keeps the side of travel of the milling direction.
                    var side = baseOffset + extra;
                    var open = Polygons.OffsetOpenSide(src, side, outside, ToolpathGenerator.ChordTolerance);
                    if (outside == climb) open.Reverse();
                    passLoops.Add(new Loop
                    {
                        Points = LoopTools.Clean(open),
                        Closed = false, SourceId = entity.Id, Source = src, IsOutside = outside, SnapSources = [src], SnapOffset = side,
                    });
                    continue;
                }
                if (onLine) offsetCache[(si, extra)] = [src];
                if (!offsetCache.TryGetValue((si, extra), out var offsets))
                    offsets = offsetCache[(si, extra)] = Polygons.Offset([src], SignOf(si) * (baseOffset + extra), JoinStyle.Round, ToolpathGenerator.ChordTolerance);
                foreach (var o in offsets)
                {
                    var pts = LoopTools.Clean(o.Flatten());
                    if (pts.Count < 3) continue;
                    var loop = LoopTools.StartAt(new Loop
                    {
                        Points = pts, SourceId = entity.Id, SourceOutline = outline[si], Source = src, IsOutside = OutsideOf(si),
                        SnapSources = [src], SnapOffset = baseOffset + extra,
                    }.Oriented(CcwOf(si)), startTarget);
                    passLoops.Add(loop);
                }
            }

            if (!onLine && op.CollisionDetection.Value && passLoops.Count(l => l.Closed) > 1)
                passLoops = MergeOverlapping(passLoops, climb);

            if (aroundClamps && KeepOut(extra) is { Count: > 0 } keepOut)
            {
                passLoops = passLoops.SelectMany(l =>
                {
                    var around = Clamps.Around(l, keepOut);
                    if (around.Count == 0) underClamps = true;
                    return around;
                }).ToList();
            }

            // Only the wall has corners of the part to reach.
            if (!onLine && op.CornerOvercut.Value && wallExtras.Contains(extra))
                passLoops = passLoops.Select(l => l.Closed && l.Source != null ? CornerOvercut(l, r, op.OvercutDirection.Value, ctx.ToolProfile == ToolProfile.VCutter, aroundClamps ? KeepOut(0) : []) : l).ToList();
            tp.SharpCorners.AddRange(passLoops.SelectMany(l => l.Rises).Select(x => x.Corner).Where(c => !tp.SharpCorners.Contains(c)).ToList());
            return passLoops;
        }

        void WarnUnderClamps()
        {
            if (underClamps) ctx.Warnings.Add(Tr.F("{0}: an outline lies completely under the clamps and is left out.", op.Name));
        }

        // The corners meet the outline only when the cutter is as wide as the diameter says where it leaves the material.
        if (!onLine && op.CornerOvercut.Value && ctx.ToolProfile == ToolProfile.VCutter && ctx.LibraryTool is { VeeAngle: > 0 and < 180 } vee)
        {
            var wide = 2 * (ctx.StockSurface - ctx.TargetDepth) * Math.Tan(Angles.ToRadians(vee.VeeAngle / 2));
            if (Math.Abs(wide - dia) > 0.02 * dia)
                ctx.Warnings.Add(Tr.F("{0}: a V-cutter of {1}° cuts {2} wide at this depth, but the tool diameter is {3}. For sharp corners on the outline both must be the same.",
                    op.Name, Math.Round(vee.VeeAngle, 2), Math.Round(wide, 3), Math.Round(dia, 3)));
        }

        var levels = ctx.Levels(op);
        var mb = new MoveBuilder(tp, ctx.Clearance, ctx.FastPlunge);
        var tabsSettings = op.HoldingTabs.Value;
        var tabTop = tabsSettings.TabMethod == TabMethod.None ? double.NegativeInfinity : ctx.TargetDepth + tabsSettings.Height;
        var cutter = new LoopCutter(ctx, mb)
        {
            TabTop = tabTop,
            TabStyle = tabsSettings.TabStyle,
            LeadIn = op.LeadInMove.Value,
            LeadOut = op.LeadOutMove.Value,
            AwayNormal = AwayNormal,
            Room = onLine ? null : LoopTools.Beside,
            ExtendStart = Math.Max(0, op.ExtendStart.Value),
            ExtendEnd = Math.Max(0, op.ExtendEnd.Value),
        };
        var mixed = op.MillingDirection.Value == MillingDirection.Mixed;

        if (!onLine && op.SideProfile.Value.Method != SideProfileMethod.None)
        {
            if (op.ExtendStart.Value < -1e-9 || op.ExtendEnd.Value < -1e-9)
                ctx.Warnings.Add(Tr.F("{0}: negative Extend Start and Extend End do not apply to a side profile; the whole path is cut.", op.Name));
            SideProfileCut(ctx, op, tp, mb, cutter, levels, BuildLoops, PrepareOffsets, passes > 1 ? cutWidth - dia : 0, stepOver, mixed, baseOffset);
            WarnUnderClamps();
            WarnNoRoom(ctx, cutter);
            mb.Retract();
            ctx.Finish(tp);
            return;
        }

        var passExtras = onLine ? [0.0] : PassOffsets(cutWidth - dia, 0, stepOver);
        if (passes > 1) PrepareOffsets(passExtras);
        var loops = new List<Loop>();
        foreach (var extra in passExtras) loops.AddRange(BuildLoops(extra));
        WarnUnderClamps();

        if (loops.Count == 0)
        {
            ctx.Finish(tp);
            return;
        }

        var startPos = op.StartXY ?? loops[0].Start;
        var ordered = LoopTools.OrderLoops(loops, startPos, op.OptimisationMode.Value);
        // Negative Extend Start / End (reported in the cnc-aus-holz.at forum): each pass starts that much later and ends
        // that much earlier along its path, e.g. to cut only part of a wall; a closed one is opened at its start.
        var trimStart = Math.Max(0, -op.ExtendStart.Value);
        var trimEnd = Math.Max(0, -op.ExtendEnd.Value);
        if (trimStart > 1e-9 || trimEnd > 1e-9)
        {
            var kept = ordered.Select(l => LoopTools.Trimmed(l, trimStart, trimEnd)).OfType<Loop>().ToList();
            if (kept.Count < ordered.Count)
                ctx.Warnings.Add(Tr.F("{0}: {1} path(s) are not longer than negative Extend Start and Extend End take off; they are left out.",
                    op.Name, ordered.Count - kept.Count));
            ordered = kept;
            loops = kept;
            if (ordered.Count == 0)
            {
                ctx.Finish(tp);
                return;
            }
        }
        if (passes > 1)
        {
            CutPasses(ctx, op, tp, mb, cutter, levels, levels.ToDictionary(z => z, _ => loops), ordered.Select(l => l.SourceId).Distinct().ToList(), mixed);
            mb.Retract();
            WarnNoRoom(ctx, cutter);
            ctx.Finish(tp);
            return;
        }
        ordered = ordered.Select(l => cutter.WithRoomForLeads(l, mixed)).ToList();
        var tabMap = ordered.ToDictionary(l => l, l => ComputeTabs(op, l, dia, tabsSettings, tp));

        // Spiral entry with angle 0: the helix laps of one loop run on from level to level; only the final depth
        // gets a flat lap. Needs the loop's levels in a row (depth first, or a single loop). The helix keeps one
        // direction: Mixed does not turn it round (as CamBam), it only alternates the levels of loops cut flat.
        bool Helix(Loop loop) =>
            levels.Count > 1 && (op.CutOrdering.Value != CutOrdering.LevelFirst || ordered.Count == 1) &&
            cutter.ContinuesAsHelix(loop, levels[0]);
        bool HelixContinues(Loop loop, int li) => li < levels.Count - 1 && Helix(loop);
        bool Reverse(Loop loop, int li) => mixed && li % 2 == 1 && !Helix(loop);

        if (op.CutOrdering.Value == CutOrdering.LevelFirst)
        {
            var prev = ctx.StockSurface;
            for (var li = 0; li < levels.Count; li++)
            {
                foreach (var loop in ordered) CutDirected(cutter, mb, loop, levels[li], prev, tabMap[loop], Reverse(loop, li), HelixContinues(loop, li));
                prev = levels[li];
            }
        }
        else
        {
            foreach (var loop in ordered)
            {
                var prev = ctx.StockSurface;
                for (var li = 0; li < levels.Count; li++)
                {
                    var z = levels[li];
                    CutDirected(cutter, mb, loop, z, prev, tabMap[loop], Reverse(loop, li), HelixContinues(loop, li));
                    prev = z;
                }
            }
        }
        mb.Retract();
        WarnNoRoom(ctx, cutter);
        ctx.Finish(tp);
    }

    internal static void WarnNoRoom(GenContext ctx, LoopCutter cutter)
    {
        if (cutter.ArcLeftOut)
            ctx.Warnings.Add(Tr.F("{0}: there is no room for the lead arc in some places; the tool goes straight down or up there. A smaller Arc Radius may fit.", ctx.Op.Name));
    }

    /// <summary>
    /// Cuts a loop, optionally in the opposite direction (Mixed milling). Tab intervals are mirrored to the
    /// reversed arc length. Open paths reversed start at their far end, saving the trip back.
    /// </summary>
    private static void CutDirected(LoopCutter cutter, MoveBuilder mb, Loop loop, double z, double prev,
        IReadOnlyList<TabInterval> tabs, bool reverse, bool helixContinues = false, double? linkFeed = null)
    {
        if (!reverse)
        {
            cutter.Cut(loop, z, prev, tabs, linkFeed, helixContinues);
            return;
        }
        Loop rev;
        if (loop.Closed) rev = loop.Reversed();
        else
        {
            var pts = new List<Point2>(loop.Points);
            pts.Reverse();
            rev = loop.WithPoints(pts);
        }
        var len = loop.Length;
        cutter.Cut(rev, z, prev, tabs.Select(t => t.Reversed(len)).ToList(), linkFeed);
    }

    /// <summary>Offsets from the far pass in full stepovers to the wall; the last step takes what is left (as the reference output).</summary>
    private static List<double> PassOffsets(double far, double near, double stepOver)
    {
        var result = new List<double>();
        for (var i = 0; far - i * stepOver > near + 1e-9; i++) result.Add(far - i * stepOver);
        result.Add(near);
        return result;
    }

    /// <summary>
    /// Several passes per level (cut width, side profile), in the given order per level: the wall comes last. As in the
    /// reference output, one shape's passes of a level stay together whatever the cut ordering. The innermost pass starts
    /// nearest the tool and the others next to it. A next pass within the maximum crossover distance is reached at the
    /// current height, as is the first pass of the next level; otherwise the tool retracts.
    /// </summary>
    private static void CutPasses(GenContext ctx, ProfileOp op, Toolpath tp, MoveBuilder mb, LoopCutter cutter,
        List<double> levels, Dictionary<double, List<Loop>> perLevel, List<int> sourceIds, bool mixed)
    {
        var dia = ctx.ToolDiameter;
        var tabsSettings = op.HoldingTabs.Value;
        var maxCross = op.MaxCrossoverDistance.Value * dia;
        var stepFeed = op.StepoverFeedrate.Value == StepoverFeedrate.CutFeedrate ? ctx.CutFeed : ctx.PlungeFeed;

        List<Loop> PassesOf(double z, int id) => perLevel[z].Where(l => l.SourceId == id).ToList();

        static Loop Innermost(List<Loop> passes) => passes.MinBy(l => Math.Abs(l.SignedArea()))!;

        // The passes in cutting order, with their starts chained from the innermost one outwards.
        List<Loop> Started(List<Loop> passes)
        {
            if (!passes.All(l => l.Closed)) return passes;
            var started = new Dictionary<Loop, Loop>();
            Point2? previous = mb.Position?.XY;
            foreach (var pass in passes.OrderBy(l => Math.Abs(l.SignedArea())))
            {
                started[pass] = cutter.WithRoomForLeads(previous is { } target ? LoopTools.StartAtNearest(pass, target) : pass, mixed);
                previous = started[pass].Start;
            }
            return passes.Select(l => started[l]).ToList();
        }

        void CutLevel(int li, int id, double prev)
        {
            var z = levels[li];
            var passes = Started(PassesOf(z, id));
            for (var i = 0; i < passes.Count; i++)
            {
                var loop = passes[i];
                double? link = null;
                if (loop.Closed && mb.Position is { } p && Point2.Distance(p.XY, loop.Start) <= maxCross + 1e-9)
                {
                    if (Math.Abs(p.Z - z) < 1e-9) link = stepFeed;
                    else if (!mixed && li > 0 && Math.Abs(p.Z - prev) < 1e-9 && cutter.LeadIn.LeadMoveType != LeadMoveType.Tangent && cutter.ExtendStart <= 0 && !p.XY.AlmostEquals(loop.Start, 1e-7))
                        mb.Line(loop.Start.ToPoint3(p.Z), stepFeed);
                }
                // With several passes a spiral entry has no flat lap before the next one, except at the final depth.
                var helix = passes.Count > 1 && i == 0 && li < levels.Count - 1 && cutter.ContinuesAsHelix(loop, z);
                // Mixed milling changes direction only for a single pass per level.
                CutDirected(cutter, mb, loop, z, prev, ComputeTabs(op, loop, dia, tabsSettings, tp), mixed && passes.Count == 1 && li % 2 == 1, helix, link);
            }
        }

        if (op.CutOrdering.Value == CutOrdering.LevelFirst || sourceIds.Count <= 1)
        {
            var prev = ctx.StockSurface;
            for (var li = 0; li < levels.Count; li++)
            {
                var z = levels[li];
                var remaining = sourceIds.Where(id => PassesOf(z, id).Count > 0).ToList();
                var first = true;
                while (remaining.Count > 0)
                {
                    // Each level goes on with the shape nearest the tool.
                    var id = mb.Position is { } at && remaining.Count > 1
                        ? remaining.MinBy(s => Point2.Distance(at.XY, LoopTools.NearestPoint(Innermost(PassesOf(z, s)), at.XY)))
                        : remaining[0];
                    remaining.Remove(id);
                    // Never linked across to another shape.
                    if (!first) mb.Retract();
                    first = false;
                    CutLevel(li, id, prev);
                }
                prev = z;
            }
            return;
        }
        foreach (var id in sourceIds)
        {
            var prev = ctx.StockSurface;
            for (var li = 0; li < levels.Count; li++)
            {
                CutLevel(li, id, prev);
                prev = levels[li];
            }
            mb.Retract();
        }
    }

    /// <summary>
    /// Extra offset (away from the part) of the profile wall at level <paramref name="z"/> for side profiles.
    /// Measured from the stock surface, as the reference output: the offset grows with depth, so that a straight tool
    /// can cut the wall. Slope: Value is the wall angle from vertical. Convex radius: rounds over the top edge. Concave
    /// radius: a cove below the top edge.
    /// </summary>
    internal static double SideProfileExtra(SideProfile sp, double z, double top, double bottom, double baseOffset)
    {
        var size = Math.Abs(sp.Value);
        var h = top - z;
        double extra, largest;
        switch (sp.Method)
        {
            case SideProfileMethod.Slope:
                var tan = Math.Tan(Angles.ToRadians(size));
                (extra, largest) = (h * tan, (top - bottom) * tan);
                break;
            case SideProfileMethod.ConvexRadius:
                (extra, largest) = (h < size ? Math.Sqrt(size * size - (size - h) * (size - h)) : size, size);
                break;
            case SideProfileMethod.ConcaveRadius:
                (extra, largest) = (h < size ? size - Math.Sqrt(size * size - h * h) : size, size);
                break;
            default:
                return 0;
        }
        // A negative value mirrors the profile: the tool runs on the other side of the shape, widening towards the top.
        return sp.Value >= 0 ? extra : largest - extra - 2 * baseOffset;
    }

    /// <summary>
    /// Side profile: the offset changes with depth, so loops are rebuilt per level. With Adjust Cut Width the
    /// stock above the profile is cleared too (extra passes out to the widest offset).
    /// </summary>
    private static void SideProfileCut(GenContext ctx, ProfileOp op, Toolpath tp, MoveBuilder mb, LoopCutter cutter,
        List<double> levels, Func<double, List<Loop>> buildLoops, Action<IEnumerable<double>> prepareOffsets,
        double cutWidthExtra, double stepOver, bool mixed, double baseOffset)
    {
        var sp = op.SideProfile.Value;
        var top = ctx.StockSurface;
        var bottom = ctx.TargetDepth;
        var extras = levels.ToDictionary(z => z, z => SideProfileExtra(sp, z, top, bottom, baseOffset));
        var maxExtra = extras.Values.DefaultIfEmpty(0).Max() + cutWidthExtra;

        // Offsets cut at each level, far passes first; a negative value mirrors the profile, so it goes on towards the inside.
        var mirrored = sp.Value < 0;
        var minExtra = extras.Values.DefaultIfEmpty(0).Min() - cutWidthExtra;
        List<double> OffsetsAt(double z) => mirrored
            ? PassOffsets(extras[z], sp.AdjustCutWidth ? minExtra : extras[z] - cutWidthExtra, stepOver)
            : PassOffsets(sp.AdjustCutWidth ? maxExtra : extras[z] + cutWidthExtra, extras[z], stepOver);

        prepareOffsets(levels.SelectMany(OffsetsAt));
        var perLevel = levels.ToDictionary(z => z, z => OffsetsAt(z).SelectMany(buildLoops).ToList());
        var sourceIds = perLevel.Values.SelectMany(l => l).Select(l => l.SourceId).Distinct().ToList();
        CutPasses(ctx, op, tp, mb, cutter, levels, perLevel, sourceIds, mixed);
    }

    /// <summary>
    /// Default start: the shape's first vertex moved by the offset along the normal of the first
    /// segment in cutting direction (matches the reference output).
    /// </summary>
    private static Point2 DefaultStart(Path2 src, bool ccw, double signedOffset)
    {
        var oriented = (src.SignedArea() > 0) == ccw ? src : src.Reversed();
        var first = oriented.Segments().First();
        var v0 = first.Start.XY;
        Point2 t;
        if (first.IsArc)
        {
            var arc = first.ToArc();
            var radial = (v0 - arc.Center).Normalized();
            t = arc.IsClockwise ? -radial.Perp : radial.Perp;
        }
        else
        {
            t = (first.End.XY - v0).Normalized();
        }
        // Outward normal: right of travel for a CCW path, left for CW.
        var outward = ccw ? new Point2(t.Y, -t.X) : t.Perp;
        return v0 + outward * signedOffset;
    }

    /// <summary>Unions overlapping offset loops so neighbouring shapes don't gouge each other.</summary>
    private static List<Loop> MergeOverlapping(List<Loop> loops, bool climb)
    {
        // Outside and inside loops apart: the holes of a sketch (cut inside) lie within its outline (cut outside) and must
        // not be swallowed by it.
        var result = loops.Where(l => !l.Closed).ToList();
        var merged = false;
        foreach (var side in loops.Where(l => l.Closed).GroupBy(l => l.IsOutside))
        {
            var closed = side.ToList();
            var union = Polygons.Union(closed.Select(l => l.ToPath(0)));
            if (union.Count >= closed.Count)
            {
                result.AddRange(closed);
                continue;
            }
            merged = true;
            foreach (var u in union)
            {
                var pts = LoopTools.Clean(u.Flatten());
                // Keep the source of the original loop the merged outline starts closest to.
                var nearest = closed.OrderBy(l => u.DistanceTo(l.Start)).First();
                result.Add(new Loop
                {
                    Points = pts, IsOutside = nearest.IsOutside, SourceId = 0,
                    SnapSources = closed.Select(l => l.Source).OfType<Path2>().ToList(), SnapOffset = nearest.SnapOffset,
                }.Oriented(side.Key ^ climb).StartNearest(nearest.Start));
            }
        }
        // Nothing overlapped: the loops as they were, in their order.
        return merged ? result : loops;
    }

    internal static Point2 AwayNormal(Loop loop, Point2 tangent)
    {
        // Left normal of travel direction; for a CCW loop that's inward.
        var left = tangent.Perp;
        // Open paths have no inside. Cut beside the line, the lead goes to the side the tool is on, away from the line:
        // right of travel when cutting conventionally, left when climbing (the path runs the other way). On the line
        // itself: to the right of travel (the side a CW spindle cuts conventionally).
        if (!loop.Closed)
        {
            // The side of travel the tool is on is the same all along: found at the start.
            if (loop.Source is { } line && loop.Points.Count > 1)
            {
                var at = loop.Points[0];
                var startLeft = (loop.Points[1] - at).Normalized().Perp;
                var gap = line.DistanceTo(at);
                if (gap > 1e-6)
                {
                    var step = Math.Min(gap / 2, 0.01);
                    return line.DistanceTo(at + startLeft * step) > line.DistanceTo(at - startLeft * step) ? left : -left;
                }
            }
            return -left;
        }
        var ccw = loop.SignedArea() > 0;
        // Away from material: outside profile → outward; inside profile → inward (hole centre).
        var outward = ccw ? -left : left;
        return loop.IsOutside ? outward : -outward;
    }

    /// <summary>
    /// Inserts dog-bone style moves into the inside corners of the part, which the round tool cannot reach: where an
    /// outside loop turns against its direction (a notch in the outline) and where an inside loop turns with it (the
    /// corners of a slot). Diagonally, or straight on along one of the two sides until the tool touches the corner.
    /// A V-cutter goes diagonally to the corner itself and rises to the stock surface on the way, which makes the corner sharp.
    /// </summary>
    private static Loop CornerOvercut(Loop loop, double r, OvercutDirection direction, bool rising, IReadOnlyList<Path2> keepOut)
    {
        // Without micro segments: a start next to a corner (off by the rounding of the offset) would hide the corner.
        var pts = new List<Point2>(loop.Points.Count);
        foreach (var p in loop.Points)
            if (pts.Count == 0 || Point2.Distance(p, pts[^1]) >= 1e-3) pts.Add(p);
        while (pts.Count > 1 && Point2.Distance(pts[^1], pts[0]) < 1e-3) pts.RemoveAt(pts.Count - 1);
        var n = pts.Count;
        var area = loop.SignedArea();
        var result = new List<Point2>(n * 2);
        Point2? firstCorner = null;
        var rises = new List<(Point2, Point2)>();
        for (var i = 0; i < n; i++)
        {
            var p = pts[i];
            result.Add(p);
            var prevPt = pts[(i - 1 + n) % n];
            var nextPt = pts[(i + 1) % n];
            var d1 = (p - prevPt).Normalized();
            var d2 = (nextPt - p).Normalized();
            var cross = Point2.Cross(d1, d2);
            var turn = Math.Atan2(cross, Point2.Dot(d1, d2));
            if (Math.Abs(turn) < Angles.ToRadians(10) || (Math.Sign(cross) == Math.Sign(area)) == loop.IsOutside) continue;
            // Interior angle of the nook between the incoming and outgoing edges.
            var phi = Math.PI - Math.Abs(turn);
            var dir = (d1 - d2).Normalized();
            var dist = r / Math.Sin(phi / 2) - r;
            if (dist <= 1e-6) continue;
            if (rising)
            {
                dist = r / Math.Sin(phi / 2);
            }
            else if (direction != OvercutDirection.Diagonal)
            {
                var corner = p + dir * (Math.Abs(loop.SnapOffset) / Math.Sin(phi / 2));
                dir = AlongIncoming(loop, corner, prevPt, p, nextPt, direction == OvercutDirection.LongerSide) ? d1 : -d2;
                dist = r / Math.Tan(phi / 2);
            }
            // Not into a clamp the path goes round.
            if (keepOut.Any(k => k.Contains(p + dir * dist))) continue;
            if (rising) rises.Add((p, p + dir * dist));
            // The corner at the start of the loop is cut at the end of the lap (as the reference output).
            if (i == 0)
            {
                firstCorner = p + dir * dist;
                continue;
            }
            result.Add(p + dir * dist);
            result.Add(p);
        }
        if (firstCorner is { } first)
        {
            result.Add(pts[0]);
            result.Add(first);
        }
        return new Loop
        {
            Points = result, Closed = loop.Closed, SourceId = loop.SourceId, SourceOutline = loop.SourceOutline, Source = loop.Source,
            IsOutside = loop.IsOutside, SnapSources = loop.SnapSources, SnapOffset = loop.SnapOffset, Rises = rises,
        };
    }

    /// <summary>
    /// Whether the side the path comes along to <paramref name="p"/> is the longer (or shorter) one of the two that meet
    /// in <paramref name="corner"/>. Measured on the drawn shape: the offset shortens its sides by different amounts.
    /// </summary>
    private static bool AlongIncoming(Loop loop, Point2 corner, Point2 prev, Point2 p, Point2 next, bool longer)
    {
        var d1 = (p - prev).Normalized();
        var d2 = (next - p).Normalized();
        var (incoming, outgoing) = (Point2.Distance(prev, p), Point2.Distance(p, next));
        foreach (var source in loop.SnapSources ?? [])
        {
            var segments = source.Segments().Where(s => s.Length > 1e-6).ToList();
            var count = segments.Count;
            var at = segments.FindIndex(s => Point2.Distance(s.Start.XY, corner) < 0.01);
            if (at < 0 || count < 2 || (at == 0 && !source.Closed)) continue;
            var before = SideLength(segments, at - 1, -1);
            var after = SideLength(segments, at, 1);
            // The path may run against the point order of the shape.
            var s0 = segments[(at - 1 + count) % count];
            var alongBefore = Point2.Dot((s0.End.XY - s0.Start.XY).Normalized(), d1);
            var againstAfter = -Point2.Dot((segments[at].End.XY - segments[at].Start.XY).Normalized(), d1);
            (incoming, outgoing) = alongBefore >= againstAfter ? (before, after) : (after, before);
            break;
        }
        // The same length: by the direction, so that all corners of a square are cut the same way.
        var first = Math.Abs(incoming - outgoing) > 1e-3 ? incoming > outgoing : Math.Abs(d1.X) > Math.Abs(d2.X);
        return first == longer;
    }

    /// <summary>Length of a side from segment <paramref name="at"/> on, with the segments that go straight on from it.</summary>
    private static double SideLength(List<Segment> segments, int at, int step)
    {
        var n = segments.Count;
        var segment = segments[(at + n) % n];
        var length = segment.Length;
        if (segment.IsArc) return length;
        var along = (segment.End.XY - segment.Start.XY).Normalized();
        for (var k = 1; k < n; k++)
        {
            var more = segments[(at + k * step + n * 2) % n];
            if (more.IsArc || Point2.Dot((more.End.XY - more.Start.XY).Normalized(), along) < 1 - 1e-9) break;
            length += more.Length;
        }
        return length;
    }

    private static List<TabInterval> ComputeTabs(ProfileOp op, Loop loop, double dia, HoldingTabSettings s, Toolpath tp)
    {
        var result = new List<TabInterval>();
        if (s.TabMethod == TabMethod.None || !loop.Closed) return result;
        if (s.TabMethod == TabMethod.AutomaticOuter && !loop.IsOutside) return result;
        if (s.TabMethod == TabMethod.AutomaticInner && loop.IsOutside) return result;

        var len = loop.Length;
        var half = (s.Width + dia) / 2;
        var centres = new List<double>();
        if (s.TabMethod == TabMethod.Manual)
        {
            if (loop.Source == null) return result;
            foreach (var tab in op.Tabs.Where(t => t.ParentEntityID == loop.SourceId && t.Outline == loop.SourceOutline))
            {
                var p = LoopTools.PointAtFraction(loop.Source, tab.ParametricPoint);
                centres.Add(LoopTools.ProjectDistance(loop.Points, true, p));
                RecordTab(tp, tab.Clone());
            }
        }
        else
        {
            var perimeter = loop.Source?.Length ?? len;
            if (perimeter < s.SizeThreshold) return result;
            var count = s.TabDistance > 0 ? (int)Math.Round(perimeter / s.TabDistance) : s.MinimumTabs;
            count = Math.Clamp(count, s.MinimumTabs, Math.Max(s.MinimumTabs, s.MaximumTabs));
            // Evenly along the shape itself, so that the tabs of all passes line up.
            for (var i = 0; i < count; i++)
                centres.Add(loop.Source != null
                    ? LoopTools.ProjectDistance(loop.Points, true, LoopTools.PointAtFraction(loop.Source, (i + 0.5) / count))
                    : (i + 0.5) * len / count);
            if (loop.Source != null)
                foreach (var c in centres)
                    RecordTab(tp, HoldingTabTools.CreateTab(loop.SourceId, loop.SourceOutline, loop.Source, LoopTools.PointAtDistance(loop.Points, c)));
        }

        foreach (var c in centres)
        {
            var a = c - half;
            var b = c + half;
            // Split intervals that wrap around the loop start.
            if (a < 0)
            {
                result.Add(new TabInterval(0, b, c, half));
                result.Add(new TabInterval(len + a, len, len + c, half));
            }
            else if (b > len)
            {
                result.Add(new TabInterval(a, len, c, half));
                result.Add(new TabInterval(0, b - len, c - len, half));
            }
            else
            {
                result.Add(new TabInterval(a, b));
            }
        }
        return result;
    }

    /// <summary>Keeps the applied tab positions for display (once per source position, across passes).</summary>
    private static void RecordTab(Toolpath tp, HoldingTab tab)
    {
        if (tp.TabPlacements.Any(t => t.ParentEntityID == tab.ParentEntityID && t.Outline == tab.Outline && Math.Abs(t.ParametricPoint - tab.ParametricPoint) < 1e-6)) return;
        tp.TabPlacements.Add(tab);
    }
}

internal static class PocketGenerator
{
    /// <summary>Regions in the order of a walk from <paramref name="from"/>: always the one whose first ring is nearest.</summary>
    private static List<(List<Loop> Normal, List<Loop> Finish)> NearestFirst(List<(List<Loop> Normal, List<Loop> Finish)> regions, Point2 from)
    {
        static double Distance(List<Loop> seq, Point2 p) => seq[0].Points.Min(q => Point2.Distance(q, p));
        var left = regions.ToList();
        var ordered = new List<(List<Loop> Normal, List<Loop> Finish)>(left.Count);
        var pos = from;
        while (left.Count > 0)
        {
            var next = left.MinBy(r => Distance(r.Normal, pos));
            left.Remove(next);
            ordered.Add(next);
            // Go on from the middle of the finished pocket (the tool leaves it somewhere on its last ring).
            var pts = next.Normal.SelectMany(l => l.Points).ToList();
            pos = new Point2((pts.Min(q => q.X) + pts.Max(q => q.X)) / 2, (pts.Min(q => q.Y) + pts.Max(q => q.Y)) / 2);
        }
        return ordered;
    }

    public static void Generate(GenContext ctx, PocketOp op, Toolpath tp)
    {
        if (RestMachining2D.Previous(ctx, op, op.PreviousToolDiameter.Value) is { } previousTool)
        {
            RestMachining2D.Pocket(ctx, op, previousTool, tp);
            return;
        }
        var dia = ctx.ToolDiameter;
        var r = dia / 2;
        var step = Math.Max(op.StepOver.Value, 0.01) * dia;
        var climb = op.MillingDirection.Value == MillingDirection.Climb;
        var closed = ctx.SourcePaths().Where(s => s.Path.Closed && s.Path.Count >= 2).Select(s => s.Path).ToList();
        if (closed.Count == 0)
        {
            ctx.Warnings.Add(Tr.F("{0}: pockets need closed shapes.", op.Name));
            ctx.Finish(tp);
            return;
        }

        var shapes = Polygons.BuildShapes(closed, ToolpathGenerator.ChordTolerance);
        var finishStep = op.FinishStepover.Value > 1e-9 ? op.FinishStepover.Value * dia : 0;
        var finishOnlyAtBottom = op.FinishStepoverAtTargetDepth.Value;
        var style = op.RegionFillStyle.Value;

        // Each region → (normal sequence, sequence with the finish stepover before the wall pass).
        var regions = new List<(List<Loop> Normal, List<Loop> Finish)>();
        // Where the tool centre may be, for the lead arcs.
        var free = new List<List<Point2>>();
        foreach (var shape in shapes)
        {
            var first = Polygons.InsetShape(shape, r + op.RoughingClearance.Value, ToolpathGenerator.ChordTolerance);
            free.AddRange(first.SelectMany(s => s.Holes.Prepend(s.Outer)).Select(p => p.Flatten().ToList()));
            if (first.Count == 0)
            {
                ctx.Warnings.Add(Tr.F("{0}: tool is too large for the pocket.", op.Name));
                continue;
            }
            foreach (var region in first)
            {
                List<Loop> Build(double wallStep) => style switch
                {
                    RegionFillStyle.HorizontalHatch or RegionFillStyle.VerticalHatch =>
                        HatchSequence(region, step, style == RegionFillStyle.VerticalHatch, climb, wallStep),
                    RegionFillStyle.OutsideOffsets when region.Holes.Count > 0 => OutsideOffsetSequence(region, step, climb, wallStep),
                    RegionFillStyle.InsideOffsets when region.Holes.Count > 0 => InsideOffsetSequence(region, step, climb, wallStep),
                    _ => OffsetSequence(region, step, climb, wallStep, closed, r + op.RoughingClearance.Value),
                };
                var normal = Build(0);
                var finish = finishStep > 0 ? Build(finishStep) : normal;
                if (normal.Count > 0) regions.Add((normal, finish));
            }
        }

        var levels = ctx.Levels(op);
        var mb = new MoveBuilder(tp, ctx.Clearance, ctx.FastPlunge);
        var cutter = new LoopCutter(ctx, mb)
        {
            LeadIn = op.LeadInMove.Value,
            LeadOut = op.LeadOutMove.Value,
            AwayNormal = ProfileGenerator.AwayNormal,
            Room = (_, p) => LoopTools.Within(free, p),
        };
        var maxCross = op.MaxCrossoverDistance.Value * dia;
        var stepFeed = op.StepoverFeedrate.Value == StepoverFeedrate.CutFeedrate ? ctx.CutFeed : ctx.PlungeFeed;
        var mixed = op.MillingDirection.Value == MillingDirection.Mixed;

        var firstPoint = op.StartXY ?? closed[0].StartPoint.XY;

        List<Loop> SequenceFor((List<Loop> Normal, List<Loop> Finish) region, int levelIndex)
        {
            var useFinish = !finishOnlyAtBottom || levelIndex == levels.Count - 1;
            var seq = useFinish ? region.Finish : region.Normal;
            if (!mixed || levelIndex % 2 == 0) return seq;
            // Mixed: every other level runs the rings the other way round.
            return seq.Select(l => l.Closed ? l.Reversed() : l.WithPoints(l.Points.AsEnumerable().Reverse().ToList())).ToList();
        }

        void CutSequence(List<Loop> seq, double z, double prev)
        {
            for (var i = 0; i < seq.Count; i++)
            {
                var loop = seq[i];
                // First pass: start nearest the shape's first point (a circle starts at +X, like the reference);
                // afterwards nearest the current position to keep stepovers short.
                if (loop.Closed) loop = cutter.WithRoomForLeads(LoopTools.StartAt(loop, mb.Position?.XY ?? firstPoint));
                double? link = null;
                if (i > 0 && mb.Position is { } q && Math.Abs(q.Z - z) < 1e-9 && Point2.Distance(q.XY, loop.Start) <= maxCross + 1e-9)
                    link = stepFeed;
                cutter.Cut(loop, z, prev, [], link);
            }
        }

        // Without a start point from left to right; with one the pocket nearest to it first, then always the nearest next
        // one (before, only the first ring's start followed the start point, while the leftmost pocket still came first).
        var ordered = op.StartXY is { } startXY ? NearestFirst(regions, startXY) : regions.OrderBy(s => s.Normal[0].Start.X).ToList();
        if (op.CutOrdering.Value == CutOrdering.LevelFirst)
        {
            var prev = ctx.StockSurface;
            for (var li = 0; li < levels.Count; li++)
            {
                foreach (var region in ordered)
                {
                    CutSequence(SequenceFor(region, li), levels[li], prev);
                    mb.Retract();
                }
                prev = levels[li];
            }
        }
        else
        {
            foreach (var region in ordered)
            {
                var prev = ctx.StockSurface;
                for (var li = 0; li < levels.Count; li++)
                {
                    var seq = SequenceFor(region, li);
                    CutSequence(seq, levels[li], prev);
                    // Next level starts at the first (innermost) ring: retract if it's far away.
                    var nextStart = li + 1 < levels.Count ? SequenceFor(region, li + 1)[0].Start : seq[0].Start;
                    if (mb.Position is { } p && Point2.Distance(p.XY, nextStart) > maxCross) mb.Retract();
                    prev = levels[li];
                }
                mb.Retract();
            }
        }
        mb.Retract();
        ProfileGenerator.WarnNoRoom(ctx, cutter);
        ctx.Finish(tp);
    }

    /// <summary>The passes of one pocket region in a fill style (also Draw > Fill Region, as polylines).</summary>
    internal static List<Loop> FillPattern(Shape region, double step, RegionFillStyle style, bool climb = true) => style switch
    {
        RegionFillStyle.HorizontalHatch or RegionFillStyle.VerticalHatch =>
            HatchSequence(region, step, style == RegionFillStyle.VerticalHatch, climb),
        RegionFillStyle.OutsideOffsets when region.Holes.Count > 0 => OutsideOffsetSequence(region, step, climb, 0),
        RegionFillStyle.InsideOffsets when region.Holes.Count > 0 => InsideOffsetSequence(region, step, climb, 0),
        _ => OffsetSequence(region, step, climb),
    };

    /// <summary>
    /// Outside offsets: rings parallel to the outer wall only, moving inwards; the islands are cut around
    /// separately at the end. Cut innermost first, outer wall last.
    /// </summary>
    private static List<Loop> OutsideOffsetSequence(Shape region, double step, bool climb, double wallStep)
    {
        var loops = new List<Loop>();
        var islands = region.Holes.Select(h => Polygons.EnsureOrientation(h, ccw: true)).ToList();
        var rings = new List<List<Path2>>();
        var distance = 0.0;
        for (var k = 0; k < 10000; k++)
        {
            var inset = Polygons.Offset([region.Outer], -distance);
            var clipped = Polygons.Difference(inset, islands);
            if (clipped.Count == 0) break;
            rings.Add(clipped.Where(p => !p.IsClockwise).ToList());
            distance += k == 0 && wallStep > 0 ? wallStep : step;
        }
        rings.Reverse();
        foreach (var ring in rings)
        foreach (var p in ring)
            loops.Add(ToLoop(p, ccw: climb, outside: false));
        foreach (var h in region.Holes) loops.Add(ToLoop(h, ccw: !climb, outside: true));
        return loops;
    }

    /// <summary>
    /// Inside offsets: rings growing outwards from the islands, clipped to the pocket; the outer wall is the
    /// last pass.
    /// </summary>
    private static List<Loop> InsideOffsetSequence(Shape region, double step, bool climb, double wallStep)
    {
        var loops = new List<Loop>();
        var outer = new List<Path2> { Polygons.EnsureOrientation(region.Outer, ccw: true) };
        var islands = region.Holes.Select(h => Polygons.EnsureOrientation(h, ccw: true)).ToList();
        // Islands first (their walls), then growing rings.
        foreach (var h in region.Holes) loops.Add(ToLoop(h, ccw: !climb, outside: true));
        var distance = step;
        // Stop the island rings short of the wall by the finish stepover (or one stepover).
        var wallGap = wallStep > 0 ? wallStep : step;
        var wallInset = Polygons.Offset(outer, -wallGap);
        for (var k = 0; k < 10000; k++)
        {
            var grown = Polygons.Offset(islands, distance);
            var free = Polygons.Difference(wallInset, grown);
            if (free.Count == 0) break;
            var rings = Polygons.Intersection(grown, wallInset);
            foreach (var p in rings.Where(p => !p.IsClockwise)) loops.Add(ToLoop(p, ccw: !climb, outside: true));
            distance += step;
        }
        loops.Add(ToLoop(region.Outer, ccw: climb, outside: false));
        return loops;
    }

    /// <summary>Concentric offsets from the centre outwards; the boundary (first inset) is cut last.</summary>
    /// <param name="sources">Original pocket outlines, for exact snapping of the rings (optional).</param>
    /// <param name="baseOffset">Distance of <paramref name="region"/> from <paramref name="sources"/>.</param>
    internal static List<Loop> OffsetSequence(Shape region, double step, bool climb, double wallStep = 0,
        IReadOnlyList<Path2>? sources = null, double baseOffset = 0, double tolerance = ToolpathGenerator.ChordTolerance)
    {
        var rings = new List<(List<Shape> Shapes, double Offset)> { (new() { region }, baseOffset) };
        var current = new List<Shape> { region };
        var distance = 0.0;
        var previousArea = Math.Abs(region.Outer.SignedArea());
        // Slivers with (almost) no area are not worth a pass.
        var minArea = Math.Max(step * step * 1e-3, 1e-6);
        for (var guard = 0; guard < 10000; guard++)
        {
            // The first ring after the wall uses the finish stepover when one is set.
            var d = guard == 0 && wallStep > 0 ? wallStep : step;
            distance += d;
            // Each ring is offset from the previous one (small offsets are fast; one large offset of a dense
            // outline is quadratic). Simplifying within 1e-5 stops the vertex count from growing ring by ring;
            // the cut geometry is made exact afterwards by OffsetSnapper.
            var next = current.SelectMany(s => Polygons.InsetShape(s, d, tolerance, simplify: tolerance))
                .Where(s => Math.Abs(s.Outer.SignedArea()) > minArea).ToList();
            if (next.Count == 0) break;
            var area = next.Sum(s => Math.Abs(s.Outer.SignedArea()));
            if (area >= previousArea - 1e-9) break;
            previousArea = area;
            rings.Add((next, baseOffset + distance));
            current = next;
        }
        rings.Reverse();
        var loops = new List<Loop>();
        foreach (var (ring, ringOffset) in rings)
        foreach (var shape in ring)
        {
            // Conventional (CW spindle): pocket walls clockwise, island walls counter-clockwise.
            loops.Add(ToLoop(shape.Outer, ccw: climb, outside: false, sources, ringOffset));
            foreach (var h in shape.Holes) loops.Add(ToLoop(h, ccw: !climb, outside: true, sources, ringOffset));
        }
        return loops;
    }

    private static Loop ToLoop(Path2 p, bool ccw, bool outside, IReadOnlyList<Path2>? sources = null, double offset = 0) =>
        new Loop { Points = LoopTools.Clean(p.Flatten()), IsOutside = outside, SnapSources = sources, SnapOffset = offset }.Oriented(ccw);

    /// <summary>Zig-zag hatch lines clipped to the region, followed by a boundary pass.</summary>
    private static List<Loop> HatchSequence(Shape region, double step, bool vertical, bool climb, double wallStep = 0)
    {
        // With a finish stepover the hatch stays that far away from the walls; the wall pass cleans up.
        var hatchArea = wallStep > 0 ? Polygons.InsetShape(region, wallStep) : [region];
        var polys = hatchArea.SelectMany(s => s.AllPaths()).Select(p => p.Flatten()).ToList();
        var bounds = region.Outer.Bounds();
        var loops = new List<Loop>();
        var (min, max) = vertical ? (bounds.Min.X, bounds.Max.X) : (bounds.Min.Y, bounds.Max.Y);
        var flip = false;
        for (var c = min + step / 2; c < max; c += step)
        {
            var xs = new List<double>();
            foreach (var poly in polys)
            {
                for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                {
                    var a = vertical ? new Point2(poly[j].Y, poly[j].X) : poly[j];
                    var b = vertical ? new Point2(poly[i].Y, poly[i].X) : poly[i];
                    if ((a.Y > c) == (b.Y > c)) continue;
                    xs.Add(a.X + (c - a.Y) * (b.X - a.X) / (b.Y - a.Y));
                }
            }
            xs.Sort();
            var segs = new List<(double A, double B)>();
            for (var i = 0; i + 1 < xs.Count; i += 2) segs.Add((xs[i], xs[i + 1]));
            if (flip) segs.Reverse();
            foreach (var (a, b) in segs)
            {
                var (s, e) = flip ? (b, a) : (a, b);
                Point2 P(double v) => vertical ? new Point2(c, v) : new Point2(v, c);
                loops.Add(new Loop { Points = [P(s), P(e)], Closed = false });
            }
            flip = !flip;
        }
        loops.Add(ToLoop(region.Outer, ccw: climb, outside: false));
        foreach (var h in region.Holes) loops.Add(ToLoop(h, ccw: !climb, outside: true));
        return loops;
    }
}

internal static class EngraveGenerator
{
    public static void Generate(GenContext ctx, EngraveOp op, Toolpath tp)
    {
        var mb = new MoveBuilder(tp, ctx.Clearance, ctx.FastPlunge);
        var levels = ctx.Levels(op);
        var paths = ctx.SourcePaths().Select(s => s.Path).Where(p => p.Count >= 2).ToList();
        var start = op.StartXY ?? (paths.Count > 0 ? paths[0].StartPoint.XY : Point2.Zero);
        var remaining = new List<Path2>(paths);
        var pos = start;
        while (remaining.Count > 0)
        {
            var next = remaining.OrderBy(p => Point2.Distance(p.StartPoint.XY, pos)).First();
            remaining.Remove(next);
            var prev = ctx.StockSurface;
            foreach (var z in levels)
            {
                // Engrave adds each point's own Z to the depth (follows 3D lines).
                var startPt = next.StartPoint;
                if (mb.Position is { } p && !p.XY.AlmostEquals(startPt.XY, 1e-7)) mb.Retract();
                mb.MoveToAndPlunge(new Point3(startPt.X, startPt.Y, z + startPt.Z), ctx.PlungeFeed, prev);
                foreach (var seg in next.Segments())
                    mb.Segment(seg, ctx.CutFeed, z);
                prev = z;
            }
            mb.Retract();
            pos = next.EndPoint.XY;
        }
        mb.Retract();
        ctx.Finish(tp);
    }
}

internal static class DrillGenerator
{
    public static void Generate(GenContext ctx, DrillOp op, Toolpath tp)
    {
        var ordered = Holes(ctx, op);
        var mb = new MoveBuilder(tp, ctx.Clearance, ctx.FastPlunge);
        var method = op.DrillingMethod.Value;
        var script = op.CustomScript.Value ?? "";
        if (method == DrillingMethod.CustomScript && string.IsNullOrWhiteSpace(script))
        {
            ctx.Warnings.Add(Tr.F("{0}: Drilling Method is Custom Script, but the Custom Script is empty: no holes.", op.Name));
            ctx.Finish(tp);
            return;
        }
        var retract = op.RetractHeight.State == ParamState.Auto ? ctx.StockSurface + ctx.FastPlunge : op.RetractHeight.Value;
        foreach (var (p, holeDia, z) in ordered)
        {
            var dia = op.HoleDiameter.Value > 0 ? op.HoleDiameter.Value : holeDia;
            if (method is DrillingMethod.SpiralMill_CW or DrillingMethod.SpiralMill_CCW)
                SpiralMill(ctx, op, mb, p, dia, method == DrillingMethod.SpiralMill_CW);
            else
            {
                mb.Rapid(p.ToPoint3(ctx.Clearance));
                var move = Move.Drill(p.ToPoint3(ctx.TargetDepth), ctx.PlungeFeed,
                    new DrillCycle(retract, op.PeckDistance.Value, op.Dwell.Value));
                if (method == DrillingMethod.CustomScript)
                    move = move with { Text = ExpandScript(ctx, op, script, dia, z, retract) };
                tp.Add(move);
            }
        }
        mb.Retract();
        ctx.Finish(tp);
    }

    /// <summary>
    /// The custom drilling script of one hole with the macros of the operation filled in (CamBam's list):
    /// $c clearance plane, $d hole diameter, $f plunge feedrate, $h Z of the drill point, $n tool number, $p dwell,
    /// $q peck distance, $r retract height, $s stock surface, $t tool diameter, $z target depth. $x and $y stay for
    /// the post processor, which knows the output position of the hole (machining origin, nesting copies).
    /// </summary>
    private static string ExpandScript(GenContext ctx, DrillOp op, string script, double holeDiameter, double z, double retract)
    {
        static string N(double v) => Math.Round(v, 6).ToString("0.######", CultureInfo.InvariantCulture);
        return System.Text.RegularExpressions.Regex.Replace(script, @"\$([cdfhnpqrstz])", m => m.Groups[1].Value[0] switch
        {
            'c' => N(ctx.Clearance),
            'd' => N(holeDiameter),
            'f' => N(ctx.PlungeFeed),
            'h' => N(z),
            'n' => op.EffectiveToolNumber(ctx.Doc).ToString(CultureInfo.InvariantCulture),
            'p' => N(op.Dwell.Value),
            'q' => N(op.PeckDistance.Value),
            'r' => N(retract),
            's' => N(ctx.StockSurface),
            't' => N(ctx.ToolDiameter),
            _ => N(ctx.TargetDepth),
        });
    }

    /// <summary>
    /// The holes of an operation (points of point lists, centres and diameters of circles, centres of other shapes),
    /// moved by its transform and ordered nearest-neighbour from its start point. Also for thread milling and tapping.
    /// </summary>
    internal static List<(Point2 P, double Diameter, double Z)> Holes(GenContext ctx, MachineOp op)
    {
        var holes = new List<(Point2 P, double Diameter, double Z)>();
        foreach (var id in op.PrimitiveIds)
        {
            switch (ctx.Doc.FindEntity(id))
            {
                case PointListEntity pl:
                    holes.AddRange(pl.WorldPoints().Select(p => (p.XY, 0.0, p.Z)));
                    break;
                case CircleEntity c:
                    var centre = c.Transform.Transform(c.Center);
                    holes.Add((centre.XY, c.Diameter * c.Transform.ScaleXY, centre.Z));
                    break;
                case { } e:
                    var b = e.Bounds();
                    if (!b.IsEmpty) holes.Add((b.Center.XY, Math.Min(b.Width, b.Height), b.Center.Z));
                    break;
                default:
                    ctx.Warnings.Add(Tr.F("{0}: drawing object {1} not found.", op.Name, id));
                    break;
            }
        }

        var mt = op.MOPTransform.Value;
        if (!mt.IsIdentity) holes = holes.Select(h => (mt.Transform(h.P), h.Diameter, h.Z)).ToList();

        // Nearest-neighbour ordering.
        var ordered = new List<(Point2 P, double Diameter, double Z)>();
        var pos = op.StartXY ?? (holes.Count > 0 ? holes[0].P : Point2.Zero);
        while (holes.Count > 0)
        {
            var next = op.OptimisationMode.Value == OptimisationMode.None ? holes[0] : holes.OrderBy(h => Point2.Distance(h.P, pos)).First();
            holes.Remove(next);
            ordered.Add(next);
            pos = next.P;
        }
        return ordered;
    }

    private static void SpiralMill(GenContext ctx, DrillOp op, MoveBuilder mb, Point2 c, double holeDia, bool clockwise)
    {
        var radius = (holeDia - ctx.ToolDiameter) / 2;
        if (radius <= 1e-6)
        {
            ctx.Warnings.Add(Tr.F("{0}: hole diameter must be larger than the tool for spiral milling.", op.Name));
            return;
        }
        var pitch = op.DepthIncrement.Value > 0 ? op.DepthIncrement.Value : 1;
        var start = c + new Point2(radius, 0);
        var opposite = c - new Point2(radius, 0);
        mb.MoveToAndPlunge(start.ToPoint3(ctx.StockSurface), ctx.PlungeFeed, ctx.StockSurface);
        var z = ctx.StockSurface;
        var feed = ctx.CutFeed;
        while (z > ctx.TargetDepth + 1e-9)
        {
            var zMid = Math.Max(z - pitch / 2, ctx.TargetDepth);
            var zEnd = Math.Max(z - pitch, ctx.TargetDepth);
            mb.Arc(opposite.ToPoint3(zMid), c, clockwise, feed);
            mb.Arc(start.ToPoint3(zEnd), c, clockwise, feed);
            z = zEnd;
        }
        if (op.SpiralFlatBase.Value)
        {
            mb.Arc(opposite.ToPoint3(z), c, clockwise, feed);
            mb.Arc(start.ToPoint3(z), c, clockwise, feed);
        }
        if (op.DrillLeadOut.Value && Math.Abs(op.LeadOutLength.Value) > 1e-9)
        {
            var toward = (c - start).Normalized() * op.LeadOutLength.Value;
            mb.Line((start + toward).ToPoint3(z), feed);
        }
        mb.Retract();
    }
}
