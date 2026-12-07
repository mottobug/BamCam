// Hatch plugin for BamCam: fills closed shapes (closed polylines, circles, closed splines, regions with holes, ...)
// with a hatch pattern. Draw ▸ Hatch... asks for pattern, scale and angle in a window with a picture of the pattern;
// the hatch stays a hatch object, changed later in the properties or with a double-click.

using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Plugins;

namespace Community.Hatch;

public sealed class HatchPlugin : IBamCamPlugin
{
    /// <summary>The values of the last hatch (kept for the session).</summary>
    private static readonly HatchValues Last = new();

    private const string Icon = "M3,3 L21,3 L21,21 L3,21 Z M3,9 L9,3 M3,15 L15,3 M3,21 L21,3 M9,21 L21,9 M15,21 L21,15";

    public void Initialize(IPluginHost host)
    {
        L.De = host.Language.StartsWith("de", StringComparison.OrdinalIgnoreCase);
        PatternLibrary.Reload(host.Log);

        host.AddEntityType<HatchEntity>();

        host.AddCommand(new PluginCommand
        {
            Header = L.T("_Hatch...", "_Schraffur..."),
            Menu = "Draw",
            Description = L.T("Fill the selected closed shapes with a hatch pattern (closed polylines, circles, closed splines, regions with holes)",
                "Die ausgewählten geschlossenen Formen mit einem Schraffurmuster füllen (geschlossene Polylinien, Kreise, geschlossene Splines, Regionen mit Löchern)"),
            RequiresSelection = true,
            Icon = Icon,
            Execute = RunHatch,
        });

        host.AddCommand(new PluginCommand
        {
            Header = L.T("Hatch _Patterns", "Schraffur_muster"),
            Menu = "Plugins",
            Description = L.T("List the available hatch patterns and the folder for your own .pat files",
                "Die verfügbaren Schraffurmuster und den Ordner für eigene .pat-Dateien anzeigen"),
            Execute = ListPatterns,
        });

        host.AddEntityEditor<HatchEntity>(Edit);
    }

    // ------------------------------------------------------------------ Draw ▸ Hatch...

    private static async Task RunHatch(ICommandContext ctx)
    {
        PatternLibrary.Reload(ctx.Log);
        if (PatternLibrary.All.Count == 0)
        {
            ctx.Log(L.T("Hatch: no hatch patterns available.", "Schraffur: Keine Schraffurmuster verfügbar."));
            return;
        }

        // The outlines of every selected closed shape.
        var groups = new List<IReadOnlyList<IReadOnlyList<Point2>>>();
        var skipped = 0;
        foreach (var entity in ctx.Selection)
        {
            if (ClosedOutlines(entity) is { } outlines) groups.Add(outlines);
            else skipped++;
        }
        if (groups.Count == 0)
        {
            ctx.Log(L.T("Hatch: none of the selected objects is a closed shape. Select closed polylines, circles, closed splines or regions.",
                "Schraffur: Keines der ausgewählten Objekte ist eine geschlossene Form. Bitte geschlossene Polylinien, Kreise, geschlossene Splines oder Regionen auswählen."));
            return;
        }
        if (skipped > 0)
            ctx.Log(L.F("Hatch: {0} selected object(s) are not closed shapes and are left out.",
                "Schraffur: {0} ausgewählte(s) Objekt(e) sind keine geschlossenen Formen und werden übergangen.", skipped));

        var values = Last;
        values.Groups = groups;
        values.DrawingUnitMm = MmPerUnit(ctx.Document.Units);
        if (PatternLibrary.Find(values.Pattern) == null) values.Pattern = PatternLibrary.All[0].Name;

        if (!await ctx.AskValues(L.T("Hatch", "Schraffur"), values, values.PreviewPaths)) return;   // Cancel

        if (PatternLibrary.Find(values.Pattern) is not { } pattern)
        {
            ctx.Log(L.F("Hatch: the pattern \"{0}\" is not known.", "Schraffur: Das Muster \"{0}\" ist unbekannt.", values.Pattern));
            return;
        }
        if (!(values.Scale > 0) || !double.IsFinite(values.Scale) || !double.IsFinite(values.Angle))
        {
            ctx.Log(L.T("Hatch: the scale must be a number greater than 0.", "Schraffur: Der Maßstab muss eine Zahl größer als 0 sein."));
            return;
        }

        IReadOnlyList<IReadOnlyList<IReadOnlyList<Point2>>> hatchGroups = values.Islands == IslandMode.Nested
            ? new List<IReadOnlyList<IReadOnlyList<Point2>>> { groups.SelectMany(g => g).ToList() }
            : groups;

        var hatches = new List<Entity>();
        var lines = 0;
        var truncated = false;
        foreach (var group in hatchGroups)
        {
            var generated = HatchGenerator.Generate(pattern, group, values.Placement, out var cut);
            truncated |= cut;
            if (generated.Count == 0) continue;
            lines += generated.Count;
            hatches.Add(new HatchEntity
            {
                Pattern = pattern.Name,
                Scale = values.Scale,
                Angle = values.Angle,
                OriginX = values.OriginX,
                OriginY = values.OriginY,
                DrawingUnitMm = values.DrawingUnitMm,
                Boundary = HatchEntity.BoundaryText(group),
            });
        }

        if (hatches.Count == 0)
        {
            ctx.Log(L.T("Hatch: the pattern gives no lines inside the shapes. Try a smaller scale.",
                "Schraffur: Das Muster ergibt keine Linien in den Formen. Bitte einen kleineren Maßstab versuchen."));
            return;
        }
        ctx.AddEntities(L.T("Hatch", "Schraffieren"), hatches);
        ctx.Log(L.F("Hatch: {0} hatch(es) with pattern {1}, {2} lines.", "Schraffur: {0} Schraffur(en) mit Muster {1}, {2} Linien.",
            hatches.Count, pattern.Name, lines));
        if (truncated)
            ctx.Log(L.F("Hatch: more than {0} lines; the rest is left out. Use a larger scale.",
                "Schraffur: Mehr als {0} Linien; der Rest wird weggelassen. Bitte einen größeren Maßstab verwenden.", HatchGenerator.MaxSegments));
    }

    // ------------------------------------------------------------------ double-click on a hatch

    private static async Task Edit(ICommandContext ctx, HatchEntity hatch)
    {
        PatternLibrary.Reload(ctx.Log);
        var values = new HatchEditValues
        {
            Pattern = hatch.Pattern,
            Scale = hatch.Scale,
            Angle = hatch.Angle,
            OriginX = hatch.OriginX,
            OriginY = hatch.OriginY,
            Outlines = hatch.Outlines,
            DrawingUnitMm = hatch.DrawingUnitMm,
        };
        if (PatternLibrary.Find(values.Pattern) == null && PatternLibrary.All.Count > 0)
        {
            ctx.Log(L.F("Hatch: the pattern \"{0}\" of this hatch is not available (its .pat file is missing?).",
                "Schraffur: Das Muster \"{0}\" dieser Schraffur ist nicht verfügbar (fehlt seine .pat-Datei?).", hatch.Pattern));
            values.Pattern = PatternLibrary.All[0].Name;
        }

        if (!await ctx.AskValues(L.T("Change Hatch", "Schraffur ändern"), values, values.PreviewPaths)) return;
        if (!(values.Scale > 0) || !double.IsFinite(values.Scale) || !double.IsFinite(values.Angle))
        {
            ctx.Log(L.T("Hatch: the scale must be a number greater than 0.", "Schraffur: Der Maßstab muss eine Zahl größer als 0 sein."));
            return;
        }
        ctx.Change(L.T("Change hatch", "Schraffur ändern"), () =>
        {
            hatch.Pattern = values.Pattern;
            hatch.Scale = values.Scale;
            hatch.Angle = values.Angle;
            hatch.OriginX = values.OriginX;
            hatch.OriginY = values.OriginY;
            hatch.Invalidate();
        });
    }

    // ------------------------------------------------------------------ Plugins ▸ Hatch Patterns

    private static Task ListPatterns(ICommandContext ctx)
    {
        var folder = PatternLibrary.Folder;
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ctx.Log(L.F("Hatch: cannot create the folder {0}: {1}", "Schraffur: Der Ordner {0} kann nicht angelegt werden: {1}", folder, ex.Message));
        }
        PatternLibrary.Reload(ctx.Log);
        ctx.Log(L.F("Hatch patterns ({0}):", "Schraffurmuster ({0}):", PatternLibrary.All.Count));
        foreach (var p in PatternLibrary.All)
            ctx.Log($"  {p.Name}{(p.Description.Length > 0 ? " - " + p.Description : "")}  [{p.Source}]");
        ctx.Log(L.F("Own patterns: put .pat files into {0}. They are read again every time Hatch is used.",
            "Eigene Muster: .pat-Dateien in {0} ablegen. Sie werden bei jeder Schraffur neu eingelesen.", folder));
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// The closed outlines of a drawing object (drawing coordinates, arcs and curves as short lines), or null when it
    /// has none or one of its outlines is open. A region gives its outer outline and its holes.
    /// </summary>
    internal static List<IReadOnlyList<Point2>>? ClosedOutlines(Entity entity)
    {
        if (entity is HatchEntity or PointListEntity or SurfaceEntity or LineEntity or ArcEntity) return null;
        var result = new List<IReadOnlyList<Point2>>();
        foreach (var path in entity.ToPaths())
        {
            if (path.Count < 2) continue;
            var points = path.Flatten();
            var closedByPoints = points.Count > 2 && points[0].AlmostEquals(points[^1], 1e-4);
            if (!path.Closed && !closedByPoints) return null;
            if (closedByPoints) points.RemoveAt(points.Count - 1);
            if (points.Count >= 3) result.Add(points);
        }
        return result.Count > 0 ? result : null;
    }

    /// <summary>Millimetres per drawing unit.</summary>
    internal static double MmPerUnit(DrawingUnits units) => units switch
    {
        DrawingUnits.Inches => 25.4,
        DrawingUnits.Centimeters => 10,
        DrawingUnits.Meters => 1000,
        DrawingUnits.Thousandths => 0.0254,
        _ => 1,
    };
}
