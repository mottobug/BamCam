using System.ComponentModel;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;

namespace BamCam.Core.Cam;

/// <summary>Where the height of a helix profile comes from.</summary>
public enum HelixProfileHeight
{
    /// <summary>The highest point of the profile at the stock surface.</summary>
    StockSurface,
    /// <summary>The lowest point of the profile at the target depth.</summary>
    TargetDepth,
    /// <summary>The Y of the profile as it is drawn is the height.</summary>
    Drawing,
}

/// <summary>Where the finishing helix of a helix profile starts.</summary>
public enum HelixStart
{
    /// <summary>At the higher end of the profile, so that the tool goes downhill.</summary>
    Auto,
    /// <summary>At the axis (the inner end of the profile).</summary>
    Inside,
    /// <summary>At the outer end of the profile.</summary>
    Outside,
}

/// <summary>Which way a helix profile turns, seen from above.</summary>
public enum HelixTurn { CounterClockwise, Clockwise }

/// <summary>
/// Helix profile: a body of revolution (bowl, dome, ...) milled from a profile drawn in X (the radius, from the Y axis
/// of the drawing) and Y (the height), round <see cref="Center"/>, with a ball nose tool. Finishing is one continuous
/// helix along the profile, the turns <see cref="StepOver"/> apart measured along the surface; roughing clears
/// level by level with flat spirals, keeping the roughing clearance off the surface.
/// </summary>
public sealed class HelixProfileOp : DepthOp
{
    public override string XmlName => "BamCamHelixProfile";
    public override string DisplayType => "Helix Profile";

    public HelixProfileOp()
    {
        // Set values, not defaults: a CAM style with an end mill must not turn them.
        ToolProfile = new(Cam.ToolProfile.BallNose, ParamState.Value);
        RoughingFinishing = new(Cam.RoughingFinishing.Finishing, ParamState.Value);
    }

    public override bool NeedsToolDiameter => true;

    public override IReadOnlySet<string> HiddenParameters => Hidden;

    private static readonly HashSet<string> Hidden = [nameof(FinalDepthIncrement)];

    [Param(60, "Helix"), DisplayName("Center"),
     Description("Where the axis of the body is: the profile's X is the distance from it.")]
    public CamParam<Point2> Center { get; set; } = new(Point2.Zero);

    [Param(61, "Helix"), DisplayName("Profile Height"),
     Description("Stock Surface: the highest point of the profile at the stock surface. Target Depth: its lowest point at the target depth. Drawing: the Y of the profile is the height.")]
    public CamParam<HelixProfileHeight> ProfileHeight { get; set; } = new(HelixProfileHeight.StockSurface);

    [Param(62, "Helix"), DisplayName("Step Over"),
     Description("Distance between the turns as a share of the tool diameter: along the surface when finishing (e.g. 0.05), between the rings of a level when roughing (e.g. 0.4).")]
    public CamParam<double> StepOver { get; set; } = new(0.1);

    [Param(63, "Helix"), DisplayName("Start"),
     Description("Where the finishing helix starts: Auto at the higher end of the profile (downhill), Inside at the axis, Outside at the outer end.")]
    public CamParam<HelixStart> Start { get; set; } = new(HelixStart.Auto);

    [Param(64, "Helix"), DisplayName("Turn Direction"), Description("Which way the tool turns round the axis, seen from above.")]
    public CamParam<HelixTurn> TurnDirection { get; set; } = new(HelixTurn.CounterClockwise);

    [Param(65, "Helix"), DisplayName("Tolerance"),
     Description("Largest distance between the straight moves and the exact helix or circle.")]
    public CamParam<double> Tolerance { get; set; } = new(0.01);
}

/// <summary>Toolpaths of the helix profile.</summary>
internal static class HelixProfileGenerator
{
    /// <summary>A piece of the profile in the plane of radius (X) and height (Y).</summary>
    internal readonly record struct Piece(Point2 A, Point2 B);

    public static void Generate(GenContext ctx, HelixProfileOp op, Toolpath tp)
    {
        var pieces = Profile(ctx, op);
        if (pieces == null)
        {
            ctx.Finish(tp);
            return;
        }
        var toolR = ctx.ToolRadius;
        var tolerance = Math.Max(1e-4, op.Tolerance.Value);
        var stepOver = op.StepOver.Value * ctx.ToolDiameter;
        if (stepOver <= 1e-6)
        {
            ctx.Warnings.Add(Tr.F("{0}: the step over must be larger than 0.", op.Name));
            ctx.Finish(tp);
            return;
        }
        if (op.ToolProfile.Value != ToolProfile.BallNose)
            ctx.Warnings.Add(Tr.F("{0}: the helix profile is computed for a ball nose tool.", op.Name));

        var rMin = Math.Max(0, pieces.Min(p => Math.Min(p.A.X, p.B.X)));
        var rMax = pieces.Max(p => Math.Max(p.A.X, p.B.X));
        if (rMax - rMin < 1e-6)
        {
            ctx.Warnings.Add(Tr.F("{0}: the profile has no width in X (the radius).", op.Name));
            ctx.Finish(tp);
            return;
        }
        var mb = new MoveBuilder(tp, ctx.Clearance, ctx.FastPlunge);
        var ccw = op.TurnDirection.Value == HelixTurn.CounterClockwise;
        var centre = op.Center.Value;
        if (op.RoughingFinishing.Value == RoughingFinishing.Finishing)
            Finish(ctx, op, mb, pieces, centre, rMin, rMax, toolR, stepOver, tolerance, ccw);
        else
            Rough(ctx, op, mb, pieces, centre, rMin, rMax, toolR, stepOver, tolerance, ccw);
        mb.Retract();
        ctx.Finish(tp);
    }

    /// <summary>
    /// The selected profile as pieces in the plane of radius and height, the height moved as
    /// <see cref="HelixProfileOp.ProfileHeight"/> says. Null (and a warning) when there is none.
    /// </summary>
    internal static List<Piece>? Profile(GenContext ctx, HelixProfileOp op)
    {
        var pieces = new List<Piece>();
        foreach (var (_, path) in ctx.SourcePaths())
        {
            var points = path.Flatten(0.001);
            if (path.Closed && points.Count > 1) points.Add(points[0]);
            for (var i = 1; i < points.Count; i++)
                if (Point2.Distance(points[i - 1], points[i]) > 1e-9) pieces.Add(new Piece(points[i - 1], points[i]));
        }
        if (pieces.Count == 0)
        {
            ctx.Warnings.Add(Tr.F("{0}: select the profile: a line, polyline, arc or spline drawn in X (radius) and Y (height).", op.Name));
            return null;
        }
        if (pieces.Any(p => p.A.X < -1e-6 || p.B.X < -1e-6))
            ctx.Warnings.Add(Tr.F("{0}: the profile goes below X = 0; X is the radius, the part left of the Y axis is not used.", op.Name));
        var top = pieces.Max(p => Math.Max(p.A.Y, p.B.Y));
        var bottom = pieces.Min(p => Math.Min(p.A.Y, p.B.Y));
        var shift = op.ProfileHeight.Value switch
        {
            HelixProfileHeight.StockSurface => ctx.StockSurface - top,
            HelixProfileHeight.TargetDepth => ctx.TargetDepth - bottom,
            _ => 0,
        };
        // Only the part right of the axis.
        var result = new List<Piece>();
        foreach (var p in pieces)
        {
            var a = p.A + new Point2(0, shift);
            var b = p.B + new Point2(0, shift);
            if (a.X < 0 && b.X < 0) continue;
            if (a.X < 0 || b.X < 0)
            {
                var t = a.X / (a.X - b.X);
                var cut = a + (b - a) * t;
                if (a.X < 0) a = cut; else b = cut;
            }
            result.Add(new Piece(a, b));
        }
        return result;
    }

    /// <summary>
    /// Height of the centre of a ball of radius <paramref name="r"/> whose centre is at the radius
    /// <paramref name="rho"/>, lowered onto the profile (the body is round, so the ball touches it in the plane through the
    /// axis). Null when no part of the profile lies under the ball.
    /// </summary>
    internal static double? DropBall(IReadOnlyList<Piece> pieces, double rho, double r)
    {
        double? best = null;
        void Take(double h) => best = best is { } b ? Math.Max(b, h) : h;
        foreach (var (a, b) in pieces)
        {
            foreach (var p in (ReadOnlySpan<Point2>)[a, b])
            {
                var dr = p.X - rho;
                if (Math.Abs(dr) <= r) Take(p.Y + Math.Sqrt(r * r - dr * dr));
            }
            // Touching the inside of the piece: the centre straight above it along its upward normal.
            var d = b - a;
            var len = d.Length;
            var n = new Point2(-d.Y / len, d.X / len);
            if (n.Y < 0) n = new Point2(-n.X, -n.Y);
            if (n.Y < 1e-12) continue;
            var t = (rho - r * n.X - a.X) / d.X;
            if (t is >= 0 and <= 1) Take(a.Y + t * d.Y + r * n.Y);
        }
        return best;
    }

    /// <summary>
    /// Height of the tool tip (the centre lowered by the tool radius) along the radius, on a fine grid from
    /// <paramref name="rMin"/> to <paramref name="rMax"/>, for a ball of the tool radius plus <paramref name="extra"/>
    /// (the roughing clearance). Null when the profile has a gap the ball does not reach over.
    /// </summary>
    internal static (double[] Rho, double[] Tip)? TipCurve(List<Piece> pieces, double rMin, double rMax, double toolR, double extra, double step)
    {
        var n = Math.Max(2, (int)Math.Ceiling((rMax - rMin) / step) + 1);
        var rho = new double[n];
        var tip = new double[n];
        for (var i = 0; i < n; i++)
        {
            rho[i] = rMin + (rMax - rMin) * i / (n - 1);
            if (DropBall(pieces, rho[i], toolR + extra) is not { } h) return null;
            tip[i] = h - toolR;
        }
        return (rho, tip);
    }

    private static Point3 At(Point2 centre, double rho, double angle, double z) =>
        new(centre.X + rho * Math.Cos(angle), centre.Y + rho * Math.Sin(angle), z);

    /// <summary>Angle step for a circle of radius <paramref name="rho"/> within the tolerance (at most 10°).</summary>
    private static double AngleStep(double rho, double tolerance) =>
        rho <= tolerance ? Math.PI / 18 : Math.Min(Math.PI / 18, 2 * Math.Acos(Math.Max(-1, 1 - tolerance / rho)));

    // ------------------------------------------------------------------ finishing

    private static void Finish(GenContext ctx, HelixProfileOp op, MoveBuilder mb, List<Piece> pieces, Point2 centre, double rMin, double rMax,
        double toolR, double stepOver, double tolerance, bool ccw)
    {
        var grid = Math.Min(Math.Min(stepOver / 4, toolR / 10), 0.05);
        if (TipCurve(pieces, rMin, rMax, toolR, 0, Math.Max(grid, 1e-3)) is not var (rho, tip))
        {
            ctx.Warnings.Add(Tr.F("{0}: the profile has a gap wider than the tool.", op.Name));
            return;
        }
        // Length along the path of the tool tip in the plane of radius and height.
        var n = rho.Length;
        var length = new double[n];
        for (var i = 1; i < n; i++) length[i] = length[i - 1] + Math.Sqrt(Sq(rho[i] - rho[i - 1]) + Sq(tip[i] - tip[i - 1]));
        var total = length[^1];
        var inside = op.Start.Value switch
        {
            HelixStart.Inside => true,
            HelixStart.Outside => false,
            _ => tip[0] >= tip[^1],
        };
        (double Rho, double Z) Along(double s)
        {
            if (!inside) s = total - s;
            var i = Array.BinarySearch(length, s);
            if (i >= 0) return (rho[i], tip[i]);
            i = ~i;
            if (i <= 0) return (rho[0], tip[0]);
            if (i >= n) return (rho[^1], tip[^1]);
            var t = (s - length[i - 1]) / Math.Max(length[i] - length[i - 1], 1e-12);
            return (rho[i - 1] + (rho[i] - rho[i - 1]) * t, tip[i - 1] + (tip[i] - tip[i - 1]) * t);
        }

        var sign = ccw ? 1 : -1;
        var (startRho, startZ) = Along(0);
        mb.MoveToAndPlunge(At(centre, startRho, 0, startZ), ctx.PlungeFeed, ctx.StockSurface);
        // A full turn at the start, then the helix, then a full turn at the end: every part of the surface is passed
        // at the same distance.
        var angle = Circle(mb, centre, startRho, startZ, 0, sign, tolerance, ctx.CutFeed);
        var turns = total / stepOver;
        var end = turns * 2 * Math.PI;
        var swept = 0.0;
        while (swept < end - 1e-12)
        {
            var (r, _) = Along(swept / (2 * Math.PI) * stepOver);
            var step = Math.Min(AngleStep(Math.Max(r, 1e-6), tolerance), end - swept);
            // Steep parts: also a small step along the profile.
            var ds = step / (2 * Math.PI) * stepOver;
            if (ds > grid * 4) step *= grid * 4 / ds;
            swept += step;
            var (rhoAt, zAt) = Along(swept / (2 * Math.PI) * stepOver);
            angle += sign * step;
            mb.Line(At(centre, rhoAt, angle, zAt), ctx.CutFeed);
        }
        var (endRho, endZ) = Along(total);
        Circle(mb, centre, endRho, endZ, angle, sign, tolerance, ctx.CutFeed);
    }

    /// <summary>A full circle at constant height from <paramref name="angle"/>; returns the angle at its end.</summary>
    private static double Circle(MoveBuilder mb, Point2 centre, double rho, double z, double angle, int sign, double tolerance, double feed)
    {
        if (rho <= 1e-6) return angle;
        var steps = Math.Max(8, (int)Math.Ceiling(2 * Math.PI / AngleStep(rho, tolerance)));
        for (var i = 1; i <= steps; i++) mb.Line(At(centre, rho, angle + sign * 2 * Math.PI * i / steps, z), feed);
        return angle + sign * 2 * Math.PI;
    }

    // ------------------------------------------------------------------ roughing

    private static void Rough(GenContext ctx, HelixProfileOp op, MoveBuilder mb, List<Piece> pieces, Point2 centre, double rMin, double rMax,
        double toolR, double stepOver, double tolerance, bool ccw)
    {
        var allowance = Math.Max(0, op.RoughingClearance.Value);
        var grid = Math.Min(toolR / 10, 0.05);
        if (TipCurve(pieces, rMin, rMax, toolR, allowance, Math.Max(grid, 1e-3)) is not var (rho, tip))
        {
            ctx.Warnings.Add(Tr.F("{0}: the profile has a gap wider than the tool.", op.Name));
            return;
        }
        var top = ctx.StockSurface;
        var bottom = tip.Min();
        if (bottom >= top - 1e-9)
        {
            ctx.Warnings.Add(Tr.F("{0}: the profile does not reach below the stock surface: nothing to rough.", op.Name));
            return;
        }
        var increment = op.DepthIncrement.Value > 1e-9 ? op.DepthIncrement.Value : top - bottom;
        var levels = new List<double>();
        for (var z = top - increment; z > bottom + 1e-9; z -= increment) levels.Add(Math.Round(z, 9));
        levels.Add(bottom);

        var sign = ccw ? 1 : -1;
        var above = top;
        foreach (var z in levels)
        {
            // The rings at this level: where the tool (with the clearance) may go down to it. They lie inside the rings
            // of the level above, which are cleared already.
            foreach (var (from, to) in Intervals(rho, tip, z))
            {
                var inner = from <= rho[0] + 1e-9 && rho[0] <= 1e-6 ? Math.Min(toolR / 2, to) : from;
                mb.MoveToAndPlunge(At(centre, inner, 0, above), ctx.PlungeFeed, above);
                // Down on a helix of one turn round the inner ring, then out in a flat spiral and once round the outside.
                var steps = Math.Max(8, (int)Math.Ceiling(2 * Math.PI / AngleStep(Math.Max(inner, 1e-6), tolerance)));
                var angle = 0.0;
                if (inner > 1e-6)
                {
                    for (var i = 1; i <= steps; i++)
                    {
                        angle = sign * 2 * Math.PI * i / steps;
                        mb.Line(At(centre, inner, angle, above + (z - above) * i / steps), ctx.PlungeFeed);
                    }
                    angle = Circle(mb, centre, inner, z, angle, sign, tolerance, ctx.CutFeed);
                }
                else mb.Line(At(centre, inner, 0, z), ctx.PlungeFeed);
                var turns = (to - inner) / stepOver;
                var end = turns * 2 * Math.PI;
                var swept = 0.0;
                while (swept < end - 1e-12)
                {
                    var r = inner + (to - inner) * swept / Math.Max(end, 1e-12);
                    var step = Math.Min(AngleStep(Math.Max(r, 1e-6), tolerance), end - swept);
                    swept += step;
                    angle += sign * step;
                    mb.Line(At(centre, inner + (to - inner) * swept / end, angle, z), ctx.CutFeed);
                }
                Circle(mb, centre, to, z, angle, sign, tolerance, ctx.CutFeed);
                mb.Retract();
            }
            above = z;
        }
    }

    /// <summary>The ranges of radius where the tool tip (with the clearance) may go down to <paramref name="z"/>.</summary>
    internal static List<(double From, double To)> Intervals(double[] rho, double[] tip, double z)
    {
        var result = new List<(double, double)>();
        int? start = null;
        for (var i = 0; i <= rho.Length; i++)
        {
            var ok = i < rho.Length && tip[i] <= z + 1e-9;
            if (ok && start == null) start = i;
            else if (!ok && start is { } s)
            {
                result.Add((rho[s], rho[i - 1]));
                start = null;
            }
        }
        return result;
    }

    private static double Sq(double x) => x * x;
}
