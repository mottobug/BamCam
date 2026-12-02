using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Plugins;

namespace BamCam.RemoveArcs;

/// <summary>
/// Edit ▸ Arcs to Lines: replaces the selected polylines, arcs, circles and splines by polylines made of straight
/// lines only (no bulges). Every arc is cut into chords whose distance from the true arc (the sagitta) stays below
/// <see cref="ChordTolerance"/>, which is under the 0.01 units asked for. A spline is already approximated by lines
/// and arcs within 0.0005 (half of the spline tolerance of 0.001); its arcs are then cut with the same chord
/// tolerance, so the total error is below 0.0055.
/// </summary>
public sealed class ArcsToLinesPlugin : IBamCamPlugin
{
    /// <summary>Largest distance, in drawing units, between a chord and the arc it replaces. Must stay below 0.01.</summary>
    public  double ChordTolerance = 0.005;

    public void Initialize(IPluginHost host)
    {
        var german = host.Language == "de";
        host.AddCommand(new PluginCommand
        {
            Header = german ? "_Arcs entfernen" : "_Remove Arcs",
            Menu = "Edit",
            Description = german
                ? "Ersetzt Polylinien, Bögen, Kreise und Keile nur durch Polylinien von geraden Linien."
                : "Replaces polylines, arcs, circles and splines by polylines of straight lines only.",
            RequiresSelection = true,
            Execute = ctx => Run(ctx, german, ChordTolerance),
        });
    }

    private static async Task<Task> Run(ICommandContext ctx, bool german, double ChordTolerance)
    {
        var targets = ctx.Selection.Where(IsSupported).ToList();
        var skipped = ctx.Selection.Count - targets.Count;
        if (targets.Count == 0)
        {
            ctx.Log(german
                ? "Entfernen Sie Bögen: wählen Sie Polylinien, Bögen, Kreise oder Splines.."
                : "Remove Arcs: select polylines, arcs, circles or splines.");
            return Task.CompletedTask;
        }
        
        var CT = await ctx.AskNumber("RemoveArcs", german ? "Akkordtoleranz:" : "Chord Tolerance:", ChordTolerance);
        if (CT == null) return Task.CompletedTask;
        else ChordTolerance = (double)CT;

       
        var created = new List<Entity>();
        ctx.Change(german ? "Arcs entfernenn" : "Remove Arcs", () =>
        {
            var doc = ctx.Document;
            foreach (var entity in targets)
            {
                var layer = entity.Layer;
                var paths = entity.ToPaths().Where(p => p.Count >= 2).Select(p => ToLines(p, ChordTolerance)).ToList();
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
            ? $"Arcs entfernen {created.Count} Polylinie(n) erzeugt, Sehnenfehler höchstens {ChordTolerance}" +
              (skipped > 0 ? $"; {skipped} Objekt(e) übersprungen." : ".")
            : $"RemoveArcs: {created.Count} polyline(s) created, chord error at most {ChordTolerance}" +
              (skipped > 0 ? $"; {skipped} object(s) skipped." : "."));
        return Task.CompletedTask;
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
