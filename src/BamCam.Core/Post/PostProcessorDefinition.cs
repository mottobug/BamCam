using System.ComponentModel;
using BamCam.Core.Cam;

namespace BamCam.Core.Post;

public enum ArcOutputMode { Normal, ConvertToLines, HelixConvertToLines }

/// <summary>
/// A post processor: text templates with {$macro} expressions plus output options.
/// Property names match the element names of .cbpp files; unset properties keep these built-in defaults.
/// </summary>
public sealed class PostProcessorDefinition
{
    /// <summary>The file name without extension; not edited in the property grid, where edits are saved to that file.</summary>
    [Browsable(false)]
    public string Name { get; set; } = "Default";

    // ---- Main sections ----
    [Category("(Main)")] public string PostFile { get; set; } = "{$header}\r\n{$mops}\r\n{$footer}";
    [Category("(Main)")] public string Header { get; set; } =
        "{$comment} {$cbfile.name} {$date} {$endcomment}\r\n" +
        "{$tooltable}\r\n" +
        "{$cbfile.header}\r\n" +
        "{$units} {$distancemode} {$velocitymode} {$cuttercomp(off)}\r\n" +
        "{$toolchange(first)}\r\n" +
        "{$clearance}";
    [Category("(Main)")] public string Footer { get; set; } = "{$clearance}\r\n{$spindle(off)}\r\n{$cbfile.footer}\r\n{$endrewind}";
    [Category("(Main)")] public string MOP { get; set; } =
        "{$comment} {$mop.name} {$endcomment}\r\n" +
        "{$toolchange}\r\n" +
        "{$velocitymode} {$workplane}\r\n" +
        "{$mop.header}\r\n" +
        "{$spindle} {$s}\r\n" +
        "{$blocks}\r\n" +
        "{$mop.footer}";
    [Category("(Main)")] public string StartCut { get; set; } = "";
    [Category("(Main)")] public string EndCut { get; set; } = "";
    [Category("(Main)")] public string PostProcessorMacros { get; set; } = "";

    // ---- Tools ----
    [Category("Tools")] public string ToolTableItem { get; set; } = "{$comment} T{$tool.index} : {$tool.diameter} {$endcomment}";
    [Category("Tools")] public string ToolChange { get; set; } =
        "{$clearance}\r\n{$comment} T{$tool.index} : {$tool.diameter} {$endcomment}\r\nT{$tool.index} M6";

    // ---- G codes ----
    [Category("G Codes")] public string G0 { get; set; } = "G0";
    [Category("G Codes")] public string G1 { get; set; } = "G1";
    [Category("G Codes")] public string G2 { get; set; } = "G2";
    [Category("G Codes")] public string G3 { get; set; } = "G3";
    [Category("G Codes")] public string G81 { get; set; } = "G81";
    [Category("G Codes")] public string G82 { get; set; } = "G82";
    [Category("G Codes")] public string G83 { get; set; } = "G83";
    [Category("G Codes")] public string G84 { get; set; } = "G84";
    [Category("G Codes")] public string ArcCenterAbsolute { get; set; } = "";
    [Category("G Codes")] public string ArcCenterIncremental { get; set; } = "";
    [Category("G Codes")] public string CannedCycleStart { get; set; } = "G98";
    [Category("G Codes")] public string CannedCycleEnd { get; set; } = "G80";
    [Category("G Codes")] public string CutterCompOff { get; set; } = "G40";
    [Category("G Codes")] public string CutterCompLeft { get; set; } = "G41";
    [Category("G Codes")] public string CutterCompRight { get; set; } = "G42";
    [Category("G Codes")] public string DistanceAbsolute { get; set; } = "G90";
    [Category("G Codes")] public string DistanceIncremental { get; set; } = "G91";
    [Category("G Codes")] public string UnitsInches { get; set; } = "G20";
    [Category("G Codes")] public string UnitsMetric { get; set; } = "G21";
    [Category("G Codes")] public string VelocityModeExactStop { get; set; } = "G61";
    [Category("G Codes")] public string VelocityModeConstantVelocity { get; set; } = "G64";
    [Category("G Codes")] public string WorkplaneXY { get; set; } = "G17";
    [Category("G Codes")] public string WorkplaneXZ { get; set; } = "G18";
    [Category("G Codes")] public string WorkplaneYZ { get; set; } = "G19";
    [Category("G Codes")] public string XModeDiameter { get; set; } = "G7";
    [Category("G Codes")] public string XModeRadius { get; set; } = "G8";

    // ---- M codes ----
    [Category("M Codes")] public string EndRewind { get; set; } = "M30";
    [Category("M Codes")] public string Repeat { get; set; } = "M47";
    [Category("M Codes")] public string SpindleCW { get; set; } = "M3";
    [Category("M Codes")] public string SpindleCCW { get; set; } = "M4";
    [Category("M Codes")] public string SpindleOff { get; set; } = "M5";
    [Category("M Codes")] public string Stop { get; set; } = "M0";

    // Devices chosen per operation (Coolant / Extraction; reported in the cnc-aus-holz.at forum). Several may share an
    // off command (M9 for M7 and M8): a device that stays on is then switched on again.
    [Category("M Codes"), DisplayName("Flood Coolant On"), Description("Switches the flood coolant on (M8); empty when the machine has none.")]
    public string FloodOn { get; set; } = "M8";
    [Category("M Codes"), DisplayName("Flood Coolant Off"), Description("Switches the flood coolant off (M9).")]
    public string FloodOff { get; set; } = "M9";
    [Category("M Codes"), DisplayName("Air Blast On"), Description("Switches the air blast or mist on (M7); empty when the machine has none.")]
    public string AirOn { get; set; } = "M7";
    [Category("M Codes"), DisplayName("Air Blast Off"), Description("Switches the air blast or mist off (M9).")]
    public string AirOff { get; set; } = "M9";
    [Category("M Codes"), DisplayName("Minimum Quantity Lubrication On"), Description("Switches the minimum quantity lubrication on; the command depends on the machine (e.g. M10 or M64 P1).")]
    public string MqlOn { get; set; } = "";
    [Category("M Codes"), DisplayName("Minimum Quantity Lubrication Off"), Description("Switches the minimum quantity lubrication off (e.g. M11 or M65 P1).")]
    public string MqlOff { get; set; } = "";
    [Category("M Codes"), DisplayName("Dust Extraction On"), Description("Switches the dust extraction on; the command depends on the machine (e.g. M64 P0).")]
    public string ExtractionOn { get; set; } = "";
    [Category("M Codes"), DisplayName("Dust Extraction Off"), Description("Switches the dust extraction off (e.g. M65 P0).")]
    public string ExtractionOff { get; set; } = "";

    /// <summary>The on and off command of a device.</summary>
    public (string On, string Off) Commands(MachineAuxiliary device) => device switch
    {
        MachineAuxiliary.Flood => (FloodOn, FloodOff),
        MachineAuxiliary.Air => (AirOn, AirOff),
        MachineAuxiliary.Mql => (MqlOn, MqlOff),
        MachineAuxiliary.Extraction => (ExtractionOn, ExtractionOff),
        _ => ("", ""),
    };

    // ---- Moves ----
    [Category("Moves")] public string Rapid { get; set; } = "{$g0} {$_f} {$_x} {$_y} {$_z} {$_a} {$_b} {$_c}";
    [Category("Moves")] public string FeedMove { get; set; } = "{$g1} {$_f} {$_x} {$_y} {$_z} {$_a} {$_b} {$_c}";
    [Category("Moves")] public string ArcCW { get; set; } = "{$g2} {$_f} {$_x} {$_y} {$_z} {$i} {$j}";
    [Category("Moves")] public string ArcCCW { get; set; } = "{$g3} {$_f} {$_x} {$_y} {$_z} {$i} {$j}";

    // ---- Canned cycles ----
    [Category("Canned Cycles")] public string Drill { get; set; } = "{$g81} {$_x} {$_y} {$_z} {$_r} {$_f}";
    [Category("Canned Cycles")] public string DrillDwell { get; set; } = "{$g82} {$_x} {$_y} {$_z} {$p} {$_r} {$_f}";
    [Category("Canned Cycles")] public string DrillPeck { get; set; } = "{$g83} {$_x} {$_y} {$_z} {$_q} {$_r} {$_f}";
    /// <summary>Tapping cycle (empty = the machine cannot tap: the holes are left out with a warning). Registers: F pitch × spindle speed, K pitch, P dwell.</summary>
    [Category("Canned Cycles"), Description("Tapping cycle (G84); empty when the machine cannot tap. Registers: X Y Z R, F = pitch × spindle speed, K pitch, P dwell.")]
    public string Tap { get; set; } = "{$g84} {$_x} {$_y} {$_z} {$_r} {$_f}";

    // ---- Line numbering ----
    [Category("Line Numbering")] public bool AddLineNumbers { get; set; }
    [Category("Line Numbering")] public string LineNumberFormat { get; set; } = "0";
    [Category("Line Numbering")] public int LineNumberIncrement { get; set; } = 10;
    [Category("Line Numbering")] public string LineNumberPrefix { get; set; } = "N";
    [Category("Line Numbering")] public string LineNumberSkip { get; set; } = "(%";
    [Category("Line Numbering")] public bool LineNumberSpaceAfter { get; set; } = true;
    [Category("Line Numbering")] public int LineNumberStart { get; set; } = 10;

    // ---- Options ----
    [Category("Options")] public ArcOutputMode ArcOutput { get; set; } = ArcOutputMode.Normal;
    [Category("Options")] public double ArcToLinesTolerance { get; set; } = 0.01;
    [Category("Options")] public string ClearancePlaneAxis { get; set; } = "Z";
    [Category("Options")] public string Comment { get; set; } = "(";
    [Category("Options")] public string EndComment { get; set; } = ")";
    [Category("Options")] public string EndOfLine { get; set; } = "\\r\\n";
    [Category("Options")] public bool InvertArcs { get; set; }
    /// <summary>Lathe X words as radius or diameter ({$lathexmode} prints XModeRadius / XModeDiameter).</summary>
    [Category("Lathe"), DisplayName("Lathe X Mode")] public LatheXMode LatheXMode { get; set; } = LatheXMode.Radius;
    /// <summary>Output the virtual tool point instead of the nose radius centre.</summary>
    [Category("Lathe"), DisplayName("Lathe Tool Radius Offset")] public bool LatheToolRadiusOffset { get; set; }
    /// <summary>
    /// Threading cycle template (empty = single passes with <see cref="ThreadPass"/>). Registers: Z thread end,
    /// P pitch, I peak offset from the drive line (radius, negative outside), J first cut, K full depth, R degression,
    /// Q infeed angle, H spring passes. Example (LinuxCNC): G76 {$_z} {$p} {$i} {$j} {$k} {$r} {$q} {$h}
    /// </summary>
    [Category("Lathe"), DisplayName("Thread Cycle")] public string ThreadCycle { get; set; } = "";
    /// <summary>One synchronised threading pass to Z (K = pitch), used when there is no thread cycle.</summary>
    [Category("Lathe"), DisplayName("Thread Pass")] public string ThreadPass { get; set; } = "G33 {$_z} {$k}";
    /// <summary>
    /// Constant cutting speed at the start of a turning operation with Surface Speed. Registers: S cutting speed
    /// (m/min, ft/min in inch drawings), D maximum spindle speed (only when the operation sets one).
    /// </summary>
    [Category("Lathe"), DisplayName("Constant Surface Speed")] public string ConstantSurfaceSpeed { get; set; } = "G96 {$s}";
    /// <summary>Spindle speed limit before G96 (Fanuc: G50 S…); empty when the limit is part of the G96 line. Register: S.</summary>
    [Category("Lathe"), DisplayName("Spindle Speed Limit")] public string SpindleSpeedLimit { get; set; } = "G50 {$s}";
    /// <summary>Back to constant spindle speed after the operation. Register: S spindle speed of the operation.</summary>
    [Category("Lathe"), DisplayName("Constant Spindle Speed")] public string ConstantSpindleSpeed { get; set; } = "G97 {$s}";
    [Category("Lathe"), DisplayName("Feed per Revolution"), Description("Switches to feeds per turn of the spindle for turning operations with a Feed per Revolution: G95, on some lathe controls (Fanuc G-code system A) G99. Empty = the control cannot do it; the feeds are then converted to feeds per minute.")]
    public string FeedPerRevolution { get; set; } = "G95";
    [Category("Lathe"), DisplayName("Feed per Minute"), Description("Back to feeds per minute after such an operation: G94, on some lathe controls (Fanuc G-code system A) G98.")]
    public string FeedPerMinute { get; set; } = "G94";
    // ---- Plasma (used by plasma operations only) ----
    [Category("Plasma"), DisplayName("Torch On"), Description("Switches the torch on at the pierce point.")]
    public string TorchOn { get; set; } = "M3";
    [Category("Plasma"), DisplayName("Torch Off"), Description("Switches the torch off at the end of a cut.")]
    public string TorchOff { get; set; } = "M5";
    [Category("Plasma"), DisplayName("Pierce Delay"), Description("Wait after Torch On. Register: P pierce delay in seconds.")]
    public string PierceDelay { get; set; } = "G4 {$p}";
    [Category("Plasma"), DisplayName("Torch Probe"),
     Description("Probing move down to the material until the torch switch triggers. Registers: Z lowest Z, F probe feedrate.")]
    public string TorchProbe { get; set; } = "G38.2 {$z} {$f}";
    [Category("Plasma"), DisplayName("Torch Probe Set Z"),
     Description("Sets the Z coordinate at the probed position (stock surface minus switch offset). Register: Z.")]
    public string TorchProbeSetZ { get; set; } = "G92 {$z}";
    [Category("Plasma"), DisplayName("Torch Height Control On"), Description("Switches the THC on when the torch has reached cut height (empty when the THC switches itself).")]
    public string ThcOn { get; set; } = "";
    [Category("Plasma"), DisplayName("Torch Height Control Off"), Description("Switches the THC off before the torch is switched off.")]
    public string ThcOff { get; set; } = "";

    [Category("Options")] public double MinimumArcLength { get; set; } = 1e-4;
    [Category("Options")] public double MaximumArcRadius { get; set; } = 1e6;
    [Category("Options")] public string NumberFormat { get; set; } = "0.0###";
    [Category("Options")] public bool RapidDownToClearance { get; set; } = true;
    [Category("Options")] public bool SuppressParserErrors { get; set; }
    [Category("Options")] public bool UpperCase { get; set; }
    [Category("Options"), DisplayName("Maximum Lines"),
     Description("Warns when the G-code has more lines than the machine can load (0 = no limit).")]
    public int MaximumLines { get; set; }

    // ---- Post build ----
    [Category("Post Build"), DisplayName("Post-Build Command"),
     Description("Program run after the G-code file has been written, e.g. to add line numbers. BamCam asks once before it runs a command.")]
    public string PostBuildCommand { get; set; } = "";
    [Category("Post Build"), DisplayName("Post-Build Command Args"),
     Description("Arguments of the post-build command: {$outfile} = the G-code file, {$cbfile.name} = the drawing name. Put file names in double quotes.")]
    public string PostBuildCommandArgs { get; set; } = "";

    /// <summary>Properties read from a file that this version does not model (name → raw text).</summary>
    [Browsable(false)]
    public Dictionary<string, string> Unknown { get; } = [];

    /// <summary>Names of properties explicitly present in the source file (written back on save).</summary>
    [Browsable(false)]
    public HashSet<string> Explicit { get; } = [];

    public string EndOfLineText => EndOfLine.Replace("\\r", "\r").Replace("\\n", "\n").Replace("\\t", "\t");

    /// <summary>Built-in posts shipped with BamCam (own templates, CamBam-compatible macro language).</summary>
    public static IEnumerable<PostProcessorDefinition> BuiltIn()
    {
        yield return new PostProcessorDefinition { Name = "Default" };
        yield return new PostProcessorDefinition
        {
            Name = "Mach3",
            Header = "{$comment} {$cbfile.name} {$date} {$endcomment}\r\n{$tooltable}\r\n{$cbfile.header}\r\n" +
                     "{$units} {$distancemode} {$velocitymode} {$cuttercomp(off)}\r\n{$arccentermode}\r\n{$toolchange(first)}\r\n{$clearance}",
            ArcCenterAbsolute = "G90.1",
            ArcCenterIncremental = "G91.1",
        };
        yield return new PostProcessorDefinition
        {
            Name = "LinuxCNC",
            Header = "%\r\n{$comment} {$cbfile.name} {$date} {$endcomment}\r\n{$tooltable}\r\n{$cbfile.header}\r\n" +
                     "{$units} {$distancemode} {$velocitymode} {$cuttercomp(off)}\r\n{$arccentermode}\r\n{$toolchange(first)}\r\n{$clearance}",
            Footer = "{$clearance}\r\n{$spindle(off)}\r\n{$cbfile.footer}\r\n{$endrewind}\r\n%",
            ArcCenterAbsolute = "G90.1",
            ArcCenterIncremental = "G91.1",
            // M6 leaves the length offset of the old tool active: G43 takes that of the new one. It moves nothing, so Z is
            // named again before the first move in X and Y, which a longer tool would else make too low.
            ToolChange = "{$clearance}\r\n{$comment} T{$tool.index} : {$tool.diameter} {$endcomment}\r\nT{$tool.index} M6 G43\r\n{$set(z,NaN)}\r\n{$clearance}",
            // LinuxCNC taps with G33.1, not with G84.
            Tap = "",
            NumberFormat = "0.0####",
        };
        yield return new PostProcessorDefinition
        {
            Name = "LinuxCNC Turn",
            Header = "%\r\n{$comment} {$cbfile.name} {$date} {$endcomment}\r\n{$tooltable}\r\n{$cbfile.header}\r\n" +
                     "{$units} {$distancemode} {$lathexmode} {$velocitymode} {$cuttercomp(off)}\r\n{$arccentermode}\r\n{$toolchange(first)}\r\n{$clearance}",
            Footer = "{$clearance}\r\n{$spindle(off)}\r\n{$cbfile.footer}\r\n{$endrewind}\r\n%",
            Rapid = "{$g0} {$_f} {$_x} {$_z}",
            FeedMove = "{$g1} {$_f} {$_x} {$_z}",
            ArcCW = "{$g2} {$_f} {$_x} {$_z} {$i} {$k}",
            ArcCCW = "{$g3} {$_f} {$_x} {$_z} {$i} {$k}",
            ArcCenterAbsolute = "G90.1",
            ArcCenterIncremental = "G91.1",
            ClearancePlaneAxis = "X",
            // The offsets of the new tool, X and Z. Both axes are named again after a change anyway (GCodePoster.ToolChange).
            ToolChange = "{$clearance}\r\n{$comment} T{$tool.index} : {$tool.diameter} {$endcomment}\r\nT{$tool.index} M6 G43",
            LatheXMode = LatheXMode.Diameter,
            ThreadCycle = "G76 {$_z} {$p} {$i} {$j} {$k} {$r} {$q} {$h}",
            // LinuxCNC limits the spindle speed with the D word of G96.
            ConstantSurfaceSpeed = "G96 {$d} {$s}",
            SpindleSpeedLimit = "",
            // LinuxCNC taps with G33.1, not with G84.
            Tap = "",
            NumberFormat = "0.0####",
        };
        yield return new PostProcessorDefinition
        {
            // Beamicon controls: as the default post, the program starting with % and without G98 before the
            // drilling cycles.
            Name = "Beamicon",
            PostFile = "%{$comment} Beamicon Controller {$endcomment}\r\n{$header}\r\n{$mops}\r\n{$footer}",
            Header = "{$comment} {$cbfile.name} {$date} {$endcomment}\r\n{$comment} Post processor: Beamicon {$endcomment}\r\n" +
                     "{$tooltable}\r\n{$cbfile.header}\r\n{$units} {$distancemode} {$velocitymode} {$cuttercomp(off)}\r\n" +
                     "{$toolchange(first)}\r\n{$clearance}",
            CannedCycleStart = "",
            MaximumArcRadius = 10000,
        };
        yield return new PostProcessorDefinition
        {
            Name = "GRBL",
            FeedPerRevolution = "",
            ToolChange = "",
            CannedCycleStart = "",
            CannedCycleEnd = "",
            DrillPeck = "",
            Tap = "",
            VelocityModeExactStop = "",
            VelocityModeConstantVelocity = "",
            NumberFormat = "0.0##",
        };
        // Diode and CO2 lasers on GRBL: no Z moves (plunges and retracts are left out, every depth pass is one more
        // pass along the shape), the power is the spindle speed of the operation (S, up to $30).
        yield return Laser("GRBL Laser", dynamic: true);
        yield return Laser("GRBL Laser M3", dynamic: false);
        yield return new PostProcessorDefinition
        {
            Name = "GRBL Plasma",
            Header = "{$comment} {$cbfile.name} {$date} {$endcomment}\r\n{$cbfile.header}\r\n{$units} {$distancemode} G17\r\n{$clearance}",
            // G92 from probing is cleared again at the end, so that the work coordinates are as before.
            Footer = "{$clearance}\r\n{$spindle(off)}\r\nG92.1\r\n{$cbfile.footer}\r\n{$endrewind}",
            // No spindle codes: the torch is switched per cut.
            MOP = "{$comment} {$mop.name} {$mop.cutdata} {$endcomment}\r\n{$mop.header}\r\n{$blocks}\r\n{$mop.footer}",
            ToolChange = "",
            ToolTableItem = "",
            CannedCycleStart = "",
            CannedCycleEnd = "",
            DrillPeck = "",
            Tap = "",
            VelocityModeExactStop = "",
            VelocityModeConstantVelocity = "",
            TorchOn = "M3 S1000",
            NumberFormat = "0.0##",
        };
        yield return new PostProcessorDefinition
        {
            // RedGear Plasma_8060_MPG hand controller (GRBL on an MKS-DLC32) with the Z-Probe extension.
            Name = "RedGear Plasma",
            Header = "{$comment} {$cbfile.name} {$date} {$endcomment}\r\n{$cbfile.header}\r\n{$units} {$distancemode} G17\r\n{$clearance}",
            // No G92.1: it would clear all axes, also an X/Y zero the hand controller may have set with G92.
            Footer = "{$clearance}\r\n{$spindle(off)}\r\n{$cbfile.footer}\r\n{$endrewind}",
            MOP = "{$comment} {$mop.name} {$mop.cutdata} {$endcomment}\r\n{$mop.header}\r\n{$blocks}\r\n{$mop.footer}",
            ToolChange = "",
            ToolTableItem = "",
            CannedCycleStart = "",
            CannedCycleEnd = "",
            DrillPeck = "",
            Tap = "",
            VelocityModeExactStop = "",
            VelocityModeConstantVelocity = "",
            TorchOn = "M3 S1000",
            // As in the Z-Probe instructions: G38.3 raises no alarm without contact.
            TorchProbe = "G38.3 {$z} {$f}",
            NumberFormat = "0.0##",
            // The hand controller loads a program into its memory, which holds 32,000 lines.
            MaximumLines = 32000,
            // Upload to the SD card of the controller, whose WLAN the computer must be connected to. HTTP 1.0 because
            // its HTTP 1.1 reply is malformed (curl: "chunk hex-length char not a hex digit") although the upload worked.
            PostBuildCommand = "curl",
            PostBuildCommandArgs = "-sS --fail --http1.0 --connect-timeout 5 --max-time 55 -o " + (OperatingSystem.IsWindows() ? "NUL" : "/dev/null") +
                                   " -F \"fupload=@{$outfile}\" http://192.168.4.1/fupload",
        };
    }

    /// <summary>
    /// A GRBL laser post. <paramref name="dynamic"/>: M4 once per operation, for laser mode ($32=1), where G0 switches
    /// the laser off and the power follows the speed. Otherwise M3 at the start of each cut (below the stock surface)
    /// and M5 at its end, which also works without laser mode.
    /// </summary>
    private static PostProcessorDefinition Laser(string name, bool dynamic) => new()
    {
        Name = name,
        Header = "{$comment} {$cbfile.name} {$date} {$endcomment}\r\n{$cbfile.header}\r\n{$units} {$distancemode} G17\r\nM5",
        Footer = "M5\r\n{$cbfile.footer}\r\n{$endrewind}",
        MOP = dynamic
            ? "{$comment} {$mop.name} {$endcomment}\r\n{$mop.header}\r\n{$spindle} {$s}\r\n{$blocks}\r\n{$mop.footer}"
            : "{$comment} {$mop.name} {$endcomment}\r\n{$mop.header}\r\n{$blocks}\r\n{$mop.footer}",
        StartCut = dynamic ? "" : "M3 {$s}",
        EndCut = dynamic ? "" : "M5",
        SpindleCW = dynamic ? "M4" : "M3",
        SpindleCCW = dynamic ? "M4" : "M3",
        ToolChange = "",
        ToolTableItem = "",
        Rapid = "{$g0} {$_x} {$_y} {$_a} {$_b} {$_c}",
        FeedMove = "{$g1} {$_f} {$_x} {$_y} {$_a} {$_b} {$_c}",
        ArcCW = "{$g2} {$_f} {$_x} {$_y} {$i} {$j}",
        ArcCCW = "{$g3} {$_f} {$_x} {$_y} {$i} {$j}",
        // A hole is no shape for a laser: drilling operations write nothing.
        Drill = "",
        DrillDwell = "",
        DrillPeck = "",
        Tap = "",
        CannedCycleStart = "",
        CannedCycleEnd = "",
        VelocityModeExactStop = "",
        VelocityModeConstantVelocity = "",
        TorchOn = (dynamic ? "M4" : "M3") + " {$s}",
        NumberFormat = "0.0##",
    };

    public PostProcessorDefinition Clone()
    {
        var c = (PostProcessorDefinition)MemberwiseClone();
        typeof(PostProcessorDefinition).GetField("<Unknown>k__BackingField",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(c, new Dictionary<string, string>(Unknown));
        typeof(PostProcessorDefinition).GetField("<Explicit>k__BackingField",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(c, new HashSet<string>(Explicit));
        return c;
    }
}

/// <summary>How lathe X coordinates are written.</summary>
public enum LatheXMode { Radius, Diameter }
