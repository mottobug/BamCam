using System.ComponentModel;
using System.Xml.Linq;

namespace BamCam.Core.Cam;

/// <summary>A named set of machining parameter values; unset values come from <see cref="ParentStyle"/>.</summary>
public sealed class CamStyle
{
    public string Name { get; set; } = "";

    /// <summary>Parent style name; empty = the library's root (default) style.</summary>
    public string ParentStyle { get; set; } = "";

    /// <summary>Parameter elements by name, kept as XML so every MOP type can read what applies to it.</summary>
    public Dictionary<string, XElement> Values { get; } = [];

    public override string ToString() => Name.Length == 0 ? "(default)" : Name;
}

public sealed class CamStyleLibrary
{
    public string Name { get; set; } = "";
    public string? SourcePath { get; set; }
    public List<CamStyle> Styles { get; } = [];

    public CamStyle? Root => Styles.FirstOrDefault(s => s.Name.Length == 0);

    public CamStyle? Find(string? name) =>
        string.IsNullOrEmpty(name) ? Root : Styles.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Style chain from the root down to <paramref name="name"/> (later entries override earlier ones).</summary>
    public List<CamStyle> Chain(string? name)
    {
        var chain = new List<CamStyle>();
        var guard = 0;
        for (var s = Find(name); s != null && guard++ < 32; s = s.Name.Length == 0 ? null : Find(s.ParentStyle))
        {
            if (chain.Contains(s)) break;
            chain.Insert(0, s);
        }
        if (Root is { } root && !chain.Contains(root)) chain.Insert(0, root);
        return chain;
    }
}

/// <summary>Kind of lathe tool (BamCam addition to the tool library).</summary>
public enum LatheToolType { None, Turning, Grooving, Threading, Drilling }

/// <summary>
/// The side of the spindle axis a lathe tool works on: X+, the side the X axis of the machine points to (behind the
/// centre on most CNC lathes, in front of it on a lathe whose X+ points to the operator), or X−, the other side, for a
/// machine with tools on both sides (gang tooling).
/// </summary>
public enum LatheToolSide
{
    [System.ComponentModel.Description("X+ (the side X+ points to)")] PositiveX,
    [System.ComponentModel.Description("X− (the other side)")] NegativeX,
}

/// <summary>
/// Shape of a turning insert by its ISO letter and corner angle (BamCam addition to the tool library). None and Round:
/// only the nose radius is taken into account.
/// </summary>
public enum InsertShape { None, C80, D55, V35, T60, W80, S90, K55, Round }

public sealed class ToolDefinition
{
    [Category("Tool"), Description("Tool number: the T word of the tool change, and the number an operation (Tool Number) chooses the tool by.")]
    public int Index { get; set; }

    [Category("Tool"), Description("Name of the tool, shown in the System tab and in the lists of tools.")]
    public string Name { get; set; } = "";

    [Category("Tool"), Description("Cutting diameter; an operation with this tool number takes it as its tool diameter unless it has one of its own. Lathe tools: the nose diameter (2 x nose radius) of turning and threading tools, the blade width of grooving tools, the drill diameter.")]
    public double Diameter { get; set; }

    [Category("Tool"), DisplayName("Tool Profile"),
     Description("Shape of the cutting end: end mill, bull nose, ball nose, V-cutter, drill, lathe tool or laser. Operations and the simulation cut with this shape.")]
    public ToolProfile ToolProfile { get; set; } = ToolProfile.EndMill;

    [Category("Tool"), Description("Number of cutting edges; the speeds and feeds calculator takes the feed per tooth times this.")]
    public int Flutes { get; set; }

    [Category("Tool"), DisplayName("Flute Length"), Description("Length of the cutting part (shown in the tool window).")]
    public double FluteLength { get; set; }

    [Category("Tool"), Description("Length of the tool out of the holder (shown in the tool window).")]
    public double Length { get; set; }

    [Category("Tool"), DisplayName("Shank Diameter"),
     Description("Diameter of the shank above the cutting part; 3D engraving with a lollipop cutter keeps it off the part.")]
    public double ShankDiameter { get; set; }

    [Category("Tool"), DisplayName("Helix Angle"), Description("Helix angle of the flutes in degrees. Kept from CamBam's tool libraries; BamCam does not use it.")]
    public double HelixAngle { get; set; }

    [Category("Tool"), DisplayName("Vee Angle"),
     Description("Included angle of a V-cutter in degrees, e.g. 60 or 90: how wide it cuts at a depth (V-engraving, the simulation).")]
    public double VeeAngle { get; set; }

    [Category("Tool"), DisplayName("Max Ramp Angle"), Description("Steepest angle to ramp into the material at. Kept from CamBam's tool libraries; BamCam does not use it.")]
    public double MaxRampAngle { get; set; }

    [Category("Tool"), DisplayName("Tooth Load"), Description("Feed per tooth. Kept from CamBam's tool libraries; BamCam does not use it (the speeds and feeds calculator has its own).")]
    public double ToothLoad { get; set; }

    [Category("Tool"), DisplayName("Axial Depth Of Cut"), Description("Depth of cut along the tool axis. Kept from CamBam's tool libraries; BamCam does not use it.")]
    public double AxialDepthOfCut { get; set; }

    [Category("Tool"), DisplayName("Radial Depth Of Cut"), Description("Width of cut across the tool. Kept from CamBam's tool libraries; BamCam does not use it.")]
    public double RadialDepthOfCut { get; set; }

    [Category("Tool"), Description("Free text, e.g. the supplier or the insert; it can be written into the G-code with the tool change.")]
    public string Comment { get; set; } = "";

    [Category("Lathe"), DisplayName("Lathe Tool Type"),
     Description("Kind of lathe tool; turning operations warn when the tool does not fit. Diameter is the nose diameter (2 x nose radius) of turning and threading tools, the blade width of grooving tools and the drill diameter.")]
    public LatheToolType LatheToolType { get; set; }

    [Category("Lathe"), DisplayName("Side of the Centre"),
     Description("The side of the centre the tool works on: X+ the side the X axis of the machine points to, X− the other side, for a machine with tools on both sides (gang tooling). Whether that is in front of or behind the centre depends on the machine: where X+ points to the operator, X+ is in front. With X− the G-code has negative X words, and G2/G3 and G41/G42 are turned round with it; the drawing stays as it is (draw the profile on either side of the axis).")]
    public LatheToolSide LatheSide { get; set; }

    [Category("Lathe"), DisplayName("Tip Orientation"),
     Description("Imaginary tool tip number (1-9) to enter in the control's tool table when the machine compensates the nose radius (G41/G42); 3 = external turning towards the chuck. Kept for reference, not used in the tool path.")]
    public int TipOrientation { get; set; }

    [Category("Lathe"), DisplayName("Holder (ISO)"),
     Description("ISO designation of the turning holder, e.g. SDJCR or PCLNR 2525M12. Typed in, it sets Insert Shape (2nd letter: C, D, K, R, S, T, V, W) and Approach Angle (3rd letter: A 90, B 75, D 45, E 60, F 90, G 90, H 107.5, J 93, K 75, L 95, M 50, N 63, P 117.5, Q 107.5, R 75, S 45, T 60, U 93, V 72.5, W 60, Y 85); both can be changed afterwards.")]
    public string Holder { get; set; } = "";

    [Category("Lathe"), DisplayName("Insert Shape"),
     Description("Shape of the turning insert (ISO letter and corner angle): C80, D55, V35, T60, W80 (trigon), S90, K55 or Round. With a shape the toolpath keeps the whole insert out of the part, not only its nose; None: only the nose radius.")]
    public InsertShape InsertShape { get; set; }

    [Category("Lathe"), DisplayName("Approach Angle"),
     Description("Approach angle κr of the holder in degrees: between the feed direction and the main cutting edge, e.g. 93 (SVJBR, SDJCR), 95 (PCLNR, PWLNR), 107.5 (SVHBR), 45 (SSSCR). With the corner angle it decides how steeply the insert can go down a falling contour: about 180 − κr − corner angle.")]
    public double ApproachAngle { get; set; } = 93;

    [Category("Lathe"), DisplayName("Cutting Edge Length"),
     Description("Length of the cutting edges of the insert; 0 = ten times the nose diameter.")]
    public double CuttingEdgeLength { get; set; }

    [Category("Lathe"), DisplayName("Corner Radius"),
     Description("Grooving and parting inserts: radius of the two corners of the blade (0 = square corners). Diameter is the blade width.")]
    public double CornerRadius { get; set; }

    [Browsable(false)]
    public List<XElement> Extensions { get; } = [];

    public override string ToString() => $"{Index}: {Name}";

    /// <summary>A lathe tool: profile Lathe, a lathe tool type or an insert shape.</summary>
    [Browsable(false)]
    public bool IsLathe => ToolProfile == ToolProfile.Lathe || LatheToolType != LatheToolType.None || InsertShape != InsertShape.None;

    private static readonly HashSet<string> MillingOnly =
    [
        nameof(Flutes), nameof(FluteLength), nameof(Length), nameof(ShankDiameter), nameof(HelixAngle), nameof(VeeAngle),
        nameof(MaxRampAngle), nameof(ToothLoad), nameof(AxialDepthOfCut), nameof(RadialDepthOfCut),
    ];

    private static readonly HashSet<string> LatheOnly =
    [
        nameof(LatheToolType), nameof(LatheSide), nameof(TipOrientation), nameof(Holder), nameof(InsertShape),
        nameof(ApproachAngle), nameof(CuttingEdgeLength), nameof(CornerRadius),
    ];

    /// <summary>
    /// Whether a value means something for this kind of tool, so that the properties show it: a lathe tool none of the
    /// milling values, a milling cutter none of the lathe values (the V angle only a V-cutter); of the lathe values a
    /// turning tool its insert and holder, a grooving blade its corner radius, a drill neither nor a tip orientation.
    /// Values hidden stay as they are and are saved.
    /// </summary>
    public bool Shows(string property)
    {
        if (!IsLathe)
            return !LatheOnly.Contains(property) && (property != nameof(VeeAngle) || ToolProfile == ToolProfile.VCutter);
        if (MillingOnly.Contains(property)) return false;
        return property switch
        {
            nameof(Holder) or nameof(InsertShape) or nameof(ApproachAngle) or nameof(CuttingEdgeLength) =>
                LatheToolType is LatheToolType.Turning or LatheToolType.None,
            nameof(CornerRadius) => LatheToolType == LatheToolType.Grooving,
            nameof(TipOrientation) => LatheToolType != LatheToolType.Drilling,
            _ => true,
        };
    }

    /// <summary>Values that decide which others <see cref="Shows"/> shows: after changing one, the properties are shown again.</summary>
    public static bool DecidesShown(string property) =>
        property is nameof(ToolProfile) or nameof(LatheToolType) or nameof(InsertShape) or nameof(Holder);

    /// <summary>Copy with its own list of preserved unknown elements.</summary>
    public ToolDefinition Clone()
    {
        var copy = new ToolDefinition();
        foreach (var p in typeof(ToolDefinition).GetProperties().Where(p => p.CanWrite)) p.SetValue(copy, p.GetValue(this));
        copy.Extensions.AddRange(Extensions.Select(x => new XElement(x)));
        return copy;
    }
}

public sealed class ToolLibrary
{
    public string Name { get; set; } = "";
    public string? SourcePath { get; set; }
    public string ToolNameFormat { get; set; } = "";
    public string NumberFormat { get; set; } = "0.00";
    public List<ToolDefinition> Tools { get; } = [];

    public ToolDefinition? Find(int index) => Tools.FirstOrDefault(t => t.Index == index);
}

/// <summary>Global libraries available to tool path generation (set by the application).</summary>
public static class CamLibraries
{
    public static List<CamStyleLibrary> StyleLibraries { get; } = [];
    public static List<ToolLibrary> ToolLibraries { get; } = [];
    public static List<PlasmaCutTable> PlasmaTables { get; } = [];

    /// <summary>Names of the available post processors, for the drop-down list of the machining options.</summary>
    public static List<string> PostProcessors { get; } = [];

    /// <summary>Name of the post processor used when a drawing does not choose one.</summary>
    public static string DefaultPostProcessor { get; set; } = "Default";

    /// <summary>All tool libraries for a drop-down list; empty = none chosen (see <see cref="FindTool"/>).</summary>
    public static IEnumerable<KeyValuePair<string, string>> ToolLibraryChoices() =>
        ToolLibraries.Select(l => new KeyValuePair<string, string>(l.Name, l.Name))
            .Prepend(new KeyValuePair<string, string>("", Localization.Tr.T("(default)")));

    /// <summary>The tool library used when none is chosen: Default-mm or Default-in.</summary>
    public static string DefaultToolLibraryName(Model.CadDocument doc) => doc.Units == Model.DrawingUnits.Inches ? "Default-in" : "Default-mm";

    /// <summary>The style library used when none is chosen (and no material library fits): Standard-mm or Standard-in.</summary>
    public static string DefaultStyleLibraryName(Model.CadDocument doc) => doc.Units == Model.DrawingUnits.Inches ? "Standard-in" : "Standard-mm";

    /// <summary>
    /// The tool libraries for a drop-down list, the empty entry naming the library it stands for
    /// ("(default: Default-mm)", or "not found" when there is none).
    /// </summary>
    public static List<KeyValuePair<string, string>> ToolLibraryChoices(Model.CadDocument doc)
    {
        var fallback = DefaultToolLibraryName(doc);
        var exists = ToolLibraries.Any(l => l.Name.Equals(fallback, StringComparison.OrdinalIgnoreCase));
        var label = exists ? Localization.Tr.F("(default: {0})", fallback) : Localization.Tr.F("(default: {0}, not found)", fallback);
        return [new("", label), .. ToolLibraries.Select(l => new KeyValuePair<string, string>(l.Name, l.Name))];
    }

    /// <summary>The style libraries for a drop-down list; the empty entry is the one found by <see cref="FindStyleLibrary"/>.</summary>
    public static List<KeyValuePair<string, string>> StyleLibraryChoices(Model.CadDocument doc)
    {
        var fallback = DefaultStyleLibraryName(doc);
        var exists = StyleLibraries.Any(l => l.Name.Equals(fallback, StringComparison.OrdinalIgnoreCase));
        var label = exists ? Localization.Tr.F("(default: {0})", fallback) : Localization.Tr.F("(default: {0}, not found)", fallback);
        return [new("", label), .. StyleLibraries.Select(l => new KeyValuePair<string, string>(l.Name, l.Name))];
    }

    /// <summary>The styles of a library for a drop-down list; the empty entry means no style of its own.</summary>
    public static List<KeyValuePair<string, string>> StyleChoices(CamStyleLibrary? library, string noneLabel) =>
        [new("", noneLabel), .. (library?.Styles ?? []).Where(s => s.Name.Length > 0).Select(s => new KeyValuePair<string, string>(s.Name, s.Name))];

    /// <summary>
    /// The tools a tool number can choose for an operation of the part, in the order <see cref="FindTool"/> searches the
    /// libraries: for each number the tool that would be found, with the name of its library.
    /// </summary>
    public static List<(ToolDefinition Tool, string Library)> AvailableTools(Model.CadDocument doc, Part? part, bool lathe = false)
    {
        var result = new List<(ToolDefinition, string)>();
        var seen = new HashSet<int>();
        foreach (var name in new[] { part?.ToolLibrary, doc.Machining.ToolLibrary, lathe ? LatheLibraryName(doc.Units) : null, DefaultToolLibraryName(doc) })
        {
            if (string.IsNullOrEmpty(name)) continue;
            var lib = ToolLibraries.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (lib == null) continue;
            foreach (var tool in lib.Tools.Where(t => t.Index > 0))
                if (seen.Add(tool.Index)) result.Add((tool, lib.Name));
        }
        return result.OrderBy(t => t.Item1.Index).ToList();
    }

    /// <summary>"8: 8 mm EndMill" — the number, name or diameter and profile of a tool, for lists and questions.</summary>
    public static string ToolLabel(ToolDefinition tool)
    {
        var name = tool.Name.Trim();
        var detail = Localization.Tr.F("Ø {0} {1}", tool.Diameter.ToString("0.####", System.Globalization.CultureInfo.CurrentCulture),
            Localization.Tr.T(tool.ToolProfile.ToString()));
        return name.Length > 0 ? $"{tool.Index}: {name} ({detail})" : $"{tool.Index}: {detail}";
    }

    /// <summary>Whether any tool library could give tools for the drawing (a chosen one or the default one).</summary>
    public static bool HasToolLibrary(Model.CadDocument doc, Part? part) =>
        new[] { part?.ToolLibrary, doc.Machining.ToolLibrary, DefaultToolLibraryName(doc) }
            .Any(n => !string.IsNullOrEmpty(n) && ToolLibraries.Any(l => l.Name.Equals(n, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Plasma cut data by name: tables in the drawing's units first, then all others.</summary>
    public static PlasmaCutData? FindCutData(Model.CadDocument doc, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var inches = doc.Units == Model.DrawingUnits.Inches;
        foreach (var table in PlasmaTables.OrderBy(t => (t.Units == Model.DrawingUnits.Inches) == inches ? 0 : 1))
            if (table.Find(name) is { } entry) return entry;
        return null;
    }

    /// <summary>
    /// Factor from the units of the table that holds <paramref name="entry"/> to the units of the drawing: 25.4 for an inch
    /// table in a millimetre drawing, 1 / 25.4 the other way round, else 1 (issue 20).
    /// </summary>
    public static double CutDataScale(Model.CadDocument doc, PlasmaCutData entry)
    {
        var table = PlasmaTables.FirstOrDefault(t => t.Entries.Contains(entry));
        if (table == null) return 1;
        var tableInches = table.Units == Model.DrawingUnits.Inches;
        var drawingInches = doc.Units == Model.DrawingUnits.Inches;
        return tableInches == drawingInches ? 1 : tableInches ? 25.4 : 1 / 25.4;
    }

    /// <summary>
    /// Tool lookup: Part tool library → Machining tool library → (turning operations) BamCam-Lathe-{units} →
    /// Default-{units}.
    /// </summary>
    public static ToolDefinition? FindTool(Model.CadDocument doc, Part? part, int index, bool lathe = false)
    {
        if (index <= 0) return null;
        var units = doc.Units == Model.DrawingUnits.Inches ? "in" : "mm";
        foreach (var name in new[] { part?.ToolLibrary, doc.Machining.ToolLibrary, lathe ? LatheLibraryName(doc.Units) : null, $"Default-{units}" })
        {
            if (string.IsNullOrEmpty(name)) continue;
            var lib = ToolLibraries.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (lib?.Find(index) is { } tool) return tool;
        }
        return null;
    }

    /// <summary>
    /// What a tool setting of the part (or, without a part, of the machining options) means for the operations that do
    /// not choose their own tool. The fields of the part stay as typed, as in CamBam, so the message shows the result.
    /// </summary>
    public static string DescribeTool(Model.CadDocument doc, Part? part)
    {
        var owner = part?.Name ?? Localization.Tr.T("Machining");
        var number = part is { ToolNumber: > 0 } ? part.ToolNumber : doc.Machining.ToolNumber;
        var typed = part is { ToolDiameter: > 0 } ? part.ToolDiameter : doc.Machining.ToolDiameter;
        var typedProfile = part is { ToolProfile: not ToolProfile.Unspecified } ? part.ToolProfile : doc.Machining.ToolProfile;
        var tool = FindTool(doc, part, number);
        if (number > 0 && tool == null && typed <= 0)
            return Localization.Tr.F("{0}: tool {1} not found in the tool libraries.", owner, number);
        var profile = tool is { ToolProfile: not ToolProfile.Unspecified } ? tool.ToolProfile : typedProfile;
        var diameter = typed > 0 ? typed : tool?.Diameter ?? 0;
        if (number > 0)
            return Localization.Tr.F("{0}: operations without their own tool use tool {1}: diameter {2}, profile {3}.",
                owner, number, diameter, Localization.Tr.T(profile.ToString()));
        return diameter > 0
            ? Localization.Tr.F("{0}: operations without their own tool use diameter {1}, profile {2}.", owner, diameter, Localization.Tr.T(profile.ToString()))
            : Localization.Tr.F("{0}: no tool set for operations without their own tool.", owner);
    }

    /// <summary>
    /// A tool number was chosen on the operation: when a library has that tool, a Tool Diameter and Tool Profile typed in
    /// the operation go back to Default, so that the tool's own values are used (choosing a tool means that tool).
    /// Without such a tool they stay. Returns the display names of the parameters set back.
    /// </summary>
    public static List<string> FollowToolNumber(Model.CadDocument doc, MachineOp op)
    {
        var reset = new List<string>();
        var number = op.ToolNumber.Value;
        if (number <= 0 || op.ToolNumber.State != ParamState.Value) return reset;
        var part = doc.Parts.FirstOrDefault(p => p.Operations.Contains(op));
        if (FindTool(doc, part, number, op is TurningOp) == null) return reset;
        if (op.ToolDiameter.State == ParamState.Value)
        {
            op.ToolDiameter.State = ParamState.Default;
            reset.Add(Localization.Tr.T("Tool Diameter"));
        }
        if (op.ToolProfile.State == ParamState.Value)
        {
            op.ToolProfile.State = ParamState.Default;
            reset.Add(Localization.Tr.T("Tool Profile"));
        }
        return reset;
    }

    /// <summary>
    /// What the tool number chosen on an operation gives: the tool of the library, a number that no library has, or a
    /// diameter typed on the operation that wins over the library. Null without a number.
    /// </summary>
    public static string? DescribeOperationTool(Model.CadDocument doc, MachineOp op)
    {
        var number = op.ToolNumber.Value;
        if (number <= 0) return null;
        var part = doc.Parts.FirstOrDefault(p => p.Operations.Contains(op));
        if (FindTool(doc, part, number, op is TurningOp) is not { } tool)
            return Localization.Tr.F("{0}: tool {1} not found in the tool libraries.", op.Name, number);
        if (op.ToolDiameter.State == ParamState.Value && Math.Abs(op.ToolDiameter.Value - tool.Diameter) > 1e-9)
            return Localization.Tr.F("{0}: tool {1} has diameter {2} in the library, but the Tool Diameter {3} typed in this operation wins. Set Tool Diameter to Default to use the library.",
                op.Name, number, tool.Diameter, op.ToolDiameter.Value);
        return Localization.Tr.F("{0}: tool {1} from the library: diameter {2}, profile {3}.",
            op.Name, number, tool.Diameter, Localization.Tr.T(tool.ToolProfile.ToString()));
    }

    /// <summary>Name of BamCam's lathe tool library for the drawing units.</summary>
    public static string LatheLibraryName(Model.DrawingUnits units) =>
        units == Model.DrawingUnits.Inches ? "BamCam-Lathe-in" : "BamCam-Lathe-mm";

    /// <summary>
    /// Lathe tool templates (BamCam-Lathe-mm / -in), written to the tool folder when missing: turning tools for
    /// roughing and finishing, grooving and parting blades, a 60° threading tool and a drill.
    /// </summary>
    public static ToolLibrary LatheTemplates(bool inches)
    {
        var lib = new ToolLibrary { Name = LatheLibraryName(inches ? Model.DrawingUnits.Inches : Model.DrawingUnits.Millimeters), NumberFormat = "0.0##" };
        void Add(int index, string name, double diameter, LatheToolType type, int tip, ToolProfile profile = ToolProfile.Lathe,
            InsertShape insert = InsertShape.None, double approach = 93, double corner = 0) =>
            lib.Tools.Add(new ToolDefinition
            {
                Index = index, Name = name, Diameter = diameter, ToolProfile = profile, LatheToolType = type, TipOrientation = tip,
                InsertShape = insert, ApproachAngle = approach, CornerRadius = corner,
            });
        if (inches)
        {
            Add(1, "Turning CNMG R1/32, 95° (roughing)", 0.0625, LatheToolType.Turning, 3, insert: InsertShape.C80, approach: 95);
            Add(2, "Turning VBMT R1/64, 93° (finishing)", 0.03125, LatheToolType.Turning, 3, insert: InsertShape.V35, approach: 93);
            Add(3, "Grooving 1/8, R0.008", 0.125, LatheToolType.Grooving, 3, corner: 0.008);
            Add(4, "Parting 1/16", 0.0625, LatheToolType.Grooving, 3);
            Add(5, "Threading 60°", 0.008, LatheToolType.Threading, 8);
            Add(6, "Drill 1/4", 0.25, LatheToolType.Drilling, 0, ToolProfile.Drill);
        }
        else
        {
            Add(1, "Turning CNMG R0.8, 95° (roughing)", 1.6, LatheToolType.Turning, 3, insert: InsertShape.C80, approach: 95);
            Add(2, "Turning VBMT R0.4, 93° (finishing)", 0.8, LatheToolType.Turning, 3, insert: InsertShape.V35, approach: 93);
            Add(3, "Grooving 3 mm, R0.2", 3, LatheToolType.Grooving, 3, corner: 0.2);
            Add(4, "Parting 2 mm", 2, LatheToolType.Grooving, 3);
            Add(5, "Threading 60°", 0.2, LatheToolType.Threading, 8);
            Add(6, "Drill 5 mm", 5, LatheToolType.Drilling, 0, ToolProfile.Drill);
        }
        return lib;
    }

    /// <summary>The tool type a turning operation needs, or None for other operations.</summary>
    public static LatheToolType RequiredLatheTool(MachineOp op) => op switch
    {
        LatheOp or LatheFacingOp => LatheToolType.Turning,
        LatheGrooveOp => LatheToolType.Grooving,
        LatheThreadOp => LatheToolType.Threading,
        LatheDrillOp => LatheToolType.Drilling,
        _ => LatheToolType.None,
    };

    /// <summary>Style library lookup: explicit name, then {Material}-{units}, then Standard-{units}.</summary>
    public static CamStyleLibrary? FindStyleLibrary(Model.CadDocument doc, Part? part)
    {
        var units = doc.Units == Model.DrawingUnits.Inches ? "in" : "mm";
        var material = (part?.Stock is { IsEmpty: false } ps ? ps : doc.Machining.Stock).Material;
        var explicitName = !string.IsNullOrEmpty(part?.StyleLibrary) ? part!.StyleLibrary : doc.Machining.StyleLibrary;
        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(explicitName))
            candidates.Add(explicitName.Replace("{$Material}", material, StringComparison.OrdinalIgnoreCase)
                .Replace("{$Units}", units, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(material)) candidates.Add($"{material}-{units}");
        candidates.Add($"Standard-{units}");
        foreach (var c in candidates)
        {
            var lib = StyleLibraries.FirstOrDefault(l => l.Name.Equals(c, StringComparison.OrdinalIgnoreCase));
            if (lib != null) return lib;
        }
        return null;
    }
}
