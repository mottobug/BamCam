// ============================================================================
// Voronoi Pattern - BamCam plugin (C#, .NET 10)
//
// Plugins ▸ Voronoi Pattern...: fills one selected closed shape (rectangle, circle, closed polyline, closed spline or
// region; the holes of a region are left out) with the cells of a Voronoi diagram. The seed points come from a square, triangular, hexagonal or diamond
// grid at a chosen spacing, centred on the middle of the shape, or from a selected point list; they are moved at
// random by a fraction of the spacing. Border thickness 0: the cells, on a new layer "Voronoi1", "Voronoi2", ...
// Border thickness > 0: each cell inset by half the thickness (but following the outline of the shape), on a new
// layer "VoronoiThick1", "VoronoiThick2", ...; cells narrower
// than the minimum size are left out.
// ============================================================================
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Plugins;

namespace GeoffRoy.Voronoi;

public sealed class VoronoiPlugin : IBamCamPlugin
{
    public void Initialize(IPluginHost host)
    {
        var texts = new Texts(host.Language == "de");
        host.AddCommand(new PluginCommand
        {
            Header = texts.Header,
            Menu = "Plugins",
            Description = texts.Description,
            RequiresSelection = true,
            Icon = "M3,3 L21,3 L21,21 L3,21 Z M3,11 L9,9 L12,3 M9,9 L13,15 L3,18 M13,15 L21,12 M13,15 L15,21 M9,9 L21,6",
            Execute = ctx => VoronoiCommand.Run(ctx, texts),
        });
    }
}

internal static class VoronoiCommand
{
    /// <summary>Layer name (followed by the next free number) for the cells without border thickness.</summary>
    public const string LayerThin = "Voronoi";

    /// <summary>Layer name (followed by the next free number) for the inset cells (border thickness > 0).</summary>
    public const string LayerThick = "VoronoiThick";

    /// <summary>Most points the preview of the window computes (more: it shows the outline only).</summary>
    private const int PreviewMaxSeeds = 4000;

    /// <summary>The values of the last use in this session.</summary>
    private static readonly VoronoiValues Last = new();

    public static async Task Run(ICommandContext ctx, Texts t)
    {
        try
        {
            // 1. The selection: exactly one closed shape, optionally point lists.
            var shapes = new List<List<Path2>>();
            var userPoints = new List<Point2>();
            var others = 0;
            var pointLists = 0;
            foreach (var e in ctx.Selection)
            {
                if (e is PointListEntity list)
                {
                    pointLists++;
                    userPoints.AddRange(list.WorldPoints().Select(p => new Point2(p.X, p.Y)));
                }
                else if (ShapePaths(e) is { } paths) shapes.Add(paths);
                else others++;
            }
            if (shapes.Count == 0) { ctx.Log(t.NoShape); return; }
            if (shapes.Count > 1) { ctx.Log(t.TooManyShapes(shapes.Count)); return; }
            if (others > 0) ctx.Log(t.IgnoredObjects(others));

            var shape = shapes[0];
            var bounds = shape[0].Bounds();
            if (pointLists > 0) Last.Grid = GridType.UserPoints;

            // 2. The values, with a preview. With Random Seed 0 the pattern is random, but the same one in the preview
            //    and in the drawing.
            var sessionSeed = Random.Shared.Next(1, int.MaxValue);
            if (!await ctx.AskValues(t.Title, Last, () => Preview(shape, bounds, userPoints, Last, sessionSeed))) return;

            var v = Last.Copy();
            if (!(v.Spacing > 0)) { ctx.Log(t.BadSpacing); return; }
            if (!(v.Perturbation >= 0 && v.Perturbation <= 1)) { ctx.Log(t.BadPerturbation); return; }
            if (!(v.Thickness >= 0)) { ctx.Log(t.BadThickness); return; }
            if (!(v.MinimumSize >= 0)) { ctx.Log(t.BadMinimumSize); return; }
            if (v.Grid == GridType.UserPoints && userPoints.Count == 0) { ctx.Log(t.NoUserPoints); return; }
            if (v.Grid != GridType.UserPoints && pointLists > 0) ctx.Log(t.PointsNotUsed);
            if (v.Thickness == 0 && v.MinimumSize > 0) ctx.Log(t.MinimumSizeUnused);

            // 3. Seed points, perturbed.
            var seed = v.Seed != 0 ? v.Seed : sessionSeed;
            var seeds = VoronoiPattern.Seeds(v, bounds, userPoints, seed);
            if (seeds == null) { ctx.Log(t.TooManySeeds(VoronoiPattern.MaxSeeds)); return; }
            if (seeds.Count == 0) { ctx.Log(t.NoSeeds); return; }

            // 4. The cells, away from the user interface thread.
            if (seeds.Count > 5000) ctx.Log(t.Working(seeds.Count));
            var result = await Task.Run(() => VoronoiPattern.Build(shape, seeds, v));
            if (result.Dropped > 0) ctx.Log(t.Dropped(result.Dropped, v.MinimumSize));
            if (result.Cells.Count == 0) { ctx.Log(t.NothingMade); return; }

            // 5. Into a new layer Voronoi<n> or VoronoiThick<n> (the next free number, so earlier patterns stay as
            //    they are), as one undoable step.
            var doc = ctx.Document;
            var layerName = doc.UniqueLayerName(v.Thickness > 0 ? LayerThick : LayerThin);
            var entities = result.Cells.Select(c => new PolylineEntity(c)).ToList();
            ctx.Change(t.Undo, () =>
            {
                var layer = new Layer(layerName)
                {
                    Color = v.Thickness > 0 ? new RgbColor(255, 140, 0) : new RgbColor(0, 170, 255),
                };
                doc.Layers.Add(layer);
                foreach (var e in entities) doc.AddEntity(e, layer);
            });
            ctx.Select(entities);
            ctx.Log(t.Done(result.Count, result.Seeds, layerName));
            if (v.Seed == 0 && v.Perturbation > 0) ctx.Log(t.SeedUsed(seed));
        }
        catch (Exception ex)
        {
            ctx.Log(t.Failed(ex.Message));
        }
    }

    /// <summary>
    /// The outline of a rectangle, circle, closed polyline or closed spline, or the outline of a region followed by
    /// its holes (drawing coordinates); null for anything else.
    /// </summary>
    private static List<Path2>? ShapePaths(Entity e)
    {
        var closed = e switch
        {
            RectEntity or CircleEntity or RegionEntity => true,
            PolylineEntity p => p.Closed,
            SplineEntity s => s.Closed,
            _ => false,
        };
        if (!closed) return null;
        var paths = new List<Path2>();
        foreach (var path in e.ToPaths())
        {
            if (path.Count < 2) continue;
            var closedPath = path.Closed ? path : new Path2(path.Vertices, closed: true);
            if (Math.Abs(closedPath.SignedArea()) > 1e-12) paths.Add(closedPath);
            else if (paths.Count == 0) return null;   // the outline itself has no area
            if (e is not RegionEntity) break;         // only a region has more than its outline
        }
        return paths.Count > 0 ? paths : null;
    }

    /// <summary>What the window shows beside the fields: the shape and the cells for the current values.</summary>
    private static IEnumerable<Path2>? Preview(List<Path2> shape, BoundingBox bounds, IReadOnlyList<Point2> userPoints,
        VoronoiValues values, int sessionSeed)
    {
        var paths = new List<Path2>(shape);
        try
        {
            var v = values.Copy();
            if (!(v.Spacing > 0) || !(v.Perturbation >= 0 && v.Perturbation <= 1) || !(v.Thickness >= 0)) return paths;
            var seeds = VoronoiPattern.Seeds(v, bounds, userPoints, v.Seed != 0 ? v.Seed : sessionSeed, PreviewMaxSeeds);
            if (seeds == null || seeds.Count == 0) return paths;
            paths.AddRange(VoronoiPattern.Build(shape, seeds, v).Cells);
        }
        catch (Exception)
        {
            // The preview only shows what it can; errors are reported when the pattern is made.
        }
        return paths;
    }
}
