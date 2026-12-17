// Inlay Path plugin for BamCam: Plugins ▸ Inlay Path... turns the selected closed shapes (closed polylines,
// rectangles, circles, closed splines, regions with holes, text) into inlay paths for an end mill of a given diameter:
// every corner rounded with the cutter radius, so that the same outline can be cut exactly on the inside (pocket) and
// on the outside (plug) and the two parts fit. The paths go into a new layer "InlayPath-<diameter>-<n>".

using System.Globalization;
using System.Text.RegularExpressions;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Plugins;

namespace GeoffRoy.InlayPath;

public sealed class InlayPlugin : IBamCamPlugin
{
    /// <summary>Cutter diameter offered each time the command runs.</summary>
    public const double DefaultDiameter = 3.0;

    /// <summary>Start of the names of the layers the plugin makes.</summary>
    public const string LayerPrefix = "InlayPath";

    /// <summary>Icon: a square with rounded corners inside a square with sharp ones.</summary>
    private const string Icon = "M3,3 L21,3 L21,21 L3,21 Z M9,6 L15,6 A3,3 0 0 1 18,9 L18,15 A3,3 0 0 1 15,18 L9,18 A3,3 0 0 1 6,15 L6,9 A3,3 0 0 1 9,6 Z";

    public void Initialize(IPluginHost host)
    {
        L.De = host.Language.StartsWith("de", StringComparison.OrdinalIgnoreCase);

        host.AddCommand(new PluginCommand
        {
            Header = L.T("_Inlay Path...", "_Inlay-Pfad..."),
            Menu = "Plugins",
            Description = L.T(
                "Round every corner of the selected closed shapes with the cutter radius, so that the outline can be cut exactly on the inside and on the outside (for inlays)",
                "Alle Ecken der ausgewählten geschlossenen Formen mit dem Fräserradius abrunden, damit die Kontur innen und außen exakt gefräst werden kann (für Intarsien)"),
            RequiresSelection = true,
            Icon = Icon,
            Execute = Run,
        });
    }

    private static async Task Run(ICommandContext ctx)
    {
        try
        {
            // 1. The closed outlines of the selection.
            var outlines = new List<Path2>();
            var skipped = 0;
            foreach (var entity in ctx.Selection)
            {
                if (ClosedOutlines(entity) is { } o) outlines.AddRange(o);
                else skipped++;
            }
            if (outlines.Count == 0)
            {
                ctx.Log(L.T("Inlay Path: none of the selected objects is a closed shape. Select closed polylines, rectangles, circles, closed splines, regions or text.",
                    "Inlay-Pfad: Keines der ausgewählten Objekte ist eine geschlossene Form. Bitte geschlossene Polylinien, Rechtecke, Kreise, geschlossene Splines, Regionen oder Text auswählen."));
                return;
            }
            if (skipped > 0)
                ctx.Log(L.F("Inlay Path: {0} selected object(s) are not closed shapes and are left out.",
                    "Inlay-Pfad: {0} ausgewählte(s) Objekt(e) sind keine geschlossenen Formen und werden übergangen.", skipped));

            // 2. The cutter diameter (in drawing units), 3.0 offered every time.
            var unit = UnitName(ctx.Document.Units);
            var diameter = await ctx.AskNumber(L.T("Inlay Path", "Inlay-Pfad"),
                L.F("Cutter diameter ({0}):", "Fräserdurchmesser ({0}):", unit), DefaultDiameter);
            if (diameter == null) return;   // Cancel
            var d = diameter.Value;
            if (!(d > 0) || !double.IsFinite(d))
            {
                ctx.Log(L.T("Inlay Path: the cutter diameter must be a number greater than 0.",
                    "Inlay-Pfad: Der Fräserdurchmesser muss eine Zahl größer als 0 sein."));
                return;
            }

            // 3. The inlay paths, away from the user interface thread (text can have many outlines).
            var results = await Task.Run(() => InlayGeometry.Shapes(outlines).Select(s => InlayGeometry.Build(s, d)).ToList());

            var paths = results.SelectMany(r => r.Paths).ToList();
            var vanished = results.Count(r => r.Paths.Count == 0);
            var changed = results.Count(r => r.ChangedNoticeably);
            if (paths.Count == 0)
            {
                ctx.Log(L.F("Inlay Path: the shapes are too small or too narrow for a cutter of diameter {0} {1}; nothing was made.",
                    "Inlay-Pfad: Die Formen sind für einen Fräser mit Durchmesser {0} {1} zu klein oder zu schmal; es wurde nichts erzeugt.",
                    FormatDiameter(d), unit));
                return;
            }

            // 4. Into a new layer InlayPath-<diameter>-<n>, as one undoable step.
            var doc = ctx.Document;
            var layerName = NextLayerName(doc.Layers.Select(l => l.Name), d);
            var entities = paths.Select(p => new PolylineEntity(p)).ToList();
            ctx.Change(L.T("Inlay Path", "Inlay-Pfad"), () =>
            {
                var layer = new Layer(layerName) { Color = new RgbColor(255, 64, 160) };
                doc.Layers.Add(layer);
                foreach (var e in entities) doc.AddEntity(e, layer);
            });
            ctx.Select(entities);

            ctx.Log(L.F("Inlay Path: {0} polyline(s) for cutter diameter {1} {2} in layer {3}.",
                "Inlay-Pfad: {0} Polylinie(n) für Fräserdurchmesser {1} {2} im Layer {3}.",
                entities.Count, FormatDiameter(d), unit, layerName));
            if (vanished > 0)
                ctx.Log(L.F("Inlay Path: {0} shape(s) are smaller or narrower than the cutter and were left out.",
                    "Inlay-Pfad: {0} Form(en) sind kleiner oder schmaler als der Fräser und wurden weggelassen.", vanished));
            if (changed > 0)
                ctx.Log(L.F("Inlay Path: in {0} shape(s) the inlay path differs from the original by more than rounded corners: parts narrower than the cutter were removed, gaps or slots narrower than the cutter were filled, or points are very sharp. Check them before cutting.",
                    "Inlay-Pfad: In {0} Form(en) weicht der Inlay-Pfad um mehr als abgerundete Ecken vom Original ab: Teile schmaler als der Fräser wurden entfernt, Spalte oder Schlitze schmaler als der Fräser gefüllt, oder Spitzen sind sehr scharf. Bitte vor dem Fräsen prüfen.",
                    changed));
        }
        catch (Exception ex)
        {
            ctx.Log(L.F("Inlay Path: failed: {0}", "Inlay-Pfad: Fehlgeschlagen: {0}", ex.Message));
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// "InlayPath-&lt;diameter&gt;-&lt;n&gt;" with n one more than the highest number of an existing InlayPath layer (of any
    /// diameter), so repeated runs count up: InlayPath-3.0-1, InlayPath-3.0-2, InlayPath-6.0-3, ...
    /// </summary>
    internal static string NextLayerName(IEnumerable<string> existing, double diameter)
    {
        var pattern = new Regex("^" + LayerPrefix + @"-.+-(\d+)$", RegexOptions.CultureInvariant);
        var highest = 0;
        foreach (var name in existing)
        {
            var m = pattern.Match(name);
            if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                highest = Math.Max(highest, n);
        }
        var names = existing.ToHashSet();
        string candidate;
        do candidate = $"{LayerPrefix}-{FormatDiameter(diameter)}-{++highest}";
        while (names.Contains(candidate));
        return candidate;
    }

    /// <summary>The diameter for names and messages: at least one decimal, at most four, with a point (3.0, 3.175, 6.35).</summary>
    internal static string FormatDiameter(double d) => d.ToString("0.0###", CultureInfo.InvariantCulture);

    private static string UnitName(DrawingUnits units) => units switch
    {
        DrawingUnits.Inches => "in",
        DrawingUnits.Centimeters => "cm",
        DrawingUnits.Meters => "m",
        DrawingUnits.Thousandths => "thou",
        DrawingUnits.Unspecified => L.T("drawing units", "Zeichnungseinheiten"),
        _ => "mm",
    };

    /// <summary>
    /// The closed outlines of a drawing object (drawing coordinates, arcs kept as arcs), or null when it has none or one
    /// of its outlines is open. A region gives its outer outline and its holes, text the outlines of its letters.
    /// </summary>
    internal static List<Path2>? ClosedOutlines(Entity entity)
    {
        if (entity is PointListEntity or SurfaceEntity or LineEntity or ArcEntity) return null;
        var result = new List<Path2>();
        foreach (var path in entity.ToPaths())
        {
            if (path.Count < 2) continue;
            var closedByPoints = path.Count > 2 && path.Vertices[0].XY.AlmostEquals(path.Vertices[^1].XY, 1e-4);
            if (!path.Closed && !closedByPoints) return null;
            var closed = new Path2(closedByPoints ? path.Vertices.Take(path.Count - 1) : path.Vertices, closed: true);
            if (Math.Abs(closed.SignedArea()) > 1e-12) result.Add(closed.WithZ(0));
        }
        return result.Count > 0 ? result : null;
    }
}
