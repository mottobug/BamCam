// Hatch patterns: the built-in ANSI31 ... ANSI38 and those of the .pat files in the folders HatchPatterns: next to the
// plugin's DLL (those that come with it) and in BamCam's folder of the user (own ones). The .pat format is AutoCAD's:
//
//   ; comment
//   *NAME, description
//   angle, x-origin, y-origin, delta-x, delta-y [, dash-1, dash-2, ...]
//
// One line per family of parallel lines: the first line passes through the origin at the angle (degrees), each next
// one is shifted by delta-x along and delta-y across the line. A dash > 0 is drawn, < 0 is a gap, 0 is a dot. No
// dashes: solid lines.
//
// Units: the values of a file are millimetres (as in AutoCAD's acadiso.pat), unless the file contains the line
// ";%UNITS=INCH" (as AutoCAD's acad.pat would need). ";%UNITS=MM" switches back. The hatch converts them to the units
// of the drawing.

using System.Globalization;

namespace GeoffRoy.Hatch;

/// <summary>One family of parallel lines of a pattern (values as in the .pat file).</summary>
public sealed record PatLine(double Angle, double OriginX, double OriginY, double DeltaX, double DeltaY, double[] Dashes);

/// <summary>A hatch pattern.</summary>
public sealed class HatchPattern
{
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public List<PatLine> Lines { get; } = [];
    /// <summary>Millimetres per unit of the pattern's values (1 or 25.4).</summary>
    public double MmPerUnit { get; init; } = 1;
    /// <summary>"built-in" or the file it was read from.</summary>
    public string Source { get; init; } = "";
    public bool BuiltIn { get; init; }

    /// <summary>A typical size of the pattern in its own units: the largest line spacing or dash cycle.</summary>
    public double Size
    {
        get
        {
            var s = Lines.Select(l => Math.Max(Math.Abs(l.DeltaY), l.Dashes.Sum(x => Math.Abs(x)))).DefaultIfEmpty(1).Max();
            return s > 1e-9 ? s : 1;
        }
    }
}

/// <summary>The available patterns, by name (case-insensitive).</summary>
public static class PatternLibrary
{
    /// <summary>Name of the folders that hold additional .pat files.</summary>
    public const string FolderName = "HatchPatterns";

    private static readonly object Lock = new();
    private static Dictionary<string, HatchPattern> _patterns = new(StringComparer.OrdinalIgnoreCase);
    private static List<HatchPattern> _ordered = [];

    /// <summary>The patterns that come with the plugin: next to its DLL (replaced when the plugin is updated).</summary>
    public static string PluginFolder
    {
        get
        {
            var dll = typeof(PatternLibrary).Assembly.Location;
            var dir = string.IsNullOrEmpty(dll) ? AppContext.BaseDirectory : Path.GetDirectoryName(dll)!;
            return Path.Combine(dir, FolderName);
        }
    }

    /// <summary>
    /// The user's own patterns (it may not exist): in BamCam's folder of the user, which is writable and stays when the
    /// plugin is updated (the plugin's folder may be under Program Files).
    /// </summary>
    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BamCam", FolderName);

    /// <summary>All patterns: the built-in ones first, then those of the files by name.</summary>
    public static IReadOnlyList<HatchPattern> All
    {
        get
        {
            lock (Lock) return _ordered;
        }
    }

    public static HatchPattern? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        lock (Lock) return _patterns.GetValueOrDefault(name.Trim());
    }

    /// <summary>(name, display text) for the drop-down list of a [Choices] property.</summary>
    public static IEnumerable<KeyValuePair<string, string>> Choices() =>
        All.Select(p => new KeyValuePair<string, string>(p.Name, p.Description.Length > 0 ? $"{p.Name} - {p.Description}" : p.Name)).ToList();

    /// <summary>
    /// Reads the built-in patterns and the .pat files again (so that files added while BamCam runs are offered).
    /// Problems in a file are reported with <paramref name="log"/>; the rest of the file is still used.
    /// </summary>
    public static void Reload(Action<string>? log)
    {
        var list = new List<HatchPattern>();
        list.AddRange(Parse(BuiltInAnsi, L.T("built-in", "eingebaut"), defaultMmPerUnit: 25.4, builtIn: true, warn: null));

        // Those that come with the plugin first, the user's own after them (so that they can replace one).
        var files = new List<HatchPattern>();
        foreach (var folder in new[] { PluginFolder, Folder }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.EnumerateFiles(folder, "*.*").Where(f => f.EndsWith(".pat", StringComparison.OrdinalIgnoreCase))
                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        files.AddRange(Parse(File.ReadAllText(file), Path.GetFileName(file), defaultMmPerUnit: 1, builtIn: false, warn: log));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        log?.Invoke(L.F("Hatch: cannot read {0}: {1}", "Schraffur: {0} kann nicht gelesen werden: {1}", file, ex.Message));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log?.Invoke(L.F("Hatch: cannot read the folder {0}: {1}", "Schraffur: Der Ordner {0} kann nicht gelesen werden: {1}", folder, ex.Message));
            }
        }

        // A pattern of a file replaces a built-in one (or one of an earlier file) of the same name.
        var byName = new Dictionary<string, HatchPattern>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in list.Concat(files))
        {
            if (byName.TryGetValue(p.Name, out var old) && !p.BuiltIn)
                log?.Invoke(L.F("Hatch: pattern {0} of {1} replaces the one of {2}.", "Schraffur: Muster {0} aus {1} ersetzt das aus {2}.",
                    p.Name, p.Source, old.Source));
            byName[p.Name] = p;
        }
        var ordered = byName.Values.Where(p => p.BuiltIn).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Concat(byName.Values.Where(p => !p.BuiltIn).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        lock (Lock)
        {
            _patterns = byName;
            _ordered = ordered;
        }
    }

    /// <summary>Reads the patterns of the text of a .pat file.</summary>
    public static List<HatchPattern> Parse(string text, string source, double defaultMmPerUnit, bool builtIn, Action<string>? warn)
    {
        var result = new List<HatchPattern>();
        var mmPerUnit = defaultMmPerUnit;
        HatchPattern? current = null;
        var lineNo = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNo++;
            var line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0) continue;
            if (line.StartsWith(';'))
            {
                var directive = line.TrimStart(';').Replace(" ", "");
                if (directive.StartsWith("%UNITS=", StringComparison.OrdinalIgnoreCase))
                {
                    var unit = directive[7..].ToUpperInvariant();
                    if (unit.StartsWith("INCH")) mmPerUnit = 25.4;
                    else if (unit.StartsWith("MM") || unit.StartsWith("MILLI")) mmPerUnit = 1;
                }
                continue;
            }
            var comment = line.IndexOf(';');
            if (comment >= 0) line = line[..comment].Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith('*'))
            {
                var header = line[1..];
                var comma = header.IndexOf(',');
                var name = (comma < 0 ? header : header[..comma]).Trim();
                var description = comma < 0 ? "" : header[(comma + 1)..].Trim();
                if (builtIn && L.De && GermanAnsi.TryGetValue(name, out var de)) description = de;
                current = name.Length == 0 ? null : new HatchPattern
                {
                    Name = name, Description = description, MmPerUnit = mmPerUnit, Source = source, BuiltIn = builtIn,
                };
                if (current != null) result.Add(current);
                else warn?.Invoke(L.F("Hatch: {0}, line {1}: pattern without a name.", "Schraffur: {0}, Zeile {1}: Muster ohne Namen.", source, lineNo));
                continue;
            }

            if (current == null)
            {
                warn?.Invoke(L.F("Hatch: {0}, line {1}: line definition before the first *NAME line, ignored.",
                    "Schraffur: {0}, Zeile {1}: Liniendefinition vor der ersten *NAME-Zeile, ignoriert.", source, lineNo));
                continue;
            }
            var numbers = new List<double>();
            var ok = true;
            foreach (var token in line.Split(','))
            {
                var t = token.Trim();
                if (t.Length == 0) continue;
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)) numbers.Add(v);
                else
                {
                    ok = false;
                    break;
                }
            }
            if (!ok || numbers.Count < 5)
            {
                warn?.Invoke(L.F("Hatch: {0}, line {1}: expected angle, x, y, delta-x, delta-y [, dashes]: \"{2}\" ignored.",
                    "Schraffur: {0}, Zeile {1}: Erwartet Winkel, x, y, Delta-x, Delta-y [, Striche]: \"{2}\" ignoriert.", source, lineNo, line));
                continue;
            }
            if (Math.Abs(numbers[4]) < 1e-12)
            {
                warn?.Invoke(L.F("Hatch: {0}, line {1}: delta-y is 0 (the lines would lie on top of each other), ignored.",
                    "Schraffur: {0}, Zeile {1}: Delta-y ist 0 (die Linien lägen übereinander), ignoriert.", source, lineNo));
                continue;
            }
            current.Lines.Add(new PatLine(numbers[0], numbers[1], numbers[2], numbers[3], numbers[4], numbers.Skip(5).ToArray()));
        }

        foreach (var empty in result.Where(p => p.Lines.Count == 0).ToList())
        {
            warn?.Invoke(L.F("Hatch: {0}: pattern {1} has no lines, ignored.", "Schraffur: {0}: Muster {1} hat keine Linien, ignoriert.", source, empty.Name));
            result.Remove(empty);
        }
        return result;
    }

    /// <summary>German descriptions of the built-in patterns.</summary>
    private static readonly Dictionary<string, string> GermanAnsi = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ANSI31"] = "ANSI Eisen, Ziegel, Mauerwerk",
        ["ANSI32"] = "ANSI Stahl",
        ["ANSI33"] = "ANSI Bronze, Messing, Kupfer",
        ["ANSI34"] = "ANSI Kunststoff, Gummi",
        ["ANSI35"] = "ANSI Schamotte, feuerfestes Material",
        ["ANSI36"] = "ANSI Marmor, Schiefer, Glas",
        ["ANSI37"] = "ANSI Blei, Zink, Magnesium, Schall-/Wärme-/Elektroisolierung",
        ["ANSI38"] = "ANSI Aluminium",
    };

    /// <summary>The standard ANSI patterns as in AutoCAD's acad.pat (values in inches).</summary>
    private const string BuiltInAnsi = """
        ;%UNITS=INCH
        *ANSI31, ANSI Iron, Brick, Stone masonry
        45, 0,0, 0,.125
        *ANSI32, ANSI Steel
        45, 0,0, 0,.375
        45, .176776695,0, 0,.375
        *ANSI33, ANSI Bronze, Brass, Copper
        45, 0,0, 0,.25
        45, .176776695,0, 0,.25, .125,-.0625
        *ANSI34, ANSI Plastic, Rubber
        45, 0,0, 0,.75
        45, .176776695,0, 0,.75
        45, .353553391,0, 0,.75
        45, .530330086,0, 0,.75
        *ANSI35, ANSI Fire brick, Refractory material
        45, 0,0, 0,.25
        45, .176776695,0, 0,.25, .3125,-.0625,0,-.0625
        *ANSI36, ANSI Marble, Slate, Glass
        45, 0,0, .21875,.125, .3125,-.0625,0,-.0625
        *ANSI37, ANSI Lead, Zinc, Magnesium, Sound/Heat/Elec Insulation
        45, 0,0, 0,.125
        135, 0,0, 0,.125
        *ANSI38, ANSI Aluminum
        45, 0,0, 0,.125
        135, 0,0, .25,.125, .3125,-.1875
        """;
}
