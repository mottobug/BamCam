using BamCam.Core.Geometry;

namespace BamCam.Core.Cam;

public enum MoveKind { Rapid, Feed, ArcCW, ArcCCW, Dwell, Comment, DrillCycle, ThreadCycle, CutterComp, Torch }

/// <summary>Plasma torch commands, see <see cref="Move.TorchSwitch"/> and <see cref="Move.TorchProbe"/>.</summary>
public enum TorchAction { On, Off, ThcOn, ThcOff, Probe }

/// <summary>Side of the machine's tool radius compensation (G41 left, G42 right, G40 off).</summary>
public enum CutterSide { Off, Left, Right }

/// <summary>
/// Threading cycle (turning). The tool stands at the drive line (start Z, drive radius) before the move;
/// <see cref="Move.To"/> is the thread root at the end of the thread. Radial values are radii.
/// </summary>
/// <param name="Pitch">Distance per spindle turn.</param>
/// <param name="PeakOffset">Thread peak (major radius external, bore internal) minus the drive radius (negative external).</param>
/// <param name="FirstCut">Depth of the first pass.</param>
/// <param name="Depth">Full thread depth from the peak.</param>
/// <param name="Degression">Depth degression (1 = equal depth per pass, 2 = equal area).</param>
/// <param name="InfeedAngle">Compound infeed angle in degrees.</param>
/// <param name="SpringPasses">Extra passes at full depth.</param>
public readonly record struct ThreadCycle(double Pitch, double PeakOffset, double FirstCut, double Depth, double Degression,
    double InfeedAngle, int SpringPasses);

/// <summary>Canned drilling cycle parameters (G81/G82/G83; G84 tapping when <paramref name="TapPitch"/> is set).</summary>
public readonly record struct DrillCycle(double RetractZ, double Peck, double Dwell, double TapPitch = 0)
{
    /// <summary>The depths a drill with pecks stops at, counted from the retract height as the G83 cycle does, the bottom last; none without pecks.</summary>
    public IEnumerable<double> PeckDepths(double bottom)
    {
        if (Peck <= 1e-9 || RetractZ <= bottom) yield break;
        for (var i = 1; RetractZ - i * Peck > bottom + 1e-9; i++) yield return RetractZ - i * Peck;
        yield return bottom;
    }
}

/// <summary>
/// One machine move. For arcs, <see cref="Center"/> is the arc centre (absolute XY) and the
/// move ends at <see cref="To"/>; Z may change linearly (helix). For drill cycles, <see cref="To"/>
/// is the hole bottom. A feed per turn of the spindle is in <c>PerRevolution</c>, <c>Feed</c> then is the same per minute.
/// </summary>
public readonly record struct Move(MoveKind Kind, Point3 To, double Feed = 0, Point2 Center = default,
    string? Text = null, double Seconds = 0, DrillCycle Cycle = default, ThreadCycle Thread = default,
    CutterSide Side = CutterSide.Off, IReadOnlyList<Move>? Programmed = null, TorchAction Torch = TorchAction.On,
    double ProbeZ = 0, double PerRevolution = 0)
{
    public static Move Rapid(Point3 to) => new(MoveKind.Rapid, to);
    public static Move Line(Point3 to, double feed) => new(MoveKind.Feed, to, feed);
    public static Move Arc(Point3 to, Point2 center, bool clockwise, double feed) =>
        new(clockwise ? MoveKind.ArcCW : MoveKind.ArcCCW, to, feed, center);
    public static Move Note(string text) => new(MoveKind.Comment, default, Text: text);
    public static Move Drill(Point3 bottom, double feed, DrillCycle cycle) =>
        new(MoveKind.DrillCycle, bottom, feed, Cycle: cycle);
    public static Move ThreadCut(Point3 rootAtEnd, ThreadCycle cycle) =>
        new(MoveKind.ThreadCycle, rootAtEnd, Thread: cycle);

    /// <summary>
    /// Switches the machine's tool radius compensation on. The moves up to the matching <see cref="CompOff"/> are the
    /// computed tool path (display, simulation); the post processor outputs <paramref name="programmed"/> instead:
    /// the same cut on the part contour, which the control offsets by the radius of its tool table.
    /// </summary>
    public static Move CompOn(CutterSide side, IReadOnlyList<Move> programmed) =>
        new(MoveKind.CutterComp, default, Side: side, Programmed: programmed);

    public static Move CompOff() => new(MoveKind.CutterComp, default, Side: CutterSide.Off);

    /// <summary>Switches the plasma torch or its height control; for <see cref="TorchAction.On"/> with the pierce delay in seconds.</summary>
    public static Move TorchSwitch(TorchAction action, double pierceDelay = 0) =>
        new(MoveKind.Torch, default, Torch: action, Seconds: pierceDelay);

    /// <summary>
    /// Probes the material surface straight down, at most to <paramref name="lowest"/>, until the torch switch triggers;
    /// the control then takes the current Z as <paramref name="zAtTrigger"/>.
    /// </summary>
    public static Move TorchProbe(Point3 lowest, double feed, double zAtTrigger) =>
        new(MoveKind.Torch, lowest, feed, Torch: TorchAction.Probe, ProbeZ: zAtTrigger);

    public bool IsArc => Kind is MoveKind.ArcCW or MoveKind.ArcCCW;
    public bool IsMotion => Kind is MoveKind.Rapid or MoveKind.Feed or MoveKind.ArcCW or MoveKind.ArcCCW;
}

/// <summary>One continuous cut of a toolpath (with the rapids leading to it), see <see cref="Toolpath.Paths"/>.</summary>
public sealed class ToolpathPath
{
    /// <summary>Position within its toolpath (0-based).</summary>
    public int Index { get; init; }

    /// <summary>Depth level of the cut (lowest horizontal cutting Z).</summary>
    public double Z { get; set; } = double.PositiveInfinity;

    internal bool HasLevel { get; set; }

    public List<(Point3 From, Point3 To, MoveKind Kind)> Segments { get; } = [];
}

/// <summary>Moves generated by one machining operation (already ordered, ready to post).</summary>
public sealed class Toolpath
{
    public List<Move> Moves { get; } = [];

    /// <summary>Cut outlines at the final depth, for display of cut widths (optional).</summary>
    public List<Path2> CutWidthOutlines { get; } = [];

    public Point3? StartPosition { get; set; }

    public List<string> Warnings { get; } = [];

    /// <summary>Turning: the end face that the passes were left out for; the toolpath is out of date when it changes.</summary>
    public FacedEnd? FacedEnd { get; set; }

    /// <summary>Holding tabs applied by the generator (profiles only), for display and editing.</summary>
    public List<HoldingTab> TabPlacements { get; } = [];

    /// <summary>Corners that a V-cutter reaches at the stock surface, narrowing on the way there (Corner Overcut), for display.</summary>
    public List<Point2> SharpCorners { get; } = [];

    public void Add(Move m) => Moves.Add(m);

    /// <summary>
    /// Splits the display segments into separate paths in execution order, as stepped through by the
    /// toolpath view filter. A new path starts at each rapid-to-cut transition and wherever the cut
    /// goes below the depth level of the current path (the next Z level of a depth-first profile).
    /// Rapids belong to the path they lead to.
    /// </summary>
    public List<ToolpathPath> Paths(double tolerance = 0.01)
    {
        var result = new List<ToolpathPath>();
        var segments = DisplaySegments(tolerance).ToList();
        // Rapids that stay at or below the highest cutting Z (e.g. hops over holding tabs) don't end a path.
        var maxCutZ = segments.Where(s => s.Kind != MoveKind.Rapid).Select(s => Math.Max(s.From.Z, s.To.Z)).DefaultIfEmpty(0).Max();
        ToolpathPath? current = null;
        var pendingRapids = new List<(Point3, Point3, MoveKind)>();
        var lastWasRapid = true;
        foreach (var seg in segments)
        {
            var (from, to, kind) = seg;
            if (kind == MoveKind.Rapid)
            {
                pendingRapids.Add(seg);
                if (Math.Max(from.Z, to.Z) > maxCutZ + 1e-6) lastWasRapid = true;
                continue;
            }
            var horizontal = Math.Abs(to.Z - from.Z) < 1e-6;
            var deeper = current is { HasLevel: true } && to.Z < current.Z - 1e-6;
            if (current == null || lastWasRapid || deeper)
            {
                current = new ToolpathPath { Index = result.Count };
                result.Add(current);
            }
            current.Segments.AddRange(pendingRapids);
            pendingRapids.Clear();
            current.Segments.Add(seg);
            if (horizontal) current.Z = current.HasLevel ? Math.Min(current.Z, to.Z) : to.Z;
            else if (!current.HasLevel) current.Z = Math.Min(current.Z, to.Z);
            current.HasLevel |= horizontal;
            lastWasRapid = false;
        }
        if (current != null) current.Segments.AddRange(pendingRapids);
        foreach (var p in result)
            if (!p.HasLevel) p.Z = p.Segments.Where(s => s.Kind != MoveKind.Rapid).Select(s => Math.Min(s.From.Z, s.To.Z)).DefaultIfEmpty(0).Min();
        return result;
    }

    /// <summary>
    /// Removes final rapid moves that only lift the tool: the post processor retracts at the start of
    /// the next operation and in the file footer, which mirrors CamBam's output.
    /// </summary>
    public void TrimTrailingRetracts()
    {
        while (Moves.Count >= 2 && Moves[^1].Kind == MoveKind.Rapid)
        {
            var prev = Moves[^2];
            if (!prev.IsMotion || !prev.To.XY.AlmostEquals(Moves[^1].To.XY, 1e-9) || Moves[^1].To.Z < prev.To.Z) break;
            Moves.RemoveAt(Moves.Count - 1);
        }
    }

    /// <summary>Last commanded position, if any motion exists.</summary>
    public Point3? LastPosition
    {
        get
        {
            for (var i = Moves.Count - 1; i >= 0; i--)
                if (Moves[i].IsMotion) return Moves[i].To;
            return StartPosition;
        }
    }

    public BoundingBox Bounds()
    {
        var b = BoundingBox.Empty;
        foreach (var m in Moves)
            if (m.IsMotion) b = b.Include(m.To);
        return b;
    }

    /// <summary>Rapid rate in units per minute taken for machining times: machines differ, this is a usual value.</summary>
    public const double DefaultRapidRate = 5000;

    /// <summary>
    /// Approximate machining time in seconds (rapids at <paramref name="rapidRate"/> units/min, threading cycles at
    /// <paramref name="spindleSpeed"/> rpm).
    /// </summary>
    public double EstimateSeconds(double rapidRate = DefaultRapidRate, double spindleSpeed = 0)
    {
        Point3? pos = StartPosition ?? Point3.Zero;
        double t = 0;
        foreach (var m in Moves)
        {
            t += MoveSeconds(pos, m, spindleSpeed, rapidRate);
            pos = PositionAfter(pos, m);
        }
        return t;
    }

    /// <summary>Where the tool stands after a move that started at <paramref name="from"/> (cycles end where they began, above the hole).</summary>
    public static Point3? PositionAfter(Point3? from, Move m) => m.Kind switch
    {
        _ when m.IsMotion => m.To,
        MoveKind.DrillCycle => from is { } p ? p with { X = m.To.X, Y = m.To.Y } : m.To with { Z = m.Cycle.RetractZ },
        _ => from,
    };

    /// <summary>
    /// Approximate time in seconds of one move starting at <paramref name="from"/>: its length at its feed (rapids at
    /// <paramref name="rapidRate"/> units/min), dwells and pierce delays as they are, drilling cycles with their pecks
    /// and threading cycles with all their passes at <paramref name="spindleSpeed"/> rpm. 0 when the start is not known.
    /// </summary>
    public static double MoveSeconds(Point3? from, Move m, double spindleSpeed = 0, double rapidRate = DefaultRapidRate)
    {
        rapidRate = Math.Max(rapidRate, 1e-6);
        if (m.IsMotion)
            return from is { } p ? MoveLength(p, m) / (m.Kind == MoveKind.Rapid ? rapidRate : Math.Max(m.Feed, 1e-6)) * 60 : 0;
        switch (m.Kind)
        {
            case MoveKind.DrillCycle:
            {
                var c = m.Cycle;
                var start = from ?? m.To with { Z = c.RetractZ };
                var depth = Math.Max(0, c.RetractZ - m.To.Z);
                var feed = Math.Max(m.Feed, 1e-6);
                // Over the hole and down to the retract height, then back up at the end.
                var rapid = Point2.Distance(start.XY, m.To.XY) + 2 * Math.Abs(start.Z - c.RetractZ);
                double cut;
                if (c.TapPitch > 0) cut = 2 * depth / feed * 60; // in and back out at the feed
                else
                {
                    cut = depth / feed * 60;
                    // Out of the hole after each peck and back down, about the depth each time.
                    rapid += depth * (c.Peck > 0 ? Math.Max(1, Math.Ceiling(depth / c.Peck)) : 1);
                }
                return cut + rapid / rapidRate * 60 + c.Dwell;
            }
            case MoveKind.ThreadCycle:
            {
                if (from is not { } drive || spindleSpeed <= 0) return 0;
                var tc = m.Thread;
                var length = Math.Abs(m.To.X - drive.X);
                var pass = length / Math.Max(tc.Pitch * spindleSpeed, 1e-6) * 60
                           + (length + 2 * (Math.Abs(tc.PeakOffset) + tc.Depth)) / rapidRate * 60;
                return ThreadPasses(tc) * pass;
            }
            default:
                return m.Seconds;
        }
    }

    /// <summary>Number of passes of a threading cycle, as the post processor writes them.</summary>
    public static int ThreadPasses(ThreadCycle tc)
    {
        var n = 1;
        if (tc.FirstCut > 0)
            while (n < 1000 && tc.FirstCut * Math.Pow(n, 1 / Math.Max(1, tc.Degression)) < tc.Depth - 1e-9) n++;
        return n + Math.Max(0, tc.SpringPasses);
    }

    public static double MoveLength(Point3 from, Move m)
    {
        if (!m.IsArc) return Point3.Distance(from, m.To);
        var r = Point2.Distance(from.XY, m.Center);
        var a0 = (from.XY - m.Center).Angle;
        var a1 = (m.To.XY - m.Center).Angle;
        var sweep = m.Kind == MoveKind.ArcCCW ? Angles.Normalize(a1 - a0) : Angles.Normalize(a0 - a1);
        if (sweep < Tolerance.Epsilon) sweep = Angles.TwoPi;
        var xy = sweep * r;
        var dz = m.To.Z - from.Z;
        return Math.Sqrt(xy * xy + dz * dz);
    }

    /// <summary>Points along the path for display (arcs flattened).</summary>
    public IEnumerable<(Point3 From, Point3 To, MoveKind Kind)> DisplaySegments(double tolerance = 0.01)
    {
        Point3? pos = StartPosition;
        foreach (var m in Moves)
        {
            if (m.Kind == MoveKind.ThreadCycle)
            {
                // Shown as the final pass: from the start position down to the root, along the thread, back out.
                if (pos is { } d)
                {
                    var rootStart = new Point3(d.X, m.To.Y, d.Z);
                    yield return (d, rootStart, MoveKind.Rapid);
                    yield return (rootStart, m.To, MoveKind.Feed);
                    yield return (m.To, new Point3(m.To.X, d.Y, d.Z), MoveKind.Rapid);
                    yield return (new Point3(m.To.X, d.Y, d.Z), d, MoveKind.Rapid);
                }
                continue;
            }
            if (m.Kind == MoveKind.DrillCycle)
            {
                var top = m.To with { Z = m.Cycle.RetractZ };
                if (pos is { } p0) yield return (p0, top with { Z = p0.Z }, MoveKind.Rapid);
                var start = pos is { } p1 ? top with { Z = p1.Z } : top;
                if (start.Z > top.Z) yield return (start, top, MoveKind.Rapid);
                yield return (top, m.To, MoveKind.Feed);
                yield return (m.To, start, MoveKind.Rapid);
                pos = start;
                continue;
            }
            if (!m.IsMotion) continue;
            if (pos is null)
            {
                pos = m.To;
                continue;
            }
            var from = pos.Value;
            if (!m.IsArc)
            {
                yield return (from, m.To, m.Kind);
            }
            else
            {
                var r = Point2.Distance(from.XY, m.Center);
                var a0 = (from.XY - m.Center).Angle;
                var a1 = (m.To.XY - m.Center).Angle;
                var ccw = m.Kind == MoveKind.ArcCCW;
                var sweep = ccw ? Angles.Normalize(a1 - a0) : -Angles.Normalize(a0 - a1);
                if (Math.Abs(sweep) < Tolerance.Epsilon) sweep = ccw ? Angles.TwoPi : -Angles.TwoPi;
                var arc = new Arc2(m.Center, r, a0, sweep);
                var n = arc.SegmentCount(tolerance);
                var prev = from;
                for (var i = 1; i <= n; i++)
                {
                    var t = (double)i / n;
                    var p = arc.PointAt(t).ToPoint3(from.Z + (m.To.Z - from.Z) * t);
                    yield return (prev, p, m.Kind);
                    prev = p;
                }
            }
            pos = m.To;
        }
    }
}
