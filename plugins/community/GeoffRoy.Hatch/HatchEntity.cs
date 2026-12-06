// The hatch as a drawing object. It keeps its boundary (the outlines it was made in, with holes) and its pattern,
// scale and angle, so that it stays a hatch: change them in the properties or with a double-click. Drawings store
// the hatch lines as ordinary polylines as well, so CamBam and BamCam without this plugin still show and machine it.

using System.ComponentModel;
using System.Globalization;
using System.Text;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace Community.Hatch;

public sealed class HatchEntity : ParametricEntity
{
    /// <summary>Stored in drawings: never change it.</summary>
    public const string Type = "community.hatch";

    public override string ParametricType => Type;
    public override string TypeName => "Hatch";

    [LocCategory("Hatch", "Schraffur"), LocDisplayName("Pattern", "Muster"), Choices(nameof(PatternChoices)),
     LocDescription("Hatch pattern: ANSI31 to ANSI38, or one of a .pat file in the HatchPatterns folder.",
         "Schraffurmuster: ANSI31 bis ANSI38 oder eines aus einer .pat-Datei im Ordner HatchPatterns.")]
    public string Pattern { get; set; } = "ANSI31";

    [LocCategory("Hatch", "Schraffur"), LocDisplayName("Scale", "Maßstab"),
     LocDescription("Scale of the pattern: 2 doubles the spacing of the lines, 0.5 halves it.",
         "Maßstab des Musters: 2 verdoppelt den Linienabstand, 0,5 halbiert ihn.")]
    public double Scale { get; set; } = 1;

    [LocCategory("Hatch", "Schraffur"), LocDisplayName("Angle", "Winkel"),
     LocDescription("Rotation of the pattern in degrees, counter-clockwise. 0 = as defined (ANSI31 runs at 45°).",
         "Drehung des Musters in Grad, gegen den Uhrzeigersinn. 0 = wie definiert (ANSI31 verläuft unter 45°).")]
    public double Angle { get; set; }

    [LocCategory("Origin", "Nullpunkt"), LocDisplayName("Origin X", "Nullpunkt X"),
     LocDescription("Point the pattern starts from. Change it to shift the lines.", "Punkt, von dem das Muster ausgeht. Ändern, um die Linien zu verschieben.")]
    public double OriginX { get; set; }

    [LocCategory("Origin", "Nullpunkt"), LocDisplayName("Origin Y", "Nullpunkt Y"),
     LocDescription("Point the pattern starts from. Change it to shift the lines.", "Punkt, von dem das Muster ausgeht. Ändern, um die Linien zu verschieben.")]
    public double OriginY { get; set; }

    /// <summary>The boundary in the object's own coordinates (see <see cref="BoundaryText"/>); hidden, but saved.</summary>
    public string Boundary
    {
        get => _boundary;
        set
        {
            _boundary = value ?? "";
            _outlines = null;
        }
    }

    /// <summary>Millimetres per drawing unit when the hatch was made (1 = mm, 25.4 = inch); hidden, but saved.</summary>
    public double DrawingUnitMm { get; set; } = 1;

    private string _boundary = "";
    private List<IReadOnlyList<Point2>>? _outlines;

    private static readonly HashSet<string> HiddenNames = [nameof(Boundary), nameof(DrawingUnitMm)];
    public override IReadOnlySet<string> HiddenParameters => HiddenNames;

    public static IEnumerable<KeyValuePair<string, string>> PatternChoices() => PatternLibrary.Choices();

    /// <summary>The outlines of the boundary (own coordinates).</summary>
    [Browsable(false)]
    public IReadOnlyList<IReadOnlyList<Point2>> Outlines => _outlines ??= ParseBoundary(_boundary);

    [Browsable(false)]
    public HatchPlacement Placement => new(Scale, Angle, new Point2(OriginX, OriginY), DrawingUnitMm);

    /// <summary>Null (the saved lines are shown) while the pattern is unknown, e.g. its .pat file was removed.</summary>
    protected override IEnumerable<Path2>? Generate()
    {
        if (PatternLibrary.Find(Pattern) is not { } pattern || !(Scale > 0) || Outlines.Count == 0) return null;
        return HatchGenerator.Generate(pattern, Outlines, Placement, out _);
    }

    /// <summary>Text of outlines: "x y;x y;...|x y;..." (invariant numbers, one outline per part between |).</summary>
    public static string BoundaryText(IEnumerable<IReadOnlyList<Point2>> outlines)
    {
        var sb = new StringBuilder();
        foreach (var outline in outlines)
        {
            if (outline.Count < 3) continue;
            if (sb.Length > 0) sb.Append('|');
            for (var i = 0; i < outline.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(outline[i].X.ToString("R", CultureInfo.InvariantCulture)).Append(' ')
                  .Append(outline[i].Y.ToString("R", CultureInfo.InvariantCulture));
            }
        }
        return sb.ToString();
    }

    public static List<IReadOnlyList<Point2>> ParseBoundary(string text)
    {
        var result = new List<IReadOnlyList<Point2>>();
        foreach (var part in text.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var points = new List<Point2>();
            foreach (var pair in part.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var xy = pair.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (xy.Length == 2 &&
                    double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                    double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                    points.Add(new Point2(x, y));
            }
            if (points.Count >= 3) result.Add(points);
        }
        return result;
    }
}
