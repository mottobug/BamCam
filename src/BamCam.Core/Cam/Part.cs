using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Xml.Linq;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>
/// Stock block definition (Machining or Part level). Saved as its two corners <see cref="PMin"/> and <see cref="PMax"/>
/// (as CamBam does); shown as a corner, a size and the surface height, which are easier to give.
/// </summary>
public sealed class Stock
{
    [DisplayName("Lower Left Corner"), Description("X and Y of the left front corner of the stock (the smallest X and Y).")]
    public Point2 Corner
    {
        get => PMin.XY;
        set
        {
            var size = Size;
            PMin = new Point3(value.X, value.Y, PMin.Z);
            PMax = new Point3(value.X + size.X, value.Y + size.Y, PMax.Z);
        }
    }

    [DisplayName("Width (X)"), Description("Size of the stock along X, from the corner to the right.")]
    public double Width
    {
        get => PMax.X - PMin.X;
        set => PMax = PMax with { X = PMin.X + Math.Max(0, value) };
    }

    [DisplayName("Length (Y)"), Description("Size of the stock along Y, from the corner to the back.")]
    public double Length
    {
        get => PMax.Y - PMin.Y;
        set => PMax = PMax with { Y = PMin.Y + Math.Max(0, value) };
    }

    [Description("Thickness of the stock, from its surface down.")]
    public double Thickness
    {
        get => PMax.Z - PMin.Z;
        set => PMin = PMin with { Z = PMax.Z - Math.Max(0, value) };
    }

    [DisplayName("Surface (Z)"), Description("Height of the top of the stock; the thickness stays.")]
    public double Surface
    {
        get => PMax.Z;
        set
        {
            var thickness = Thickness;
            PMax = PMax with { Z = value };
            PMin = PMin with { Z = value - thickness };
        }
    }

    // Turned parts: the stock is a bar along X (the spindle axis) around the machining origin, X 0 at the face of the
    // part; Y and Z go from minus to plus the radius. Shown instead of corner and sizes (see TurnedOnly).

    [DisplayName("Diameter"),
     Description("Diameter of the bar. Turning operations whose Stock Surface is Auto start at its radius.")]
    public double Diameter
    {
        get => PMax.Y - PMin.Y;
        set
        {
            var r = Math.Max(0, value) / 2;
            PMin = PMin with { Y = -r, Z = -r };
            PMax = PMax with { Y = r, Z = r };
        }
    }

    [DisplayName("Bar Length"),
     Description("Length of the bar along X (the spindle axis), from its end at the face to the end in the chuck.")]
    public double BarLength
    {
        get => PMax.X - PMin.X;
        set => PMin = PMin with { X = PMax.X - Math.Max(0, value) };
    }

    [DisplayName("Face Allowance"),
     Description("How far the bar stands out beyond the face of the part (X 0 at the machining origin): the material facing takes off. The bar length stays.")]
    public double FaceAllowance
    {
        get => PMax.X;
        set
        {
            var length = BarLength;
            PMax = PMax with { X = value };
            PMin = PMin with { X = value - length };
        }
    }

    /// <summary>Stock values shown for milled parts only.</summary>
    public static readonly IReadOnlySet<string> MilledOnly =
        new HashSet<string> { nameof(Corner), nameof(Width), nameof(Length), nameof(Thickness), nameof(Surface) };

    /// <summary>Stock values shown for turned parts only.</summary>
    public static readonly IReadOnlySet<string> TurnedOnly =
        new HashSet<string> { nameof(Diameter), nameof(BarLength), nameof(FaceAllowance) };

    /// <summary>Whether the stock value <paramref name="name"/> is shown, for a turned part or a milled one.</summary>
    public static bool Shows(string name, bool turned) => !(turned ? MilledOnly : TurnedOnly).Contains(name);

    [Description("Stock material name; used for style library lookup.")]
    public string Material { get; set; } = "";

    public RgbColor Color { get; set; } = new(255, 165, 0);

    /// <summary>Lower corner (X, Y, Z of the bottom).</summary>
    [Browsable(false)]
    public Point3 PMin { get; set; }

    /// <summary>Upper corner (Z = stock surface).</summary>
    [Browsable(false)]
    public Point3 PMax { get; set; }

    [Browsable(false)] public bool IsEmpty => PMax.X - PMin.X <= 0 || PMax.Y - PMin.Y <= 0;

    [Browsable(false)] public Point3 Min => PMin;
    [Browsable(false)] public Point3 Max => PMax;

    [Browsable(false)] public double SurfaceZ => PMax.Z;
    [Browsable(false)] public Point3 Size => PMax - PMin;

    public Stock Clone() => (Stock)MemberwiseClone();

    public override string ToString() => IsEmpty ? "(none)" : $"{Size.X} x {Size.Y} x {Size.Z}";
}

public sealed class NestingSettings
{
    public Point2 BasePoint { get; set; }

    [DisplayName("Nest Method"), Description("Grid / ISO Grid lay out Rows x Columns copies; Manual keeps the copy list as edited.")]
    public NestMethod NestMethod { get; set; } = NestMethod.None;

    public int Rows { get; set; } = 1;
    public int Columns { get; set; } = 1;

    [Description("Gap between the outermost toolpaths of neighbouring copies.")]
    public double Spacing { get; set; }

    [DisplayName("Grid Order"), Description("First direction, then the direction of the next row or column.")]
    public NestGridOrder GridOrder { get; set; } = NestGridOrder.RightUp;

    [DisplayName("Grid Alternate"), Description("Zig-zag rows (or columns) instead of returning to the start of each row.")]
    public bool GridAlternate { get; set; } = true;

    [DisplayName("Point List ID")]
    public int PointListID { get; set; }

    /// <summary>Unknown nesting children kept for round-tripping.</summary>
    public List<XElement> Extensions { get; } = [];

    public override string ToString() => NestMethod.ToString();
}

public sealed class NestingItem
{
    public Point2 Location { get; set; }
    public Matrix4 Transform { get; set; } = Matrix4.Identity;
}

/// <summary>A group of machining operations (one output job), as in the "parts" section of a project.</summary>
public sealed class Part
{
    [Category("Part")]
    public string Name { get; set; } = "Part";

    [Category("Part"), Description("Disabled parts are skipped when generating toolpaths and G-code.")]
    public bool Enabled { get; set; } = true;

    [Category("Part"), Description(Model.TagText.Note)]
    public string? Tag { get; set; }

    [Category("Output"), DisplayName("Out File")]
    public string OutFile { get; set; } = "";

    [Category("Machining"), DisplayName("Machining Origin"), Description("Drawing point that becomes X0 Y0 for this part.")]
    public OptionalPoint MachiningOrigin { get; set; } = OptionalPoint.None;

    [Category("Machining"), Description("Default CAM style for operations in this part.")]
    public string Style { get; set; } = "";

    [Category("Machining"), DisplayName("Style Library")]
    public string StyleLibrary { get; set; } = "";

    [Category("Tool"), DisplayName("Tool Library"), Choices(nameof(ToolLibraryChoices)),
     Description("Library in which the tool numbers of this part are looked up, before the library of the machining options.")]
    public string ToolLibrary { get; set; } = "";

    /// <summary>The tool libraries, for the drop-down list.</summary>
    public static IEnumerable<KeyValuePair<string, string>> ToolLibraryChoices() => CamLibraries.ToolLibraryChoices();

    [Category("Tool"), DisplayName("Tool Number")]
    public int ToolNumber { get; set; }

    [Category("Tool"), DisplayName("Tool Diameter"),
     Description("Stays empty when a tool number is set: the diameter then comes from the tool library. A value typed here wins over the library.")]
    public double ToolDiameter { get; set; }

    [Category("Tool"), DisplayName("Tool Profile"),
     Description("Stays empty when a tool number is set: the profile then comes from the tool library, which wins over a value typed here.")]
    public ToolProfile ToolProfile { get; set; } = ToolProfile.Unspecified;

    [Category("Stock")]
    public Stock Stock { get; set; } = new() { Color = RgbColor.Black };

    [Category("Nesting")]
    public NestingSettings Nesting { get; set; } = new();

    [Category("Rotary Axis"), DisplayName("Rotary Axis"), Description("A rotary (4th) axis: wrapping the toolpaths round it, and the letter for the index angles of the operations.")]
    public RotaryAxis Rotary { get; set; } = new();

    [Browsable(false)]
    public List<NestingItem> NestingItems { get; } = [];

    [Browsable(false)]
    public ObservableCollection<MachineOp> Operations { get; } = [];

    /// <summary>Unknown/unmodelled part-level XML, preserved on save.</summary>
    [Browsable(false)]
    public List<XElement> Extensions { get; } = [];

    public override string ToString() => Name;
}

/// <summary>Project-wide machining settings ("MachiningOptions").</summary>
public sealed class MachiningOptions
{
    [Category("Output"), DisplayName("Out File")]
    public string OutFile { get; set; } = "";

    [Category("Output"), DisplayName("Post Processor"), Choices(nameof(PostProcessorChoices)),
     Description("Post processor of this drawing, saved in the file. (Default) = the system default post processor.")]
    public string PostProcessor { get; set; } = "";

    /// <summary>The default and all available post processors, for the drop-down list.</summary>
    public static IEnumerable<KeyValuePair<string, string>> PostProcessorChoices() =>
        CamLibraries.PostProcessors.Select(n => new KeyValuePair<string, string>(n, n))
            .Prepend(new KeyValuePair<string, string>("", Localization.Tr.F("(Default: {0})", CamLibraries.DefaultPostProcessor)));

    [Category("Output"), DisplayName("Post Processor Macros"), Description("Lines of the form $name=value.")]
    public string PostProcessorMacros { get; set; } = "";

    [Category("Output"), DisplayName("Custom File Header")]
    public string CustomFileHeader { get; set; } = "";

    [Category("Output"), DisplayName("Custom File Footer")]
    public string CustomFileFooter { get; set; } = "";

    [Category("Output"), DisplayName("Arc Center Mode")]
    public ArcCenterMode ArcCenterMode { get; set; } = ArcCenterMode.Default;

    [Category("Output"), DisplayName("Velocity Mode")]
    public VelocityMode VelocityMode { get; set; } = VelocityMode.Default;

    [Category("Output"), DisplayName("Rebuild Toolpath Before Post")]
    public RebuildToolpath RebuildToolpathBeforePost { get; set; } = RebuildToolpath.IfNeeded;

    [Category("Machining"), DisplayName("Fast Plunge Height"),
     Description("Rapid down to this height above the stock or last cut level, then feed. 0 = always feed.")]
    public double FastPlungeHeight { get; set; } = 0.2;

    [Category("Machining"), DisplayName("Machining Origin")]
    public OptionalPoint MachiningOrigin { get; set; } = OptionalPoint.None;

    [Category("Machining")]
    public string Style { get; set; } = "";

    [Category("Machining"), DisplayName("Style Library")]
    public string StyleLibrary { get; set; } = "";

    [Category("Tool"), DisplayName("Tool Library"), Choices(nameof(ToolLibraryChoices)),
     Description("Library in which tool numbers are looked up, before Default-mm or Default-in. A part can choose another one.")]
    public string ToolLibrary { get; set; } = "";

    /// <summary>The tool libraries, for the drop-down list.</summary>
    public static IEnumerable<KeyValuePair<string, string>> ToolLibraryChoices() => CamLibraries.ToolLibraryChoices();

    [Category("Tool"), DisplayName("Tool Number")]
    public int ToolNumber { get; set; }

    [Category("Tool"), DisplayName("Tool Diameter")]
    public double ToolDiameter { get; set; }

    [Category("Tool"), DisplayName("Tool Profile")]
    public ToolProfile ToolProfile { get; set; } = ToolProfile.Unspecified;

    [Category("Stock")]
    public Stock Stock { get; set; } = new();

    [Browsable(false)]
    public List<XElement> Extensions { get; } = [];
}

/// <summary>
/// An outline of a sketch chosen for an operation: the sketch's id and the id of a geometry the outline is made of. With
/// <paramref name="Edge"/> only that one line, arc or circle of the sketch (edges chosen next to each other are joined
/// into one path), for example the groove of a lathe profile.
/// </summary>
public readonly record struct ContourRef(int Entity, int Geometry, bool Edge = false)
{
    /// <summary>The key of the chosen outline or edge as <see cref="Model.SketchEntity.ChosenPaths"/> takes it.</summary>
    public int Key => Edge ? Model.SketchEntity.EdgeKey(Geometry) : Geometry;

    /// <summary>The reference for a key of <see cref="Model.SketchEntity.ChosenPaths"/>.</summary>
    public static ContourRef FromKey(int entity, int key) =>
        Model.SketchEntity.EdgeOf(key) is { } edge ? new ContourRef(entity, edge, true) : new ContourRef(entity, key);

    /// <summary>
    /// References for chosen outlines and edges of a sketch: an outline by every geometry it is made of, so that it
    /// stays chosen when one of its edges is deleted in the sketch (an outline by one edge alone got lost with it).
    /// </summary>
    public static List<ContourRef> ForKeys(Model.SketchEntity sketch, IEnumerable<int> keys)
    {
        var outlines = sketch.Contours();
        var result = new List<ContourRef>();
        foreach (var key in keys)
        {
            var refs = Model.SketchEntity.EdgeOf(key) == null && outlines.FirstOrDefault(c => c.Key == key) is { Geometry.Count: > 0 } outline
                ? outline.Geometry.Order().Select(g => new ContourRef(sketch.Id, g))
                : [FromKey(sketch.Id, key)];
            foreach (var r in refs)
                if (!result.Contains(r)) result.Add(r);
        }
        return result;
    }
}

/// <summary>
/// Devices an operation switches on beside the spindle (reported in the cnc-aus-holz.at forum). The post processor
/// has an on and an off command for each.
/// </summary>
[Flags]
public enum MachineAuxiliary
{
    None = 0,
    [System.ComponentModel.Description("Flood coolant")] Flood = 1,
    [System.ComponentModel.Description("Air blast")] Air = 2,
    [System.ComponentModel.Description("Minimum quantity lubrication")] Mql = 4,
    [System.ComponentModel.Description("Dust extraction")] Extraction = 8,
}

/// <summary>Marks a <see cref="CamParam{T}"/> property with its file/grid order and category.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ParamAttribute(int order, string category = "General") : Attribute
{
    public int Order { get; } = order;
    public string Category { get; } = category;

    /// <summary>Element name in files when it differs from the property name.</summary>
    public string? XmlName { get; init; }
}

/// <summary>Base of all machining operations (MOPs).</summary>
public abstract class MachineOp
{
    /// <summary>Element name in project files ("profile", "pocket", ...).</summary>
    [Browsable(false)]
    public abstract string XmlName { get; }

    [Browsable(false)]
    public abstract string DisplayType { get; }

    /// <summary>
    /// A kind of operation CamBam does not know: it opens a drawing without such operations and without a message,
    /// so that saving there loses them.
    /// </summary>
    [Browsable(false)]
    public bool OnlyInBamCam => XmlName.StartsWith("BamCam", StringComparison.Ordinal);

    [Category("General")]
    public string Name { get; set; } = "";

    [Category("General")]
    public bool Enabled { get; set; } = true;

    /// <summary>Ids of the drawing objects this operation machines.</summary>
    [Category("General"), DisplayName("Primitive IDs"),
     Description("Drawing objects this operation machines, by their ID (shown in brackets in the drawing tree), e.g. 6, 9, 13. Edit the list or click [...] to change the objects in the drawing.")]
    public List<int> PrimitiveIds { get; } = [];

    /// <summary>
    /// Outlines of sketches this operation machines, when only some of a sketch's outlines are wanted: by the sketch's
    /// id and the id of a sketch geometry the outline is made of (see <see cref="SketchEntity.Contours"/>). A sketch of
    /// <see cref="PrimitiveIds"/> without an entry here is machined with all its outlines. Only BamCam knows this:
    /// CamBam machines the whole sketch.
    /// </summary>
    [Browsable(false)]
    public List<ContourRef> Contours { get; } = [];

    /// <summary>
    /// The outlines of a drawing object this operation machines, in drawing coordinates: all of them, or of a sketch
    /// with chosen outlines (<see cref="Contours"/>) only those.
    /// </summary>
    public IEnumerable<Path2> PathsOf(Entity entity)
    {
        if (entity is not SketchEntity sketch || Contours.All(c => c.Entity != entity.Id)) return entity.ToPaths();
        return sketch.ChosenPaths(Contours.Where(c => c.Entity == entity.Id).Select(c => c.Key));
    }

    /// <summary>Whether open shapes whose ends meet are machined as one.</summary>
    private protected virtual bool JoinsShapes => JoinShapes.Value;

    /// <summary>
    /// The shapes this operation machines, in drawing coordinates (without <see cref="MOPTransform"/>), each with the
    /// drawing object it comes from, in the order of <see cref="PrimitiveIds"/>. With <see cref="JoinShapes"/> open
    /// shapes whose ends meet are one shape, at the place and with the object of its first piece. Ids not in the
    /// drawing go to <paramref name="missing"/>; sketches of which none of the chosen outlines is left (their edges were
    /// deleted in the sketch) to <paramref name="lostOutlines"/>.
    /// </summary>
    public IEnumerable<(Entity Entity, Path2 Path)> SourcePaths(CadDocument doc, Action<int>? missing = null, Action<int>? lostOutlines = null)
    {
        var all = new List<(Entity Entity, Path2 Path)>();
        foreach (var id in PrimitiveIds)
        {
            if (doc.FindEntity(id) is not { } e)
            {
                missing?.Invoke(id);
                continue;
            }
            var before = all.Count;
            foreach (var p in PathsOf(e)) all.Add((e, p));
            if (all.Count == before && e is Model.SketchEntity && Contours.Any(c => c.Entity == id)) lostOutlines?.Invoke(id);
        }
        if (!JoinsShapes) return all;

        var open = Enumerable.Range(0, all.Count).Where(i => !all[i].Path.Closed && all[i].Path.SegmentCount > 0).ToList();
        var joined = new Dictionary<int, Path2>();
        var taken = new HashSet<int>();
        foreach (var (path, pieces) in PathChains.Join(open.Select(i => all[i].Path).ToList(), JoinTolerance))
        {
            joined[open[pieces[0]]] = path;
            foreach (var k in pieces.Skip(1)) taken.Add(open[k]);
        }
        return all.Select((s, i) => (s, i)).Where(x => !taken.Contains(x.i))
            .Select(x => joined.TryGetValue(x.i, out var path) ? (x.s.Entity, path) : x.s).ToList();
    }

    [Category("General"), Description("CAM style providing default values.")]
    public string Style { get; set; } = "";

    [Category("General"), Description(Model.TagText.OperationNote)]
    public string? Tag { get; set; }


    /// <summary>Order of parameter elements as read from file (for faithful re-writing).</summary>
    [Browsable(false)]
    public List<string> ElementOrder { get; } = [];

    [Browsable(false)]
    public List<XElement> Extensions { get; } = [];

    /// <summary>Common parameters that mean nothing for this kind of operation; not shown in the properties.</summary>
    [Browsable(false)]
    public virtual IReadOnlySet<string> HiddenParameters => NoHiddenParameters;

    private static readonly HashSet<string> NoHiddenParameters = [];

    /// <summary>Hidden for operations that do not machine lines and outlines (drilling, 3D, NC files): Join Shapes.</summary>
    protected static readonly HashSet<string> NoShapesToJoin = [nameof(JoinShapes)];

    /// <summary>
    /// Why a parameter has no effect with the other settings as they are (shown greyed out with this reason), or null
    /// when it is in effect.
    /// </summary>
    public virtual string? InactiveReason(string parameter) => null;

    /// <summary>
    /// True when no toolpath can be made without a tool diameter (a plugin operation such as a trochoidal pocket):
    /// BamCam then says so (no tool, or a tool number not in the libraries) and does not call the generator.
    /// </summary>
    [Browsable(false)]
    public virtual bool NeedsToolDiameter => false;

    // ---- Common parameters (§6.2.1) -----------------------------------------------------

    [Param(10, "Tool")] public CamParam<WorkPlane> WorkPlane { get; set; } = new(Cam.WorkPlane.XY);
    [Param(11, "Tool")] public CamParam<OptimisationMode> OptimisationMode { get; set; } = new(Cam.OptimisationMode.Experimental);
    [Param(12, "Cutting")] public CamParam<RoughingFinishing> RoughingFinishing { get; set; } = new(Cam.RoughingFinishing.Roughing);
    [Param(13, "Tool")] public CamParam<double> ToolDiameter { get; set; } = new(0);
    [Param(14, "Tool")] public CamParam<int> ToolNumber { get; set; } = new(0);
    [Param(15, "Tool")] public CamParam<ToolProfile> ToolProfile { get; set; } = new(Cam.ToolProfile.EndMill);
    [Param(16, "Feedrates")] public CamParam<double> PlungeFeedrate { get; set; } = new(300);
    [Param(17, "Feedrates")] public CamParam<double> CutFeedrate { get; set; } = new(800);
    [Param(18, "Options")] public CamParam<double> MaxCrossoverDistance { get; set; } = new(0.7);
    [Param(19, "G-Code")] public CamParam<string> CustomMOPHeader { get; set; } = new("");
    [Param(20, "G-Code")] public CamParam<string> CustomMOPFooter { get; set; } = new("");
    [Param(30, "Depth")] public CamParam<double> StockSurface { get; set; } = new(0);
    [Param(31, "Cutting")] public CamParam<double> RoughingClearance { get; set; } = new(0);
    [Param(32, "Depth")] public CamParam<double> ClearancePlane { get; set; } = new(3);
    [Param(33, "Spindle")] public CamParam<SpindleDirection> SpindleDirection { get; set; } = new(Cam.SpindleDirection.CW);
    [Param(34, "Spindle")] public CamParam<double> SpindleSpeed { get; set; } = new(1000);
    [Param(35, "Spindle")] public CamParam<int> SpindleRange { get; set; } = new(0);

    // Reported in the cnc-aus-holz.at forum: coolant, air, lubrication and extraction chosen per operation.
    [Param(88, "Spindle"), DisplayName("Coolant / Extraction"),
     Description("Devices switched on for this operation, after the spindle: flood coolant, air blast, minimum quantity lubrication, dust extraction. A device stays on into the next operation that wants it too; it goes off when an operation does not want it, before a tool change and before the spindle stops at the end. The commands are those of the post processor (M Codes). Only in BamCam; CamBam ignores it.")]
    public CamParam<MachineAuxiliary> Auxiliaries { get; set; } = new(MachineAuxiliary.None);
    [Param(36, "G-Code")] public CamParam<VelocityMode> VelocityMode { get; set; } = new(Cam.VelocityMode.Undefined);
    [Param(37, "Options")] public CamParam<OptionalPoint> StartPoint { get; set; } = new(OptionalPoint.None);
    [Param(38, "Options", XmlName = "Transform"),
     Description("Moves, turns, scales or mirrors the drawing objects of this operation before its toolpath is computed, e.g. scale Y -1 for the other half of a mold. The milling direction stays as set. Click [...] to edit.")]
    public CamParam<Matrix4> MOPTransform { get; set; } = new(Matrix4.Identity);

    // Reported in the cnc-aus-holz.at forum: a line, an arc and a spline in a row cut in one go, without joining them in
    // the drawing (where they are still wanted on their own for other operations).
    [Param(39, "Options"), DisplayName("Join Shapes"),
     Description("Open drawing objects of this operation whose ends meet (within 0.001) are machined as one shape: a line, an arc and a spline in a row are cut in one go, and a row that closes is a closed outline (inside/outside, pockets, holding tabs). The row runs in the direction of its first object in the list. The drawing stays as it is. Only in BamCam; CamBam machines each object on its own.")]
    public CamParam<bool> JoinShapes { get; set; } = new(false);

    /// <summary>How near the ends of open objects must be for <see cref="JoinShapes"/>.</summary>
    public const double JoinTolerance = 1e-3;

    [Param(21, "Rotary Axis"), DisplayName("Rotary Index"),
     Description("Turns the rotary axis of the part to the index angle before this operation (with the tool at the clearance plane), so that it machines another side. With wrapping the index angle turns the wrapped toolpath.")]
    public CamParam<bool> RotaryIndex { get; set; } = new(false);

    [Param(22, "Rotary Axis"), DisplayName("Index Angle"), Description("Angle of the rotary axis in degrees for this operation (with Rotary Index).")]
    public CamParam<double> IndexAngle { get; set; } = new(0);

    /// <summary>
    /// The start point where the toolpath is computed: moved with the transform of the operation, like its drawing
    /// objects (it was set beside them). Null when none is set.
    /// </summary>
    [Browsable(false)]
    public Point2? StartXY => StartPoint.Value.Point is { } p ? MOPTransform.Value.Transform(p.XY) : null;

    /// <summary>
    /// Set while the tool values in the Default state came from the part or the machining options, so that they go
    /// away again with the setting they came from. Not saved.
    /// </summary>
    [Browsable(false)]
    public bool ToolValuesInherited { get; set; }

    /// <summary>
    /// Tool diameter used for this op: its own value, the tool numbered on the op, a diameter typed in the part or the
    /// machining options, the tool numbered there. 0 when there is none: the tool then runs on the line, with a warning.
    /// </summary>
    public double EffectiveToolDiameter(CadDocument doc)
    {
        if (ToolDiameter.Value > 0) return ToolDiameter.Value;
        var part = doc.Parts.FirstOrDefault(p => p.Operations.Contains(this));
        if (ToolNumber is not { State: ParamState.Value, Value: > 0 })
        {
            if (part is { ToolDiameter: > 0 }) return part.ToolDiameter;
            if (doc.Machining.ToolDiameter > 0) return doc.Machining.ToolDiameter;
        }
        return CamLibraries.FindTool(doc, part, EffectiveToolNumber(doc), this is TurningOp)?.Diameter ?? 0;
    }

    /// <summary>
    /// The value an Auto parameter has from the stock (of the part, else of the machining options), as the toolpath is
    /// computed with it: Stock Surface the top of the stock (for turning its radius), Target Depth its bottom; the maximum
    /// depth of a photo engraving from its line spacing and V-bit angle. Null when
    /// the parameter is not Auto, has no such value, or there is no stock.
    /// </summary>
    public object? AutoValue(CadDocument doc, string name)
    {
        // Photo engraving: the maximum depth from the line spacing and the V-bit (no stock needed).
        if (this is PhotoEngraveOp { MaxDepth.State: ParamState.Auto } photo && name == nameof(PhotoEngraveOp.MaxDepth))
            return Math.Round(photo.EffectiveMaxDepth, 4);
        var stock = PartSetup.StockOf(doc, this);
        if (stock.IsEmpty) return null;
        return name switch
        {
            nameof(StockSurface) when StockSurface.State == ParamState.Auto => stock.SurfaceZ,
            nameof(DepthOp.TargetDepth) when this is DepthOp { TargetDepth.State: ParamState.Auto } => stock.PMin.Z,
            _ => null,
        };
    }

    /// <summary>Tool number cascade: MOP (non-zero) → Part → Machining.</summary>
    public int EffectiveToolNumber(CadDocument doc)
    {
        if (ToolNumber.Value > 0) return ToolNumber.Value;
        var part = doc.Parts.FirstOrDefault(p => p.Operations.Contains(this));
        if (part is { ToolNumber: > 0 }) return part.ToolNumber;
        return doc.Machining.ToolNumber;
    }

    /// <summary>
    /// Paste Format: takes all parameter values and states of <paramref name="source"/> (same type), except those tied
    /// to this operation's own objects (<see cref="KeepsOnPasteFormat"/>).
    /// </summary>
    public void PasteFormatFrom(MachineOp source)
    {
        if (source.GetType() != GetType()) throw new ArgumentException("Paste Format needs an operation of the same type.", nameof(source));
        foreach (var (name, p, _) in source.Parameters())
        {
            if (KeepsOnPasteFormat(name)) continue;
            var t = FindParameter(name)!;
            t.State = p.State;
            t.BoxedValue = p.CloneParam().BoxedValue;
        }
    }

    /// <summary>Parameters that belong to the operation's objects and so stay as they are on Paste Format.</summary>
    protected virtual bool KeepsOnPasteFormat(string name) => false;

    /// <summary>All parameters in canonical order. Name is the file element name.</summary>
    public IEnumerable<(string Name, ICamParam Param, ParamAttribute Info)> Parameters()
    {
        return GetType().GetProperties()
            .Select(p => (Prop: p, Info: p.GetCustomAttributes(typeof(ParamAttribute), true).OfType<ParamAttribute>().FirstOrDefault()))
            .Where(x => x.Info != null && typeof(ICamParam).IsAssignableFrom(x.Prop.PropertyType))
            .OrderBy(x => x.Info!.Order)
            .Select(x => (x.Info!.XmlName ?? x.Prop.Name, (ICamParam)x.Prop.GetValue(this)!, x.Info!));
    }

    /// <summary>
    /// Parameters whose value in the drawing (or its style) BamCam does not know, e.g. a CamBam option BamCam lacks:
    /// the file element name and the text. Their value is only a stand-in, so no toolpath is generated.
    /// </summary>
    public List<(string Name, string Text)> UnknownValues() =>
        Parameters().Where(p => p.Param.UnknownText != null).Select(p => (p.Name, p.Param.UnknownText!)).ToList();

    public ICamParam? FindParameter(string name) =>
        Parameters().Where(p => p.Name == name).Select(p => p.Param).FirstOrDefault();

    /// <summary>Puts every parameter back into the inherited (Default) state.</summary>
    public void ResetToDefaults()
    {
        foreach (var (_, p, _) in Parameters()) p.State = ParamState.Default;
    }

    public MachineOp CloneOp()
    {
        var clone = (MachineOp)Activator.CreateInstance(GetType())!;
        clone.Name = Name;
        clone.Enabled = Enabled;
        clone.Style = Style;
        clone.Tag = Tag;
        clone.PrimitiveIds.AddRange(PrimitiveIds);
        clone.Contours.AddRange(Contours);
        clone.ElementOrder.AddRange(ElementOrder);
        clone.Extensions.AddRange(Extensions.Select(x => new XElement(x)));
        foreach (var prop in GetType().GetProperties())
            if (typeof(ICamParam).IsAssignableFrom(prop.PropertyType) && prop.CanWrite)
                prop.SetValue(clone, ((ICamParam)prop.GetValue(this)!).CloneParam());
        CloneExtra(clone);
        return clone;
    }

    protected virtual void CloneExtra(MachineOp clone) { }

    public override string ToString() => Name;
}
