using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Plugins;

namespace BamCam.RemoveArcs;

/// <summary>
/// Edit ▸ Remove Arcs: replaces the selected polylines, arcs, circles and splines by polylines made of straight
/// lines only (no bulges). Every arc is cut into chords whose distance from the true arc (the sagitta) stays below
/// the chord tolerance asked for (<see cref="ChordTolerance"/> the first time, then the last one entered). A spline
/// is already approximated by lines and arcs within 0.0005 (half of the spline tolerance of 0.001); its arcs are
/// then cut with the same chord tolerance, so its error is at most 0.0005 more.
/// </summary>
public sealed class ArcsToLinesPlugin : IBamCamPlugin
{
    /// <summary>Largest distance, in drawing units, between a chord and the arc it replaces; the last one entered.</summary>
    public double ChordTolerance { get; private set; } = 0.005;

    public void Initialize(IPluginHost host)
    {
        var german = host.Language == "de";
        host.AddCommand(new PluginCommand
        {
            Header = german ? "_Bögen entfernen" : "_Remove Arcs",
            Menu = "Edit",
            Description = german
                ? "Ersetzt Polylinien, Bögen, Kreise und Splines durch Polylinien aus geraden Linien."
                : "Replaces polylines, arcs, circles and splines by polylines of straight lines only.",
            RequiresSelection = true,
            Execute = ctx => Run(ctx, german),
        });
    }

    private async Task Run(ICommandContext ctx, bool german)
    {
        var targets = ctx.Selection.Where(IsSupported).ToList();
        var skipped = ctx.Selection.Count - targets.Count;
        if (targets.Count == 0)
        {
            ctx.Log(german
                ? "Bögen entfernen: Wählen Sie Polylinien, Bögen, Kreise oder Splines."
                : "Remove Arcs: select polylines, arcs, circles or splines.");
            return;
        }

        var answer = await ctx.AskNumber(german ? "Bögen entfernen" : "Remove Arcs",
            german ? "Sehnentoleranz (größter Abstand einer Sehne vom Bogen):" : "Chord tolerance (largest distance of a chord from the arc):",
            ChordTolerance);
        if (answer is not { } tolerance) return;
        if (!(tolerance > 0))
        {
            ctx.Log(german ? "Bögen entfernen: Die Sehnentoleranz muss größer als 0 sein." : "Remove Arcs: the chord tolerance must be greater than 0.");
            return;
        }
        ChordTolerance = tolerance;

        var created = new List<Entity>();
        ctx.Change(german ? "Bögen entfernen" : "Remove Arcs", () =>
        {
            var doc = ctx.Document;
            foreach (var entity in targets)
            {
                var layer = entity.Layer;
                var paths = entity.ToPaths().Where(p => p.Count >= 2).Select(p => ToLines(p, tolerance)).ToList();
                if (layer == null || paths.Count == 0) continue;

                doc.RemoveEntity(entity);
                for (var i = 0; i < paths.Count; i++)
                {
                    var polyline = new PolylineEntity(paths[i]) { Tag = entity.Tag };
                    foreach (var x in entity.Extensions) polyline.Extensions.Add(new System.Xml.Linq.XElement(x));
                    // The first (normally only) result keeps the id, so machining operations that refer to it still find it.
                    if (i == 0) polyline.Id = entity.Id;
                    created.Add(doc.AddEntity(polyline, layer));
                }
            }
        });
        ctx.Select(created);

        ctx.Log(german
            ? $"Bögen entfernen: {created.Count} Polylinie(n) erzeugt, Sehnenfehler höchstens {tolerance}" +
              (skipped > 0 ? $"; {skipped} Objekt(e) übersprungen." : ".")
            : $"Remove Arcs: {created.Count} polyline(s) created, chord error at most {tolerance}" +
              (skipped > 0 ? $"; {skipped} object(s) skipped." : "."));
    }

    private static bool IsSupported(Entity e) => e is PolylineEntity or ArcEntity or CircleEntity or SplineEntity;

    /// <summary>
    /// The path with every arc segment replaced by straight chords (all bulges 0). Z values are kept: they are
    /// interpolated along each arc. Start and end points of every segment are exactly the original vertices.
    /// </summary>
    public static Path2 ToLines(Path2 path, double tolerance)
    {
        var result = new Path2 { Closed = path.Closed };
        foreach (var s in path.Segments())
        {
            result.Vertices.Add(new Vertex(s.Start));
            if (!s.IsArc) continue;

            var arc = s.ToArc();
            var n = arc.SegmentCount(tolerance);
            for (var i = 1; i < n; i++)
            {
                var t = (double)i / n;
                var z = s.Start.Z + (s.End.Z - s.Start.Z) * t;
                result.Vertices.Add(new Vertex(arc.PointAt(t).ToPoint3(z)));
            }
        }
        // An open path still needs its last point; a closed one returns to its first vertex by itself.
        if (!path.Closed) result.Vertices.Add(new Vertex(path.Vertices[^1].Point));
        return result;
    }
}
