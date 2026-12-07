// ============================================================================
// Shape Surface - BamCam plugin (C#, .NET 10)
//
// Builds surfaces (SurfaceEntity) from closed shapes drawn in the X,Y plane at
// Z = 0. The depth (or height) at a point inside a shape depends on its distance
// to the nearest border of that shape: Linear, Circular or Exponential profile.
//
// - Several shapes selected: one surface per shape.
// - One of them tagged "B" (Border) or "G" (Grenze): one surface over the
//   border shape; points inside it but in none of the other shapes get Z = 0.
//
// Texts written by the plugin (menu, messages) are chosen with host.Language;
// the texts of the values window (labels, help, choices) are translated by
// BamCam from lang/de.json.
// ============================================================================
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using BamCam.Core.Geometry;   // Point2, Point3, Path2, Vertex
using BamCam.Core.Model;      // Entity, SurfaceEntity
using BamCam.Plugins;         // IBamCamPlugin, IPluginHost, PluginCommand, ICommandContext

namespace GeoffRoy.ShapeSurface
{
    public sealed class ShapeSurfacePluginEntry : IBamCamPlugin
    {
        public void Initialize(IPluginHost host)
        {
            var german = (host.Language ?? "").StartsWith("de", StringComparison.OrdinalIgnoreCase);
            var t = new Texts(german);
            host.AddCommand(new PluginCommand
            {
                Header = t.Pick("_Shape Surface...", "_Formfläche..."),
                Menu = "Plugins",
                Description = t.Pick(
                    "Creates surfaces from closed shapes; the depth depends on the distance to the shape's border",
                    "Erzeugt Flächen aus geschlossenen Formen; die Tiefe hängt vom Abstand zum Rand der Form ab"),
                RequiresSelection = true,
                // Profile across a border: a step down and a curve to a flat bottom.
                Icon = "M2,6 L8,6 C11,6 11,18 16,18 L22,18",
                Execute = ctx => ShapeSurfaceCommand.Run(ctx, t),
            });
        }
    }

    /// <summary>
    /// The values asked for in one window (BamCam's AskValues). Labels, descriptions, categories and the choices of
    /// the enums are English keys; lang/de.json gives the German texts.
    /// </summary>
    public sealed class ShapeSurfaceValues
    {
        [Category("Surface"), DisplayName("Profile")]
        [Description("Linear: constant slope from the border down to Max Depth, then flat. Circular: vertical at the border, then a quarter circle of radius Max Depth. Exponential: depth = M(1 - e^(-(tan S / M) x)).")]
        public SurfaceProfile Profile { get; set; } = SurfaceProfile.Linear;

        [Category("Surface"), DisplayName("Direction")]
        [Description("Negative: the surface lies below Z=0 (a pocket). Positive: above Z=0 (a boss). The same for all surfaces of one run.")]
        public SurfaceSide Direction { get; set; } = SurfaceSide.Negative;

        [Category("Surface"), DisplayName("Initial Slope (degrees)")]
        [Description("Slope of the surface at the border, more than 0 and less than 90 degrees. Used by Linear and Exponential; Circular is always vertical at the border.")]
        public double SlopeAngle { get; set; } = 45;

        [Category("Surface"), DisplayName("Max Depth")]
        [Description("Maximum depth (or height) of the surface, more than 0. For Circular it is also the radius of the curve.")]
        public double MaxDepth { get; set; } = 3;

        [Category("Grid"), DisplayName("Grid Spacing")]
        [Description("Distance between the points of the square grid the surface is built on, more than 0. Halving it gives four times as many points.")]
        public double GridSpacing { get; set; } = 0.1;
    }

    internal static class ShapeSurfaceCommand
    {
        /// <summary>Values of the last run, kept for the session.</summary>
        private static readonly ShapeSurfaceValues Last = new();

        /// <summary>More grid points than this in one run are refused (memory: about 40 bytes per point).</summary>
        private const long MaxNodes = 25_000_000;
        /// <summary>From this number of grid points the log says that it may take a while.</summary>
        private const long WarnNodes = 3_000_000;

        public static async Task Run(ICommandContext ctx, Texts t)
        {
            // 1. Shapes from the selection; the one tagged B or G is the border.
            var shapes = new List<Shape>();
            var borders = new List<Shape>();
            int ignored = 0;
            foreach (var entity in ctx.Selection)
            {
                var shape = entity is SurfaceEntity ? null : Shape.From(entity);
                if (shape == null) { ignored++; continue; }
                if (IsBorderTag(entity.Tag)) borders.Add(shape);
                else shapes.Add(shape);
            }

            if (ignored > 0)
                ctx.Log(t.F("{0}: {1} selected object(s) are not closed shapes and were ignored.",
                            "{0}: {1} ausgewählte(s) Objekt(e) sind keine geschlossenen Formen und wurden übergangen.", t.Name, ignored));
            if (borders.Count > 1)
            {
                ctx.Log(t.F("{0}: only one shape may be the border (Tag \"B\" or \"G\"), but {1} are selected.",
                            "{0}: Nur eine Form darf die Grenze sein (Notiz „B“ oder „G“), ausgewählt sind aber {1}.", t.Name, borders.Count));
                return;
            }
            var border = borders.FirstOrDefault();
            if (shapes.Count == 0)
            {
                ctx.Log(border != null
                    ? t.F("{0}: the border shape needs at least one other selected shape inside it.",
                          "{0}: Zur Grenzform muss mindestens eine weitere Form darin ausgewählt sein.", t.Name)
                    : t.F("{0}: select one or more closed shapes (polylines, rectangles, circles, regions, text) drawn in the X,Y plane.",
                          "{0}: Wählen Sie eine oder mehrere geschlossene Formen (Polylinien, Rechtecke, Kreise, Regionen, Text) in der X,Y-Ebene.", t.Name));
                return;
            }

            // 2. Values.
            var title = border != null
                ? t.F("{0} ({1} shapes, with border)", "{0} ({1} Formen, mit Grenze)", t.Name, shapes.Count)
                : t.F("{0} ({1} shapes)", "{0} ({1} Formen)", t.Name, shapes.Count);
            if (!await ctx.AskValues(title, Last, Preview)) return;
            var v = Last;

            if (!(v.MaxDepth > 0))
            {
                ctx.Log(t.F("{0}: Max Depth must be more than 0.", "{0}: Die maximale Tiefe muss größer als 0 sein.", t.Name));
                return;
            }
            if (v.Profile != SurfaceProfile.Circular && !(v.SlopeAngle > 0 && v.SlopeAngle < 90))
            {
                ctx.Log(t.F("{0}: the initial slope must be more than 0 and less than 90 degrees.",
                            "{0}: Die Anfangsneigung muss größer als 0 und kleiner als 90 Grad sein.", t.Name));
                return;
            }
            if (!(v.GridSpacing > 0))
            {
                ctx.Log(t.F("{0}: the grid spacing must be more than 0.", "{0}: Der Rasterabstand muss größer als 0 sein.", t.Name));
                return;
            }

            // 3. Size check before computing anything.
            double h = v.GridSpacing;
            long nodes = border != null
                ? border.EstimateNodes(h) + shapes.Sum(s => s.EstimateNodes(h))
                : shapes.Sum(s => s.EstimateNodes(h));
            if (nodes > MaxNodes)
            {
                ctx.Log(t.F("{0}: the grid would have about {1:N0} points, more than the limit of {2:N0}. Please use a larger grid spacing.",
                            "{0}: Das Raster hätte etwa {1:N0} Punkte, mehr als die Grenze von {2:N0}. Bitte einen größeren Rasterabstand wählen.",
                            t.Name, nodes, MaxNodes));
                return;
            }
            if (nodes > WarnNodes)
                ctx.Log(t.F("{0}: about {1:N0} grid points, this may take a while.",
                            "{0}: Etwa {1:N0} Rasterpunkte, das kann eine Weile dauern.", t.Name, nodes));

            if (border != null)
            {
                int outside = shapes.Count(s => !border.Bounds.Contains(s.Bounds));
                if (outside > 0)
                    ctx.Log(t.F("{0}: {1} shape(s) reach beyond the border; only the parts inside the border are used.",
                                "{0}: {1} Form(en) ragen über die Grenze hinaus; nur die Teile innerhalb der Grenze werden verwendet.",
                                t.Name, outside));
            }

            // 4. Compute off the user interface thread.
            var profile = new DepthProfile(v.Profile, v.MaxDepth, v.SlopeAngle);
            double sign = v.Direction == SurfaceSide.Positive ? 1 : -1;
            var polygons = shapes.Select(s => s.Polygons).ToList();
            var watch = Stopwatch.StartNew();
            List<(List<Point3> Vertices, List<int> Faces)> meshes;
            try
            {
                var borderPolygons = border?.Polygons;
                meshes = await Task.Run(() => borderPolygons != null
                    ? new List<(List<Point3> Vertices, List<int> Faces)> { SurfaceBuilder.WithBorder(borderPolygons, polygons, profile, sign, h) }
                    : SurfaceBuilder.Separate(polygons, profile, sign, h));
            }
            catch (OutOfMemoryException)
            {
                ctx.Log(t.F("{0}: not enough memory. Please use a larger grid spacing.",
                            "{0}: Nicht genug Speicher. Bitte einen größeren Rasterabstand wählen.", t.Name));
                return;
            }

            // 5. Surfaces: one undo step, on the active layer, selected afterwards.
            var tag = string.Format(CultureInfo.InvariantCulture, "ShapeSurface {0} {1} S={2} M={3} h={4}",
                v.Profile, v.Direction, v.Profile == SurfaceProfile.Circular ? 90 : v.SlopeAngle, v.MaxDepth, h);
            var surfaces = new List<Entity>();
            int empty = 0;
            long points = 0, triangles = 0;
            foreach (var (vertices, faces) in meshes)
            {
                if (faces.Count == 0) { empty++; continue; }
                var surface = new SurfaceEntity { Tag = tag };
                surface.ShareMesh(vertices, faces);
                surfaces.Add(surface);
                points += vertices.Count;
                triangles += faces.Count / 3;
            }
            if (empty > 0)
                ctx.Log(t.F("{0}: {1} shape(s) are too small for the grid spacing and got no surface.",
                            "{0}: {1} Form(en) sind für den Rasterabstand zu klein und erhielten keine Fläche.", t.Name, empty));
            if (surfaces.Count == 0) return;

            ctx.AddEntities(t.Pick("Shape surface", "Formfläche"), surfaces);
            ctx.Log(t.F("{0}: {1} surface(s) created, {2:N0} points, {3:N0} triangles ({4:F1} s).",
                        "{0}: {1} Fläche(n) erzeugt, {2:N0} Punkte, {3:N0} Dreiecke ({4:F1} s).",
                        t.Name, surfaces.Count, points, triangles, watch.Elapsed.TotalSeconds));
        }

        private static bool IsBorderTag(string? tag)
        {
            var s = tag?.Trim();
            return string.Equals(s, "B", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(s, "G", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Preview beside the values: the cross-section of the surface. To the right is the distance from the border,
        /// up is Z; the short flat piece on the left is the drawing at Z = 0 outside the shape.
        /// </summary>
        private static IEnumerable<Path2>? Preview()
        {
            var v = Last;
            if (!(v.MaxDepth > 0)) return null;
            if (v.Profile != SurfaceProfile.Circular && !(v.SlopeAngle > 0 && v.SlopeAngle < 90)) return null;
            var profile = new DepthProfile(v.Profile, v.MaxDepth, v.SlopeAngle);
            double sign = v.Direction == SurfaceSide.Positive ? 1 : -1;
            double flat = profile.FlatDistance;
            if (!(flat > 0) || double.IsInfinity(flat)) return null;
            double length = Math.Max(1.5 * flat, v.MaxDepth);

            var pts = new List<Vertex> { new(new Point3(-0.2 * length, 0, 0)), new(new Point3(0, 0, 0)) };
            const int steps = 120;
            for (int k = 1; k <= steps; k++)
            {
                // Denser near the border, where the circular profile turns fastest.
                double u = (double)k / steps;
                double x = length * u * u;
                pts.Add(new Vertex(new Point3(x, sign * profile.Depth(x), 0)));
            }
            return [new Path2(pts, false)];
        }
    }

    /// <summary>A shape: its closed outlines, flattened to polygons, in drawing coordinates.</summary>
    internal sealed class Shape
    {
        /// <summary>
        /// All outlines of the object: for a region its outer outline and its holes, for text every letter outline.
        /// The inside test uses the even-odd rule, so points in a hole are outside the shape; the depth is measured
        /// from the nearest of all outlines, so the surface rises to Z = 0 at the edge of a hole as at the outer edge.
        /// </summary>
        public required IReadOnlyList<(double X, double Y)>[] Polygons { get; init; }
        public required Box Bounds { get; init; }

        public long EstimateNodes(double h) => DistanceField.EstimateNodes(Bounds.MinX, Bounds.MinY, Bounds.MaxX, Bounds.MaxY, h);

        public static Shape? From(Entity entity)
        {
            var polygons = new List<IReadOnlyList<(double X, double Y)>>();
            foreach (var path in entity.ToPaths())
            {
                if (!path.Closed || path.Vertices.Count == 0) continue;
                var pts = new List<(double X, double Y)>();
                foreach (Point2 p in path.Flatten())
                {
                    if (pts.Count == 0 || Math.Abs(pts[^1].X - p.X) > 1e-9 || Math.Abs(pts[^1].Y - p.Y) > 1e-9)
                        pts.Add((p.X, p.Y));
                }
                if (pts.Count > 1 && Math.Abs(pts[^1].X - pts[0].X) <= 1e-9 && Math.Abs(pts[^1].Y - pts[0].Y) <= 1e-9)
                    pts.RemoveAt(pts.Count - 1);
                if (pts.Count >= 3) polygons.Add(pts);
            }
            if (polygons.Count == 0) return null;

            var all = polygons.SelectMany(p => p).ToList();
            return new Shape
            {
                Polygons = polygons.ToArray(),
                Bounds = new Box(all.Min(p => p.X), all.Min(p => p.Y), all.Max(p => p.X), all.Max(p => p.Y)),
            };
        }
    }

    internal readonly record struct Box(double MinX, double MinY, double MaxX, double MaxY)
    {
        public bool Contains(Box b) => b.MinX >= MinX && b.MinY >= MinY && b.MaxX <= MaxX && b.MaxY <= MaxY;
    }

    /// <summary>English or German text, as BamCam's user interface language.</summary>
    internal sealed class Texts(bool german)
    {
        public string Name => Pick("Shape Surface", "Formfläche");

        public string Pick(string english, string deutsch) => german ? deutsch : english;

        public string F(string english, string deutsch, params object[] args) =>
            string.Format(german ? CultureInfo.GetCultureInfo("de-DE") : CultureInfo.GetCultureInfo("en-US"), Pick(english, deutsch), args);
    }
}
