// The fields of the hatch windows (AskValues) and their preview pictures.

using BamCam.Core.Geometry;

namespace Community.Hatch;

/// <summary>How several selected shapes are hatched.</summary>
public enum IslandMode
{
    [LocDescription("Shapes inside shapes are holes (one hatch)", "Formen in Formen sind Löcher (eine Schraffur)")]
    Nested,

    [LocDescription("Each shape on its own (one hatch per shape)", "Jede Form für sich (eine Schraffur je Form)")]
    Separate,
}

/// <summary>What the picture beside the fields shows.</summary>
public enum PreviewMode
{
    [LocDescription("Pattern sample", "Musterbeispiel")]
    Sample,

    [LocDescription("Selected shapes", "Ausgewählte Formen")]
    Selection,
}

/// <summary>The values asked for when a new hatch is made.</summary>
public sealed class HatchValues
{
    [LocCategory("Hatch", "Schraffur"), LocDisplayName("Pattern", "Muster"), BamCam.Core.Model.Choices(nameof(PatternChoices)),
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

    [LocCategory("Shapes", "Formen"), LocDisplayName("Islands", "Inseln"),
     LocDescription("Nested: a shape inside another one is left out, a shape inside that one is hatched again (as the holes of a region). Separate: every selected shape is filled completely, with a hatch of its own; holes of a region stay holes.",
         "Verschachtelt: Eine Form in einer anderen bleibt frei, eine Form darin wird wieder schraffiert (wie die Löcher einer Region). Einzeln: Jede ausgewählte Form wird ganz gefüllt, mit einer eigenen Schraffur; Löcher einer Region bleiben Löcher.")]
    public IslandMode Islands { get; set; } = IslandMode.Nested;

    [LocCategory("Preview", "Vorschau"), LocDisplayName("Show", "Anzeigen"),
     LocDescription("Pattern sample: the pattern in a square with a round hole, at the chosen scale and angle. Selected shapes: the hatch as it will be made.",
         "Musterbeispiel: das Muster in einem Quadrat mit rundem Loch, mit gewähltem Maßstab und Winkel. Ausgewählte Formen: die Schraffur, wie sie erzeugt wird.")]
    public PreviewMode Preview { get; set; } = PreviewMode.Sample;

    public static IEnumerable<KeyValuePair<string, string>> PatternChoices() => PatternLibrary.Choices();

    // Not fields of the window (no property): set by the command before it asks.
    internal IReadOnlyList<IReadOnlyList<IReadOnlyList<Point2>>> Groups = [];
    internal double DrawingUnitMm = 1;

    internal HatchPlacement Placement => new(Scale, Angle, new Point2(OriginX, OriginY), DrawingUnitMm);

    /// <summary>The picture beside the fields.</summary>
    internal IEnumerable<Path2>? PreviewPaths()
    {
        if (PatternLibrary.Find(Pattern) is not { } pattern || !(Scale > 0)) return null;
        if (Preview == PreviewMode.Sample) return PreviewPictures.Sample(pattern, Placement);
        IReadOnlyList<IReadOnlyList<IReadOnlyList<Point2>>> groups = Islands == IslandMode.Nested
            ? new List<IReadOnlyList<IReadOnlyList<Point2>>> { Groups.SelectMany(g => g).ToList() }
            : Groups;
        return PreviewPictures.Shapes(pattern, groups, Placement);
    }
}

/// <summary>The values of an existing hatch for its double-click window.</summary>
public sealed class HatchEditValues
{
    [LocCategory("Hatch", "Schraffur"), LocDisplayName("Pattern", "Muster"), BamCam.Core.Model.Choices(nameof(PatternChoices)),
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

    [LocCategory("Preview", "Vorschau"), LocDisplayName("Show", "Anzeigen"),
     LocDescription("Pattern sample: the pattern in a square with a round hole. Selected shapes: this hatch as it will be.",
         "Musterbeispiel: das Muster in einem Quadrat mit rundem Loch. Ausgewählte Formen: diese Schraffur, wie sie wird.")]
    public PreviewMode Preview { get; set; } = PreviewMode.Selection;

    public static IEnumerable<KeyValuePair<string, string>> PatternChoices() => PatternLibrary.Choices();

    internal IReadOnlyList<IReadOnlyList<Point2>> Outlines = [];
    internal double DrawingUnitMm = 1;

    internal HatchPlacement Placement => new(Scale, Angle, new Point2(OriginX, OriginY), DrawingUnitMm);

    internal IEnumerable<Path2>? PreviewPaths()
    {
        if (PatternLibrary.Find(Pattern) is not { } pattern || !(Scale > 0)) return null;
        return Preview == PreviewMode.Sample
            ? PreviewPictures.Sample(pattern, Placement)
            : PreviewPictures.Shapes(pattern, [Outlines], Placement);
    }
}

/// <summary>The outlines the preview shows (BamCam fits them into the picture).</summary>
internal static class PreviewPictures
{
    /// <summary>Lines drawn at most in a preview, so that it stays quick.</summary>
    private const int MaxPreviewSegments = 20_000;

    private static (string Key, List<Path2> Paths)? _last;

    /// <summary>
    /// The pattern in a square with a round hole. The square has the same size for every scale (8 times the size of
    /// the pattern at scale 1), so a larger scale shows fewer, wider-spaced lines.
    /// </summary>
    public static List<Path2> Sample(HatchPattern pattern, HatchPlacement placement)
    {
        var key = $"S|{pattern.Name}|{pattern.Source}|{placement}";
        if (_last is { } last && last.Key == key) return last.Paths;
        var side = 8 * pattern.Size * placement.Factor(pattern) / placement.Scale;
        var h = side / 2;
        var square = new List<Point2> { new(-h, -h), new(h, -h), new(h, h), new(-h, h) };
        var hole = Enumerable.Range(0, 72).Select(i => Point2.FromAngle(i * Math.PI / 36, side * 0.2)).ToList();
        var paths = HatchGenerator.Generate(pattern, [square, hole], placement, out _, MaxPreviewSegments);
        paths.Add(Path2.FromPoints(square, closed: true));
        paths.Add(Path2.FromPoints(hole, closed: true));
        _last = (key, paths);
        return paths;
    }

    /// <summary>The hatch of each group of outlines (one hatch each), with the outlines.</summary>
    public static List<Path2> Shapes(HatchPattern pattern, IReadOnlyList<IReadOnlyList<IReadOnlyList<Point2>>> groups, HatchPlacement placement)
    {
        var all = groups.SelectMany(g => g).ToList();
        var key = $"H|{pattern.Name}|{pattern.Source}|{placement}|{groups.Count}|{all.Count}|{all.Sum(o => o.Count)}|{(all.Count > 0 ? all[0][0] : default)}";
        if (_last is { } last && last.Key == key) return last.Paths;
        var paths = new List<Path2>();
        foreach (var group in groups)
            paths.AddRange(HatchGenerator.Generate(pattern, group, placement, out _, Math.Max(MaxPreviewSegments - paths.Count, 0)));
        paths.AddRange(all.Select(o => Path2.FromPoints(o, closed: true)));
        _last = (key, paths);
        return paths;
    }
}
