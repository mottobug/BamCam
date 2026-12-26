using BamCam.Core.Cam;
using BamCam.Core.Model;
using BamCam.IO.Cb;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Services;

/// <summary>
/// Makes machining operations for drawing objects with the values the Machining menu gives them (units, style, stock,
/// inside or outside). Used by the menu and by AI assistants (<see cref="Mcp.McpTools"/>).
/// </summary>
public static class OperationBuilder
{
    /// <summary>One operation made: its objects, and the side found for a profile or plasma cut.</summary>
    public readonly record struct Built(MachineOp Op, List<Entity> Objects, InsideOutside? Side);

    /// <summary>Why the operation cannot be made for these objects (as a message to the user), or null.</summary>
    public static string? Refusal(MachineOp op, IReadOnlyList<Entity> objects)
    {
        if (op is Profile3DOp && !objects.Any(e => e is SurfaceEntity))
            return T("Select surface (mesh) objects before inserting a 3D Profile operation. Import meshes with File > Open (.stl).");
        // Face milling without a selection faces the stock.
        if (op is DrillOp ? !objects.Any() : op is not FaceMillingOp && !objects.Any(e => e is not PointListEntity))
            return F("Select drawing objects before inserting a {0} operation.", T(op.DisplayType));
        return null;
    }

    /// <summary>
    /// Adds the operation to the part as one undo step. Holes and outlines chosen together give two profiles.
    /// </summary>
    /// <param name="contours">The chosen outlines of a sketch, or null for all of them.</param>
    /// <param name="configure">Further values, set in the same undo step after the defaults.</param>
    public static List<Built> Add(DocumentSession session, MachineOp op, IReadOnlyList<Entity> objects, Part part,
        Func<SketchEntity, IEnumerable<ContourRef>?>? contours = null, Action<MachineOp>? configure = null)
    {
        var doc = session.Document;
        // A profile cuts inside where the objects are holes (inside other outlines of the drawing), else outside. Holes and
        // outlines selected together give two profiles: the holes first, while the part is still held by its outline.
        // Plasma likewise (its holes on their own are cut inside, with the lead moves in the hole).
        var groups = new List<Built>();
        if (op is ProfileOp or PlasmaOp)
        {
            var (holes, rest) = ProfileSides.Split(doc, objects);
            if (holes.Count > 0 && rest.Count > 0)
            {
                groups.Add(new(op, holes, InsideOutside.Inside));
                groups.Add(new(op.CloneOp(), rest, InsideOutside.Outside));
            }
            // Outlines alone: a profile cuts outside; a plasma cut keeps Automatic (an island in them is cut as a hole).
            else groups.Add(new(op, objects.ToList(), holes.Count > 0 ? InsideOutside.Inside : op is ProfileOp ? InsideOutside.Outside : null));
        }
        else groups.Add(new(op, objects.ToList(), null));
        var taken = new HashSet<string>();
        foreach (var (o, own, _) in groups)
        {
            o.Name = UniqueName(doc, o, taken);
            taken.Add(o.Name);
            o.PrimitiveIds.AddRange(own.Select(e => e.Id));
            // Sketches of which single outlines were clicked: only those.
            foreach (var sketch in own.OfType<SketchEntity>())
                if (contours?.Invoke(sketch) is { } refs) o.Contours.AddRange(refs);
        }
        session.Execute(F("Insert {0}", T(op.DisplayType)), () =>
        {
            foreach (var (o, own, side) in groups)
            {
                part.Operations.Add(o);
                if (CamLibraries.FindStyleLibrary(doc, part) == null) ApplyUnitDefaults(doc, o);
                LibraryFiles.ApplyStyle(doc, o);
                if (o is IInchDefaults inchOp && doc.Units == DrawingUnits.Inches) inchOp.UseInchDefaults();
                var stockEmpty = (part.Stock.IsEmpty ? doc.Machining.Stock : part.Stock).IsEmpty;
                if (o is Profile3DOp p3 && stockEmpty)
                {
                    // Without stock: machine from the top of the selected meshes down to their lowest point.
                    var b = Core.Cad.CadOps.Bounds(own.OfType<SurfaceEntity>());
                    p3.StockSurface.Set(Math.Round(b.Max.Z, 3));
                    p3.TargetDepth.Set(Math.Round(b.Min.Z, 3));
                }
                // Turning starts at the radius of the stock (and follows it when the stock changes), unless the style
                // gives a Stock Surface.
                if (o is TurningOp turning && !LibraryFiles.StyleSets(doc, o, "StockSurface"))
                {
                    var stock = part.Stock.IsEmpty ? doc.Machining.Stock : part.Stock;
                    if (!stock.IsEmpty) turning.StockSurface.Value = stock.SurfaceZ;
                    turning.StockSurface.State = ParamState.Auto;
                }
                if (o is DepthOp depth && (depth.TargetDepth.Value >= depth.StockSurface.Value && (stockEmpty || depth.TargetDepth.State != ParamState.Auto)))
                    depth.TargetDepth.Set(doc.Units == DrawingUnits.Inches ? -0.04 : -1);
                // The side found from the drawing, unless the style sets one.
                if (o is ProfileOp profile && side is { } s && profile.InsideOutside.Value != s && !LibraryFiles.StyleSets(doc, o, "InsideOutside"))
                    profile.InsideOutside.Set(s);
                if (o is PlasmaOp plasma && side is { } k && !LibraryFiles.StyleSets(doc, o, "KerfSide"))
                    plasma.KerfSide.Set(k == InsideOutside.Inside ? PlasmaKerfSide.Inside : PlasmaKerfSide.Outside);
                configure?.Invoke(o);
            }
        });
        return groups;
    }

    /// <summary>"Profile1", "Pocket3": the first free name for the kind of operation.</summary>
    public static string UniqueName(CadDocument doc, MachineOp op, IEnumerable<string>? taken = null)
    {
        var type = op.DisplayType.Split(" (")[0].Replace(" ", "").Replace("(", "").Replace(")", "");
        var all = doc.Parts.SelectMany(p => p.Operations).Select(o => o.Name).Concat(taken ?? []).ToHashSet();
        for (var i = 1; ; i++)
            if (!all.Contains(type + i)) return type + i;
    }

    private static void ApplyUnitDefaults(CadDocument doc, MachineOp op)
    {
        op.ToolDiameter.Value = doc.Machining.ToolDiameter > 0 ? doc.Machining.ToolDiameter : op.ToolDiameter.Value;
        if (doc.Machining.ToolNumber > 0) op.ToolNumber.Value = doc.Machining.ToolNumber;
        if (doc.Units != DrawingUnits.Inches) return;
        op.PlungeFeedrate.Value = 10;
        op.CutFeedrate.Value = 30;
        op.ClearancePlane.Value = 0.125;
        if (op is DepthOp d)
        {
            d.DepthIncrement.Value = 0.015;
            d.TargetDepth.Value = -0.04;
        }
    }
}
