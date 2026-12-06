using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Plugins;

namespace BamCam.ShapeProperties;

/// <summary>
/// Plugins ▸ Shape Properties: for each selected closed plane shape (polyline, rectangle, circle, spline or region,
/// whose holes are cut-outs) writes to the log window its area, perimeter, centroid, the second moments of area about the X and
/// Y axes through the centroid (and the product moment) and, for each selected line, the second moment of area about
/// that line. Each shape is measured on its own. Afterwards a new layer ShapeProperties1, ShapeProperties2, ...
/// holds, for each shape, a point at the centroid and a horizontal and a vertical line through it, each as long as
/// the shape is wide or high.
/// </summary>
public sealed class ShapePropertiesPlugin : IBamCamPlugin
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
            // A shape with a centroid mark and its two axes.
            Icon = "M4,6 C4,3 9,3 12,4 C16,5 20,6 20,11 C20,17 15,20 10,19 C5,18 4,14 4,6 Z M2,12 L22,12 M12,2 L12,22",
            Execute = ctx => { Run(ctx, texts); return Task.CompletedTask; },
        });
    }

    private const string LayerName = "ShapeProperties";

    private sealed record ShapeInput(Entity Entity, string Type, Path2 Outer, List<Path2> Holes);

    private static void Run(ICommandContext ctx, Texts t)
    {
        try
        {
            // 1. The selection: closed shapes and lines.
            var shapes = new List<ShapeInput>();
            var lines = new List<(Point2 P, Point2 Q)>();
            var open = 0;
            var others = 0;
            foreach (var e in ctx.Selection)
            {
                switch (e)
                {
                    case LineEntity line:
                    {
                        var path = line.ToPaths().FirstOrDefault();
                        if (path == null || path.Count < 2) { others++; break; }
                        var p = path.Vertices[0].Point.XY;
                        var q = path.Vertices[^1].Point.XY;
                        if ((q - p).Length < 1e-12) { ctx.Log(t.BadLine); break; }
                        lines.Add((p, q));
                        if (path.Count > 2) ctx.Log(t.LineMorePoints(lines.Count, path.Count));
                        break;
                    }
                    case RegionEntity:
                    {
                        var paths = e.ToPaths().ToList();
                        if (paths.Count == 0) { others++; break; }
                        shapes.Add(new ShapeInput(e, "Region", paths[0], paths.Skip(1).ToList()));
                        break;
                    }
                    case RectEntity or CircleEntity:
                        shapes.Add(new ShapeInput(e, e is RectEntity ? "Rectangle" : "Circle", e.ToPaths().First(), []));
                        break;
                    case PolylineEntity or SplineEntity:
                    {
                        var closed = e is PolylineEntity pl ? pl.Closed : ((SplineEntity)e).Closed;
                        if (!closed) { open++; break; }
                        var path = e.ToPaths().FirstOrDefault();
                        if (path == null || path.Count < 2) { others++; break; }
                        shapes.Add(new ShapeInput(e, e is PolylineEntity ? "Polyline" : "Spline", path, []));
                        break;
                    }
                    default:
                        others++;
                        break;
                }
            }
            if (open > 0) ctx.Log(t.OpenSkipped(open));
            if (others > 0) ctx.Log(t.OthersSkipped(others));
            if (shapes.Count == 0) { ctx.Log(t.NoShape); return; }

            // 2. The values of each shape, on its own, into the log window.
            var doc = ctx.Document;
            var units = UnitText(doc.Units);
            ctx.Log(t.Heading(shapes.Count, lines.Count, units));
            var markers = new List<Entity>();
            var totalPerimeter = 0.0;
            for (var i = 0; i < shapes.Count; i++)
            {
                var s = shapes[i];
                ctx.Log(t.ShapeTitle(i + 1, t.TypeName(s.Type), s.Holes.Count, s.Entity.Layer?.Name));

                var zs = new[] { s.Outer }.Concat(s.Holes).SelectMany(p => p.Vertices).Select(v => v.Point.Z).ToList();
                if (zs.Any(z => Math.Abs(z) > 1e-9)) ctx.Log(t.NotAtZ0(zs.Min(), zs.Max()));

                // Perimeter: the outline plus the edges of any holes.
                var outerLength = SectionProperties.Perimeter(s.Outer);
                var holesLength = s.Holes.Sum(SectionProperties.Perimeter);
                totalPerimeter += outerLength + holesLength;

                var props = SectionProperties.Of(s.Outer, s.Holes);
                if (props == null)
                {
                    ctx.Log(t.NoArea);
                    ctx.Log(t.Perimeter(outerLength, holesLength, s.Holes.Count, units));
                    continue;
                }

                var c = props.Centroid;
                ctx.Log(t.Area(props.Area, units));
                ctx.Log(t.Perimeter(outerLength, holesLength, s.Holes.Count, units));
                ctx.Log(t.Centroid(c.X, c.Y, units));
                ctx.Log(t.Ixc(props.Ixc, units));
                ctx.Log(t.Iyc(props.Iyc, units));
                ctx.Log(t.Ixyc(props.Ixyc, units));
                for (var k = 0; k < lines.Count; k++)
                {
                    var (p, q) = lines[k];
                    var (iLine, distance) = props.AboutLine(p, q);
                    ctx.Log(t.AboutLine(k + 1, p.X, p.Y, q.X, q.Y, iLine, distance, units));
                }

                // Point at the centroid; horizontal and vertical line through it across the extent of the shape.
                var b = s.Outer.Bounds();
                var point = new PointListEntity();
                point.Points.Add(new Point3(c.X, c.Y, 0));
                markers.Add(point);
                markers.Add(Line(new Point3(b.Min.X, c.Y, 0), new Point3(b.Max.X, c.Y, 0)));
                markers.Add(Line(new Point3(c.X, b.Min.Y, 0), new Point3(c.X, b.Max.Y, 0)));
            }
            if (shapes.Count > 1) ctx.Log(t.TotalPerimeter(shapes.Count, totalPerimeter, units));
            if (markers.Count == 0) return;

            // 3. The markers on a new layer ShapeProperties<n>, as one undoable step.
            var layerName = doc.UniqueLayerName(LayerName);
            ctx.Change(t.Undo, () =>
            {
                var layer = new Layer(layerName) { Color = new RgbColor(220, 0, 220) };
                doc.Layers.Add(layer);
                foreach (var m in markers) doc.AddEntity(m, layer);
            });
            ctx.Log(t.Markers(layerName));
        }
        catch (Exception ex)
        {
            ctx.Log(t.Failed(ex.Message));
        }
    }

    private static LineEntity Line(Point3 a, Point3 b)
    {
        var line = new LineEntity();
        line.Points.Add(a);
        line.Points.Add(b);
        return line;
    }

    private static string UnitText(DrawingUnits units) => units switch
    {
        DrawingUnits.Millimeters => "mm",
        DrawingUnits.Centimeters => "cm",
        DrawingUnits.Meters => "m",
        DrawingUnits.Inches => "in",
        DrawingUnits.Thousandths => "thou",
        _ => "",
    };
}
