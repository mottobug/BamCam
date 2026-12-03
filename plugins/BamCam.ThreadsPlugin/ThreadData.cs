// The thread data of the plugin, from the standards and the formulas of the thread forms (no data of other programs):
// ISO metric coarse and fine (ISO 261 / ISO 724), Unified UNC and UNF (ASME B1.1), Whitworth BSW and BSF (BS 84),
// British Association BA (BS 93) and pipe threads G (ISO 228-1). Clearance holes after ISO 273.

namespace Threads;

/// <summary>How close a clearance hole fits the screw (ISO 273).</summary>
public enum ClearanceFit { Fine, Medium, Coarse }

/// <summary>A thread size: its name, major diameter and pitch in mm, and threads per inch for inch threads.</summary>
public sealed record ThreadSize(ThreadStandard Standard, string Name, double Major, double Pitch, double? Tpi)
{
    /// <summary>Minor diameter of the nut thread (basic profile).</summary>
    public double Minor => Major - Standard.MinorFactor * Pitch;

    /// <summary>The usual tapping drill.</summary>
    public double TapDrill => Major - Standard.TapFactor * Pitch;

    /// <summary>Radial depth of the nut thread, from the minor to the major diameter.</summary>
    public double ThreadDepth => (Major - Minor) / 2;

    public double Clearance(ClearanceFit fit) => ThreadData.Clearance(Major, fit);
}

/// <summary>
/// A thread standard: its sizes and the thread form. The minor diameter is the major diameter less
/// <see cref="MinorFactor"/> × pitch; the tapping drill the major diameter less <see cref="TapFactor"/> × pitch.
/// </summary>
public sealed class ThreadStandard(string key, string english, string german, string rule, string ruleDe, double minorFactor, double tapFactor)
{
    public string Key { get; } = key;
    public string English { get; } = english;
    public string German { get; } = german;
    /// <summary>How the tapping drill is chosen, for the window.</summary>
    public string Rule { get; } = rule;
    public string RuleDe { get; } = ruleDe;
    public double MinorFactor { get; } = minorFactor;
    public double TapFactor { get; } = tapFactor;
    public List<ThreadSize> Sizes { get; } = [];
    public bool Inch => Sizes.Any(s => s.Tpi != null);

    internal ThreadStandard Metric(string name, double major, double pitch)
    {
        Sizes.Add(new ThreadSize(this, name, major, pitch, null));
        return this;
    }

    internal ThreadStandard Inches(string name, double majorInch, double tpi)
    {
        Sizes.Add(new ThreadSize(this, name, majorInch * 25.4, 25.4 / tpi, tpi));
        return this;
    }
}

public static class ThreadData
{
    // 60° thread (ISO metric, Unified): fundamental triangle H = 0.866025 P, nut minor diameter D - 1.082532 P.
    private const double Iso60 = 1.082532;
    // 55° Whitworth form (BSW, BSF, G): thread depth 0.640327 P.
    private const double Whitworth55 = 2 * 0.640327;
    // 47.5° BA form: thread depth 0.6 P.
    private const double Ba475 = 1.2;

    public static IReadOnlyList<ThreadStandard> Standards { get; } = Build();

    private static List<ThreadStandard> Build()
    {
        var coarse = new ThreadStandard("M", "Metric coarse", "Metrisch Regel", "Tapping drill: d - P (DIN 336).", "Kernlochbohrer: d - P (DIN 336).", Iso60, 1);
        foreach (var (d, p) in new[]
                 {
                     (1.0, 0.25), (1.2, 0.25), (1.4, 0.3), (1.6, 0.35), (1.8, 0.35), (2.0, 0.4), (2.2, 0.45), (2.5, 0.45),
                     (3.0, 0.5), (3.5, 0.6), (4.0, 0.7), (4.5, 0.75), (5.0, 0.8), (6.0, 1.0), (7.0, 1.0), (8.0, 1.25),
                     (10.0, 1.5), (12.0, 1.75), (14.0, 2.0), (16.0, 2.0), (18.0, 2.5), (20.0, 2.5), (22.0, 2.5),
                     (24.0, 3.0), (27.0, 3.0), (30.0, 3.5), (33.0, 3.5), (36.0, 4.0), (39.0, 4.0), (42.0, 4.5),
                     (45.0, 4.5), (48.0, 5.0), (52.0, 5.0), (56.0, 5.5), (60.0, 5.5), (64.0, 6.0),
                 })
            coarse.Metric($"M{Number(d)}", d, p);

        var fine = new ThreadStandard("MF", "Metric fine", "Metrisch Fein", "Tapping drill: d - P (DIN 336).", "Kernlochbohrer: d - P (DIN 336).", Iso60, 1);
        foreach (var (d, p) in new[]
                 {
                     (3.0, 0.35), (4.0, 0.5), (5.0, 0.5), (6.0, 0.75), (8.0, 0.75), (8.0, 1.0), (10.0, 0.75), (10.0, 1.0),
                     (10.0, 1.25), (12.0, 1.0), (12.0, 1.25), (12.0, 1.5), (14.0, 1.0), (14.0, 1.25), (14.0, 1.5),
                     (16.0, 1.0), (16.0, 1.5), (18.0, 1.0), (18.0, 1.5), (18.0, 2.0), (20.0, 1.0), (20.0, 1.5), (20.0, 2.0),
                     (22.0, 1.5), (22.0, 2.0), (24.0, 1.5), (24.0, 2.0), (27.0, 1.5), (27.0, 2.0), (30.0, 1.5), (30.0, 2.0),
                     (33.0, 2.0), (36.0, 1.5), (36.0, 2.0), (36.0, 3.0), (39.0, 3.0), (42.0, 2.0), (42.0, 3.0), (45.0, 3.0),
                     (48.0, 2.0), (48.0, 3.0), (52.0, 4.0), (56.0, 4.0), (60.0, 4.0), (64.0, 4.0),
                 })
            fine.Metric($"M{Number(d)}x{Number(p)}", d, p);

        const string unifiedRule = "Tapping drill: about 75 % thread, d - 0.974 / TPI.";
        const string unifiedRuleDe = "Kernlochbohrer: etwa 75 % Gewindetiefe, d - 0,974 / TPI.";
        var unc = new ThreadStandard("UNC", "UNC", "UNC", unifiedRule, unifiedRuleDe, Iso60, 0.974);
        foreach (var (name, d, tpi) in new[]
                 {
                     ("#1", Numbered(1), 64.0), ("#2", Numbered(2), 56), ("#3", Numbered(3), 48), ("#4", Numbered(4), 40),
                     ("#5", Numbered(5), 40), ("#6", Numbered(6), 32), ("#8", Numbered(8), 32), ("#10", Numbered(10), 24),
                     ("#12", Numbered(12), 24), ("1/4", 0.25, 20), ("5/16", 0.3125, 18), ("3/8", 0.375, 16),
                     ("7/16", 0.4375, 14), ("1/2", 0.5, 13), ("9/16", 0.5625, 12), ("5/8", 0.625, 11), ("3/4", 0.75, 10),
                     ("7/8", 0.875, 9), ("1", 1.0, 8), ("1 1/8", 1.125, 7), ("1 1/4", 1.25, 7), ("1 3/8", 1.375, 6),
                     ("1 1/2", 1.5, 6), ("1 3/4", 1.75, 5), ("2", 2.0, 4.5),
                 })
            unc.Inches($"{name}-{Number(tpi)} UNC", d, tpi);

        var unf = new ThreadStandard("UNF", "UNF", "UNF", unifiedRule, unifiedRuleDe, Iso60, 0.974);
        foreach (var (name, d, tpi) in new[]
                 {
                     ("#0", Numbered(0), 80.0), ("#1", Numbered(1), 72), ("#2", Numbered(2), 64), ("#3", Numbered(3), 56),
                     ("#4", Numbered(4), 48), ("#5", Numbered(5), 44), ("#6", Numbered(6), 40), ("#8", Numbered(8), 36),
                     ("#10", Numbered(10), 32), ("#12", Numbered(12), 28), ("1/4", 0.25, 28), ("5/16", 0.3125, 24),
                     ("3/8", 0.375, 24), ("7/16", 0.4375, 20), ("1/2", 0.5, 20), ("9/16", 0.5625, 18), ("5/8", 0.625, 18),
                     ("3/4", 0.75, 16), ("7/8", 0.875, 14), ("1", 1.0, 12), ("1 1/8", 1.125, 12), ("1 1/4", 1.25, 12),
                     ("1 3/8", 1.375, 12), ("1 1/2", 1.5, 12),
                 })
            unf.Inches($"{name}-{Number(tpi)} UNF", d, tpi);

        const string whitworthRule = "Tapping drill: about 80 % thread, d - 1.0245 P.";
        const string whitworthRuleDe = "Kernlochbohrer: etwa 80 % Gewindetiefe, d - 1,0245 P.";
        var bsw = new ThreadStandard("BSW", "BSW", "BSW (Whitworth)", whitworthRule, whitworthRuleDe, Whitworth55, 1.0245);
        foreach (var (name, d, tpi) in new[]
                 {
                     ("1/16", 0.0625, 60.0), ("3/32", 0.09375, 48), ("1/8", 0.125, 40), ("5/32", 0.15625, 32),
                     ("3/16", 0.1875, 24), ("7/32", 0.21875, 24), ("1/4", 0.25, 20), ("5/16", 0.3125, 18), ("3/8", 0.375, 16),
                     ("7/16", 0.4375, 14), ("1/2", 0.5, 12), ("9/16", 0.5625, 12), ("5/8", 0.625, 11), ("11/16", 0.6875, 11),
                     ("3/4", 0.75, 10), ("7/8", 0.875, 9), ("1", 1.0, 8), ("1 1/8", 1.125, 7), ("1 1/4", 1.25, 7),
                     ("1 1/2", 1.5, 6), ("1 3/4", 1.75, 5), ("2", 2.0, 4.5),
                 })
            bsw.Inches($"{name} BSW", d, tpi);

        var bsf = new ThreadStandard("BSF", "BSF", "BSF", whitworthRule, whitworthRuleDe, Whitworth55, 1.0245);
        foreach (var (name, d, tpi) in new[]
                 {
                     ("3/16", 0.1875, 32.0), ("7/32", 0.21875, 28), ("1/4", 0.25, 26), ("9/32", 0.28125, 26),
                     ("5/16", 0.3125, 22), ("3/8", 0.375, 20), ("7/16", 0.4375, 18), ("1/2", 0.5, 16), ("9/16", 0.5625, 16),
                     ("5/8", 0.625, 14), ("11/16", 0.6875, 14), ("3/4", 0.75, 12), ("7/8", 0.875, 11), ("1", 1.0, 10),
                     ("1 1/8", 1.125, 9), ("1 1/4", 1.25, 9), ("1 1/2", 1.5, 8), ("1 3/4", 1.75, 7), ("2", 2.0, 7),
                 })
            bsf.Inches($"{name} BSF", d, tpi);

        var ba = new ThreadStandard("BA", "BA", "BA", "Tapping drill: about 75 % thread, d - 0.9 P.", "Kernlochbohrer: etwa 75 % Gewindetiefe, d - 0,9 P.", Ba475, 0.9);
        foreach (var (n, d, p) in new[]
                 {
                     (0, 6.0, 1.0), (1, 5.3, 0.9), (2, 4.7, 0.81), (3, 4.1, 0.73), (4, 3.6, 0.66), (5, 3.2, 0.59),
                     (6, 2.8, 0.53), (7, 2.5, 0.48), (8, 2.2, 0.43), (9, 1.9, 0.39), (10, 1.7, 0.35), (11, 1.5, 0.31),
                     (12, 1.3, 0.28),
                 })
            ba.Metric($"{n} BA", d, p);

        // ISO 228-1: the major diameter in mm is given by the standard (it is not the nominal size in inches).
        var pipe = new ThreadStandard("G", "Pipe G (BSPP)", "Rohrgewinde G", whitworthRule, whitworthRuleDe, Whitworth55, 1.0245);
        foreach (var (name, d, tpi) in new[]
                 {
                     ("1/16", 7.723, 28.0), ("1/8", 9.728, 28), ("1/4", 13.157, 19), ("3/8", 16.662, 19), ("1/2", 20.955, 14),
                     ("5/8", 22.911, 14), ("3/4", 26.441, 14), ("7/8", 30.201, 14), ("1", 33.249, 11), ("1 1/8", 37.897, 11),
                     ("1 1/4", 41.910, 11), ("1 1/2", 47.803, 11), ("1 3/4", 53.746, 11), ("2", 59.614, 11),
                 })
            pipe.Sizes.Add(new ThreadSize(pipe, $"G {name}", d, 25.4 / tpi, tpi));

        return [coarse, fine, unc, unf, bsw, bsf, ba, pipe];
    }

    /// <summary>Major diameter of a numbered Unified size (#0 … #12) in inches.</summary>
    private static double Numbered(int n) => 0.060 + 0.013 * n;

    private static string Number(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    // ISO 273: clearance holes (fine, medium, coarse) for the nominal diameters of metric screws.
    private static readonly (double D, double Fine, double Medium, double Coarse)[] Iso273 =
    [
        (1, 1.1, 1.2, 1.3), (1.2, 1.3, 1.4, 1.5), (1.4, 1.5, 1.6, 1.8), (1.6, 1.7, 1.8, 2), (1.8, 2, 2.1, 2.2),
        (2, 2.2, 2.4, 2.6), (2.5, 2.7, 2.9, 3.1), (3, 3.2, 3.4, 3.6), (3.5, 3.7, 3.9, 4.2), (4, 4.3, 4.5, 4.8),
        (4.5, 4.8, 5, 5.3), (5, 5.3, 5.5, 5.8), (6, 6.4, 6.6, 7), (7, 7.4, 7.6, 8), (8, 8.4, 9, 10), (10, 10.5, 11, 12),
        (12, 13, 13.5, 14.5), (14, 15, 15.5, 16.5), (16, 17, 17.5, 18.5), (18, 19, 20, 21), (20, 21, 22, 24),
        (22, 23, 24, 26), (24, 25, 26, 28), (27, 28, 30, 32), (30, 31, 33, 35), (33, 34, 36, 38), (36, 37, 39, 42),
        (39, 40, 42, 45), (42, 43, 45, 48), (45, 46, 48, 52), (48, 50, 52, 56), (52, 54, 56, 62), (56, 58, 62, 66),
        (60, 62, 66, 70), (64, 66, 70, 74),
    ];

    /// <summary>
    /// The clearance hole for a screw of this major diameter (mm): the ISO 273 value of a metric size, between two sizes
    /// (inch threads) in proportion, rounded to 0.1 mm.
    /// </summary>
    public static double Clearance(double major, ClearanceFit fit)
    {
        double Of((double D, double Fine, double Medium, double Coarse) row) =>
            fit switch { ClearanceFit.Fine => row.Fine, ClearanceFit.Coarse => row.Coarse, _ => row.Medium };
        var first = Iso273[0];
        var last = Iso273[^1];
        if (major <= first.D) return Math.Round(Of(first) * major / first.D, 1);
        if (major >= last.D) return Math.Round(Of(last) * major / last.D, 1);
        for (var i = 1; i < Iso273.Length; i++)
        {
            var (a, b) = (Iso273[i - 1], Iso273[i]);
            if (major > b.D + 1e-9) continue;
            var t = (major - a.D) / (b.D - a.D);
            return Math.Round(Of(a) + t * (Of(b) - Of(a)), 1);
        }
        return Math.Round(Of(last), 1);
    }
}
