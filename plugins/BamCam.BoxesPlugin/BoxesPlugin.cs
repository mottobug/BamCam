using System.ComponentModel;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Plugins;

namespace Boxes;

/// <summary>
/// Draw ▸ Box with Finger Joints: a box of flat panels joined by finger joints, laid out flat for cutting, optionally
/// with dividers and the machining operations. The box stays one object: a double-click opens its values again.
/// </summary>
public sealed class BoxesPlugin : IBamCamPlugin
{
    /// <summary>The values of the last box, as the start for the next one (in this session).</summary>
    private static readonly NewBoxValues Last = new();

    public void Initialize(IPluginHost host)
    {
        var german = host.Language == "de";
        host.AddEntityType<BoxEntity>();
        host.AddCommand(new PluginCommand
        {
            Header = german ? "_Kiste mit Fingerzinken..." : "_Box with Finger Joints...",
            Menu = "Draw",
            Description = german
                ? "Kiste aus Platten mit Fingerzinken, flach zum Ausschneiden ausgelegt, mit Trennwänden und Bearbeitungen"
                : "Box of flat panels with finger joints, laid out flat for cutting, with dividers and machining",
            Icon = "M3,8 L12,4 L21,8 L21,17 L12,21 L3,17 Z M3,8 L12,12 L21,8 M12,12 L12,21",
            Execute = async ctx =>
            {
                if (!await ctx.AskValues(german ? "Kiste mit Fingerzinken" : "Box with Finger Joints", Last, () => Last.Preview())) return;
                Create(ctx, Last, german);
            },
        });
        host.AddEntityEditor<BoxEntity>(async (ctx, box) =>
        {
            var values = new BoxValues();
            values.CopyFrom(box);
            if (!await ctx.AskValues(german ? "Kiste mit Fingerzinken" : "Box with Finger Joints", values, () => values.Preview())) return;
            ctx.Change(german ? "Kiste ändern" : "Change box", () =>
            {
                var all = ctx.Document.AllEntities().OfType<BoxEntity>().Where(b => b.BoxName == box.BoxName).ToList();
                foreach (var b in all)
                {
                    values.CopyTo(b);
                    b.Invalidate();
                }
                // Dividers added to a box without them: the object of their pockets.
                if (values.HasPockets && all.All(b => b.Part != BoxPart.Pockets) && box.Layer is { } layer)
                {
                    var pockets = new BoxEntity { BoxName = box.BoxName, Part = BoxPart.Pockets, Transform = box.Transform };
                    values.CopyTo(pockets);
                    ctx.Document.AddEntity(pockets, layer);
                }
            });
        });
    }

    /// <summary>The box (and the object of its pockets), and the operations if wanted, as one undo step.</summary>
    private static void Create(ICommandContext ctx, NewBoxValues values, bool german)
    {
        var doc = ctx.Document;
        var name = NextName(doc);
        var created = new List<Entity>();
        ctx.Change(german ? "Kiste zeichnen" : "Draw box", () =>
        {
            var panels = new BoxEntity { BoxName = name, Part = BoxPart.Panels };
            values.CopyTo(panels);
            created.Add(doc.AddEntity(panels, doc.ActiveLayer));
            BoxEntity? pockets = null;
            if (values.HasPockets)
            {
                pockets = new BoxEntity { BoxName = name, Part = BoxPart.Pockets };
                values.CopyTo(pockets);
                created.Add(doc.AddEntity(pockets, doc.ActiveLayer));
            }
            if (values.CreateMachining)
                foreach (var op in Machining(name, panels, pockets, values, german)) doc.ActivePart.Operations.Add(op);
        });
        ctx.Select(created);
        if (!values.CreateMachining) return;
        if (values.Dogbones && Math.Abs(values.DogboneDiameter - values.ToolDiameter) > 1e-9)
            ctx.Log(german
                ? "Kiste: Der Dogbone-Durchmesser ist nicht der Werkzeugdurchmesser; mit einem größeren Werkzeug schließen die Zinken nicht."
                : "Box: the dogbone diameter is not the tool diameter; with a larger tool the joints do not close.");
        if (values.HasPockets && values.ToolDiameter > values.Thickness + values.Clearance - 1e-9)
            ctx.Log(german
                ? "Kiste: Das Werkzeug ist für die Nuten der Trennwände zu groß; sie sind so breit wie das Material."
                : "Box: the tool is too large for the slots of the dividers; they are as wide as the material.");
    }

    /// <summary>
    /// The operations that cut a box: the slots for the dividers (a profile inside over their whole width), then the
    /// panels out (a profile outside with holding tabs). Both clear the inside corners (Corner Overcut) unless the box
    /// has dogbones, so that the square fingers and divider ends fit although the tool is round.
    /// </summary>
    public static List<MachineOp> Machining(string name, BoxEntity panels, BoxEntity? pockets, NewBoxValues values, bool german)
    {
        var t = values.Thickness;
        var overcut = !values.Dogbones;
        var ops = new List<MachineOp>();
        if (pockets != null)
        {
            var slots = new ProfileOp { Name = $"{name} {(german ? "Nuten" : "slots")}" };
            slots.PrimitiveIds.Add(pockets.Id);
            slots.InsideOutside.Set(InsideOutside.Inside);
            slots.CutWidth.Set(t + values.Clearance);
            slots.CornerOvercut.Set(overcut);
            slots.ToolDiameter.Set(values.ToolDiameter);
            slots.StockSurface.Set(0);
            slots.TargetDepth.Set(-Math.Clamp(values.SlotDepth, 0, 0.9) * t);
            slots.DepthIncrement.Set(values.DepthIncrement);
            ops.Add(slots);
        }
        var profile = new ProfileOp { Name = $"{name} {(german ? "Platten" : "panels")}" };
        profile.PrimitiveIds.Add(panels.Id);
        profile.InsideOutside.Set(InsideOutside.Outside);
        profile.CornerOvercut.Set(overcut);
        profile.ToolDiameter.Set(values.ToolDiameter);
        profile.StockSurface.Set(0);
        profile.TargetDepth.Set(-(t + values.CutThrough));
        profile.DepthIncrement.Set(values.DepthIncrement);
        if (values.HoldingTabs)
            profile.HoldingTabs.Set(new HoldingTabSettings(TabMethod.Automatic, Width: Math.Max(3, values.ToolDiameter), Height: Math.Min(2, t / 2), MinimumTabs: 2, MaximumTabs: 4));
        ops.Add(profile);
        return ops;
    }

    private static string NextName(CadDocument doc)
    {
        var used = doc.AllEntities().OfType<BoxEntity>().Select(b => b.BoxName).ToHashSet();
        var k = 1;
        while (used.Contains($"Box {k}")) k++;
        return $"Box {k}";
    }
}

/// <summary>Which part of a box an object is: the outlines of the panels, or the pockets for the dividers.</summary>
public enum BoxPart { Panels, Pockets }

/// <summary>
/// A box with finger joints: its panels laid out flat (<see cref="BoxPart.Panels"/>), or the pockets in them for the
/// dividers (<see cref="BoxPart.Pockets"/>), which need another operation. Both objects of a box have the same values
/// and name; a double-click on either changes both.
/// </summary>
public sealed class BoxEntity : ParametricEntity
{
    public override string ParametricType => "bamcam.box";
    public override string TypeName => Part == BoxPart.Pockets ? "Box Pockets" : "Box";

    [Category("Box"), DisplayName("Box Name"), Description("The objects of one box (panels and pockets) have the same name.")]
    public string BoxName { get; set; } = "Box 1";

    [Category("Box"), Description("Panels: the outlines, cut out (profile outside). Pockets: the slots for the dividers, a pocket into the inside face.")]
    public BoxPart Part { get; set; } = BoxPart.Panels;

    [Category("Box")] public int Sides { get; set; } = 4;
    [Category("Box")] public double Width { get; set; } = 120;
    [Category("Box")] public double Depth { get; set; } = 80;
    [Category("Box")] public double Radius { get; set; } = 60;
    [Category("Box")] public double Height { get; set; } = 50;
    [Category("Box")] public BoxMeasure Measure { get; set; } = BoxMeasure.Outside;
    [Category("Box")] public BoxKind Kind { get; set; } = BoxKind.Open;
    [Category("Joints")] public double Thickness { get; set; } = 6;
    [Category("Joints"), DisplayName("Finger Width")] public double FingerWidth { get; set; } = 15;
    [Category("Joints")] public double Clearance { get; set; } = 0.05;
    [Category("Joints")] public double Overlength { get; set; }
    [Category("Joints")] public bool Dogbones { get; set; }
    [Category("Joints"), DisplayName("Dogbone Diameter")] public double DogboneDiameter { get; set; } = 3;
    [Category("Dividers"), DisplayName("Dividers X")] public int DividersX { get; set; }
    [Category("Dividers"), DisplayName("Dividers Y")] public int DividersY { get; set; }
    [Category("Dividers"), DisplayName("Slot Depth")] public double SlotDepth { get; set; } = 0.5;
    [Category("Layout")] public double Gap { get; set; } = 10;

    [Category("Box"), DisplayName("Note")]
    public string Note => string.Join(" ", Notes());

    private List<string>? _notes;

    private List<string> Notes()
    {
        if (_notes == null) _ = Generate()?.ToList();
        return _notes ?? [];
    }

    /// <summary>The values are changed by a double-click (so that both objects of a box keep the same ones).</summary>
    public override IReadOnlySet<string> HiddenParameters => ChangedByDoubleClick;

    private static readonly HashSet<string> ChangedByDoubleClick =
    [
        nameof(Part), nameof(Sides), nameof(Width), nameof(Depth), nameof(Radius), nameof(Height), nameof(Measure), nameof(Kind),
        nameof(Thickness), nameof(FingerWidth), nameof(Clearance), nameof(Overlength), nameof(Dogbones), nameof(DogboneDiameter),
        nameof(DividersX), nameof(DividersY), nameof(SlotDepth), nameof(Gap),
    ];

    internal BoxSpec Spec => new()
    {
        Sides = Sides, Width = Width, Depth = Depth, Radius = Radius, Height = Height, Measure = Measure, Kind = Kind,
        Thickness = Thickness, FingerWidth = FingerWidth, Clearance = Clearance, Overlength = Overlength,
        DividersX = DividersX, DividersY = DividersY, SlotDepth = SlotDepth, Dogbones = Dogbones,
        DogboneDiameter = DogboneDiameter, Gap = Gap,
    };

    protected override IEnumerable<Path2>? Generate()
    {
        var notes = new List<string>();
        var panels = BoxGeometry.Build(Spec, notes);
        _notes = notes;
        return Part == BoxPart.Pockets ? panels.SelectMany(p => p.Pockets).ToList() : panels.SelectMany(p => p.Outline).ToList();
    }
}

/// <summary>The values of a box in the window (a double-click on a box).</summary>
public class BoxValues
{
    [Category("Box"), DisplayName("Sides"), Description("4: a rectangular box of Width x Depth. 3 to 20: a regular polygon of the Radius.")]
    public int Sides { get; set; } = 4;

    [Category("Box"), DisplayName("Width"), Description("Along X (4 sides).")]
    public double Width { get; set; } = 120;

    [Category("Box"), DisplayName("Depth"), Description("Along Y (4 sides).")]
    public double Depth { get; set; } = 80;

    [Category("Box"), DisplayName("Radius"), Description("From the centre to a corner (not 4 sides).")]
    public double Radius { get; set; } = 60;

    [Category("Box"), DisplayName("Height")]
    public double Height { get; set; } = 50;

    [Category("Box"), DisplayName("Sizes"), Description("Whether the sizes are the outside or the inside of the box.")]
    public BoxMeasure Measure { get; set; } = BoxMeasure.Outside;

    [Category("Box"), DisplayName("Kind"), Description("Closed: walls, bottom and lid. Open: walls and bottom. Frame: walls only.")]
    public BoxKind Kind { get; set; } = BoxKind.Open;

    [Category("Joints"), DisplayName("Thickness"), Description("Thickness of the material.")]
    public double Thickness { get; set; } = 6;

    [Category("Joints"), DisplayName("Finger Width"), Description("About this wide; each edge gets an odd number of equal fingers.")]
    public double FingerWidth { get; set; } = 15;

    [Category("Joints"), DisplayName("Clearance"), Description("Gap on each side of a finger, so that the joints go together (e.g. 0.05 to 0.1).")]
    public double Clearance { get; set; } = 0.05;

    [Category("Joints"), DisplayName("Overlength"), Description("The fingers stand out of the face they go through by this much, to be sanded flush.")]
    public double Overlength { get; set; }

    [Category("Joints"), DisplayName("Dogbones"), Description("Round cut-outs drawn into the inside corners. Usually not needed: the operations clear the corners (Corner Overcut) without changing the outline.")]
    public bool Dogbones { get; set; }

    [Category("Joints"), DisplayName("Dogbone Diameter"), Description("The diameter of the tool that cuts the box.")]
    public double DogboneDiameter { get; set; } = 3;

    [Category("Dividers"), DisplayName("Dividers X"), Description("Dividers parallel to X, between the left and the right wall (4 sides).")]
    public int DividersX { get; set; }

    [Category("Dividers"), DisplayName("Dividers Y"), Description("Dividers parallel to Y, between the front and the back wall (4 sides).")]
    public int DividersY { get; set; }

    [Category("Dividers"), DisplayName("Slot Depth"), Description("How deep the dividers go into the walls and the bottom, as a share of the thickness (0.5 = half).")]
    public double SlotDepth { get; set; } = 0.5;

    [Category("Layout"), DisplayName("Gap"), Description("Space between the panels laid out.")]
    public double Gap { get; set; } = 10;

    internal bool HasPockets => Sides == 4 && (DividersX > 0 || DividersY > 0) && SlotDepth > 0;

    internal void CopyFrom(BoxEntity b)
    {
        (Sides, Width, Depth, Radius, Height, Measure, Kind) = (b.Sides, b.Width, b.Depth, b.Radius, b.Height, b.Measure, b.Kind);
        (Thickness, FingerWidth, Clearance, Overlength, Dogbones, DogboneDiameter) = (b.Thickness, b.FingerWidth, b.Clearance, b.Overlength, b.Dogbones, b.DogboneDiameter);
        (DividersX, DividersY, SlotDepth, Gap) = (b.DividersX, b.DividersY, b.SlotDepth, b.Gap);
    }

    internal void CopyTo(BoxEntity b)
    {
        (b.Sides, b.Width, b.Depth, b.Radius, b.Height, b.Measure, b.Kind) = (Sides, Width, Depth, Radius, Height, Measure, Kind);
        (b.Thickness, b.FingerWidth, b.Clearance, b.Overlength, b.Dogbones, b.DogboneDiameter) = (Thickness, FingerWidth, Clearance, Overlength, Dogbones, DogboneDiameter);
        (b.DividersX, b.DividersY, b.SlotDepth, b.Gap) = (DividersX, DividersY, SlotDepth, Gap);
    }

    /// <summary>The outlines and pockets for the preview of the window.</summary>
    internal IEnumerable<Path2> Preview()
    {
        var box = new BoxEntity();
        CopyTo(box);
        return BoxGeometry.Build(box.Spec, []).SelectMany(p => p.Outline.Concat(p.Pockets));
    }
}

/// <summary>The values of a new box: the box, and the operations to cut it.</summary>
public sealed class NewBoxValues : BoxValues
{
    [Category("Machining"), DisplayName("Create Machining"), Description("Also add the operations: a profile inside for the slots of the dividers and a profile outside that cuts the panels out, both clearing the inside corners (Corner Overcut).")]
    public bool CreateMachining { get; set; } = true;

    [Category("Machining"), DisplayName("Tool Diameter")]
    public double ToolDiameter { get; set; } = 3;

    [Category("Machining"), DisplayName("Depth Increment")]
    public double DepthIncrement { get; set; } = 2;

    [Category("Machining"), DisplayName("Cut Through"), Description("How far the profile goes below the material, into the spoil board.")]
    public double CutThrough { get; set; } = 0.2;

    [Category("Machining"), DisplayName("Holding Tabs"), Description("Tabs that keep the panels in the sheet.")]
    public bool HoldingTabs { get; set; } = true;
}
