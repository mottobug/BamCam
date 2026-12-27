using System.ComponentModel;
using BamCam.Core.Geometry;

namespace BamCam.Core.Cam;

/// <summary>Operations with stepped depth passes (profile, pocket, engrave, drill, 3D).</summary>
public abstract class DepthOp : MachineOp
{
    [Param(40, "Depth")] public CamParam<double> TargetDepth { get; set; } = new(-1);
    [Param(41, "Depth")] public CamParam<double> DepthIncrement { get; set; } = new(0.4);
    [Param(42, "Depth")] public CamParam<double> FinalDepthIncrement { get; set; } = new(0);

    /// <summary>Z levels from just below the stock surface down to target depth.</summary>
    public List<double> DepthLevels()
    {
        var top = StockSurface.Value;
        var bottom = TargetDepth.Value;
        var levels = new List<double>();
        if (bottom >= top - 1e-9)
        {
            levels.Add(top);
            return levels;
        }
        var inc = DepthIncrement.Value <= 0 ? top - bottom : DepthIncrement.Value;
        var finalInc = Math.Clamp(FinalDepthIncrement.Value, 0, top - bottom);
        var roughBottom = bottom + finalInc;
        var z = top;
        while (z - inc > roughBottom + 1e-9)
        {
            z -= inc;
            levels.Add(z);
        }
        if (finalInc > 1e-9)
        {
            if (roughBottom < top - 1e-9 && (levels.Count == 0 || Math.Abs(levels[^1] - roughBottom) > 1e-9)) levels.Add(roughBottom);
        }
        levels.Add(bottom);
        return levels;
    }
}

/// <summary>Operations with offsets / passes (profile, pocket, 3D).</summary>
public abstract class AreaOp : DepthOp
{
    [Param(50, "Cutting")] public CamParam<CutOrdering> CutOrdering { get; set; } = new(Cam.CutOrdering.DepthFirst);
    [Param(52, "Cutting")] public CamParam<double> StepOver { get; set; } = new(0.4);
    [Param(53, "Feedrates")] public CamParam<StepoverFeedrate> StepoverFeedrate { get; set; } = new(Cam.StepoverFeedrate.PlungeFeedrate);
    [Param(55, "Cutting")] public CamParam<MillingDirection> MillingDirection { get; set; } = new(Cam.MillingDirection.Conventional);
    [Param(56, "Options")] public CamParam<bool> CollisionDetection { get; set; } = new(true);
    [Param(58, "Lead Moves")] public CamParam<LeadMove> LeadInMove { get; set; } = new(LeadMove.None);
    [Param(59, "Lead Moves")] public CamParam<LeadMove> LeadOutMove { get; set; } = new(LeadMove.None);
}

public sealed class ProfileOp : AreaOp
{
    internal const string RestMachiningText = "Rest machining: the diameter of the larger tool that cut these outlines before. Only what it could not reach is cut (corners, narrow places). 0: off.";
    internal const string RestOverlapText = "Rest machining: how far the rest is cut beyond what the larger tool left, into what it cleared, as a part of the tool diameter, so that the cuts of both tools overlap.";

    public override string XmlName => "profile";
    public override string DisplayType => "Profile";

    [Param(51, "Cutting")] public CamParam<double> CutWidth { get; set; } = new(0);
    [Param(54, "Cutting")] public CamParam<InsideOutside> InsideOutside { get; set; } = new(Cam.InsideOutside.Outside);
    [Param(57, "Cutting"), Description("Adds a move into each inside corner, which a round tool cannot reach otherwise. With the tool profile V-cutter the move goes to the corner itself and rises to the stock surface on the way, so that the corner gets sharp; the tool diameter is then the width of the cut at the stock surface.")]
    public CamParam<bool> CornerOvercut { get; set; } = new(false);

    // Wished for in the cnc-aus-holz.at forum: overcuts that are out of sight in a joint.
    [Param(57, "Cutting"), DisplayName("Overcut Direction"),
     Description("Which way Corner Overcut runs into the inside corners. Diagonal takes the least material. Along the longer or the shorter of the two sides that meet in the corner, the tool goes straight on along that side and cuts only into the other one, e.g. so that a joint hides it. Sides of the same length: longer is the one nearer to the X direction, shorter the other. Not for a V-cutter, which always goes diagonally. Only in BamCam; CamBam ignores it and cuts diagonally.")]
    public CamParam<OvercutDirection> OvercutDirection { get; set; } = new(Cam.OvercutDirection.Diagonal);

    [Param(60, "Holding Tabs")] public CamParam<HoldingTabSettings> HoldingTabs { get; set; } = new(new HoldingTabSettings());
    [Param(62, "Cutting")] public CamParam<SideProfile> SideProfile { get; set; } = new(new SideProfile());

    [Param(64, "Rest Machining"), DisplayName("Previous Tool Diameter"), Description(RestMachiningText)]
    public CamParam<double> PreviousToolDiameter { get; set; } = new(0);

    [Param(65, "Rest Machining"), DisplayName("Rest Overlap"), Description(ProfileOp.RestOverlapText)]
    public CamParam<double> RestOverlap { get; set; } = new(0.25);

    [Param(68, "Cutting"), DisplayName("On The Line"),
     Description("The tool centre runs on the drawn line, as in an engraving: a slot as wide as the tool. Inside/Outside, Cut Width, Roughing Clearance, the side profile and rest machining then do not apply; the milling direction keeps the point order of open shapes. Only in BamCam; CamBam ignores it and cuts beside the line.")]
    public CamParam<bool> OnTheLine { get; set; } = new(false);

    // Reported in the cnc-aus-holz.at forum: a frame held by clamps, cut outside and inside.
    [Param(69, "Cutting"), DisplayName("Go Around Clamps"),
     Description("Closed outlines are cut round the clamps (closed outlines on a layer marked as clamps): outside the path goes out round a clamp, inside it leaves the clamp out. The material under a clamp stays and is cut after moving it. The clamps need not be chosen in the operation. Not for open shapes, On The Line and rest machining. Only in BamCam; CamBam ignores it and cuts through the clamps.")]
    public CamParam<bool> GoAroundClamps { get; set; } = new(false);

    private static readonly HashSet<string> NotOnTheLine =
        [nameof(InsideOutside), nameof(CutWidth), nameof(RoughingClearance), nameof(SideProfile), nameof(CornerOvercut), nameof(OvercutDirection), nameof(PreviousToolDiameter), nameof(RestOverlap), nameof(GoAroundClamps)];

    public override string? InactiveReason(string parameter) =>
        OnTheLine.Value && NotOnTheLine.Contains(parameter) ? "No effect: On The Line is switched on."
        : PreviousToolDiameter.Value > 0 && parameter == nameof(GoAroundClamps) ? "No effect: rest machining is switched on."
        : !CornerOvercut.Value && parameter == nameof(OvercutDirection) ? "No effect: Corner Overcut is switched off."
        : ToolProfile.Value == Cam.ToolProfile.VCutter && parameter == nameof(OvercutDirection) ? "No effect: a V-cutter always goes diagonally into the corner." : null;

    // Reported in the cnc-aus-holz.at forum: going down beside the material, e.g. for slots in the end of a tube.
    [Param(66, "Lead Moves"), DisplayName("Extend Start"),
     Description("Each pass starts this far before its start point, straight along the direction it starts in, so that the tool goes down beside the material. Works with the lead-in None and Arc (the arc then leads onto the extension). A negative value starts it that much later along its path (a closed one is opened at its start), e.g. to cut only part of a wall. Only in BamCam; CamBam ignores it.")]
    public CamParam<double> ExtendStart { get; set; } = new(0);

    [Param(67, "Lead Moves"), DisplayName("Extend End"),
     Description("Each pass ends this far beyond its end point, straight along the direction it ends in (before a lead-out arc). A negative value ends it that much earlier along its path. Only in BamCam; CamBam ignores it.")]
    public CamParam<double> ExtendEnd { get; set; } = new(0);

    /// <summary>Holding tab positions (the "Tabs" list; not a stateful parameter).</summary>
    public List<HoldingTab> Tabs { get; } = [];

    protected override void CloneExtra(MachineOp clone) =>
        ((ProfileOp)clone).Tabs.AddRange(Tabs.Select(t => t.Clone()));
}

public sealed class PocketOp : AreaOp
{
    public override string XmlName => "pocket";
    public override string DisplayType => "Pocket";

    [Param(60, "Cutting")] public CamParam<RegionFillStyle> RegionFillStyle { get; set; } = new(Cam.RegionFillStyle.InsideOutsideOffsets);
    [Param(61, "Cutting")] public CamParam<double> FinishStepover { get; set; } = new(0);
    [Param(62, "Cutting")] public CamParam<bool> FinishStepoverAtTargetDepth { get; set; } = new(false);

    [Param(64, "Rest Machining"), DisplayName("Previous Tool Diameter"), Description(ProfileOp.RestMachiningText)]
    public CamParam<double> PreviousToolDiameter { get; set; } = new(0);

    [Param(65, "Rest Machining"), DisplayName("Rest Overlap"), Description(ProfileOp.RestOverlapText)]
    public CamParam<double> RestOverlap { get; set; } = new(0.25);
}

public sealed class EngraveOp : DepthOp
{
    public override string XmlName => "engrave";
    public override string DisplayType => "Engrave";
}

public sealed class DrillOp : DepthOp
{
    public override string XmlName => "drill";
    public override string DisplayType => "Drill";
    public override IReadOnlySet<string> HiddenParameters => NoShapesToJoin;

    [Param(60, "Drilling")] public CamParam<DrillingMethod> DrillingMethod { get; set; } = new(Cam.DrillingMethod.CannedCycle);
    [Param(61, "Drilling")] public CamParam<double> HoleDiameter { get; set; } = new(0);
    [Param(62, "Drilling")] public CamParam<bool> SpiralFlatBase { get; set; } = new(true);
    [Param(63, "Drilling")] public CamParam<bool> DrillLeadOut { get; set; } = new(false);
    [Param(64, "Drilling")] public CamParam<double> LeadOutLength { get; set; } = new(0);
    [Param(65, "Drilling")] public CamParam<double> PeckDistance { get; set; } = new(0);
    [Param(66, "Drilling")] public CamParam<double> RetractHeight { get; set; } = new(1.5);
    [Param(67, "Drilling")] public CamParam<double> Dwell { get; set; } = new(0);
    [Param(68, "Drilling")] public CamParam<string> CustomScript { get; set; } = new("");
}

/// <summary>3D surface machining of triangle meshes (scanline and waterline strategies).</summary>
public class Profile3DOp : AreaOp
{
    public override string XmlName => "surface3d";
    public override string DisplayType => "3D Profile";
    public override IReadOnlySet<string> HiddenParameters => NoShapesToJoin;

    [Param(60, "3D")] public CamParam<Profile3DMethod> Profile3DMethod { get; set; } = new(Cam.Profile3DMethod.WaterlineRough);
    [Param(61, "3D")] public CamParam<double> Resolution { get; set; } = new(0.2);
    [Param(62, "3D")] public CamParam<Point2> ClipAreaMin { get; set; } = new(Point2.Zero);
    [Param(63, "3D")] public CamParam<Point2> ClipAreaMax { get; set; } = new(Point2.Zero);
    [Param(64, "3D")] public CamParam<StartCorner> StartCorner { get; set; } = new(Cam.StartCorner.BottomLeft);
    [Param(65, "3D")] public CamParam<bool> BackFaceCulling { get; set; } = new(true);
    [Param(66, "3D")] public CamParam<bool> PlaneSliceOnly { get; set; } = new(false);
    [Param(67, "3D")] public CamParam<double> ScanlineGradientThreshold { get; set; } = new(90);
    [Param(68, "3D")] public CamParam<bool> Mold { get; set; } = new(false);
    [Param(69, "3D")] public CamParam<bool> Additive { get; set; } = new(false);
    [Param(70, "Back Face")] public CamParam<bool> BackFace { get; set; } = new(false);
    [Param(71, "Back Face")] public CamParam<double> BackFaceZeroZ { get; set; } = new(0);
    [Param(72, "Back Face")] public CamParam<FlipAxis> FlipAxis { get; set; } = new(Cam.FlipAxis.X);
    [Param(73, "Boundary"), DisplayName("Boundary Method"),
     Description("The area the centre of the tool may reach: the outline of the surfaces, the rectangle round them, chosen shapes, or the stock. With Stock the tool goes a radius beyond the edge of the stock, so that all of it is cleared, and follows it when its size changes; the margin is added to that. Only BamCam has Stock: CamBam gets a rectangle of that size.")]
    public CamParam<BoundaryMethod> BoundaryMethod { get; set; } = new(Cam.BoundaryMethod.ShapeOutline);
    [Param(74, "Boundary")] public CamParam<double> BoundaryMargin { get; set; } = new(0);
    [Param(75, "Boundary")] public CamParam<double> BoundaryTaper { get; set; } = new(0);
    [Param(77, "3D"), DisplayName("Corner Radius"),
     Description("Corner radius of a bull nose cutter (Tool Profile Bull Nose); 0 = computed like a ball nose (as CamBam).")]
    public CamParam<double> CornerRadius { get; set; } = new(0);
    [Param(78, "3D"), DisplayName("Scan Angle"),
     Description("Horizontal and Vertical: turns the rows by this angle (degrees, counter-clockwise about the origin), e.g. to cut along a slanted part. Start Corner and Milling Direction apply to the turned rows. Only BamCam has it: CamBam cuts the rows unturned.")]
    public CamParam<double> ScanAngle { get; set; } = new(0);
    [Param(79, "3D"), DisplayName("Rest From Operation"),
     Description("Waterline Rough (also trochoidal): name of the roughing operation done before with a larger tool. Only the rest it left at each level is cut: corners, gaps and narrow places it could not reach. Empty = everything. Only BamCam has it: CamBam cuts everything.")]
    public CamParam<string> RestFromOperation { get; set; } = new("");
    [Param(80, "3D"), DisplayName("Mold Half"),
     Description("A mold with a parting surface (Edit > Surface > Parting Surface): Lower Half cuts the underside of the bodies and the parting surface around them, Upper Half their top side, turned over about the Flip Axis as with Back Face. Only BamCam has it.")]
    public CamParam<MoldHalf> MoldHalf { get; set; } = new(Cam.MoldHalf.None);

    /// <summary>Cut with the part turned over: Back Face, or the upper half of a mold.</summary>
    [Browsable(false)]
    public bool TurnedOver => BackFace.Value || MoldHalf.Value == Cam.MoldHalf.Upper;
    [Param(76, "Cutting")] public CamParam<RegionFillStyle> RegionFillStyle { get; set; } = new(Cam.RegionFillStyle.InsideOutsideOffsets);

    /// <summary>Entity ids used as boundary when <see cref="BoundaryMethod"/> is SelectedShapes (no state attribute).</summary>
    [Category("Boundary"), DisplayName("Boundary Shapes"),
     Description("Drawing objects (IDs) whose outline limits the machining when Boundary Method is Selected Shapes. Click [...] to choose them in the drawing.")]
    public List<int> BoundaryShapes { get; } = [];

    protected override void CloneExtra(MachineOp clone) => ((Profile3DOp)clone).BoundaryShapes.AddRange(BoundaryShapes);
}

/// <summary>Embeds an existing G-code file (back-plotted for display, copied verbatim on output).</summary>
public sealed class NcFileOp : MachineOp
{
    public override string XmlName => "ncfile";
    public override string DisplayType => "NC File";
    public override IReadOnlySet<string> HiddenParameters => NoShapesToJoin;

    [Param(60, "NC File")] public CamParam<string> SourceFile { get; set; } = new("");
}

/// <summary>
/// Turning (lathe) operation, stored as &lt;mop xsi:type="MOPLathe"&gt;. The drawing holds only the profile line on one
/// side of the spindle axis: lathe +Z runs along drawing +X, lathe +X (radius) away from the axis, which passes
/// through the machining origin. Roughing cuts straight passes per Depth Increment (radial) down to the
/// profile plus Roughing Clearance, then one pass along the contour; finishing makes the contour pass only.
/// </summary>
public sealed class LatheOp : SurfaceSpeedTurningOp
{
    /// <summary>Value of the xsi:type attribute in drawing files.</summary>
    public const string XsiType = "MOPLathe";

    public override string XmlName => XsiType;
    public override string DisplayType => "Lathe";

    /// <summary>The lead-in length of CamBam files is kept, but has no effect.</summary>
    private protected override IEnumerable<string> AlsoHidden => [nameof(LatheLeadInLength)];

    /// <summary>A contour drawn as single lines and arcs is one contour: each piece turned on its own is never meant.</summary>
    private protected override bool JoinsShapes => true;

    [Param(41, "Depth")] public CamParam<double> DepthIncrement { get; set; } = new(0.25);
    [Param(70, "Lathe")] public CamParam<LatheCutDirection> LatheCutDirection { get; set; } = new(Cam.LatheCutDirection.RightHand);
    [Param(71, "Lathe")] public CamParam<double> LatheLeadInLength { get; set; } = new(0);
    [Param(72, "Lathe")] public CamParam<double> LatheLeadOutLength { get; set; } = new(0);

    [Param(73, "Lathe"), DisplayName("Nose Compensation"),
     Description("Computed: the tool path allows for the nose radius (virtual tool tip). Machine: the contour pass is output on the part contour with G41/G42, and the control offsets it by the nose radius and tip orientation of its tool table. Roughing passes stay computed.")]
    public CamParam<NoseCompensation> NoseCompensation { get; set; } = new(Cam.NoseCompensation.Computed);

    [Param(74, "Lathe"), DisplayName("Turning Side"),
     Description("External: the profile is the outside of the part. Internal (boring): the profile is the wall of a bore; Stock Surface is the radius of the pre-drilled hole and Clearance Plane a radius inside it, where the tool retracts to.")]
    public CamParam<TurningSide> TurningSide { get; set; } = new(Cam.TurningSide.External);

    [Param(75, "Lathe"), DisplayName("Turning Direction"),
     Description("Longitudinal: passes along the axis, stepping down towards it. Face: a contour in the front face (a groove, a step, a profile that ends at a bore): passes across, stepping into the part along Z from the front of the stock, then one pass along the contour. Right hand cuts towards the axis, left hand away from it; the approach angle of the insert is measured from that feed direction (a neutral V35 insert pointing at the face: 72.5). Clearance Plane is then as far in front of the face as it is outside the stock surface.")]
    public CamParam<TurningDirection> TurningDirection { get; set; } = new(Cam.TurningDirection.Longitudinal);
}

/// <summary>
/// An operation type this version does not machine (3D profile, lathe, plugins). Its parameters
/// are kept in <see cref="MachineOp.Extensions"/> and written back unchanged.
/// </summary>
public sealed class UnsupportedOp(string xmlName) : MachineOp
{
    private string _xmlName = xmlName;

    public UnsupportedOp() : this("unknown") { }

    public override string XmlName => _xmlName;
    public override string DisplayType => XmlName;

    /// <summary>The complete original element, written back unchanged (with Name/Enabled updated).</summary>
    public System.Xml.Linq.XElement? RawXml { get; set; }

    protected override void CloneExtra(MachineOp clone)
    {
        var c = (UnsupportedOp)clone;
        c._xmlName = _xmlName;
        c.RawXml = RawXml == null ? null : new System.Xml.Linq.XElement(RawXml);
    }
}

public static class MachineOpFactory
{
    private static readonly Dictionary<string, Func<MachineOp>> Plugins = new(StringComparer.Ordinal);

    /// <summary>Element names of the built-in operations; every other type is stored as &lt;mop xsi:type="…"&gt;.</summary>
    public static readonly IReadOnlySet<string> BuiltInElements = new HashSet<string> { "profile", "pocket", "engrave", "drill", "surface3d", "ncfile" };

    /// <summary>Registers an operation type added by a plugin under its <see cref="MachineOp.XmlName"/> (the xsi:type in files).</summary>
    public static void Register(string xmlName, Func<MachineOp> create)
    {
        if (BuiltInElements.Contains(xmlName) || xmlName == LatheOp.XsiType || xmlName.StartsWith("BamCam", StringComparison.Ordinal))
            throw new ArgumentException($"'{xmlName}' is a built-in operation type.", nameof(xmlName));
        Plugins[xmlName] = create;
    }

    /// <summary>Operation types added by plugins (name, factory).</summary>
    public static IEnumerable<(string XmlName, Func<MachineOp> Create)> Registered => Plugins.Select(kv => (kv.Key, kv.Value));

    /// <summary>Removes all plugin operation types (tests).</summary>
    public static void ClearRegistered() => Plugins.Clear();

    public static MachineOp? Create(string xmlName) => Plugins.TryGetValue(xmlName, out var plugin) ? plugin() : xmlName switch
    {
        "profile" => new ProfileOp(),
        "pocket" => new PocketOp(),
        "engrave" => new EngraveOp(),
        "drill" => new DrillOp(),
        "surface3d" => new Profile3DOp(),
        "ncfile" => new NcFileOp(),
        LatheOp.XsiType => new LatheOp(),
        "BamCamLatheFacing" => new LatheFacingOp(),
        "BamCamLatheGroove" => new LatheGrooveOp(),
        "BamCamLatheThread" => new LatheThreadOp(),
        "BamCamLatheDrill" => new LatheDrillOp(),
        "BamCamDragKnife" => new DragKnifeOp(),
        "BamCamPlasma" => new PlasmaOp(),
        "BamCamVEngrave" => new VEngraveOp(),
        "BamCamThreadMill" => new ThreadMillOp(),
        "BamCamHelixProfile" => new HelixProfileOp(),
        "BamCamLollipopEngrave" => new LollipopEngraveOp(),
        "BamCamPhotoEngrave" => new PhotoEngraveOp(),
        "BamCamTap" => new TapOp(),
        "BamCamFaceMilling" => new FaceMillingOp(),
        _ => null,
    };
}
