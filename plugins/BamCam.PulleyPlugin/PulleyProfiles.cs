namespace TimingPulley;

/// <summary>The belt profiles the pulley can be made for.</summary>
public enum BeltProfile
{
    MXL, XL, L,
    T2_5, T5, T10, AT5,
    HTD_3M, HTD_5M, HTD_8M,
    GT2_2mm, GT2_3mm, GT2_5mm,
    S3M, S5M, S8M,
}

/// <summary>
/// Pitch, pitch line differential and groove of a belt profile. The groove: depth below the outside circle, width of its
/// bottom where the flanks would meet it (0: round bottom), included flank angle, rounding at the bottom corners (root)
/// and at the outside circle (tip). Outside diameter = teeth x pitch / pi - 2 x pitch line differential.
/// </summary>
public sealed record PulleyProfile(double Pitch, double LineDifferential, double Depth, double BottomWidth, double FlankAngle,
    double RootRadius, double TipRadius, bool Exact, string Source)
{
    /// <summary>
    /// The groove of a trapezoidal tooth: as wide at the outside circle as the belt tooth at its base, with its flank
    /// angle, and somewhat deeper than the tooth is high. This is how the published rack forms of MXL, XL and L relate to
    /// their belts; the T and AT grooves are made the same way.
    /// </summary>
    private static PulleyProfile FromTooth(double pitch, double differential, double toothBase, double toothHeight, double angle,
        double radius, string source)
    {
        var depth = Math.Round(1.1 * toothHeight, 2);
        var bottom = Math.Round(toothBase - 2 * depth * Math.Tan(angle / 2 * Math.PI / 180), 2);
        return new PulleyProfile(pitch, differential, depth, bottom, angle, radius, radius, false, source);
    }

    private const string York = "Rack form of the York Industries synchronous drive tables.";
    private const string Trapezoid = "Approximation from the belt tooth (DIN 7721): check the fit with a belt.";
    private const string Round = "Approximation from the published groove depth and belt tooth: check the fit with a belt.";

    public static PulleyProfile For(BeltProfile profile) => profile switch
    {
        // Rack form for 24 and more grooves; for 10 to 23 the tables give a 56° flank and a bottom of 0.61.
        BeltProfile.MXL => new(2.032, 0.254, 0.64, 0.67, 40, 0.30, 0.23, true, York),
        BeltProfile.XL => new(5.08, 0.254, 1.40, 1.27, 50, 0.61, 0.61, true, York),
        BeltProfile.L => new(9.525, 0.381, 2.13, 3.10, 40, 0.86, 0.53, true, York),
        BeltProfile.T2_5 => FromTooth(2.5, 0.3, 1.5, 0.7, 40, 0.2, Trapezoid),
        BeltProfile.T5 => FromTooth(5, 0.5, 2.65, 1.2, 40, 0.4, Trapezoid),
        BeltProfile.T10 => FromTooth(10, 1.0, 5.3, 2.5, 40, 0.6, Trapezoid),
        // AT belts lie on the groove bottom with their teeth: a little wider than the tooth (2.5 at its base).
        BeltProfile.AT5 => FromTooth(5, 0.75, 2.75, 1.2, 50, 0.4, Trapezoid),
        // Round bottom close to the semicircular tooth, flanks opening by 10°.
        BeltProfile.HTD_3M => new(3, 0.381, 1.26, 0, 10, 1.01, 0.31, false, Round),
        BeltProfile.HTD_5M => new(5, 0.5715, 2.15, 0, 10, 1.72, 0.52, false, Round),
        BeltProfile.HTD_8M => new(8, 0.686, 3.49, 0, 10, 2.80, 0.85, false, Round),
        BeltProfile.GT2_2mm => new(2, 0.254, 0.76, 0, 30, 0.555, 0.15, false, Round),
        BeltProfile.GT2_3mm => new(3, 0.381, 1.14, 0, 30, 0.83, 0.23, false, Round),
        BeltProfile.GT2_5mm => new(5, 0.5715, 1.93, 0, 30, 1.41, 0.39, false, Round),
        // Broad, flat rounded bottom, about 0.65 pitches wide at the outside circle.
        BeltProfile.S3M => new(3, 0.381, 1.20, 1.44, 24, 0.60, 0.25, false, Round),
        BeltProfile.S5M => new(5, 0.5715, 2.00, 2.40, 24, 1.00, 0.40, false, Round),
        BeltProfile.S8M => new(8, 0.686, 3.15, 3.86, 24, 1.60, 0.65, false, Round),
        _ => throw new ArgumentOutOfRangeException(nameof(profile)),
    };
}
