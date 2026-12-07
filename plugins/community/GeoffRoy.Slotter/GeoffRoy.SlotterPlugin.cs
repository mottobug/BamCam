// Slotter: a machining operation that cuts a horizontal slot into a vertical edge of the stock with a slot cutter
// (a disc of Tool Diameter = cutter diameter and Cutter Thickness, on a vertical arbor).
//
// The edge is a line, polyline, arc, circle or spline. The cutter runs on the side chosen with Inside / Outside, as
// for a profile; for open shapes Outside is to the right of the drawing direction (an arbitrary choice). For every
// cut width (Cut Width Increment steps up to Width Of Slot), and for every depth (Cut Depth Increment steps from
// Top Of Slot - Cutter Thickness down to Bottom Of Slot), one pass:
//
//   approach point (normal to the edge, cutter radius + Cutter Clearance from it) at the clearance plane
//   → down to the depth → in, normal to the edge, by Cutter Clearance + cut width
//   → along the edge, parallel to it, to its end → out by Cutter Clearance + cut width → up to the clearance plane.
//
// Z values are those of the underside of the cutter: the cutter fills CutDepth ... CutDepth + Cutter Thickness.

using System.ComponentModel;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;
using BamCam.Plugins;

namespace Slotter;

/// <summary>Registers the Slotter operation (Machining menu) and its toolbar button.</summary>
public sealed class Plugin : IBamCamPlugin
{
    /// <summary>
    /// Toolbar icon (SVG path data, 24 x 24, drawn as lines): the stock on the right with a slot in its left edge, the
    /// slot cutter seen from the side (a thin disc in the slot) and its arbor coming down from above.
    /// </summary>
    internal const string Icon =
        "M13,3 L22,3 L22,21 L13,21 L13,13.5 L18,13.5 L18,10.5 L13,10.5 Z " +   // stock with the slot
        "M2,10.5 L17,10.5 L17,13.5 L2,13.5 Z " +                               // cutter disc
        "M8.5,2 L8.5,10.5 M5.5,2 L11.5,2";                                     // arbor and holder

    public void Initialize(IPluginHost host)
    {
        // The plugin's own texts in the user interface language: German or English.
        var german = host.Language == "de";
        Texts.German = german;

        // The names and help texts of the operation and its parameters are translated by BamCam itself (English text
        // as the key): they are in lang/de.json beside the plugin, in the format of BamCam's own language files.
        AddTranslations();

        // Machining ▸ Slotter: added by BamCam for every registered operation type.
        host.AddOperation<SlotterOp>(SlotterGenerator.Generate);

        // The toolbar button (a plugin operation has no button of its own): the same as Machining ▸ Slotter.
        host.AddCommand(new PluginCommand
        {
            Header = german ? "_Seitennut" : "_Slotter",
           // Menu = "Machining",
            Description = german
                ? "Seitennut: fräst mit einem Scheibennutfräser eine waagrechte Nut in eine senkrechte Kante des Materials. Zuerst die Kanten auswählen."
                : "Slotter: cut a horizontal slot into a vertical edge of the stock with a slot cutter. Select the edge shapes first.",
            RequiresSelection = true,
            Icon = Icon,
            Execute = InsertOperation,
        });
    }

    /// <summary>
    /// Adds the plugin's lang folder to the folders BamCam reads language files from. It goes first, so that a user's
    /// own language file (next to BamCam or in the system folder) can still change single texts.
    /// </summary>
    private static void AddTranslations()
    {
        var dir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        if (string.IsNullOrEmpty(dir)) return;
        var lang = Path.Combine(dir, "lang");
        if (!Directory.Exists(lang) || Tr.SearchFolders.Contains(lang)) return;
        Tr.SearchFolders.Insert(0, lang);
        if (File.Exists(Path.Combine(lang, Tr.Language + ".json"))) Tr.Reload();
    }

    /// <summary>Adds a Slotter operation for the selected drawing objects to the active part, as one undo step.</summary>
    private static Task InsertOperation(ICommandContext ctx)
    {
        var shapes = ctx.Selection.Where(e => e is not PointListEntity && e is not SurfaceEntity).ToList();
        if (shapes.Count == 0)
        {
            ctx.Log(Texts.S("Slotter: select the edge shapes (line, polyline, arc, circle or spline) first.",
                "Seitennut: zuerst die Kanten auswählen (Linie, Polylinie, Bogen, Kreis oder Spline)."));
            return Task.CompletedTask;
        }

        var doc = ctx.Document;
        var op = new SlotterOp { Name = UniqueName(doc, "Slotter") };
        op.PrimitiveIds.AddRange(shapes.Select(e => e.Id));
        Part? part = null;

        //ctx.Change(Texts.S("Insert Slotter", "Seitennut einfügen"), () =>
        ctx.Change(Texts.S("Slotter", "Seitennut"), () =>
        {
            part = doc.ActivePart;
            if (doc.Units == DrawingUnits.Inches) op.UseInchDefaults();
            part.Operations.Add(op);
        });
        ctx.Log(Texts.S(
            $"{op.Name} added to {part?.Name} ({shapes.Count} object(s)). Set the tool diameter and the slot values, then generate toolpaths.",
            $"{op.Name} zu {part?.Name} hinzugefügt ({shapes.Count} Zeichnungsobjekt(e)). Werkzeugdurchmesser und Nutwerte einstellen, dann Werkzeugwege erzeugen."));
        return Task.CompletedTask;
    }

    private static string UniqueName(CadDocument doc, string stem)
    {
        var names = doc.Parts.SelectMany(p => p.Operations).Select(o => o.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; ; i++)
            if (!names.Contains(stem + i)) return stem + i;
    }
}

/// <summary>The plugin's own messages in German or English, chosen when BamCam loads the plugin.</summary>
internal static class Texts
{
    public static bool German { get; set; }

    public static string S(string english, string german) => German ? german : english;
}

/// <summary>
/// The Slotter operation: the parameters of a profile plus those of the slot. The depth values of a profile (Target
/// Depth, Depth Increment, ...) are replaced by Top / Bottom Of Slot and Cut Depth Increment, and those that mean
/// nothing for a slot cutter are hidden.
/// </summary>
public sealed class SlotterOp : AreaOp, IInchDefaults
{
    public override string XmlName => "MOPSlotter";
    public override string DisplayType => "Slotter";

    [Param(54, "Cutting"),
     Description("Side of the shapes on which the cutter runs; the slot is cut into the material on the other side. For open shapes Outside is to the right of the drawing direction.")]
    public CamParam<InsideOutside> InsideOutside { get; set; } = new(BamCam.Core.Cam.InsideOutside.Outside);

    [Param(80, "Slot"), DisplayName("Cutter Thickness"),
     Description("Thickness (height) of the slot cutter's disc. Its diameter is the Tool Diameter.")]
    public CamParam<double> CutterThickness { get; set; } = new(3);

    [Param(81, "Slot"), DisplayName("Top Of Slot"),
     Description("Z of the top of the slot. The first pass has the top of the cutter here.")]
    public CamParam<double> TopOfSlot { get; set; } = new(-2);

    [Param(82, "Slot"), DisplayName("Bottom Of Slot"),
     Description("Z of the bottom of the slot. The last pass has the underside of the cutter here.")]
    public CamParam<double> BottomOfSlot { get; set; } = new(-8);

    [Param(83, "Slot"), DisplayName("Width Of Slot"),
     Description("Depth of the slot into the material, measured from the edge. Must be less than the cutter radius, so that the arbor stays clear of the stock.")]
    public CamParam<double> WidthOfSlot { get; set; } = new(6);

    [Param(84, "Slot"), DisplayName("Cutter Clearance"),
     Description("Gap between the cutter and the edge while the cutter goes down and up beside the stock.")]
    public CamParam<double> CutterClearance { get; set; } = new(2);

    [Param(85, "Slot"), DisplayName("Cut Width Increment"),
     Description("Width added into the material by each round of passes. 0 = the full Width Of Slot at once.")]
    public CamParam<double> CutWidthIncrement { get; set; } = new(2);

    [Param(86, "Slot"), DisplayName("Cut Depth Increment"),
     Description("Step down between passes at each cut width: more than 0 and at most the Cutter Thickness.")]
    public CamParam<double> CutDepthIncrement { get; set; } = new(2);

    public override IReadOnlySet<string> HiddenParameters => Hidden;

    // Replaced by the slot values, or without meaning for a slot cutter that follows the edge from start to end.
    private static readonly HashSet<string> Hidden =
    [
        nameof(TargetDepth), nameof(DepthIncrement), nameof(FinalDepthIncrement),
        nameof(StepOver), nameof(StepoverFeedrate), nameof(CutOrdering), nameof(MillingDirection),
        nameof(CollisionDetection), nameof(LeadInMove), nameof(LeadOutMove), nameof(RoughingClearance),
    ];

    // The cutter's diameter sets every position: BamCam reports a missing diameter as for its own pocket.
    public override bool NeedsToolDiameter => true;

    public void UseInchDefaults()
    {
        CutterThickness.Value = 0.125;
        TopOfSlot.Value = -0.08;
        BottomOfSlot.Value = -0.32;
        WidthOfSlot.Value = 0.25;
        CutterClearance.Value = 0.08;
        CutWidthIncrement.Value = 0.08;
        CutDepthIncrement.Value = 0.08;
    }
}

/// <summary>Toolpath of the Slotter operation.</summary>
internal static class SlotterGenerator
{
    /// <summary>A message for the user that ends the calculation without a toolpath.</summary>
    private sealed class Problem(string message) : Exception(message);

    /// <summary>The moves of one cut width along one edge (the same at every depth).</summary>
    private sealed record Pass(double Width, Point2 Approach, Point2 Entry, List<Point2> Along, Point2 Exit);

    /// <summary>One edge with its passes, widest last.</summary>
    private sealed record EdgePlan(Point2 Start, List<Pass> Passes);

    public static void Generate(ToolpathContext ctx, SlotterOp op, Toolpath tp)
    {
        try
        {
            var plans = Plan(ctx, op, tp, out var depths);
            if (plans.Count > 0) Emit(ctx, tp, plans, depths);
        }
        catch (Problem problem)
        {
            tp.Moves.Clear();
            tp.Warnings.Add($"{op.Name}: {problem.Message}");
        }
    }

    // ---------------------------------------------------------------- values

    /// <summary>Checks the values and computes every pass before a single move is written (an error leaves no toolpath).</summary>
    private static List<EdgePlan> Plan(ToolpathContext ctx, SlotterOp op, Toolpath tp, out List<double> depths)
    {
        var r = ctx.ToolRadius;
        var thickness = op.CutterThickness.Value;
        var top = op.TopOfSlot.Value;
        var bottom = op.BottomOfSlot.Value;
        var width = op.WidthOfSlot.Value;
        var clearance = op.CutterClearance.Value;
        var widthInc = op.CutWidthIncrement.Value;
        var depthInc = op.CutDepthIncrement.Value;
        const double eps = 1e-9;

        if (ctx.ToolDiameter <= 0) throw new Problem(Texts.S("the Tool Diameter (cutter diameter) must be more than 0.", "der Werkzeugdurchmesser (Fräserdurchmesser) muss größer als 0 sein."));
        if (thickness <= 0) throw new Problem(Texts.S("Cutter Thickness must be more than 0.", "die Fräserdicke muss größer als 0 sein."));
        if (depthInc <= 0 || depthInc > thickness + eps) throw new Problem(Texts.S("Cut Depth Increment must be more than 0 and at most the Cutter Thickness.", "die Zustellung in Z muss größer als 0 und höchstens so groß wie die Fräserdicke sein."));
        if (top - thickness < bottom - eps) throw new Problem(Texts.S("the slot (Top Of Slot - Bottom Of Slot) is thinner than the Cutter Thickness.", "die Nut (Oberkante Nut - Unterkante Nut) ist schmaler als die Fräserdicke."));
        if (width <= 0) throw new Problem(Texts.S("Width Of Slot must be more than 0.", "die Nuttiefe muss größer als 0 sein."));
        if (width >= r - eps) throw new Problem(Texts.S("Width Of Slot must be less than the cutter radius (Tool Diameter / 2), so that the arbor stays clear of the stock.", "die Nuttiefe muss kleiner als der Fräserradius (Werkzeugdurchmesser / 2) sein, damit der Fräserdorn das Material nicht berührt."));
        if (clearance < 0) throw new Problem(Texts.S("Cutter Clearance must not be negative.", "der Fräserabstand darf nicht negativ sein."));
        if (widthInc < 0) throw new Problem(Texts.S("Cut Width Increment must not be negative.", "die Zustellung der Nuttiefe darf nicht negativ sein."));
        if (ctx.Clearance < top + eps) throw new Problem(Texts.S("the Clearance Plane must be above Top Of Slot.", "die Sicherheitsebene muss über der Oberkante der Nut liegen."));
        if (top > ctx.StockSurface + eps) tp.Warnings.Add($"{op.Name}: " + Texts.S("Top Of Slot is above the Stock Surface.", "die Oberkante der Nut liegt über der Materialoberfläche."));

        // Steps 3 and 6: cut widths. Steps 4 and 5.6: depths of the cutter's underside at each width.
        var widths = new List<double>();
        var w = widthInc <= eps ? width : Math.Min(widthInc, width);
        widths.Add(w);
        while (w < width - eps)
        {
            w = w + widthInc < width ? w + widthInc : width;
            widths.Add(w);
        }
        depths = [];
        var z = top - thickness;
        depths.Add(z);
        while (z > bottom + eps)
        {
            z = z - depthInc > bottom ? Math.Round(z - depthInc, 9) : bottom;
            depths.Add(z);
        }

        var outside = op.InsideOutside.Value == InsideOutside.Outside;
        var startXY = op.StartXY;
        var plans = new List<EdgePlan>();
        foreach (var (entity, source) in ctx.SourcePaths())
        {
            ctx.Cancel.ThrowIfCancellationRequested();
            if (source.Count < 2 || source.Length < eps) continue;
            plans.Add(PlanEdge(ctx, source, outside, startXY, r, clearance, widths, entity.Id));
        }
        if (plans.Count == 0) tp.Warnings.Add($"{op.Name}: " + Texts.S("no edge shapes (line, polyline, arc, circle or spline) to cut.", 
            "keine Kanten (Linie, Polylinie, Bogen, Kreis oder Spline) zu bearbeiten."));
        return plans;
    }

    // ---------------------------------------------------------------- geometry

    private static EdgePlan PlanEdge(ToolpathContext ctx, Path2 edge, bool outside, Point2? startXY, double r, double clearance,
        List<double> widths, int id)
    {
        var closed = edge.Closed;

        // Start Point (Options), if set: a closed edge starts nearest to it, an open one at its nearer end.
        var right = closed ? outside != edge.IsClockwise : outside;   // CCW: the outside is to the right
        if (startXY is { } sp)
        {
            if (closed) edge = edge.StartAt(sp);
            else if (Point2.Distance(sp, edge.EndPoint.XY) < Point2.Distance(sp, edge.StartPoint.XY))
            {
                edge = edge.Reversed();
                right = !right;   // the same side of the shape
            }
        }

        var flat = Dedupe(edge.Flatten(Tolerance.Chord), closed);
        if (flat.Count < 2) throw new Problem(Texts.S($"drawing object {id} is too short to follow.", $"Zeichnungsobjekt {id} ist zu kurz, um ihm zu folgen."));
        var sign = right ? 1.0 : -1.0;
        var n0 = Normal(flat[0], flat[1]) * sign;                 // towards the cutter's side
        var nEnd = closed ? n0 : Normal(flat[^2], flat[^1]) * sign;
        var p0 = flat[0];
        var pEnd = closed ? flat[0] : flat[^1];

        var passes = new List<Pass>();
        foreach (var w in widths)
        {
            ctx.Cancel.ThrowIfCancellationRequested();
            var offset = r - w;                                    // tool centre from the edge (> 0, checked)
            var approach = p0 + n0 * (r + clearance);              // step 5
            var entry = p0 + n0 * offset;                          // step 5.2: Cutter Clearance + width towards the edge
            var exit = pEnd + nEnd * (r + clearance);              // step 5.4

            List<Point2> along;                                    // step 5.3: parallel to the edge
            if (closed)
            {
                var loops = Polygons.Offset([edge], outside ? offset : -offset);
                if (loops.Count == 0)
                    throw new Problem(Texts.S($"not enough room for the cutter inside drawing object {id}.", $"in Zeichnungsobjekt {id} ist nicht genug Platz für den Fräser."));
                if (loops.Count > 1)
                    throw new Problem(Texts.S(
                        $"not enough room for the cutter along drawing object {id}: the edge comes too close to itself for a cut width of {w:0.###}.",
                        $"entlang Zeichnungsobjekt {id} ist nicht genug Platz für den Fräser: Die Kante kommt sich bei einer Nuttiefe von {w:0.###} selbst zu nahe."));
                var loop = Polygons.EnsureOrientation(loops[0], ccw: !edge.IsClockwise).StartAt(entry);
                along = Dedupe(loop.Flatten(Tolerance.Chord), closed: true);
                along.Add(along[0]);                                // all the way round, back to the start
                if (Point2.Distance(along[0], entry) > 1e-6) along.Insert(0, entry);
                if (Point2.Distance(along[^1], entry) > 1e-6) along.Add(entry);
            }
            else
            {
                along = Polygons.OffsetOpenSide(edge, offset, right, Tolerance.Chord);
            }

            // Step 5.3.1: the cutter must not reach another part of the edge further along it.
            var centres = new List<Point2> { approach };
            centres.AddRange(along);
            centres.Add(exit);
            CheckRoom(ctx, flat, closed, centres, r, window: 4 * r, id);
            // And it must nowhere cut deeper than the cut width (e.g. going in at an inside corner of a closed shape).
            CheckDepth(ctx, flat, closed, centres, offset, r, id);

            passes.Add(new Pass(w, approach, entry, along, exit));
        }
        return new EdgePlan(p0, passes);
    }

    /// <summary>Unit normal to the right of the direction a → b.</summary>
    private static Point2 Normal(Point2 a, Point2 b)
    {
        var d = (b - a).Normalized();
        return new Point2(d.Y, -d.X);
    }

    private static List<Point2> Dedupe(List<Point2> pts, bool closed)
    {
        var result = new List<Point2>(pts.Count);
        foreach (var p in pts)
            if (result.Count == 0 || Point2.Distance(result[^1], p) > 1e-9) result.Add(p);
        if (closed && result.Count > 1 && Point2.Distance(result[^1], result[0]) <= 1e-9) result.RemoveAt(result.Count - 1);
        return result;
    }

    /// <summary>
    /// Step 5.3.1: at every cutter position, the disc (radius <paramref name="r"/>) may only touch the edge near the
    /// point it is cutting: within <paramref name="window"/> along the edge. Two cutter diameters are used rather than
    /// one, because going round an inside corner of 90° the disc rightly cuts into the next wall up to about 1.5
    /// diameters along the edge. If it reaches any part of the edge further away (the far side of a narrow gap, a
    /// neighbouring tooth of a concave outline, ...), there is no room for the cutter: the calculation stops with an
    /// error and no toolpath.
    /// </summary>
    private static void CheckRoom(ToolpathContext ctx, List<Point2> edge, bool closed, List<Point2> centres, double r, double window, int id)
    {
        // Edge as segments with their arc length positions.
        var count = closed ? edge.Count : edge.Count - 1;
        var s = new double[count + 1];
        for (var k = 0; k < count; k++) s[k + 1] = s[k] + Point2.Distance(edge[k], edge[(k + 1) % edge.Count]);
        var length = s[count];
        if (closed && 2 * window >= length) return;   // the whole edge is "near": nothing to check

        var tol = Math.Max(1e-6, r * 1e-6);
        var step = Math.Max(r / 8, 1e-3);
        foreach (var c in Densify(centres, step))
        {
            ctx.Cancel.ThrowIfCancellationRequested();

            // Where along the edge the cutter is: the nearest point of the edge.
            double s0 = 0, best = double.PositiveInfinity;
            for (var k = 0; k < count; k++)
            {
                var (a, b) = (edge[k], edge[(k + 1) % edge.Count]);
                var t = Project(c, a, b);
                var d = Point2.Distance(c, a + (b - a) * t);
                if (d < best) { best = d; s0 = s[k] + (s[k + 1] - s[k]) * t; }
            }

            var near = NearIntervals(s0, window, length, closed);
            for (var k = 0; k < count; k++)
            {
                var (a, b) = (edge[k], edge[(k + 1) % edge.Count]);
                var (sa, sb) = (s[k], s[k + 1]);
                if (sb - sa < 1e-12) continue;
                // Quick reject: the segment is out of reach.
                if (Path2.DistanceToSegment(c, a, b) >= r - tol) continue;
                foreach (var (ta, tb) in Subtract(sa, sb, near))
                {
                    var pa = a + (b - a) * ((ta - sa) / (sb - sa));
                    var pb = a + (b - a) * ((tb - sa) / (sb - sa));
                    if (Path2.DistanceToSegment(c, pa, pb) < r - tol)
                        throw new Problem(Texts.S(
                            $"not enough room for the cutter near X={c.X:0.###} Y={c.Y:0.###}: it would cut into another part of drawing object {id}. " +
                            "Use a smaller cutter, a smaller Width Of Slot or Cutter Clearance, or the other side.",
                            $"nicht genug Platz für den Fräser bei X={c.X:0.###} Y={c.Y:0.###}: Er würde in einen anderen Teil von Zeichnungsobjekt {id} fräsen. " +
                            "Einen kleineren Fräser, eine kleinere Nuttiefe oder einen kleineren Fräserabstand verwenden, oder die andere Seite wählen."));
                }
            }
        }
    }

    /// <summary>
    /// The tool centre must stay at least <paramref name="offset"/> (cutter radius - cut width) from every point of the
    /// edge, otherwise the slot would be cut deeper than asked somewhere.
    /// </summary>
    private static void CheckDepth(ToolpathContext ctx, List<Point2> edge, bool closed, List<Point2> centres, double offset, double r, int id)
    {
        var count = closed ? edge.Count : edge.Count - 1;
        var tol = Math.Max(4 * Tolerance.Chord, offset * 1e-4);
        foreach (var c in Densify(centres, Math.Max(r / 8, 1e-3)))
        {
            ctx.Cancel.ThrowIfCancellationRequested();
            for (var k = 0; k < count; k++)
            {
                if (Path2.DistanceToSegment(c, edge[k], edge[(k + 1) % edge.Count]) >= offset - tol) continue;
                throw new Problem(Texts.S(
                    $"the cutter would cut deeper than the slot width near X={c.X:0.###} Y={c.Y:0.###} on drawing object {id}. " +
                    (closed ? "If the shape starts at an inside corner, set a Start Point (Options) on a straight side." : "The edge turns too sharply for this cutter."),
                    $"der Fräser würde bei X={c.X:0.###} Y={c.Y:0.###} an Zeichnungsobjekt {id} tiefer als die Nuttiefe fräsen. " +
                    (closed ? "Beginnt die Form an einer Innenecke, einen Startpunkt (Optionen) auf einer geraden Seite setzen." : "Die Kante ist für diesen Fräser zu stark gekrümmt.")));
            }
        }
    }

    private static double Project(Point2 p, Point2 a, Point2 b)
    {
        var ab = b - a;
        var len2 = ab.LengthSquared;
        return len2 < 1e-18 ? 0 : Math.Clamp(Point2.Dot(p - a, ab) / len2, 0, 1);
    }

    /// <summary>Arc length intervals within <paramref name="window"/> of <paramref name="s0"/> (wrapping round a closed edge).</summary>
    private static List<(double, double)> NearIntervals(double s0, double window, double length, bool closed)
    {
        var (lo, hi) = (s0 - window, s0 + window);
        if (!closed) return [(Math.Max(0, lo), Math.Min(length, hi))];
        if (lo < 0) return [(0, hi), (length + lo, length)];
        if (hi > length) return [(lo, length), (0, hi - length)];
        return [(lo, hi)];
    }

    /// <summary>The parts of [a, b] outside all <paramref name="cut"/> intervals.</summary>
    private static IEnumerable<(double, double)> Subtract(double a, double b, List<(double Lo, double Hi)> cut)
    {
        var parts = new List<(double, double)> { (a, b) };
        foreach (var (lo, hi) in cut)
        {
            var next = new List<(double, double)>();
            foreach (var (pa, pb) in parts)
            {
                if (hi <= pa || lo >= pb) { next.Add((pa, pb)); continue; }
                if (lo > pa) next.Add((pa, lo));
                if (hi < pb) next.Add((hi, pb));
            }
            parts = next;
        }
        return parts.Where(p => p.Item2 - p.Item1 > 1e-9);
    }

    /// <summary>The points of a polyline with extra points so that none are further apart than <paramref name="step"/>.</summary>
    private static IEnumerable<Point2> Densify(List<Point2> pts, double step)
    {
        for (var i = 0; i < pts.Count; i++)
        {
            if (i > 0)
            {
                var (a, b) = (pts[i - 1], pts[i]);
                var n = (int)Math.Ceiling(Point2.Distance(a, b) / step);
                for (var j = 1; j < n; j++) yield return a + (b - a) * ((double)j / n);
            }
            yield return pts[i];
        }
    }

    // ---------------------------------------------------------------- moves

    private static void Emit(ToolpathContext ctx, Toolpath tp, List<EdgePlan> plans, List<double> depths)
    {
        var safe = ctx.Clearance;
        var plunge = ctx.PlungeFeed;
        var cut = ctx.CutFeed;
        // Rapid down to just above the stock surface; the cutter is beside the stock, clear of the edge.
        var near = Math.Min(safe, ctx.StockSurface + ctx.FastPlungeHeight);

        foreach (var plan in plans)
        {
            // Steps 1 and 2: the clearance plane, then above the start of the edge.
            tp.Add(Move.Rapid(plan.Start.ToPoint3(safe)));
            foreach (var pass in plan.Passes)
            {
                foreach (var z in depths)
                {
                    ctx.Cancel.ThrowIfCancellationRequested();
                    tp.Add(Move.Rapid(pass.Approach.ToPoint3(safe)));                       // 5
                    if (near < safe - 1e-9 && near > z + 1e-9) tp.Add(Move.Rapid(pass.Approach.ToPoint3(near)));
                    tp.Add(Move.Line(pass.Approach.ToPoint3(z), plunge));                    // 5.1
                    tp.Add(Move.Line(pass.Entry.ToPoint3(z), cut));                          // 5.2
                    var at = pass.Entry;
                    foreach (var p in pass.Along)                                            // 5.3
                    {
                        if (Point2.Distance(p, at) <= 1e-9) continue;
                        tp.Add(Move.Line(p.ToPoint3(z), cut));
                        at = p;
                    }
                    tp.Add(Move.Line(pass.Exit.ToPoint3(z), cut));                           // 5.4
                    tp.Add(Move.Rapid(pass.Exit.ToPoint3(safe)));                            // 5.5
                }
            }
        }
    }
}
