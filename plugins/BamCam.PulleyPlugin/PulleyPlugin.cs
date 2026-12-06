using System.ComponentModel;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Plugins;

namespace TimingPulley;

/// <summary>Draw ▸ Timing Pulley: inserts a toothed belt pulley, whose values are then changed in the properties.</summary>
public sealed class PulleyPlugin : IBamCamPlugin
{
    public void Initialize(IPluginHost host)
    {
        var german = host.Language == "de";
        host.AddEntityType<PulleyEntity>();
        host.AddCommand(new PluginCommand
        {
            Header = german ? "_Zahnriemenscheibe" : "_Timing Pulley",
            Menu = "Draw",
            Description = german
                ? "Zahnriemenscheibe für MXL, XL, L, T, AT, HTD, GT2 und STD: Profil, Zähnezahl und Rillenmaße im Eigenschaftenfenster ändern"
                : "Toothed belt pulley for MXL, XL, L, T, AT, HTD, GT2 and STD belts: change profile, teeth and groove in the properties",
            Execute = context =>
            {
                context.AddEntities(german ? "Zahnriemenscheibe zeichnen" : "Draw timing pulley", [new PulleyEntity()]);
                return Task.CompletedTask;
            },
        });
    }
}

/// <summary>A timing pulley around the origin: the outside circle with a groove for each tooth of the belt.</summary>
public sealed class PulleyEntity : ParametricEntity
{
    private BeltProfile _profile;

    public PulleyEntity() => LoadGroove(BeltProfile.GT2_2mm);

    public override string ParametricType => "bamcam.timingpulley";
    public override string TypeName => "Timing Pulley";

    // The profile comes first: choosing one sets the groove values below, and a drawing stores the parameters in this
    // order, so that its own groove values are read after it.
    [Category("Pulley"), Description("Belt profile. Choosing one sets pitch and groove to its values.")]
    public BeltProfile Profile
    {
        get => _profile;
        set
        {
            if (value == _profile) return;
            LoadGroove(value);
        }
    }

    [Category("Pulley"), Description("Number of teeth (grooves).")]
    public int Teeth { get; set; } = 20;

    [Category("Pulley"), DisplayName("Bore Diameter"), Description("Hole in the centre; 0 for none.")]
    public double BoreDiameter { get; set; } = 5;

    [Category("Pulley"), DisplayName("Diameter Adjust"), Description("Added to the outside diameter, e.g. negative to make a pulley that comes out too large fit.")]
    public double DiameterAdjust { get; set; }

    [Category("Groove"), Description("Distance between two teeth of the belt.")]
    public double Pitch { get; set; }

    [Category("Groove"), DisplayName("Pitch Line Differential"), Description("Half the difference between pitch and outside diameter: where the belt's pitch line runs above the outside circle.")]
    public double LineDifferential { get; set; }

    [Category("Groove"), Description("Depth of a groove below the outside circle.")]
    public double Depth { get; set; }

    [Category("Groove"), DisplayName("Bottom Width"), Description("Width of the groove bottom, measured where the flanks would meet it; 0 for a round bottom.")]
    public double BottomWidth { get; set; }

    [Category("Groove"), DisplayName("Flank Angle"), Description("Angle between the two flanks of a groove, in degrees.")]
    public double FlankAngle { get; set; }

    [Category("Groove"), DisplayName("Root Radius"), Description("Rounding at the bottom of the groove.")]
    public double RootRadius { get; set; }

    [Category("Groove"), DisplayName("Tip Radius"), Description("Rounding where a groove meets the outside circle.")]
    public double TipRadius { get; set; }

    private void LoadGroove(BeltProfile profile)
    {
        var p = PulleyProfile.For(profile);
        _profile = profile;
        Pitch = p.Pitch;
        LineDifferential = p.LineDifferential;
        Depth = p.Depth;
        BottomWidth = p.BottomWidth;
        FlankAngle = p.FlankAngle;
        RootRadius = p.RootRadius;
        TipRadius = p.TipRadius;
    }

    private PulleyGeometry Geometry => new(Teeth, Pitch, LineDifferential, DiameterAdjust, Depth, BottomWidth, FlankAngle, RootRadius, TipRadius);

    [Category("Dimensions"), DisplayName("Pitch Diameter")] public double PitchDiameter => 2 * Geometry.PitchRadius;
    [Category("Dimensions"), DisplayName("Outside Diameter")] public double OutsideDiameter => 2 * Geometry.OutsideRadius;
    [Category("Dimensions"), DisplayName("Root Diameter")] public double RootDiameter => 2 * Geometry.RootRadius;

    [Category("Dimensions"), DisplayName("Largest Tool Diameter"), Description("A larger end mill leaves material at the bottom of the grooves.")]
    public double LargestToolDiameter => Geometry.LargestToolDiameter;

    [Category("Dimensions"), DisplayName("Groove Data"), Description("Where the groove values of the profile come from.")]
    public string Source
    {
        get
        {
            var standard = PulleyProfile.For(Profile);
            var changed = standard with { Exact = false, Source = "" } != new PulleyProfile(Pitch, LineDifferential, Depth, BottomWidth, FlankAngle, RootRadius, TipRadius, false, "");
            return changed ? "Changed from the values of the profile." : standard.Source;
        }
    }

    [Category("Dimensions"), DisplayName("Note")]
    public string Note => Geometry.Note;

    public override IReadOnlySet<string> HiddenParameters =>
        Note.Length == 0 ? new HashSet<string> { nameof(Note) } : new HashSet<string>();

    protected override IEnumerable<Path2>? Generate()
    {
        var geometry = Geometry;
        yield return geometry.Outline();
        if (BoreDiameter > 0 && BoreDiameter / 2 < geometry.RootRadius)
            yield return new Path2([new Vertex(new Point3(BoreDiameter / 2, 0, 0), 1), new Vertex(new Point3(-BoreDiameter / 2, 0, 0), 1)], true);
    }
}
