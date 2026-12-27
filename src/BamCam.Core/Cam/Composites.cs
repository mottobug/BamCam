using BamCam.Core.Geometry;

namespace BamCam.Core.Cam;

// Composite machining parameters. Records so that CamParam<T> copies stay independent.

public sealed record LeadMove(
    LeadMoveType LeadMoveType = LeadMoveType.None,
    double SpiralAngle = 0,
    [property: System.ComponentModel.DisplayName("Arc Radius")] double TangentRadius = 0,
    double LeadMoveFeedrate = 0)
{
    public static readonly LeadMove None = new();
    // Worked out from the type, not a setting: not shown in the properties (it showed as "Is None").
    [System.ComponentModel.Browsable(false)] public bool IsNone => LeadMoveType == LeadMoveType.None;
    // The type as shown: the quarter circle (Tangent in the files, as in CamBam) is an arc.
    public override string ToString() => IsNone ? "None" : LeadMoveType == LeadMoveType.Tangent ? "Arc" : $"{LeadMoveType}";
}

public sealed record HoldingTabSettings(
    TabMethod TabMethod = TabMethod.None,
    double Width = 3,
    double Height = 3,
    int MinimumTabs = 3,
    int MaximumTabs = 6,
    double TabDistance = 40,
    double SizeThreshold = 4,
    // Kept for CamBam only: without effect here, so not shown (reported in the cnc-aus-holz.at forum).
    [property: System.ComponentModel.Browsable(false)] bool UseLeadIns = false,
    TabStyle TabStyle = TabStyle.Triangle)
{
    public override string ToString() => TabMethod.ToString();
}

public sealed record SideProfile(
    SideProfileMethod Method = SideProfileMethod.None,
    double Value = 0,
    bool AdjustCutWidth = false)
{
    public override string ToString() => Method.ToString();
}

/// <summary>A manually placed or generated holding tab on a profile's source shape.</summary>
public sealed class HoldingTab
{
    public int ParentEntityID { get; set; }

    /// <summary>
    /// Which closed outline of the parent object (0 the first) when it has several, as a box of panels or a sketch: in
    /// the order the operation sees them. Only BamCam has it; CamBam knows one outline per object.
    /// </summary>
    [System.ComponentModel.Browsable(false)]
    public int Outline { get; set; }

    /// <summary>Position along the source shape, 0..1 of its length.</summary>
    public double ParametricPoint { get; set; }

    public Point2 Normal { get; set; }
    public bool NormalInverted { get; set; }

    public HoldingTab Clone() => (HoldingTab)MemberwiseClone();
}

/// <summary>An optional point (e.g. MOP start point); null = not set.</summary>
public sealed record OptionalPoint(Point3? Point)
{
    public static readonly OptionalPoint None = new((Point3?)null);
    [System.ComponentModel.Browsable(false)] public bool IsSet => Point.HasValue;
    public override string ToString() => Point?.ToString() ?? "";
}
