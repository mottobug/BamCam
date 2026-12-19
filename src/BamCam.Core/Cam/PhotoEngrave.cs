using System.ComponentModel;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>The grooves a photo engraving cuts the picture with.</summary>
public enum PhotoPattern
{
    /// <summary>Straight lines side by side, at the angle given.</summary>
    Lines,
    /// <summary>Rings round a centre.</summary>
    Circles,
    /// <summary>One spiral from the centre outwards, without lifting.</summary>
    Spiral,
    /// <summary>Lines side by side that run as waves.</summary>
    Waves,
}

/// <summary>
/// Photo engraving with a V-bit: grooves side by side across an image object (File ▸ Import Image ▸ As Photo), each one
/// deeper (and so wider) where the picture is darker. From a distance the grooves make the picture, as on a light
/// board whose grooves are filled dark. Only in BamCam; CamBam opens the drawing without this operation.
/// </summary>
public sealed class PhotoEngraveOp : MachineOp
{
    public override string XmlName => "BamCamPhotoEngrave";
    public override string DisplayType => "Photo Engrave";

    public PhotoEngraveOp()
    {
        // Set values, not defaults: a CAM style with an end mill must not turn them.
        ToolProfile = new(Cam.ToolProfile.VCutter, ParamState.Value);
        RoughingFinishing = new(Cam.RoughingFinishing.Finishing, ParamState.Value);
    }

    public override IReadOnlySet<string> HiddenParameters => Hidden;

    private static readonly HashSet<string> Hidden =
        [nameof(RoughingClearance), nameof(RoughingFinishing), nameof(JoinShapes), nameof(ToolDiameter), nameof(MaxCrossoverDistance)];

    [Param(60, "Photo"), Description("The grooves: straight lines at an angle, rings round a centre, one spiral, or lines that run as waves.")]
    public CamParam<PhotoPattern> Pattern { get; set; } = new(PhotoPattern.Lines);

    [Param(61, "Photo"), DisplayName("Line Spacing"),
     Description("Distance between the grooves. The widest groove (at the maximum depth) should not be wider, or the grooves run into each other.")]
    public CamParam<double> LineSpacing { get; set; } = new(1.5);

    [Param(62, "Photo"), DisplayName("V-Bit Angle"), Description("Included angle of the V-bit in degrees: with the depth it gives how wide a groove is.")]
    public CamParam<double> VBitAngle { get; set; } = new(60);

    [Param(63, "Photo"), DisplayName("Maximum Depth"),
     Description("Depth of the grooves where the picture is black. Auto: so deep that the widest groove is as wide as the line spacing, so that black becomes fully dark.")]
    public CamParam<double> MaxDepth { get; set; } = new(1, ParamState.Auto);

    /// <summary>The maximum depth used: Auto from the line spacing and the V-bit angle, else the value.</summary>
    [Browsable(false)]
    public double EffectiveMaxDepth =>MaxDepth.State == ParamState.Auto
        ? Math.Max(LineSpacing.Value, 0) / (2 * Math.Tan(Angles.ToRadians(Math.Clamp(VBitAngle.Value, 1, 179) / 2)))
        : MaxDepth.Value;

    [Param(64, "Photo"), DisplayName("Minimum Depth"),
     Description("Depth of the grooves where the picture is white; 0 = the tool lifts just above the surface there, so white stays uncut.")]
    public CamParam<double> MinDepth { get; set; } = new(0);

    [Param(65, "Photo"), DisplayName("Gamma"),
     Description("Shapes the step from light to dark: above 1 the light parts stay lighter (shallower), below 1 the mid tones get darker (deeper).")]
    public CamParam<double> Gamma { get; set; } = new(1);

    [Param(66, "Photo"), Description("Light is deep and dark shallow: for grooves that stay light on a dark board.")]
    public CamParam<bool> Invert { get; set; } = new(false);

    [Param(67, "Photo"), Description("Direction of the lines and waves in degrees (0 = along X).")]
    public CamParam<double> Angle { get; set; } = new(0);

    [Param(68, "Photo"), DisplayName("Zigzag"), Description("Lines and waves one way and back, instead of all in one direction.")]
    public CamParam<bool> Zigzag { get; set; } = new(true);

    [Param(69, "Photo"), DisplayName("Wave Length"), Description("Length of one wave along the line.")]
    public CamParam<double> WaveLength { get; set; } = new(10);

    [Param(70, "Photo"), DisplayName("Wave Height"), Description("How far the waves go to each side of the line.")]
    public CamParam<double> WaveHeight { get; set; } = new(1.5);

    [Param(71, "Photo"), Description("Centre of the rings and the spiral; none = the middle of the picture.")]
    public CamParam<OptionalPoint> Centre { get; set; } = new(OptionalPoint.None);

    [Param(72, "Photo"), DisplayName("Resolution"), Description("Distance between the points along the grooves.")]
    public CamParam<double> Resolution { get; set; } = new(0.2);

    [Param(73, "Photo"), DisplayName("Tone Correction"),
     Description("Grooves as wide as the eye needs them: from a distance the eye averages the light, so a mid grey needs far more dark area than half. Off: the depth follows the grey value directly (mid tones come out much lighter).")]
    public CamParam<bool> ToneCorrection { get; set; } = new(true);

    /// <summary>
    /// How deep a place is cut, 0 … 1, for a grey value (0 = black … 1 = white). With tone correction the share of the
    /// area the grooves cover matches the light of the picture (linear luminance), as the eye averages it from a distance.
    /// </summary>
    public double Darkness(double grey)
    {
        var v = Math.Clamp(grey, 0, 1);
        if (ToneCorrection.Value) v = v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return Invert.Value ? v : 1 - v;
    }

    public override string? InactiveReason(string parameter) => parameter switch
    {
        nameof(Angle) or nameof(Zigzag) when Pattern.Value is PhotoPattern.Circles or PhotoPattern.Spiral =>
            "No effect: only for the patterns Lines and Waves.",
        nameof(WaveLength) or nameof(WaveHeight) when Pattern.Value != PhotoPattern.Waves => "No effect: only for the pattern Waves.",
        nameof(Centre) when Pattern.Value is PhotoPattern.Lines or PhotoPattern.Waves => "No effect: only for the patterns Circles and Spiral.",
        _ => null,
    };

    /// <summary>Width of the widest groove: at the maximum depth with the V-bit angle.</summary>
    [Category("Photo"), DisplayName("Widest Groove"), Description("Width of the deepest grooves, from the maximum depth and the V-bit angle: at most the line spacing.")]
    public double MaxGrooveWidth => 2 * Math.Max(EffectiveMaxDepth, MinDepth.Value) *Math.Tan(Angles.ToRadians(Math.Clamp(VBitAngle.Value, 1, 179) / 2));
}

/// <summary>Toolpaths of the photo engraving.</summary>
internal static class PhotoEngraveGenerator
{
    /// <summary>Height above the surface the tool runs at over white (minimum depth 0), between grooves of a zigzag.</summary>
    private const double Lift = 0.2;

    public static void Generate(GenContext ctx, PhotoEngraveOp op, Toolpath tp)
    {
        var images = op.PrimitiveIds.Select(ctx.Doc.FindEntity).OfType<ImageEntity>().ToList();
        if (images.Count == 0)
        {
            ctx.Warnings.Add(Tr.F("{0}: choose an image object (File > Import Image > As Photo) for the photo engraving.", op.Name));
            ctx.Finish(tp);
            return;
        }
        var spacing = op.LineSpacing.Value;
        var step = Math.Max(op.Resolution.Value, 0.01);
        if (spacing <= 1e-6)
        {
            ctx.Warnings.Add(Tr.F("{0}: Line Spacing must be greater than 0.", op.Name));
            ctx.Finish(tp);
            return;
        }
        var width = op.MaxGrooveWidth;
        if (width > spacing + 1e-9)
            ctx.Warnings.Add(Tr.F("{0}: the deepest grooves are {1} wide, wider than the line spacing {2}: they run into each other.",
                op.Name, width.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture), spacing.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture)));

        var mb = new MoveBuilder(tp, ctx.Clearance, ctx.FastPlunge);
        var surface = ctx.StockSurface;
        var mt = op.MOPTransform.Value;
        var (minDepth, maxDepth) = (Math.Max(0, op.MinDepth.Value), Math.Max(0, op.EffectiveMaxDepth));
        var gamma = Math.Max(op.Gamma.Value, 0.01);
        foreach (var image in images)
        {
            if (image.Gray == null)
            {
                ctx.Warnings.Add(Tr.F("{0}: the picture of image object {1} cannot be read.", op.Name, image.Id));
                continue;
            }
            // In the image's own coordinates: 0 … W, 0 … H.
            var (w, h) = (image.Width, image.Height);
            var world = image.Transform * mt;
            Point3 At(Point2 local)
            {
                var dark = op.Darkness(image.BrightnessAt(local));
                var depth = minDepth + (maxDepth - minDepth) * Math.Pow(dark, gamma);
                // White with no minimum depth: just above the surface, so it stays uncut.
                var z = depth < 1e-4 ? surface + Lift : surface - depth;
                var p = world.Transform(local.ToPoint3());
                return new Point3(p.X, p.Y, z);
            }
            var grooves = Grooves(op, w, h, spacing, step);
            Point3? last = null;
            foreach (var groove in grooves)
            {
                var pts = Simplify(groove.Select(At).ToList(), 0.002);
                if (pts.Count < 2) continue;
                // On to the next groove right beside the last one (zigzag, rings): over at the lift height, else up and over.
                var near = last is { } l && Point2.Distance(l.XY, pts[0].XY) <= 2.5 * spacing;
                if (near)
                {
                    mb.Line(new Point3(last!.Value.X, last.Value.Y, surface + Lift), ctx.CutFeed);
                    mb.Line(new Point3(pts[0].X, pts[0].Y, surface + Lift), ctx.CutFeed);
                    mb.Line(pts[0], ctx.PlungeFeed);
                }
                else
                {
                    mb.Retract();
                    mb.MoveToAndPlunge(pts[0], ctx.PlungeFeed, surface);
                }
                foreach (var p in pts.Skip(1)) mb.Line(p, ctx.CutFeed);
                last = pts[^1];
            }
        }
        mb.Retract();
        ctx.Finish(tp);
    }

    /// <summary>The grooves in the image's own coordinates (0 … w, 0 … h), as points every <paramref name="step"/>, in cutting order.</summary>
    internal static List<List<Point2>> Grooves(PhotoEngraveOp op, double w, double h, double spacing, double step)
    {
        var result = new List<List<Point2>>();
        bool Inside(Point2 p) => p.X >= -1e-9 && p.Y >= -1e-9 && p.X <= w + 1e-9 && p.Y <= h + 1e-9;
        // A curve as runs of points inside the picture (a ring or a wave can leave it and come back).
        void AddRuns(IEnumerable<Point2> points)
        {
            List<Point2>? run = null;
            foreach (var p in points)
            {
                if (Inside(p)) (run ??= []).Add(p);
                else if (run != null)
                {
                    if (run.Count > 1) result.Add(run);
                    run = null;
                }
            }
            if (run is { Count: > 1 }) result.Add(run);
        }
        var centre = op.Centre.Value.Point is { } c ? c.XY : new Point2(w / 2, h / 2);
        var reach = new[] { new Point2(0, 0), new Point2(w, 0), new Point2(w, h), new Point2(0, h) }.Max(p => Point2.Distance(p, centre));
        switch (op.Pattern.Value)
        {
            case PhotoPattern.Lines:
            case PhotoPattern.Waves:
            {
                var a = Angles.ToRadians(op.Angle.Value);
                var along = new Point2(Math.Cos(a), Math.Sin(a));
                var across = along.Perp;
                var mid = new Point2(w / 2, h / 2);
                var half = Math.Sqrt(w * w + h * h) / 2 + spacing;
                var waves = op.Pattern.Value == PhotoPattern.Waves;
                var waveLength = Math.Max(op.WaveLength.Value, step);
                var amplitude = waves ? Math.Max(op.WaveHeight.Value, 0) : 0;
                var count = (int)Math.Ceiling((half + amplitude) / spacing);
                var index = 0;
                for (var k = -count; k <= count; k++)
                {
                    var offset = k * spacing;
                    var points = new List<Point2>();
                    for (var t = -half; t <= half + 1e-9; t += step)
                    {
                        var wave = waves ? amplitude * Math.Sin(2 * Math.PI * t / waveLength) : 0;
                        points.Add(mid + along * t + across * (offset + wave));
                    }
                    var before = result.Count;
                    AddRuns(points);
                    if (result.Count == before) continue;
                    // Zigzag: every other line back.
                    if (op.Zigzag.Value && index % 2 == 1)
                    {
                        var added = result.GetRange(before, result.Count - before);
                        added.Reverse();
                        foreach (var run in added) run.Reverse();
                        result.RemoveRange(before, added.Count);
                        result.AddRange(added);
                    }
                    index++;
                }
                break;
            }
            case PhotoPattern.Circles:
                for (var r = spacing; r <= reach + 1e-9; r += spacing)
                {
                    var n = Math.Max(16, (int)Math.Ceiling(2 * Math.PI * r / step));
                    // Each ring starts and ends on the same side (to the right of the centre).
                    AddRuns(Enumerable.Range(0, n + 1).Select(i => centre + Point2.FromAngle(2 * Math.PI * i / n, r)));
                }
                break;
            case PhotoPattern.Spiral:
            {
                // r = spacing · θ / 2π: one spacing further out each turn, points every step along it.
                var points = new List<Point2>();
                var theta = 0.0;
                while (true)
                {
                    var r = spacing * theta / (2 * Math.PI);
                    if (r > reach) break;
                    points.Add(centre + Point2.FromAngle(theta, r));
                    theta += step / Math.Max(Math.Sqrt(r * r + Math.Pow(spacing / (2 * Math.PI), 2)), step);
                }
                AddRuns(points);
                break;
            }
        }
        return result;
    }

    /// <summary>The points without those that lie within <paramref name="tolerance"/> of the line between their neighbours (in 3D).</summary>
    private static List<Point3> Simplify(List<Point3> pts, double tolerance)
    {
        if (pts.Count < 3) return pts;
        var kept = new List<Point3> { pts[0] };
        for (var i = 1; i < pts.Count - 1; i++)
        {
            var a = kept[^1];
            var b = pts[i + 1];
            var d = b - a;
            var len = d.Length;
            var off = len < 1e-12 ? (pts[i] - a).Length : Point3.Cross(d, pts[i] - a).Length / len;
            if (off > tolerance) kept.Add(pts[i]);
        }
        kept.Add(pts[^1]);
        return kept;
    }
}
