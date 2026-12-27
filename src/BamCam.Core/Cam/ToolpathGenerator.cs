using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>Computes toolpaths for machining operations.</summary>
public static class ToolpathGenerator
{
    /// <summary>Chord tolerance used when flattening source geometry.</summary>
    /// <summary>
    /// Chord tolerance when flattening source geometry before offsetting. Exactness of the output does not come
    /// from this value but from OffsetSnapper (exact arcs, lines and junctions); finer values make offsets of dense
    /// outlines quadratically slower and arc fitting worse.
    /// </summary>
    public const double ChordTolerance = 1e-4;

    /// <summary>
    /// One message per value of the operation that BamCam does not know (see <see cref="MachineOp.UnknownValues"/>); such
    /// an operation gets no toolpath.
    /// </summary>
    public static List<string> UnknownValueWarnings(MachineOp op) =>
        op.UnknownValues().Select(u => Tr.F("{0}: {1} '{2}' is not known to BamCam, so no toolpath is generated. Choose a value for {1} in the properties.",
            op.Name, Tr.T(System.Text.RegularExpressions.Regex.Replace(u.Name, "(?<=[a-z0-9])(?=[A-Z])", " ")), u.Text)).ToList();

    /// <param name="cancel">Stops long calculations early: the result is then incomplete and is to be dropped.</param>
    public static Toolpath Generate(CadDocument doc, MachineOp op, CancellationToken cancel = default)
    {
        var ctx = new GenContext(doc, op) { Cancel = cancel };
        var tp = new Toolpath();
        if (UnknownValueWarnings(op) is { Count: > 0 } unknown)
        {
            // A stand-in value could cut somewhere else than intended (issue 14: Start Corner Top became BottomLeft).
            tp.Warnings.AddRange(unknown);
            return tp;
        }
        if (!CheckTool(ctx, op, tp)) return tp;
        try
        {
            // Plugin generators first: a plugin operation may derive from a built-in one (e.g. matmill's trochoidal 3D
            // roughing from the 3D profile) and still has its own toolpath.
            if (Generators.TryGetValue(op.GetType(), out var pluginGenerator))
            {
                pluginGenerator(new ToolpathContext(ctx), op, tp);
                ctx.Finish(tp); // what the core found, e.g. about Rest From Operation
            }
            else switch (op)
            {
                case ProfileOp p: ProfileGenerator.Generate(ctx, p, tp); break;
                case PocketOp p: PocketGenerator.Generate(ctx, p, tp); break;
                case FaceMillingOp face: FaceMillingGenerator.Generate(ctx, face, tp); break;
                case EngraveOp e: EngraveGenerator.Generate(ctx, e, tp); break;
                case DragKnifeOp knife: DragKnifeGenerator.Generate(ctx, knife, tp); break;
                case PlasmaOp plasma: PlasmaGenerator.Generate(ctx, plasma, tp); break;
                case VEngraveOp vEngrave: VEngraveGenerator.Generate(ctx, vEngrave, tp); break;
                case DrillOp d: DrillGenerator.Generate(ctx, d, tp); break;
                case ThreadMillOp thread: ThreadMillGenerator.Generate(ctx, thread, tp); break;
                case TapOp tap: TapGenerator.Generate(ctx, tap, tp); break;
                case Profile3DOp p3: Profile3DGenerator.Generate(ctx, p3, tp); break;
                case HelixProfileOp helix: HelixProfileGenerator.Generate(ctx, helix, tp); break;
                case LollipopEngraveOp lollipop: LollipopEngraveGenerator.Generate(ctx, lollipop, tp); break;
                case PhotoEngraveOp photo: PhotoEngraveGenerator.Generate(ctx, photo, tp); break;
                case LatheOp lathe: LatheGenerator.Generate(ctx, lathe, tp); break;
                case LatheFacingOp facing: TurningGenerators.Facing(ctx, facing, tp); break;
                case LatheGrooveOp groove: TurningGenerators.Grooving(ctx, groove, tp); break;
                case LatheThreadOp thread: TurningGenerators.Threading(ctx, thread, tp); break;
                case LatheDrillOp drill: TurningGenerators.Drilling(ctx, drill, tp); break;
                case NcFileOp nc:
                {
                    var path = ResolveNcPath(doc, nc);
                    if (path == null) tp.Warnings.Add(Tr.F("{0}: G-code file '{1}' not found.", op.Name, nc.SourceFile.Value));
                    else
                    {
                        var parsed = GCodeParser.Parse(File.ReadAllText(path));
                        tp.Moves.AddRange(parsed.Moves);
                        tp.StartPosition = parsed.StartPosition;
                    }
                    break;
                }
                default:
                    tp.Warnings.Add(Tr.F("{0}: toolpath generation for '{1}' is not supported yet.", op.Name, Tr.T(op.DisplayType)));
                    break;
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return tp;
        }
        catch (Exception ex)
        {
            tp.Warnings.Add(Tr.F("{0}: toolpath generation failed: {1}", op.Name, ex.Message));
        }
        if (op is TurningOp && CamLibraries.RequiredLatheTool(op) is var needed &&
            CamLibraries.FindTool(doc, ctx.Part, op.EffectiveToolNumber(doc), lathe: true) is { LatheToolType: not LatheToolType.None } tool &&
            tool.LatheToolType != needed)
            tp.Warnings.Add(Tr.F("{0}: tool {1} \"{2}\" is a {3} tool; this operation needs a {4} tool.",
                op.Name, tool.Index, tool.Name, Tr.T(tool.LatheToolType.ToString()), Tr.T(needed.ToString())));
        if (op is TurningOp { FeedsPerRevolution: true } perTurn) TurningGenerators.PerRevolution(ctx, perTurn, tp);
        if (op is not NcFileOp) tp.TrimTrailingRetracts();
        // Clamps: rapid moves go over them, cuts into them are reported (the cuts touch them with the tool's edge).
        if (op is not (NcFileOp or TurningOp) && tp.Moves.Count > 0)
        {
            if (Clamps.Of(doc, ctx.ToolRadius) is { } touched)
                tp.Warnings.AddRange(touched.CheckCuts(tp, op.Name));
            Clamps.Of(doc, ctx.ToolRadius + ClampRoom)?.RaiseRapids(tp, ClampSafety(ctx));
        }
        if (tp.Moves.Count == 0 && tp.Warnings.Count == 0)
            tp.Warnings.Add(Tr.F("{0}: no toolpath was generated (check the selected drawing objects).", op.Name));
        return tp;
    }

    /// <summary>Room between the tool and a clamp when a rapid move passes beside it, in drawing units.</summary>
    public const double ClampRoom = 1;

    /// <summary>How high over the top of a clamp rapid moves pass: the clearance of the operation above the stock.</summary>
    internal static double ClampSafety(GenContext ctx) => Math.Max(ctx.Clearance - ctx.StockSurface, 1);

    /// <summary>
    /// Warns about tool libraries and numbers that are not found and about a missing diameter. Returns false for an
    /// operation that cannot be cut without a diameter (its stepover is a share of it).
    /// </summary>
    private static bool CheckTool(GenContext ctx, MachineOp op, Toolpath tp)
    {
        if (op is NcFileOp or VEngraveOp or DragKnifeOp || op.HiddenParameters.Contains(nameof(MachineOp.ToolDiameter))) return true;
        foreach (var name in new[] { ctx.Part?.ToolLibrary, ctx.Doc.Machining.ToolLibrary }.Distinct())
            if (!string.IsNullOrEmpty(name) && !CamLibraries.ToolLibraries.Any(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                tp.Warnings.Add(Tr.F("{0}: tool library '{1}' not found.", op.Name, name));
        if (ctx.ToolDiameter > 0) return true;

        var number = op.EffectiveToolNumber(ctx.Doc);
        if (number > 0) tp.Warnings.Add(Tr.F("{0}: tool {1} not found in the tool libraries.", op.Name, number));
        if (op.NeedsToolDiameter || op is PocketOp or Profile3DOp or TurningOp or ProfileOp { CutWidth.Value: > 0 })
        {
            tp.Warnings.Add(Tr.F("{0}: no toolpath without a tool diameter. Set a tool number or a tool diameter.", op.Name));
            return false;
        }
        if (op is ProfileOp)
            tp.Warnings.Add(Tr.F("{0}: no tool diameter: the tool runs on the line. Set a tool number or a tool diameter.", op.Name));
        return true;
    }

    private static readonly Dictionary<Type, Action<ToolpathContext, MachineOp, Toolpath>> Generators = [];

    /// <summary>
    /// Registers the toolpath generator of an operation type added by a plugin. The generator appends moves to the
    /// toolpath (in drawing coordinates) and may add warnings to <see cref="Toolpath.Warnings"/>.
    /// </summary>
    public static void RegisterGenerator<TOp>(Action<ToolpathContext, TOp, Toolpath> generator) where TOp : MachineOp =>
        Generators[typeof(TOp)] = (ctx, op, tp) => generator(ctx, (TOp)op, tp);

    /// <summary>Removes all registered plugin generators (tests).</summary>
    public static void ClearRegisteredGenerators() => Generators.Clear();

    /// <summary>Resolves an NC file path (absolute, or relative to the drawing).</summary>
    public static string? ResolveNcPath(CadDocument doc, NcFileOp op)
    {
        var src = op.SourceFile.Value;
        if (string.IsNullOrWhiteSpace(src)) return null;
        if (File.Exists(src)) return Path.GetFullPath(src);
        if (doc.FilePath != null)
        {
            var rel = Path.Combine(Path.GetDirectoryName(doc.FilePath)!, src);
            if (File.Exists(rel)) return rel;
        }
        return null;
    }
}

/// <summary>
/// Inputs of a plugin toolpath generator: the operation's resolved values (style, Auto values from the stock,
/// tool from the library) and its source geometry.
/// </summary>
public sealed class ToolpathContext
{
    private readonly GenContext _ctx;

    internal ToolpathContext(GenContext ctx) => _ctx = ctx;

    public CadDocument Document => _ctx.Doc;
    public MachineOp Operation => _ctx.Op;
    public Part? Part => _ctx.Part;
    /// <summary>Stock of the part, or of the machining options when the part has none (may be empty).</summary>
    public Stock Stock => _ctx.Stock;
    public double ToolDiameter => _ctx.ToolDiameter;
    public double ToolRadius => _ctx.ToolRadius;
    /// <summary>Z where machining starts (Auto = top of the stock).</summary>
    public double StockSurface => _ctx.StockSurface;
    /// <summary>Set when the user cancels: a generator with long loops should end when this fires.</summary>
    public CancellationToken Cancel => _ctx.Cancel;
    /// <summary>Final depth for operations derived from <see cref="DepthOp"/> (Auto = bottom of the stock).</summary>
    public double TargetDepth => _ctx.TargetDepth;
    /// <summary>Safe Z for rapid moves.</summary>
    public double Clearance => _ctx.Clearance;
    /// <summary>Rapid plunges may go down to this height above the stock surface or the last cut level.</summary>
    public double FastPlungeHeight => _ctx.FastPlunge;
    public double PlungeFeed => _ctx.PlungeFeed;
    public double CutFeed => _ctx.CutFeed;

    /// <summary>Geometry of the operation's drawing objects (Primitive IDs) in drawing coordinates.</summary>
    public IEnumerable<(Entity Entity, Path2 Path)> SourcePaths() => _ctx.SourcePaths();

    /// <summary>Depth levels from just below the stock surface down to the target depth (Depth Increment, Final Depth Increment).</summary>
    public List<double> DepthLevels(DepthOp op) => _ctx.Levels(op);

    /// <summary>
    /// For an operation derived from <see cref="Profile3DOp"/>: the areas to rough at each water level, as Waterline
    /// Rough clears them (surfaces of the operation, boundary, taper, back face, mold, Roughing Clearance). Each area is
    /// a pocket outline: cleared with the tool centre a tool radius inside it, the tool stays clear of the model.
    /// Null when there is nothing to machine; <paramref name="problem"/> then says why (with the operation name).
    /// </summary>
    public IReadOnlyList<WaterlineLevel>? WaterlineAreas(Profile3DOp op, out string? problem) =>
        Profile3DGenerator.WaterlineAreas(_ctx, op, out problem);
}

/// <summary>Resolved inputs shared by the generators.</summary>
internal sealed class GenContext
{
    public GenContext(CadDocument doc, MachineOp op)
    {
        Doc = doc;
        Op = op;
        Part = doc.Parts.FirstOrDefault(p => p.Operations.Contains(op));
        ToolDiameter = op.EffectiveToolDiameter(doc);
        var stock = PartSetup.StockOf(doc, op);
        Stock = stock;

        StockSurface = op.StockSurface.State == ParamState.Auto && !stock.IsEmpty ? stock.SurfaceZ : op.StockSurface.Value;
        if (op is DepthOp d)
        {
            TargetDepth = d.TargetDepth.State == ParamState.Auto && !stock.IsEmpty ? stock.PMin.Z : d.TargetDepth.Value;
            if (TargetDepth > StockSurface)
            {
                Warnings.Add(Tr.F("{0}: Target Depth is above Stock Surface; using Stock Surface.", op.Name));
                TargetDepth = StockSurface;
            }
        }
        Clearance = op.ClearancePlane.Value;
        if (Clearance < StockSurface) Clearance = StockSurface + Math.Abs(op.ClearancePlane.Value);
        // -1 (default when absent from the file) = one minor grid unit.
        FastPlunge = doc.Machining.FastPlungeHeight < 0 ? (doc.Units == DrawingUnits.Inches ? 1.0 / 16 : 1) : doc.Machining.FastPlungeHeight;
    }

    public CadDocument Doc { get; }
    public MachineOp Op { get; }
    public CancellationToken Cancel { get; init; }
    public Part? Part { get; }
    /// <summary>The stock as it lies for the operation (turned over with the part for the back face).</summary>
    public Stock Stock { get; }
    public double ToolDiameter { get; }
    public double ToolRadius => ToolDiameter / 2;

    /// <summary>The shape of the tool: of the operation, or of the library tool when the operation leaves it open.</summary>
    public ToolProfile ToolProfile => Op.ToolProfile.Value != ToolProfile.Unspecified ? Op.ToolProfile.Value : LibraryTool?.ToolProfile ?? ToolProfile.Unspecified;

    /// <summary>The library tool of the operation's tool number (lathe tools for turning operations), or null.</summary>
    public ToolDefinition? LibraryTool => _libraryTool ??= CamLibraries.FindTool(Doc, Part, Op.EffectiveToolNumber(Doc), Op is TurningOp);
    private ToolDefinition? _libraryTool;

    public double StockSurface { get; }
    public double TargetDepth { get; }
    public double Clearance { get; }
    public double FastPlunge { get; }
    public List<string> Warnings { get; } = [];

    /// <summary>Feeds per minute; of a turning operation with feeds per revolution those (see <see cref="TurningGenerators.PerRevolution"/>).</summary>
    public double PlungeFeed => Op is not TurningOp { FeedsPerRevolution: true } t ? Op.PlungeFeedrate.Value
        : t is not LatheDrillOp && t.PlungeFeedPerRevolution.Value > 0 ? t.PlungeFeedPerRevolution.Value : t.FeedPerRevolution.Value;
    public double CutFeed => Op is TurningOp { FeedsPerRevolution: true } t ? t.FeedPerRevolution.Value : Op.CutFeedrate.Value;

    public IEnumerable<(Entity Entity, Path2 Path)> SourcePaths()
    {
        var mt = Op.MOPTransform.Value;
        void Warn(string text)
        {
            if (!Warnings.Contains(text)) Warnings.Add(text);
        }
        foreach (var (e, p) in Op.SourcePaths(Doc, id => Warn(Tr.F("{0}: drawing object {1} not found.", Op.Name, id)),
                     id => Warn(Tr.F("{0}: the outlines chosen of sketch {1} are no longer in it (their edges were deleted in the sketch). Choose the objects again: Primitive IDs [...].", Op.Name, id))))
            yield return (e, mt.IsIdentity ? p : p.Transformed(mt));
    }

    /// <summary>Depth levels with the given increment rules (from just below stock surface to target depth).</summary>
    public List<double> Levels(DepthOp op)
    {
        var levels = new List<double>();
        var top = StockSurface;
        var bottom = TargetDepth;
        if (bottom >= top - 1e-9)
        {
            levels.Add(top);
            return levels;
        }
        var inc = op.DepthIncrement.Value <= 1e-9 ? top - bottom : op.DepthIncrement.Value;
        var finalInc = Math.Clamp(op.FinalDepthIncrement.Value, 0, top - bottom);
        var roughBottom = bottom + finalInc;
        var z = top;
        while (z - inc > roughBottom + 1e-9)
        {
            z = Math.Round(z - inc, 9);
            levels.Add(z);
        }
        if (finalInc > 1e-9 && roughBottom < top - 1e-9 && (levels.Count == 0 || Math.Abs(levels[^1] - roughBottom) > 1e-9))
            levels.Add(roughBottom);
        levels.Add(bottom);
        return levels;
    }

    public void Finish(Toolpath tp) => tp.Warnings.AddRange(Warnings);
}

/// <summary>A closed or open cutting loop as a flattened point list (XY), with its cut metadata.</summary>
internal sealed class Loop
{
    public List<Point2> Points { get; init; } = [];
    public bool Closed { get; init; } = true;
    public int SourceId { get; init; }
    /// <summary>Which closed outline of the source object the loop belongs to (see <see cref="HoldingTab.Outline"/>).</summary>
    public int SourceOutline { get; init; }
    /// <summary>Source outline the loop was offset from (for tabs and corner overcuts).</summary>
    public Path2? Source { get; init; }
    public bool IsOutside { get; init; }

    /// <summary>Geometry this loop was offset from, and the distance, for exact snapping (see OffsetSnapper).</summary>
    public IReadOnlyList<Path2>? SnapSources { get; init; }
    public double SnapOffset { get; init; }

    /// <summary>
    /// Ways into corners that a V-cutter cuts rising, from the path to the drawn corner, where it reaches the stock surface.
    /// </summary>
    public IReadOnlyList<(Point2 From, Point2 Corner)> Rises { get; init; } = [];

    public double Length
    {
        get
        {
            double len = 0;
            for (var i = 1; i < Points.Count; i++) len += Point2.Distance(Points[i - 1], Points[i]);
            if (Closed && Points.Count > 1) len += Point2.Distance(Points[^1], Points[0]);
            return len;
        }
    }

    public Point2 Start => Points[0];
    public Point2 End => Closed ? Points[0] : Points[^1];

    public double SignedArea()
    {
        double a = 0;
        for (int i = 0, j = Points.Count - 1; i < Points.Count; j = i++)
            a += (Points[j].X * Points[i].Y - Points[i].X * Points[j].Y) / 2;
        return a;
    }

    public Loop WithPoints(List<Point2> pts) => new()
    {
        Points = pts, Closed = Closed, SourceId = SourceId, SourceOutline = SourceOutline, Source = Source, IsOutside = IsOutside,
        SnapSources = SnapSources, SnapOffset = SnapOffset, Rises = Rises,
    };

    public Loop Reversed()
    {
        var pts = new List<Point2>(Points);
        pts.Reverse();
        if (Closed && pts.Count > 0)
        {
            // Keep the same start point.
            pts.Insert(0, pts[^1]);
            pts.RemoveAt(pts.Count - 1);
        }
        return WithPoints(pts);
    }

    public Loop Oriented(bool ccw) => (SignedArea() > 0) == ccw ? this : Reversed();

    /// <summary>Rotates a closed loop so that it starts at the point closest to <paramref name="target"/> (inserting it on a segment).</summary>
    public Loop StartNearest(Point2 target)
    {
        if (!Closed || Points.Count < 2) return this;
        var bestDist = double.PositiveInfinity;
        var bestIdx = 0;
        var bestPt = Points[0];
        for (var i = 0; i < Points.Count; i++)
        {
            var a = Points[i];
            var b = Points[(i + 1) % Points.Count];
            var ab = b - a;
            var len2 = ab.LengthSquared;
            var t = len2 < 1e-18 ? 0 : Math.Clamp(Point2.Dot(target - a, ab) / len2, 0, 1);
            var p = a + ab * t;
            var d = Point2.Distance(p, target);
            if (d < bestDist - 1e-9)
            {
                bestDist = d;
                bestIdx = i;
                bestPt = p;
            }
        }
        var result = new List<Point2> { bestPt };
        var n = Points.Count;
        for (var k = 1; k <= n; k++)
        {
            var p = Points[(bestIdx + k) % n];
            if (!p.AlmostEquals(result[^1], 1e-7) && !(k == n && p.AlmostEquals(bestPt, 1e-7))) result.Add(p);
        }
        if (result.Count > 1 && result[^1].AlmostEquals(result[0], 1e-7)) result.RemoveAt(result.Count - 1);
        return WithPoints(result);
    }

    public Path2 ToPath(double z) => Path2.FromPoints(Points, Closed, z);
}

internal static class LoopTools
{
    public static List<Point2> Clean(IEnumerable<Point2> pts)
    {
        var result = new List<Point2>();
        foreach (var p in pts)
            if (result.Count == 0 || !result[^1].AlmostEquals(p, 1e-7)) result.Add(p);
        if (result.Count > 2 && result[^1].AlmostEquals(result[0], 1e-7)) result.RemoveAt(result.Count - 1);
        return result;
    }

    /// <summary>
    /// Orders loops by nearest neighbour from <paramref name="from"/>, cutting nested (inner) loops first. Distance is
    /// measured to the nearest point of each loop, and closed loops then start there (reference behaviour).
    /// </summary>
    /// <summary>
    /// The loop without <paramref name="fromStart"/> at its start and <paramref name="fromEnd"/> at its end (negative
    /// Extend Start / End): an open loop, a closed one opened at its start. Null when nothing is left of it.
    /// </summary>
    public static Loop? Trimmed(Loop loop, double fromStart, double fromEnd)
    {
        var path = Path2.FromPoints(loop.Points, loop.Closed);
        var len = path.Length;
        if (fromStart + fromEnd >= len - 1e-6) return null;
        var part = path.Between(fromStart, len - fromEnd);
        if (part.Count < 2) return null;
        return new Loop
        {
            Points = part.Vertices.Select(v => v.Point.XY).ToList(), Closed = false, SourceId = loop.SourceId,
            SourceOutline = loop.SourceOutline, Source = loop.Source, IsOutside = loop.IsOutside,
            SnapSources = loop.SnapSources, SnapOffset = loop.SnapOffset, Rises = loop.Rises,
        };
    }

    public static List<Loop> OrderLoops(IEnumerable<Loop> loops, Point2 from, OptimisationMode mode)
    {
        var list = loops.ToList();
        if (mode == OptimisationMode.None || list.Count < 2) return list;
        // Loops whose bounds are contained in another loop's bounds are cut before it.
        var depth = list.ToDictionary(l => l, l => list.Count(o => !ReferenceEquals(o, l) && Contains(o, l)));
        var result = new List<Loop>();
        var pos = from;
        while (list.Count > 0)
        {
            var maxDepth = list.Max(l => depth[l]);
            var candidates = list.Where(l => depth[l] == maxDepth).ToList();
            var next = candidates.OrderBy(l => DistanceTo(l, pos)).First();
            list.Remove(next);
            var started = next.Closed ? StartAt(next, pos) : next;
            result.Add(started);
            pos = started.End;
        }
        return result;
    }

    /// <summary>Distance from <paramref name="p"/> to the nearest point of the loop (end points for open loops).</summary>
    private static double DistanceTo(Loop loop, Point2 p)
    {
        if (!loop.Closed) return Math.Min(Point2.Distance(loop.Start, p), Point2.Distance(loop.End, p));
        var best = double.PositiveInfinity;
        var pts = loop.Points;
        for (var i = 0; i < pts.Count; i++)
            best = Math.Min(best, Path2.DistanceToSegment(p, pts[i], pts[(i + 1) % pts.Count]));
        return best;
    }
    /// <summary>True when <paramref name="inner"/> lies inside the closed <paramref name="outer"/> loop (geometrically, not just by bounds).</summary>
    private static bool Contains(Loop outer, Loop inner)
    {
        if (!outer.Closed || ReferenceEquals(outer, inner)) return false;
        var bo = BoundingBox.FromPoints(outer.Points.Select(p => p.ToPoint3()));
        var bi = BoundingBox.FromPoints(inner.Points.Select(p => p.ToPoint3()));
        if (!bo.ContainsXY(bi) || !(bo.Width > bi.Width + 1e-6 || bo.Height > bi.Height + 1e-6)) return false;
        var pts = outer.Points;
        var p = inner.Points[0];
        var inside = false;
        for (int i = 0, k = pts.Count - 1; i < pts.Count; k = i++)
            if ((pts[i].Y > p.Y) != (pts[k].Y > p.Y) &&
                p.X < (pts[k].X - pts[i].X) * (p.Y - pts[i].Y) / (pts[k].Y - pts[i].Y) + pts[i].X)
                inside = !inside;
        return inside;
    }

    /// <summary>
    /// Starts a closed loop near <paramref name="target"/>. Circular loops start exactly on the ray from the
    /// centre through the target (a radial stepover, like the reference output).
    /// </summary>
    public static Loop StartAt(Loop loop, Point2 target)
    {
        if (OntoEdge(loop, target) is { } exact) return exact;
        var l = loop.StartNearest(target);
        if (!l.Closed || l.Points.Count < 8) return l;
        // The polygon only approximates arcs, so its nearest point is off by up to half a chord. If the start lies
        // on an arc (a whole circle or part of a curve), use the exact nearest point of that circle instead.
        if (LocalCircle(l.Points) is not { } circle) return l;
        var (c, r) = circle;
        // Exact circle the loop was offset from (source radius ± offset), so the start lies on the snapped path.
        if (l.SnapSources is { Count: > 0 } src && OffsetSnapper.ExactCircle(c, r, src, l.SnapOffset, out var ec, out var er))
            (c, r) = (ec, er);
        if (Point2.Distance(target, c) < 1e-9) return l;
        var start = c + (target - c).Normalized() * r;
        if (Point2.Distance(start, l.Points[0]) > 0.05) return l;
        // Replace the start and drop neighbours closer than 1 µm (they would form a micro kink).
        var pts = new List<Point2> { start };
        pts.AddRange(l.Points.Skip(1).Where(p => Point2.Distance(p, start) > 1e-3));
        return l.WithPoints(pts);
    }

    /// <summary>Whether a place lies within closed outlines (inside an odd number of them) or on one, within 0.01.</summary>
    public static bool Within(IEnumerable<List<Point2>> outlines, Point2 p)
    {
        var inside = false;
        foreach (var pts in outlines)
            for (int i = 0, k = pts.Count - 1; i < pts.Count; k = i++)
            {
                if (Path2.DistanceToSegment(p, pts[k], pts[i]) <= 0.01) return true;
                if ((pts[i].Y > p.Y) != (pts[k].Y > p.Y) &&
                    p.X < (pts[k].X - pts[i].X) * (p.Y - pts[i].Y) / (pts[k].Y - pts[i].Y) + pts[i].X)
                    inside = !inside;
            }
        return inside;
    }

    /// <summary>Whether a place is on the free side of a closed profile path or on it, within 0.01: beside the wall, not in it.</summary>
    public static bool Beside(Loop loop, Point2 p)
    {
        if (!loop.Closed) return true;
        var pts = loop.Points;
        for (int i = 0, k = pts.Count - 1; i < pts.Count; k = i++)
            if (Path2.DistanceToSegment(p, pts[k], pts[i]) <= 0.01) return true;
        return Within([pts], p) != loop.IsOutside;
    }

    /// <summary>A closed loop starting at its point nearest to <paramref name="target"/>, also between its vertices.</summary>
    public static Loop StartAtNearest(Loop loop, Point2 target)
    {
        var nearest = NearestPoint(loop, target);
        // The nearest point lies on the polygon only: a start there already is the exact one.
        if (Point2.Distance(loop.Start, nearest) <= 0.1) return loop;
        if (StartOnCornerArc(loop, target, nearest) is { } onArc) return onArc;
        var started = StartAt(loop, target);
        // On an arc the start is exact already (on the circle, not on a chord of the polygon).
        return Point2.Distance(started.Start, nearest) <= 0.01 ? started : StartAt(loop, nearest);
    }

    /// <summary>
    /// The start on the rounded corner of an offset, if <paramref name="nearest"/> lies on one: its circle around the
    /// corner of the source shape is known exactly, unlike the chords of the flattened polygon.
    /// </summary>
    private static Loop? StartOnCornerArc(Loop loop, Point2 target, Point2 nearest)
    {
        var radius = Math.Abs(loop.SnapOffset);
        if (loop.Source == null || radius < 1e-6) return null;
        foreach (var corner in loop.Source.Segments().Select(s => s.Start.XY))
        {
            if (Math.Abs(Point2.Distance(corner, nearest) - radius) > 2 * ToolpathGenerator.ChordTolerance || Point2.Distance(target, corner) < 1e-9) continue;
            var start = corner + (target - corner).Normalized() * radius;
            if (Point2.Distance(start, nearest) > 0.1) continue;
            var l = loop.StartNearest(start);
            var pts = new List<Point2> { start };
            pts.AddRange(l.Points.Skip(1).Where(p => Point2.Distance(p, start) > 1e-3));
            return l.WithPoints(pts);
        }
        return null;
    }

    /// <summary>Point of a closed loop nearest to <paramref name="target"/>, also between its vertices.</summary>
    public static Point2 NearestPoint(Loop loop, Point2 target)
    {
        var pts = loop.Points;
        var best = pts[0];
        var bestDistance = double.MaxValue;
        for (var i = 0; i < pts.Count; i++)
        {
            var p = ClosestOnEdge(pts[i], pts[(i + 1) % pts.Count], target);
            var d = Point2.Distance(p, target);
            if (d < bestDistance - 1e-9) (best, bestDistance) = (p, d);
        }
        return best;
    }

    private static Point2 ClosestOnEdge(Point2 a, Point2 b, Point2 target)
    {
        var d = b - a;
        return a + d * Math.Clamp(Point2.Dot(target - a, d) / Math.Max(Point2.Dot(d, d), 1e-18), 0, 1);
    }

    /// <summary>
    /// A closed loop starting exactly at <paramref name="target"/> if that lies on it, or null: a start between line
    /// and arc has no vertex of its own in a flattened offset, which would leave a micro segment.
    /// </summary>
    private static Loop? OntoEdge(Loop loop, Point2 target)
    {
        var pts = loop.Points;
        if (!loop.Closed || pts.Count < 3) return null;
        for (var i = 0; i < pts.Count; i++)
        {
            if (Point2.Distance(ClosestOnEdge(pts[i], pts[(i + 1) % pts.Count], target), target) > 2 * ToolpathGenerator.ChordTolerance) continue;
            var result = new List<Point2> { target };
            for (var k = 1; k <= pts.Count; k++)
            {
                var p = pts[(i + k) % pts.Count];
                // Only next to the start: a corner overcut comes back to its corner, and that point has to stay. (Without it
                // the tool went slantwise into the wall.)
                if (result.Count > 1 || Point2.Distance(p, target) > 1e-3) result.Add(p);
            }
            while (result.Count > 1 && Point2.Distance(result[^1], target) <= 1e-3) result.RemoveAt(result.Count - 1);
            return loop.WithPoints(result);
        }
        return null;
    }

    /// <summary>Circle through the points around index 0 of a closed loop, if they lie on one.</summary>
    private static (Point2 Center, double Radius)? LocalCircle(List<Point2> pts)
    {
        var n = pts.Count;
        // A whole circle is fitted best from the whole loop.
        if (ArcFitter.TryCircle(pts, 1e-3, out var fc, out var fr)) return (fc, fr);
        // Otherwise the widest span around the start that still lies on one circle (wider = more accurate centre).
        foreach (var m in new[] { 64, 32, 16, 8, 4, 2 })
        {
            if (2 * m + 1 > n) continue;
            if (Arc2.FromThreePoints(pts[n - m], pts[0], pts[m]) is not { } arc || arc.Radius > 1e4) continue;
            var ok = true;
            for (var k = -m; k <= m && ok; k++)
                ok = Math.Abs(Point2.Distance(pts[(k + n) % n], arc.Center) - arc.Radius) < 1e-3;
            if (ok) return (arc.Center, arc.Radius);
        }
        return null;
    }
    /// <summary>Point at arc-length fraction <paramref name="t"/> (0..1) along a path.</summary>
    public static Point2 PointAtFraction(Path2 path, double t)
    {
        var pts = path.Flatten(ToolpathGenerator.ChordTolerance);
        if (path.Closed) pts.Add(pts[0]);
        double total = 0;
        for (var i = 1; i < pts.Count; i++) total += Point2.Distance(pts[i - 1], pts[i]);
        var target = Math.Clamp(t, 0, 1) * total;
        double acc = 0;
        for (var i = 1; i < pts.Count; i++)
        {
            var seg = Point2.Distance(pts[i - 1], pts[i]);
            if (acc + seg >= target - 1e-12)
                return seg < 1e-12 ? pts[i] : Point2.Lerp(pts[i - 1], pts[i], (target - acc) / seg);
            acc += seg;
        }
        return pts[^1];
    }

    /// <summary>Point at arc-length <paramref name="s"/> along a closed point loop.</summary>
    public static Point2 PointAtDistance(List<Point2> pts, double s)
    {
        double acc = 0;
        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            var len = Point2.Distance(a, b);
            if (acc + len >= s && len > 1e-12) return Point2.Lerp(a, b, (s - acc) / len);
            acc += len;
        }
        return pts[0];
    }

    /// <summary>Arc-length position of the point on the loop closest to <paramref name="p"/>.</summary>
    public static double ProjectDistance(List<Point2> pts, bool closed, Point2 p)
    {
        double best = double.PositiveInfinity, bestS = 0, acc = 0;
        var n = closed ? pts.Count : pts.Count - 1;
        for (var i = 0; i < n; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            var ab = b - a;
            var len = ab.Length;
            var t = len < 1e-12 ? 0 : Math.Clamp(Point2.Dot(p - a, ab) / (len * len), 0, 1);
            var d = Point2.Distance(a + ab * t, p);
            if (d < best)
            {
                best = d;
                bestS = acc + t * len;
            }
            acc += len;
        }
        return bestS;
    }
}
