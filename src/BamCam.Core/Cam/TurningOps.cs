using System.ComponentModel;

namespace BamCam.Core.Cam;

/// <summary>
/// Base of all turning operations: the drawing shows the part on one side of the spindle axis, which runs through
/// the machining origin parallel to drawing X (lathe Z); lathe X is the radius. Work plane XZ, lathe tool.
/// </summary>
public abstract class TurningOp : MachineOp
{
    protected TurningOp()
    {
        WorkPlane = new(Cam.WorkPlane.XZ) { State = ParamState.Value };
        ToolProfile = new(Cam.ToolProfile.Lathe);
    }

    /// <summary>
    /// Values of milling that do nothing in turning, and those that are always the same: the work plane is XZ, the tool
    /// profile comes with the tool, and pieces of a contour are always joined (<see cref="MachineOp.JoinsShapes"/>).
    /// </summary>
    private static readonly string[] NotForTurning =
    [
        nameof(OptimisationMode), nameof(MaxCrossoverDistance), nameof(StartPoint), nameof(JoinShapes), nameof(SpindleRange), nameof(ToolProfile),
    ];

    /// <summary>Further parameters without effect in this kind of turning.</summary>
    private protected virtual IEnumerable<string> AlsoHidden => [];

    /// <summary>
    /// A value that would show in the G-code although it is of no use here (another work plane, turning the rotary axis,
    /// set in the file) stays visible, so that it can be found and taken back.
    /// </summary>
    public override IReadOnlySet<string> HiddenParameters
    {
        get
        {
            HashSet<string> hidden = [.. NotForTurning, .. AlsoHidden];
            if (WorkPlane.Value == Cam.WorkPlane.XZ) hidden.Add(nameof(WorkPlane));
            if (!RotaryIndex.Value) hidden.UnionWith([nameof(RotaryIndex), nameof(IndexAngle)]);
            return hidden;
        }
    }

    [Param(20, "Feedrates"), DisplayName("Feed per Revolution"),
     Description("Feed in drawing units per turn of the spindle, as the makers of inserts give it (e.g. 0.2 mm); 0 = Cut Feedrate per minute. Output with G95, which needs a spindle encoder; a post processor without it gets the feed per minute. CamBam ignores it and uses the Cut Feedrate.")]
    public CamParam<double> FeedPerRevolution { get; set; } = new(0);

    [Param(21, "Feedrates"), DisplayName("Plunge Feed per Revolution"),
     Description("Feed per turn of the spindle for plunging into the material; 0 = the Feed per Revolution. Used only when that is set.")]
    public CamParam<double> PlungeFeedPerRevolution { get; set; } = new(0);

    /// <summary>Whether the feeds are per turn of the spindle (a threading operation has its pitch instead).</summary>
    internal bool FeedsPerRevolution => FeedPerRevolution.Value > 0 && this is not LatheThreadOp;

    /// <summary>
    /// Spindle speed (rpm) while cutting at a radius: the Spindle Speed, or with a constant cutting speed what it asks for
    /// there, up to the Max Spindle Speed (else 10000, for times: towards the axis it has no end).
    /// </summary>
    internal double SpindleSpeedAt(double radius, Model.DrawingUnits units)
    {
        if (this is not SurfaceSpeedTurningOp { SurfaceSpeed.Value: > 0 } css) return Math.Max(1, SpindleSpeed.Value);
        var most = css.MaxSpindleSpeed.Value > 0 ? css.MaxSpindleSpeed.Value : 10000;
        var speed = css.SurfaceSpeed.Value * (units is Model.DrawingUnits.Inches or Model.DrawingUnits.Thousandths ? 0.3048 : 1);
        var diameter = 2 * Math.Abs(radius) * CuttingData.MillimetresPerUnit(units);
        return diameter < 1e-6 ? most : Math.Min(most, speed * 1000 / (Math.PI * diameter));
    }
}

/// <summary>
/// Turning operations that may cut with constant cutting speed (G96): turning, facing, grooving. Threading and
/// drilling on the axis always run with constant spindle speed.
/// </summary>
public abstract class SurfaceSpeedTurningOp : TurningOp
{
    [Param(80, "Spindle"), DisplayName("Surface Speed"),
     Description("Constant cutting speed (G96) in m/min (ft/min in inch drawings); 0 = constant spindle speed. The Spindle Speed starts the spindle and applies again after the operation (G97).")]
    public CamParam<double> SurfaceSpeed { get; set; } = new(0);

    [Param(81, "Spindle"), DisplayName("Max Spindle Speed"),
     Description("Spindle speed limit (rpm) with constant cutting speed; 0 = no limit (not recommended: towards the axis the speed rises sharply).")]
    public CamParam<double> MaxSpindleSpeed { get; set; } = new(0);
}

/// <summary>Outside of the part (external turning) or inside a bore (internal turning, boring).</summary>
public enum TurningSide { External, Internal }

/// <summary>Who allows for the tool nose radius: BamCam in the tool path, or the control (G41/G42).</summary>
public enum NoseCompensation { Computed, Machine }

/// <summary>
/// Along the axis (passes along Z, stepping down in X), or on the face (passes across, along X, stepping into the part
/// along Z): a contour in the front face, such as an O-ring groove (issue 63).
/// </summary>
public enum TurningDirection { Longitudinal, Face }

/// <summary>Thread on the outside of the part or inside a bore.</summary>
public enum ThreadType { External, Internal }

/// <summary>
/// Facing: turns the end of the part flat. The selected drawing objects mark the end face (their largest lathe Z);
/// the stock in front of it is removed in axial steps from the stock radius down to the inner radius.
/// </summary>
public sealed class LatheFacingOp : SurfaceSpeedTurningOp
{
    public override string XmlName => "BamCamLatheFacing";
    public override string DisplayType => "Lathe Facing";
    private protected override IEnumerable<string> AlsoHidden => [nameof(RoughingFinishing), nameof(PlungeFeedrate), nameof(PlungeFeedPerRevolution)];

    [Param(41, "Depth"), Description("Axial (Z) step between facing passes.")]
    public CamParam<double> DepthIncrement { get; set; } = new(0.5);

    [Param(70, "Lathe"), DisplayName("Inner Radius"), Description("Radius where facing stops; 0 = across the axis.")]
    public CamParam<double> InnerRadius { get; set; } = new(0);
}

/// <summary>
/// Grooving and parting off with a grooving (parting) tool whose blade width is the Tool Diameter. The selected
/// drawing objects outline the groove: their Z range is the groove width, their smallest radius the groove bottom
/// (0 = parting off). The tool reference point is the left (chuck side) corner of the blade.
/// </summary>
public sealed class LatheGrooveOp : SurfaceSpeedTurningOp
{
    public override string XmlName => "BamCamLatheGroove";
    public override string DisplayType => "Lathe Grooving";
    private protected override IEnumerable<string> AlsoHidden => [nameof(RoughingFinishing)];

    [Param(41, "Depth"), Description("Radial depth per peck; 0 = plunge to the bottom in one go.")]
    public CamParam<double> DepthIncrement { get; set; } = new(1);

    [Param(70, "Lathe"), DisplayName("Peck Retract"), Description("Retract after each peck to break the chip.")]
    public CamParam<double> PeckRetract { get; set; } = new(0.2);

    [Param(71, "Lathe"), DisplayName("Step Over"), Description("Axial step between plunges as a fraction of the blade width.")]
    public CamParam<double> StepOver { get; set; } = new(0.8);

    [Param(72, "Lathe"), DisplayName("Finish Pass"), Description("Clean the groove bottom with one pass after the plunges.")]
    public CamParam<bool> FinishPass { get; set; } = new(true);
}

/// <summary>
/// Thread turning. The selected drawing object is the threaded length on the major diameter (external) or the
/// bore (internal). Output as a threading cycle (G76) when the post processor defines one, otherwise as single
/// synchronised passes (G33).
/// </summary>
public sealed class LatheThreadOp : TurningOp
{
    public override string XmlName => "BamCamLatheThread";
    public override string DisplayType => "Lathe Threading";
    /// <summary>The pitch is the feed, and the depth is that of the thread.</summary>
    private protected override IEnumerable<string> AlsoHidden =>
        [nameof(FeedPerRevolution), nameof(PlungeFeedPerRevolution), nameof(CutFeedrate), nameof(PlungeFeedrate), nameof(RoughingFinishing), nameof(RoughingClearance)];

    [Param(70, "Thread"), Description("Thread pitch (distance per turn).")]
    public CamParam<double> Pitch { get; set; } = new(1.5);

    [Param(71, "Thread"), DisplayName("Thread Depth"), Description("Radial thread depth; 0 = metric ISO depth from the pitch (0.6134 x pitch external, 0.5413 x pitch internal).")]
    public CamParam<double> ThreadDepth { get; set; } = new(0);

    [Param(72, "Thread"), DisplayName("Thread Type")]
    public CamParam<ThreadType> ThreadType { get; set; } = new(Cam.ThreadType.External);

    [Param(73, "Thread"), DisplayName("First Cut Depth"), Description("Depth of the first pass; later passes get thinner (degression).")]
    public CamParam<double> FirstCutDepth { get; set; } = new(0.1);

    [Param(74, "Thread"), DisplayName("Depth Degression"), Description("1 = equal depth per pass, 2 = equal chip area per pass.")]
    public CamParam<double> DepthDegression { get; set; } = new(2);

    [Param(75, "Thread"), DisplayName("Infeed Angle"), Description("Compound infeed angle in degrees (29.5 for 60° threads, 0 = radial).")]
    public CamParam<double> InfeedAngle { get; set; } = new(29.5);

    [Param(76, "Thread"), DisplayName("Spring Passes"), Description("Extra passes at full depth.")]
    public CamParam<int> SpringPasses { get; set; } = new(1);

    [Param(77, "Thread"), DisplayName("Run In"), Description("Start this far in front of the thread (in pitches) so that the feed is up to speed.")]
    public CamParam<double> RunIn { get; set; } = new(2);
}

/// <summary>
/// Drilling on the spindle axis (centre drill, drill, peck drill). The selected drawing object spans the hole along
/// the axis: the hole starts at its largest Z and ends at its smallest.
/// </summary>
public sealed class LatheDrillOp : TurningOp
{
    public override string XmlName => "BamCamLatheDrill";
    public override string DisplayType => "Lathe Drilling";
    /// <summary>Drilled with the plunge feed (or the feed per revolution).</summary>
    private protected override IEnumerable<string> AlsoHidden =>
        [nameof(PlungeFeedPerRevolution), nameof(CutFeedrate), nameof(RoughingFinishing), nameof(RoughingClearance)];

    [Param(70, "Drilling"), DisplayName("Peck Distance"), Description("Depth per peck with full retract; 0 = drill in one go.")]
    public CamParam<double> PeckDistance { get; set; } = new(0);

    [Param(71, "Drilling"), DisplayName("Retract Height"), Description("Distance in front of the hole for rapid approach and retracts.")]
    public CamParam<double> RetractHeight { get; set; } = new(2);
}
