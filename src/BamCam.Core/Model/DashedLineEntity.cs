using System.ComponentModel;
using System.Globalization;
using BamCam.Core.Geometry;

namespace BamCam.Core.Model;

/// <summary>What a dashed line is made of.</summary>
public enum DashedLineStyle
{
    [Description("Dashes")] Dash,
    [Description("Dash, dot")] DashDot,
    [Description("Dots")] Dot,
    [Description("Long and short dashes")] LongShortDash,
    [Description("Dash, two dots")] DashTwoDots,
    [Description("Continuous")] Continuous,
}

/// <summary>
/// The outlines of other objects as dashes (Edit ▸ Convert To ▸ Dashed Line). The dashes are real pieces: an operation cuts
/// or engraves them, for example a perforation.
/// The object keeps the lines it was made of, so style and lengths can be changed later. Drawings also store the dashes
/// as polylines, so CamBam sees them.
/// </summary>
public sealed class DashedLineEntity : ParametricEntity
{
    /// <summary>Stored in drawings: never change it.</summary>
    public const string Type = "bamcam.dashed";

    /// <summary>More pieces than this are a mistyped length: the lines stay continuous.</summary>
    public const int MaxPieces = 20_000;

    public override string ParametricType => Type;
    public override string TypeName => "Dashed Line";

    [Category("Dashed Line"), DisplayName("Line Style"),
     Description("Dashes, dots or both. Dots are short dashes, a tenth of the Dash Length. Continuous shows the lines it was made of.")]
    public DashedLineStyle Style { get; set; }

    [Category("Dashed Line"), DisplayName("Dash Length"),
     Description("Length of a dash in drawing units; a long dash is twice as long, a dot a tenth.")]
    public double DashLength { get; set; } = 5;

    [Category("Dashed Line"), DisplayName("Gap"),
     Description("Length of the gaps in drawing units, measured along the line. A tool of some width makes them shorter by its diameter.")]
    public double Gap { get; set; } = 2.5;

    [Category("Dashed Line"), DisplayName("Fit To Length"),
     Description("Stretches or shortens dashes and gaps a little, so that an open line begins and ends with a whole dash and a closed one meets evenly. Off: the lengths are exact and the last dash is cut off.")]
    public bool FitToLength { get; set; } = true;

    /// <summary>The lines the dashes are made of, as text (see <see cref="SetSource"/>); hidden, but saved.</summary>
    public string Source
    {
        get => _source;
        set
        {
            _source = value ?? "";
            _paths = null;
            Invalidate();
        }
    }

    private string _source = "";
    private List<Path2>? _paths;

    public override IReadOnlySet<string> HiddenParameters => Style == DashedLineStyle.Continuous ? HiddenContinuous : HiddenAlways;

    private static readonly HashSet<string> HiddenAlways = [nameof(Source)];
    private static readonly HashSet<string> HiddenContinuous = [nameof(Source), nameof(DashLength), nameof(Gap), nameof(FitToLength)];

    /// <summary>The lines the dashes are made of, in the object's own coordinates.</summary>
    public IReadOnlyList<Path2> SourcePaths() => _paths ??= Read(_source);

    public void SetSource(IEnumerable<Path2> paths) => Source = string.Join("|", paths.Where(p => p.SegmentCount > 0).Select(p =>
        (p.Closed ? "C" : "O") + string.Concat(p.Vertices.Select(v => ";" + string.Join(",",
            new[] { v.Point.X, v.Point.Y, v.Point.Z, v.Bulge }.Select(n => n.ToString("R", CultureInfo.InvariantCulture)))))));

    private static List<Path2> Read(string text)
    {
        var result = new List<Path2>();
        foreach (var line in text.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(';');
            var path = new Path2 { Closed = parts[0].Trim() == "C" };
            foreach (var part in parts.Skip(1))
            {
                var n = part.Split(',').Select(s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : double.NaN).ToArray();
                if (n.Length == 4 && !n.Any(double.IsNaN)) path.Vertices.Add(new Vertex(new Point3(n[0], n[1], n[2]), n[3]));
            }
            if (path.SegmentCount > 0) result.Add(path);
        }
        return result;
    }

    protected override IEnumerable<Path2>? Generate() => Dashes(SourcePaths(), Style, DashLength, Gap, FitToLength);

    /// <summary>The pattern of a style as pieces with the gap after each: (length, gap).</summary>
    private static double[] Pattern(DashedLineStyle style, double dash) => style switch
    {
        DashedLineStyle.DashDot => [dash, dash / 10],
        DashedLineStyle.Dot => [dash / 10],
        DashedLineStyle.LongShortDash => [2 * dash, dash],
        DashedLineStyle.DashTwoDots => [dash, dash / 10, dash / 10],
        _ => [dash],
    };

    /// <summary>About how many pieces lines give (lengths above 0).</summary>
    public static double PieceCount(IReadOnlyList<Path2> lines, DashedLineStyle style, double dash, double gap)
    {
        var pattern = Pattern(style, dash);
        return lines.Sum(l => l.Length / pattern.Sum(p => p + gap) + 1) * pattern.Length;
    }

    /// <summary>
    /// The dashes of <paramref name="lines"/>, arcs staying arcs. The lines themselves for a continuous style, lengths that
    /// are not above 0, or more than <see cref="MaxPieces"/> pieces.
    /// </summary>
    public static List<Path2> Dashes(IReadOnlyList<Path2> lines, DashedLineStyle style, double dash, double gap, bool fit)
    {
        if (style == DashedLineStyle.Continuous || !(dash > 0) || !(gap > 0) || !double.IsFinite(dash) || !double.IsFinite(gap)) return [.. lines];
        var pattern = Pattern(style, dash);
        var period = pattern.Sum(p => p + gap);
        if (PieceCount(lines, style, dash, gap) > MaxPieces) return [.. lines];

        var result = new List<Path2>();
        foreach (var line in lines)
        {
            var length = line.Length;
            if (length < 1e-9) continue;
            // Open: whole patterns and a first piece at the end. Closed: whole patterns, the last gap before the start.
            var end = line.Closed ? 0 : pattern[0];
            var count = Math.Round((length - end) / period);
            if (fit && count < 1)
            {
                // Too short for a gap.
                result.Add(line.Clone());
                continue;
            }
            var scale = fit ? length / (count * period + end) : 1;
            var last = length - 1e-9 * Math.Max(1, length);
            var at = 0.0;
            for (var i = 0; at < last; i = (i + 1) % pattern.Length)
            {
                var piece = line.Between(at, Math.Min(at + pattern[i] * scale, length));
                if (piece.SegmentCount > 0) result.Add(piece);
                at += (pattern[i] + gap) * scale;
            }
        }
        return result;
    }

    /// <summary>
    /// A dashed line from an object's outlines, in drawing coordinates; of a dashed line its own lines again. Null when it
    /// has no lines (points, meshes, pictures).
    /// </summary>
    public static DashedLineEntity? From(Entity entity, DashedLineStyle style, double dash, double gap, bool fit)
    {
        var lines = LinesOf(entity);
        if (lines.Count == 0) return null;
        var result = new DashedLineEntity { Style = style, DashLength = dash, Gap = gap, FitToLength = fit, Tag = entity.Tag };
        result.SetSource(lines);
        return result;
    }

    /// <summary>The lines of an object that can be dashed, in drawing coordinates.</summary>
    public static List<Path2> LinesOf(Entity entity) => entity switch
    {
        SurfaceEntity or PointListEntity or ImageEntity => [],
        DashedLineEntity d => d.SourcePaths().Select(p => d.Transform.IsIdentity ? p : p.Transformed(d.Transform)).ToList(),
        _ => entity.ToPaths().Where(p => p.SegmentCount > 0).ToList(),
    };
}
