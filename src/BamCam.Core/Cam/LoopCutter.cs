using BamCam.Core.Geometry;

namespace BamCam.Core.Cam;

/// <summary>
/// Holding tab placement on a loop: arc-length interval [Start, End]. A tab across the start of the loop comes as two
/// intervals with the same middle and half length; the middle of one of them then lies outside its interval.
/// </summary>
internal readonly record struct TabInterval(double Start, double End, double Mid, double Half)
{
    public TabInterval(double start, double end) : this(start, end, (start + end) / 2, (end - start) / 2) { }

    public TabInterval Scaled(double f) => new(Start * f, End * f, Mid * f, Half * f);

    /// <summary>The interval on the loop of length <paramref name="length"/> run the other way round.</summary>
    public TabInterval Reversed(double length) => new(length - End, length - Start, length - Mid, Half);
}

/// <summary>
/// Emits the moves for cutting one loop at one depth level, including lead moves and holding tabs.
/// </summary>
internal sealed class LoopCutter(GenContext ctx, MoveBuilder mb)
{
    // Offset points are accurate to ~1e-5 (fine flattening), so arcs can be fitted tightly; OffsetSnapper then
    // makes them exact.
    private const double FitTolerance = 0.003;

    public double TabTop { get; init; } = double.NegativeInfinity;
    public TabStyle TabStyle { get; init; } = TabStyle.Square;
    public LeadMove LeadIn { get; init; } = LeadMove.None;
    public LeadMove LeadOut { get; init; } = LeadMove.None;

    /// <summary>Normal pointing away from the material at the loop start (for tangent leads).</summary>
    public Func<Loop, Point2, Point2>? AwayNormal { get; init; }

    /// <summary>Whether the tool centre may be at a place on a lead arc of a loop; null: everywhere.</summary>
    public Func<Loop, Point2, bool>? Room { get; init; }

    /// <summary>Whether a lead arc had to be left out because there was no room for it anywhere.</summary>
    public bool ArcLeftOut { get; private set; }

    private static double ArcRadius(LeadMove lead) => lead.LeadMoveType == LeadMoveType.Tangent ? Math.Max(0, lead.TangentRadius) : 0;

    private bool Fits(Loop loop, LeadArc arc)
    {
        if (Room == null) return true;
        // A quarter circle, from its start to its end.
        var (a, b) = (arc.Start - arc.Center, arc.End - arc.Center);
        for (var i = 0; i <= 8; i++)
        {
            var angle = Math.PI / 16 * i;
            if (!Room(loop, arc.Center + a * Math.Cos(angle) + b * Math.Sin(angle))) return false;
        }
        return true;
    }

    private bool LeadsFit(Loop loop) =>
        (LeadArcAtStart(loop, LeadIn) is not { } a || Fits(loop, a)) && (LeadArcAtEnd(loop, LeadOut) is not { } b || Fits(loop, b));

    /// <summary>
    /// The closed loop started where its lead arcs have room (<see cref="Room"/>): in an inside corner they would cut into the
    /// wall beside it. The nearest such place along the loop; the loop as it is when they fit already or nowhere. With
    /// <paramref name="bothWays"/> (Mixed milling) they must fit in both directions.
    /// </summary>
    public Loop WithRoomForLeads(Loop loop, bool bothWays = false)
    {
        var (before, after) = (ArcRadius(LeadIn), ArcRadius(LeadOut));
        if (Room == null || AwayNormal == null || !loop.Closed || loop.Points.Count < 3 || (before <= 0 && after <= 0)) return loop;
        if (bothWays) before = after = Math.Max(before, after);
        bool Good(Loop l) => LeadsFit(l) && (!bothWays || LeadsFit(l.Reversed()));
        if (Good(loop)) return loop;

        var pts = loop.Points;
        var n = pts.Count;
        var length = loop.Length;
        // In and out of a corner overcut is no place to start.
        bool TurnsBack(int i) => Point2.Dot((pts[i] - pts[(i + n - 1) % n]).Normalized(), (pts[(i + 1) % n] - pts[i]).Normalized()) < -0.999;
        var places = new List<(double Way, int Edge, double At)>();
        double walked = 0;
        for (var i = 0; i < n; i++)
        {
            var edge = Point2.Distance(pts[i], pts[(i + 1) % n]);
            if (edge > 1e-6 && !TurnsBack(i) && !TurnsBack((i + 1) % n))
                foreach (var at in edge >= before + after ? new[] { before, edge / 2, edge - after } : [0, edge / 2])
                    places.Add((Math.Min(walked + at, length - walked - at), i, at));
            walked += edge;
        }
        foreach (var (_, i, at) in places.OrderBy(p => p.Way).Take(400))
        {
            var (a, b) = (pts[i], pts[(i + 1) % n]);
            var start = a + (b - a).Normalized() * at;
            // At the ends of an edge the vertex itself, without a micro segment beside it.
            var turned = new List<Point2>(n + 1);
            if (Point2.Distance(start, b) > 1e-3 && Point2.Distance(start, a) > 1e-3) turned.Add(start);
            var first = Point2.Distance(start, a) <= 1e-3 ? i : i + 1;
            for (var k = 0; k < n; k++) turned.Add(pts[(first + k) % n]);
            var moved = loop.WithPoints(turned);
            if (Good(moved)) return moved;
        }
        return loop;
    }

    /// <summary>
    /// True when the spiral entry of <paramref name="loop"/> at level <paramref name="z"/> can run straight into
    /// the next level: spiral angle 0 (one helix lap per depth increment, as in CamBam) and a closed loop. Holding
    /// tabs do not stop it: the ramp lifts over them (<see cref="RampOverTabs"/>), the flat lap at the final depth too.
    /// </summary>
    public bool ContinuesAsHelix(Loop loop, double z) =>
        LeadIn.LeadMoveType == LeadMoveType.Spiral && LeadIn.SpiralAngle <= 0.01 && loop.Closed;

    /// <summary>
    /// Cuts <paramref name="loop"/> at <paramref name="z"/>. <paramref name="prevZ"/> is the previous cut level
    /// (or stock surface) used for the rapid-down rule. Linking feed is used when the tool is already close.
    /// With <paramref name="helixContinues"/> a spiral entry ends after its helix lap at <paramref name="z"/>
    /// (no flat lap, no lead out): the next level's lap follows without a step.
    /// </summary>
    public void Cut(Loop loop, double z, double prevZ, IReadOnlyList<TabInterval> tabs, double? linkFeed = null, bool helixContinues = false)
    {
        // Everything on the way into a corner, also spiral entries, tabs and plunges there, stays above the rising line.
        mb.Floor = loop.Rises.Count == 0 ? null : at => RiseAt(loop, at, z);
        CutLap(loop, z, prevZ, tabs, linkFeed, helixContinues);
        mb.Floor = null;
    }

    /// <summary>
    /// The height of a V-cutter on its way from depth <paramref name="z"/> into a corner of <see cref="Loop.Rises"/>: evenly
    /// up to the stock surface, so that it narrows as the corner does. Null beside these ways.
    /// </summary>
    private double? RiseAt(Loop loop, Point2 at, double z)
    {
        foreach (var (from, corner) in loop.Rises)
        {
            var way = corner - from;
            var length = way.Length;
            var along = Point2.Dot(at - from, way) / length;
            if (along < 0.005 || Path2.DistanceToSegment(at, from, corner) > 0.005) continue;
            return z + (ctx.StockSurface - z) * Math.Min(1, along / length);
        }
        return null;
    }

    private void CutLap(Loop loop, double z, double prevZ, IReadOnlyList<TabInterval> tabs, double? linkFeed, bool helixContinues)
    {
        _loop = loop;
        // A loop that starts on a tab is entered at the height of the tab there, not down through it.
        var startZ = z < TabTop - 1e-9 ? HeightAt(0, z, tabs) : z;
        var start = loop.Start.ToPoint3(z);
        var leadInStart = TangentLeadStart(loop, LeadIn);
        // Extend Start: the pass begins this far before its start, straight along its first direction (not with a spiral
        // entry, which ramps along the loop); a lead-in arc leads onto the extension.
        var before = ExtendStart > 1e-9 && LeadIn.LeadMoveType != LeadMoveType.Spiral && loop.Points.Count > 1
            ? (loop.Points[1] - loop.Start).Normalized() * ExtendStart : Point2.Zero;
        var startAt = (loop.Start - before).ToPoint3(z);
        var extended = before != Point2.Zero;

        if (linkFeed is { } lf && mb.Position is { } pos && Math.Abs(pos.Z - z) < 1e-9)
        {
            // Stepover move at the current level.
            mb.Line(startAt, lf);
            if (extended) mb.Line(start, ctx.CutFeed);
        }
        else if (leadInStart is { } ls && LeadIn.LeadMoveType == LeadMoveType.Tangent)
        {
            var enterZ = extended ? z : startZ;
            mb.MoveToAndPlunge((ls.Start - before).ToPoint3(enterZ), ctx.PlungeFeed, prevZ);
            var feed = LeadIn.LeadMoveFeedrate > 0 ? LeadIn.LeadMoveFeedrate : ctx.CutFeed;
            mb.Arc(startAt with { Z = enterZ }, ls.Center - before, ls.Clockwise, feed);
            if (extended) mb.Line(start, ctx.CutFeed);
        }
        else if (extended)
        {
            mb.MoveToAndPlunge(startAt, ctx.PlungeFeed, prevZ);
            mb.Line(start, ctx.CutFeed);
        }
        else if (LeadIn.LeadMoveType == LeadMoveType.Spiral && loop.Closed && z < prevZ - 1e-9)
        {
            var overTabs = tabs.Count > 0 && z < TabTop - 1e-9;
            // A loop that starts on a tab is entered no lower than the top of the tab.
            var startOnTab = overTabs && tabs.Any(t => t.Start < 1e-9 || t.End > loop.Length - 1e-9);
            var entry = startOnTab ? Math.Max(prevZ, TabTop) : prevZ;
            mb.MoveToAndPlunge(loop.Start.ToPoint3(entry), ctx.PlungeFeed, entry);
            if (overTabs) RampOverTabs(loop, prevZ, z, tabs);
            else Ramp(loop, prevZ, z);
            if (helixContinues) return;
        }
        else if (LeadIn.LeadMoveType == LeadMoveType.Spiral && !loop.Closed && loop.Points.Count > 1 && z < prevZ - 1e-9)
        {
            RampOpen(loop, prevZ, z);
        }
        else
        {
            mb.MoveToAndPlunge(start with { Z = startZ }, ctx.PlungeFeed, prevZ);
        }

        FollowWithTabs(loop, z, prevZ, z < TabTop - 1e-9 ? tabs : []);

        // Extend End: on beyond the end, straight along the last direction, then the lead-out arc from there.
        var after = Point2.Zero;
        if (ExtendEnd > 1e-9 && loop.Points.Count > 1)
        {
            var prev = loop.Closed ? loop.Points[^1] : loop.Points[^2];
            after = (loop.End - prev).Normalized() * ExtendEnd;
            mb.Line((loop.End + after).ToPoint3(z), ctx.CutFeed);
        }
        var leadOut = TangentLeadEnd(loop, LeadOut);
        if (leadOut is { } lo && LeadOut.LeadMoveType == LeadMoveType.Tangent)
        {
            var feed = LeadOut.LeadMoveFeedrate > 0 ? LeadOut.LeadMoveFeedrate : ctx.CutFeed;
            mb.Arc((lo.End + after).ToPoint3(z), lo.Center + after, lo.Clockwise, feed);
        }
    }

    /// <summary>Length of the straight extension before each pass (0: none).</summary>
    public double ExtendStart { get; init; }

    /// <summary>Length of the straight extension after each pass (0: none).</summary>
    public double ExtendEnd { get; init; }

    /// <summary>
    /// Ramped entry on an open path, as the reference output: enter at the ramp length along the path (its far end
    /// for angle 0) and descend backwards to the start; the pass itself then cuts forwards at depth.
    /// </summary>
    private void RampOpen(Loop loop, double fromZ, double toZ)
    {
        _loop = loop;
        var segments = Fitted(loop.Points).Segments().ToList();
        var total = segments.Sum(s => s.Length);
        if (total < 1e-9) return;
        var angle = LeadIn.SpiralAngle;
        var rampLen = Math.Min(angle > 0.01 ? (fromZ - toZ) / Math.Tan(Angles.ToRadians(angle)) : total, total);
        var feed = LeadIn.LeadMoveFeedrate > 0 ? LeadIn.LeadMoveFeedrate : ctx.CutFeed;

        var ramp = new List<Segment>();
        double along = 0;
        foreach (var seg in segments)
        {
            if (along + seg.Length < rampLen - 1e-9)
            {
                ramp.Add(seg);
                along += seg.Length;
                continue;
            }
            ramp.Add(Split(seg, seg.Length < 1e-12 ? 1 : (rampLen - along) / seg.Length).First);
            break;
        }

        mb.MoveToAndPlunge(ramp[^1].End.XY.ToPoint3(fromZ), ctx.PlungeFeed, fromZ);
        double walked = 0;
        for (var i = ramp.Count - 1; i >= 0; i--)
        {
            walked += ramp[i].Length;
            var z = fromZ - (fromZ - toZ) * Math.Min(walked, rampLen) / rampLen;
            mb.Segment(new Segment(ramp[i].End, ramp[i].Start with { Z = z }, -ramp[i].Bulge), feed);
        }
    }

    /// <summary>Spiral (ramped) entry along the loop from <paramref name="fromZ"/> down to <paramref name="toZ"/>.</summary>
    private void Ramp(Loop loop, double fromZ, double toZ)
    {
        var len = loop.Length;
        if (len < 1e-9) return;
        var angle = LeadIn.SpiralAngle;
        var feed = LeadIn.LeadMoveFeedrate > 0 ? LeadIn.LeadMoveFeedrate : ctx.CutFeed;
        _loop = loop;
        // Ramp along the fitted (exact) geometry: lines and helical arcs, not the dense polygon.
        var segments = Fitted(new List<Point2>(loop.Points) { loop.Points[0] }).Segments().ToList();
        if (segments.Count == 0) return;
        // Angle 0: exactly one lap of the fitted geometry (slightly longer than the polygon), so depth is reached at the start point.
        var rampLen = angle > 0.01 ? (fromZ - toZ) / Math.Tan(Angles.ToRadians(angle)) : segments.Sum(s => s.Length);
        double s = 0;
        double ZAt(double dist) => fromZ - (fromZ - toZ) * Math.Min(dist, rampLen) / rampLen;
        for (var guard = 0; guard < 10000; guard++)
        {
            foreach (var seg in segments)
            {
                var segLen = seg.Length;
                if (s + segLen < rampLen - 1e-9)
                {
                    s += segLen;
                    mb.Segment(seg with { End = seg.End with { Z = ZAt(s) } }, feed);
                    continue;
                }
                // The ramp reaches depth inside this segment: split it there, then finish the lap at depth.
                var t = segLen < 1e-12 ? 1 : (rampLen - s) / segLen;
                var (first, rest) = Split(seg, t);
                mb.Segment(first with { End = first.End with { Z = toZ } }, feed);
                if (rest is { } r) mb.Segment(r with { End = r.End with { Z = toZ } }, ctx.CutFeed);
                var idx = segments.IndexOf(seg);
                for (var k = idx + 1; k < segments.Count; k++)
                    mb.Segment(segments[k] with { End = segments[k].End with { Z = toZ } }, ctx.CutFeed);
                return;
            }
        }
    }

    /// <summary>
    /// The spiral entry of a loop with holding tabs that ramps below their top: along the fitted geometry of the loop
    /// (lines and arcs, as <see cref="Ramp"/>), lifted to the top of each tab where it passes one (straight up before
    /// it, down again after it; a triangle tab along its flanks), as the flat laps do. Like <see cref="Ramp"/> it ends at the start of the loop, the
    /// rest of the lap after the ramp at depth.
    /// </summary>
    private void RampOverTabs(Loop loop, double fromZ, double toZ, IReadOnlyList<TabInterval> tabs)
    {
        var polygonLen = loop.Length;
        if (polygonLen < 1e-9) return;
        _loop = loop;
        var segments = Fitted(new List<Point2>(loop.Points) { loop.Points[0] }).Segments().ToList();
        var len = segments.Sum(s => s.Length);
        if (segments.Count == 0 || len < 1e-9) return;
        // The tabs are placed along the polygon; the fitted geometry is a little longer: scale them onto it.
        var scale = len / polygonLen;
        var scaled = tabs.Select(t => t.Scaled(scale)).ToList();
        var angle = LeadIn.SpiralAngle;
        var rampFeed = LeadIn.LeadMoveFeedrate > 0 ? LeadIn.LeadMoveFeedrate : ctx.CutFeed;
        var rampLen = angle > 0.01 ? (fromZ - toZ) / Math.Tan(Angles.ToRadians(angle)) : len;
        double RampZ(double s) => fromZ - (fromZ - toZ) * Math.Min(s, rampLen) / rampLen;
        TabInterval? TabAt(double s)
        {
            var m = s - Math.Floor(s / len) * len;
            foreach (var t in scaled)
                if (m > t.Start + 1e-9 && m < t.End - 1e-9) return t;
            return null;
        }
        // Over a tab: along its top, or up and down the flanks of a triangle, from the ramp to the top and back to it.
        double TabZ(double s, TabInterval t, double lapStart)
        {
            if (TabStyle != TabStyle.Triangle) return Math.Max(RampZ(s), TabTop);
            var mid = lapStart + t.Mid;
            var foot = RampZ(Math.Max(0, s < mid ? mid - t.Half : mid + t.Half));
            var peak = Math.Max(RampZ(Math.Max(0, mid)), TabTop);
            return peak + (foot - peak) * Math.Clamp(Math.Abs(s - mid) / t.Half, 0, 1);
        }
        // Whole laps until the ramp has reached the depth, so that it ends at the start of the loop.
        var laps = Math.Max(1, (int)Math.Ceiling(rampLen / len - 1e-9));
        var z = mb.Position?.Z ?? fromZ;
        double walked = 0;
        for (var lap = 0; lap < laps; lap++)
        {
            foreach (var seg in segments)
            {
                var segLen = seg.Length;
                if (segLen < 1e-12) continue;
                // Pieces between the ends of the tabs and the end of the ramp.
                var cuts = new List<double> { walked, walked + segLen };
                foreach (var t in scaled)
                    foreach (var edge in TabStyle == TabStyle.Triangle ? new[] { t.Start, t.Mid, t.End } : [t.Start, t.End])
                    {
                        var at = lap * len + edge;
                        if (at > walked + 1e-9 && at < walked + segLen - 1e-9) cuts.Add(at);
                    }
                if (rampLen > walked + 1e-9 && rampLen < walked + segLen - 1e-9) cuts.Add(rampLen);
                cuts.Sort();
                for (var k = 1; k < cuts.Count; k++)
                {
                    var s0 = cuts[k - 1];
                    var s1 = cuts[k];
                    if (s1 - s0 < 1e-12) continue;
                    var tab = TabAt((s0 + s1) / 2);
                    var z0 = tab is { } t0 ? TabZ(s0, t0, lap * len) : RampZ(s0);
                    var z1 = tab is { } t1 ? TabZ(s1, t1, lap * len) : RampZ(s1);
                    var piece = Piece(seg, (s0 - walked) / segLen, (s1 - walked) / segLen);
                    var p0 = piece.Start.XY;
                    // Straight up onto a tab, straight down after it.
                    if (z0 > z + 1e-9) mb.Rapid(p0.ToPoint3(z0));
                    else if (z0 < z - 1e-9) mb.Line(p0.ToPoint3(z0), ctx.PlungeFeed);
                    mb.Segment(piece with { Start = piece.Start with { Z = z0 }, End = piece.End with { Z = z1 } },
                        s0 < rampLen - 1e-9 ? rampFeed : ctx.CutFeed);
                    z = z1;
                }
                walked += segLen;
            }
        }
    }

    /// <summary>The part of a line or arc segment between the fractions <paramref name="t0"/> and <paramref name="t1"/> of its length.</summary>
    private static Segment Piece(Segment seg, double t0, double t1)
    {
        var tail = t1 < 1 - 1e-12 ? Split(seg, t1).First : seg;
        if (t0 <= 1e-12) return tail;
        return Split(tail, t0 / t1).Remainder ?? tail;
    }

    /// <summary>Splits a line or arc segment at fraction <paramref name="t"/> of its length.</summary>
    private static (Segment First, Segment? Remainder) Split(Segment seg, double t)
    {
        if (t >= 1 - 1e-12) return (seg, null);
        if (!seg.IsArc)
        {
            var p = seg.Start + (seg.End - seg.Start) * t;
            return (new Segment(seg.Start, p, 0), new Segment(p, seg.End, 0));
        }
        var arc = seg.ToArc();
        var mid = arc.PointAt(t).ToPoint3(seg.Start.Z + (seg.End.Z - seg.Start.Z) * t);
        return (new Segment(seg.Start, mid, Math.Tan(arc.Sweep * t / 4)), new Segment(mid, seg.End, Math.Tan(arc.Sweep * (1 - t) / 4)));
    }

    private readonly record struct LeadArc(Point2 Start, Point2 End, Point2 Center, bool Clockwise);

    /// <summary>The lead-in arc, or null when there is none or no room for it: then the tool goes straight down.</summary>
    private LeadArc? TangentLeadStart(Loop loop, LeadMove lead) => WithRoom(loop, LeadArcAtStart(loop, lead));

    private LeadArc? TangentLeadEnd(Loop loop, LeadMove lead) => WithRoom(loop, LeadArcAtEnd(loop, lead));

    private LeadArc? WithRoom(Loop loop, LeadArc? arc)
    {
        if (arc is not { } a || Fits(loop, a)) return arc;
        ArcLeftOut = true;
        return null;
    }

    private LeadArc? LeadArcAtStart(Loop loop, LeadMove lead)
    {
        if (lead.LeadMoveType != LeadMoveType.Tangent || lead.TangentRadius <= 0 || loop.Points.Count < 2 || AwayNormal == null) return null;
        var p = loop.Start;
        var t = (loop.Points[1] - p).Normalized();
        var n = AwayNormal(loop, t);
        var r = lead.TangentRadius;
        var c = p + n * r;
        var s = c - t * r;
        var clockwise = Point2.Cross(s - c, p - c) < 0;
        return new LeadArc(s, p, c, clockwise);
    }

    private LeadArc? LeadArcAtEnd(Loop loop, LeadMove lead)
    {
        if (lead.LeadMoveType != LeadMoveType.Tangent || lead.TangentRadius <= 0 || loop.Points.Count < 2 || AwayNormal == null) return null;
        var p = loop.End;
        var prev = loop.Closed ? loop.Points[^1] : loop.Points[^2];
        var t = (p - prev).Normalized();
        var n = AwayNormal(loop, t);
        var r = lead.TangentRadius;
        var c = p + n * r;
        var e = c + t * r;
        var clockwise = Point2.Cross(p - c, e - c) < 0;
        return new LeadArc(p, e, c, clockwise);
    }

    /// <summary>The height of a flat lap at depth <paramref name="z"/> at the distance <paramref name="s"/> along the loop: over a tab its top or flank.</summary>
    private double HeightAt(double s, double z, IReadOnlyList<TabInterval> tabs)
    {
        foreach (var t in tabs)
        {
            if (s < t.Start - 1e-9 || s > t.End + 1e-9) continue;
            if (TabStyle != TabStyle.Triangle) return TabTop;
            return z + (TabTop - z) * Math.Clamp(1 - Math.Abs(s - t.Mid) / t.Half, 0, 1);
        }
        return z;
    }

    /// <summary>Follows the loop from its start, lifting over holding tabs.</summary>
    private void FollowWithTabs(Loop loop, double z, double prevZ, IReadOnlyList<TabInterval> tabs)
    {
        var pts = new List<Point2>(loop.Points);
        if (loop.Closed) pts.Add(pts[0]);

        if (tabs.Count == 0)
        {
            EmitRun(pts, z);
            return;
        }

        // Build a list of (point, z) samples with breaks at tab boundaries.
        var samples = new List<(Point2 P, double Z)>();
        var sorted = tabs.OrderBy(t => t.Start).ToList();
        double ZAt(double s) => HeightAt(s, z, sorted);

        double acc = 0;
        samples.Add((pts[0], ZAt(0)));
        for (var i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            var len = Point2.Distance(a, b);
            if (len < 1e-12) continue;
            var cuts = new List<double>();
            foreach (var t in sorted)
            {
                foreach (var s in TabStyle == TabStyle.Triangle ? new[] { t.Start, t.Mid, t.End } : [t.Start, t.End])
                    if (s > acc + 1e-9 && s < acc + len - 1e-9) cuts.Add(s);
            }
            cuts.Sort();
            foreach (var s in cuts)
            {
                var p = Point2.Lerp(a, b, (s - acc) / len);
                if (TabStyle == TabStyle.Triangle)
                {
                    samples.Add((p, ZAt(s)));
                }
                else
                {
                    // Square tab boundary: vertical step.
                    var inside = sorted.Any(t => Math.Abs(t.Start - s) < 1e-9);
                    samples.Add((p, inside ? z : TabTop));
                    samples.Add((p, inside ? TabTop : z));
                }
            }
            acc += len;
            samples.Add((b, ZAt(acc)));
        }

        // Emit: runs of constant Z are arc-fitted; vertical steps become rapid-up / plunge-down. The flanks of a
        // triangle tab (Z rising or falling evenly) are arc-fitted too, as lines and helical arcs.
        var run = new List<Point2> { samples[0].P };
        var runZ = samples[0].Z;
        List<Point2>? slope = null;
        double slopeZ0 = 0;
        var slopeSign = 0;
        void FlushSlope()
        {
            if (slope == null) return;
            EmitSloped(slope, slopeZ0, runZ);
            slope = null;
            slopeSign = 0;
        }
        for (var i = 1; i < samples.Count; i++)
        {
            var (p, sz) = samples[i];
            var samePos = p.AlmostEquals(samples[i - 1].P, 1e-9);
            if (samePos && Math.Abs(sz - runZ) > 1e-9)
            {
                FlushSlope();
                EmitRun(run, runZ);
                if (sz > runZ) mb.Rapid(p.ToPoint3(sz));
                else mb.PlungeTo(sz, ctx.PlungeFeed, prevZ);
                run = [p];
                runZ = sz;
            }
            else if (Math.Abs(sz - runZ) > 1e-9)
            {
                // Sloped (triangle tab) segment: one flank collects its points.
                var sign = Math.Sign(sz - runZ);
                if (slope == null || sign != slopeSign)
                {
                    FlushSlope();
                    EmitRun(run, runZ);
                    slope = [samples[i - 1].P];
                    slopeZ0 = runZ;
                    slopeSign = sign;
                }
                slope.Add(p);
                run = [p];
                runZ = sz;
            }
            else
            {
                FlushSlope();
                run.Add(p);
            }
        }
        FlushSlope();
        EmitRun(run, runZ);
    }

    /// <summary>A run whose Z goes evenly from <paramref name="z0"/> to <paramref name="z1"/> along it, arc-fitted.</summary>
    private void EmitSloped(List<Point2> run, double z0, double z1)
    {
        if (run.Count < 2) return;
        var segments = Fitted(run).Segments().ToList();
        var total = segments.Sum(s => s.Length);
        double walked = 0;
        foreach (var seg in segments)
        {
            walked += seg.Length;
            var z = total < 1e-12 ? z1 : z0 + (z1 - z0) * walked / total;
            mb.Segment(seg with { End = seg.End with { Z = z } }, ctx.CutFeed);
        }
    }

    private Loop? _loop;
    private readonly Dictionary<(Point2, Point2, Point2, Point2, int, double), (Point2[] Run, Path2 Fit)> _fitCache = [];

    private void EmitRun(List<Point2> run, double z)
    {
        if (run.Count < 2) return;
        mb.Follow(Fitted(run).WithZ(z), ctx.CutFeed);
    }

    /// <summary>
    /// Arc-fitted and snapped run at Z = 0. The same loop is cut at every level with the same start: cached. The key only
    /// finds a candidate, all its points are compared: the outlines of two water levels can agree in both ends and in the
    /// number of points but not between them, and the lower level then ran along the upper outline, into the model.
    /// </summary>
    private Path2 Fitted(List<Point2> run)
    {
        var key = (run[0], run[1], run[^2], run[^1], run.Count, _loop?.SnapOffset ?? 0);
        if (_fitCache.TryGetValue(key, out var known) && known.Run.AsSpan().SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(run))) return known.Fit;
        var flat = ArcFitter.Fit(Path2.FromPoints(run, closed: false, 0), FitTolerance);
        if (_loop?.SnapSources is { Count: > 0 } sources) flat = OffsetSnapper.Snap(flat, sources, _loop.SnapOffset);
        _fitCache[key] = ([.. run], flat);
        return flat;
    }
}
