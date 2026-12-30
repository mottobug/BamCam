using Avalonia;
using Avalonia.Input;
using BamCam.App.Drawing;
using BamCam.App.Services;
using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Draw ▸ Dimension: dimensions placed in the drawing that follow their objects.</summary>
public class PlacedDimensionTests
{
    private sealed class Host : IToolHost
    {
        public DocumentSession Session { get; } = new(new CadDocument());
        public ViewTransform View { get; } = new() { Scale = 4 };
        public string? Prompt { get; private set; }
        public bool Ended { get; private set; }
        public Point2 Snap(Point2 world, Point screen) => world;
        public void Invalidate() { }
        public void SetPrompt(string? text) => Prompt = text;
        public void EndTool() => Ended = true;
        public IReadOnlyList<Entity> HitTest(Point screen, double pixelTolerance = 5) =>
            Session.Document.AllEntities().Where(e => e.ToPaths().Any(p => p.SegmentCount > 0 && p.DistanceTo(View.ToWorld(screen)) <= View.ToWorldLength(pixelTolerance))).ToList();
        public IReadOnlyList<Entity> WindowSelect(Point a, Point b, bool crossing) => [];
    }

    private static readonly PointerPointProperties Left = new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);

    /// <summary>The dimension the clicks give, in drawing coordinates.</summary>
    private static (DrawingDimension Dimension, CadDocument Doc) Place(Entity[] entities, params (double X, double Y)[] clicks)
    {
        var host = new Host();
        foreach (var e in entities) host.Session.Document.AddEntity(e);
        var tool = new DimensionTool();
        tool.Attach(host);
        foreach (var (x, y) in clicks) tool.PointerPressed(host.View.ToScreen(new Point2(x, y)), new Point2(x, y), Left, KeyModifiers.None);
        return (Assert.Single(host.Session.Document.Dimensions), host.Session.Document);
    }

    private static RectEntity Rect() => RectEntity.FromCorners(new(0, 0), new(80, 50));

    private static CircleEntity Circle(double x, double y, double d) => new() { Center = new Point3(x, y, 0), Diameter = d };

    [Fact]
    public void A_circle_gives_its_diameter_and_an_arc_its_radius()
    {
        var (d, _) = Place([Circle(100, 0, 40)], (114.142, 14.142), (140, 30));
        Assert.Equal((DrawingDimensionKind.Diameter, 40.0), (d.Kind, Math.Round(d.Value, 9)));
        Assert.Equal(new Point2(40, 30), d.Label);

        (d, _) = Place([new RectEntity { Width = 80, Height = 50, CornerRadius = 20 }], (74.142, 44.142), (100, 70));
        Assert.Equal((DrawingDimensionKind.Radius, 20.0), (d.Kind, Math.Round(d.Value, 9)));
    }

    [Fact]
    public void An_edge_gives_its_length_and_with_a_second_one_distance_or_angle()
    {
        var (d, _) = Place([Rect()], (25, 0), (40, -20));
        Assert.Equal((DrawingDimensionKind.Distance, 80.0), (d.Kind, d.Value));
        Assert.Equal(new Point2(0, -20), d.Label);
        // The opposite edge: their distance. One round the corner: the angle.
        (d, _) = Place([Rect()], (25, 0), (25, 50), (-20, 25));
        Assert.Equal((DrawingDimensionKind.ToLine, 50.0), (d.Kind, d.Value));
        (d, _) = Place([Rect()], (25, 0), (0, 15), (10, 10));
        Assert.Equal((DrawingDimensionKind.Angle, 90.0), (d.Kind, Math.Round(d.Value, 9)));
    }

    [Theory]
    [InlineData(40, 90, DrawingDimensionKind.Horizontal, 60)]
    [InlineData(100, 30, DrawingDimensionKind.Vertical, 80)]
    [InlineData(45, 45, DrawingDimensionKind.Distance, 100)]
    public void Two_points_give_the_distance_the_place_of_the_number_asks_for(double x, double y, DrawingDimensionKind kind, double value)
    {
        var (d, _) = Place([Circle(10, 0, 5), Circle(70, 80, 5)], (10, 0), (70, 80), (x, y));
        Assert.Equal((kind, value), (d.Kind, Math.Round(d.Value, 9)));
    }

    [Theory]
    [InlineData(20, 5, 30)]
    [InlineData(-5, 10, 150)]
    public void An_angle_is_the_one_its_number_stands_in(double x, double y, double degrees)
    {
        PolylineEntity Line(double dx, double dy) => new(Path2.FromPoints([new(-40 * dx, -40 * dy), new(40 * dx, 40 * dy)], false));
        var (d, _) = Place([Line(1, 0), Line(Math.Cos(Math.PI / 6), 0.5)], (-25, 0), (22, 22 * Math.Tan(Math.PI / 6)), (x, y));
        Assert.Equal((DrawingDimensionKind.Angle, degrees), (d.Kind, Math.Round(d.Value, 6)));
    }

    [Fact]
    public void Esc_first_drops_what_was_begun_and_then_ends_the_tool()
    {
        var host = new Host();
        host.Session.Document.AddEntity(Rect());
        var tool = new DimensionTool();
        tool.Attach(host);
        tool.PointerPressed(host.View.ToScreen(new Point2(25, 0)), default, Left, KeyModifiers.None);
        tool.KeyDown(Key.Escape, KeyModifiers.None);
        Assert.False(host.Ended);
        Assert.Empty(host.Session.Document.Dimensions);
        tool.KeyDown(Key.Escape, KeyModifiers.None);
        Assert.True(host.Ended);
    }

    // ------------------------------------------------------------------ following the objects

    [Fact]
    public void It_follows_when_the_object_is_moved_or_changed()
    {
        var (d, doc) = Place([Rect()], (25, 0), (40, -20));
        var rect = (RectEntity)doc.AllEntities().Single();
        rect.ApplyTransform(Matrix4.Translation(100, 7));
        doc.NotifyChanged();
        Assert.Equal(new Point2(100, 7), d.Anchors[0].At);
        rect.Width = 95;
        doc.NotifyChanged();
        Assert.Equal(95, d.Value, 9);
        Assert.False(d.Lost);

        var (dia, doc2) = Place([Circle(0, 0, 40)], (14.142, 14.142), (40, 30));
        ((CircleEntity)doc2.AllEntities().Single()).Diameter = 25;
        doc2.NotifyChanged();
        Assert.Equal(25, dia.Value, 9);
    }

    [Fact]
    public void Converted_or_with_more_corners_the_point_is_found_again()
    {
        var (d, doc) = Place([Rect()], (25, 0), (40, -20));
        var rect = doc.AllEntities().Single();
        var line = CadOps.ToPolylines(rect).Single();
        doc.RemoveEntity(rect);
        doc.AddEntity(line);
        doc.NotifyChanged();
        Assert.False(d.Lost);
        Assert.All(d.Anchors, a => Assert.Equal(line.Id, a.Entity));
        // A corner more before the others: the keys move on, the dimension must not.
        line.Points.Insert(1, new Vertex(new Point3(30, 0, 0)));
        doc.NotifyChanged();
        Assert.Equal(80, d.Value, 9);
        line.Points[2] = new Vertex(new Point3(90, 0, 0));
        doc.NotifyChanged();
        Assert.Equal(90, d.Value, 9);
    }

    [Fact]
    public void Deleting_an_object_deletes_its_dimensions_and_leaves_the_others()
    {
        // Issue 70: they stayed as "? 80" and had to be deleted one by one.
        var (between, doc) = Place([Rect(), Circle(200, 0, 25)], (80, 0), (200, 0), (140, -30));
        var rect = doc.AllEntities().OfType<RectEntity>().Single();
        var circle = doc.AllEntities().OfType<CircleEntity>().Single();
        DrawingDimension Dimension(Entity e, DrawingDimensionKind kind, params string[] keys)
        {
            var d = new DrawingDimension { Kind = kind };
            d.Anchors.AddRange(keys.Select(k => DimensionAnchor.To(e, DimensionAnchor.PointsOf(e).First(p => p.Key == k))));
            doc.Dimensions.Add(d);
            return d;
        }
        Dimension(rect, DrawingDimensionKind.Distance, "v0", "v1");
        var diameter = Dimension(circle, DrawingDimensionKind.Diameter, "c0");
        // One that lost its object some other way, before: it is not this deletion's business.
        var old = Dimension(circle, DrawingDimensionKind.Diameter, "c0");
        old.Anchors[0].Entity = 999;
        old.Anchors[0].At = new Point2(-500, -500);
        doc.NotifyChanged();
        Assert.True(old.Lost);
        Assert.False(between.Lost);

        doc.DeleteWithDimensions(() => doc.RemoveEntity(rect));

        Assert.Equal([diameter, old], doc.Dimensions);
    }

    [Fact]
    public void Deleting_a_layer_deletes_the_dimensions_of_its_objects()
    {
        var (_, doc) = Place([Rect()], (25, 0), (40, -20));
        doc.Layers.Add(new Layer("Other"));
        doc.DeleteWithDimensions(() => doc.Layers.RemoveAt(0));
        Assert.Empty(doc.Dimensions);
    }

    [Fact]
    public void Deleted_with_an_equal_object_in_its_place_the_dimension_holds_on_to_that()
    {
        var (d, doc) = Place([Rect(), Rect()], (25, 0), (40, -20));
        var held = doc.AllEntities().Single(e => e.Id == d.Anchors[0].Entity);
        doc.DeleteWithDimensions(() => doc.RemoveEntity(held));
        Assert.Same(d, Assert.Single(doc.Dimensions));
        Assert.False(d.Lost);
        Assert.Equal(80, d.Value, 9);
    }

    [Fact]
    public void Undo_brings_the_object_and_its_dimension_back_in_one_step()
    {
        var (_, doc) = Place([Rect()], (25, 0), (40, -20));
        var meshes = new CbMeshStore();
        var session = new DocumentSession(doc) { Snapshot = d => CbWriter.ToSnapshot(d, meshes), Restore = t => CbReader.FromSnapshot(t, meshes) };
        session.Execute("Delete", () => session.Document.DeleteWithDimensions(() => session.Document.RemoveEntity(session.Document.AllEntities().Single())));
        Assert.Empty(session.Document.Dimensions);
        session.Undo();
        Assert.Single(session.Document.AllEntities());
        Assert.Equal(80, Assert.Single(session.Document.Dimensions).Value, 6);
        Assert.False(session.Document.Dimensions[0].Lost);
    }

    [Fact]
    public void Without_its_object_it_stays_where_it_was_and_is_marked()
    {
        var (d, doc) = Place([Rect()], (25, 0), (40, -20));
        doc.RemoveEntity(doc.AllEntities().Single());
        doc.NotifyChanged();
        Assert.True(d.Lost);
        Assert.Equal(80, d.Value, 9);
        // Not printed, as its value may be wrong; the print window says so.
        doc.AddEntity(Circle(500, 500, 10));
        using var job = PdfPrint.Prepare(doc, new Dictionary<MachineOp, Toolpath>(), new PrintOptions());
        Assert.Equal(1, job.LostDimensions);
    }

    [Fact]
    public void It_is_kept_in_the_file_and_undone()
    {
        var (d, doc) = Place([Rect(), Circle(20, 20, 8)], (20, 20), (0, 15), (10, 35));
        Assert.Equal((DrawingDimensionKind.ToLine, 20.0), (d.Kind, d.Value));
        var xml = CbWriter.ToString(doc);
        var again = CbReader.Parse(xml);
        var back = Assert.Single(again.Dimensions);
        Assert.Equal((d.Kind, d.Value, d.Label), (back.Kind, back.Value, back.Label));
        Assert.Empty(again.Extensions);
        // Still held by the objects of the new document.
        again.AllEntities().OfType<CircleEntity>().Single().Center = new Point3(33, 20, 0);
        again.NotifyChanged();
        Assert.Equal(33, back.Value, 9);
        // Broken data does not stop a drawing from opening.
        Assert.Empty(CbReader.Parse(xml.Replace("kind=\"ToLine\"", "kind=\"Nonsense\"")).Dimensions);

        var session = new DocumentSession(CadDocument.CreateNew()) { Snapshot = CbWriter.ToString, Restore = CbReader.Parse };
        session.Document.AddEntity(Rect());
        session.Execute("Dimension", () => session.Document.Dimensions.Add(new DrawingDimension { Kind = DrawingDimensionKind.Distance, Anchors = { new(), new() } }));
        session.Undo();
        Assert.Empty(session.Document.Dimensions);
        session.Redo();
        Assert.Single(session.Document.Dimensions);
    }

    [Fact]
    public void It_is_printed_only_with_its_object_and_when_wanted()
    {
        var (_, doc) = Place([Rect(), Circle(40, 30, 10)], (25, 0), (40, -20));
        string[] Printed(bool placed)
        {
            var o = new PrintOptions { PlacedDimensions = placed };
            using var job = PdfPrint.Prepare(doc, new Dictionary<MachineOp, Toolpath>(), o);
            return [$"{job.Layout.Scale:0.000}"];
        }
        // The number below the part takes room on the page.
        Assert.NotEqual(Printed(true), Printed(false));
        var paper = new DimensionPaper(1, 3, 2, t => t.Length * 1.8);
        Assert.Equal("80", Assert.Single(DrawingDimensions.Create(doc.AllEntities().ToList(), Point2.Zero, true, false, paper, doc.Dimensions).Texts).Text);
        doc.AllEntities().First().Hidden = true;
        Assert.Equal(Printed(false), Printed(true));
    }

    [Fact]
    public void Automatic_dimensions_do_not_repeat_a_placed_diameter()
    {
        var (_, doc) = Place([Circle(0, 0, 40), Circle(100, 0, 12), Circle(200, 0, 12)], (14.142, 14.142), (40, 30));
        var paper = new DimensionPaper(1, 3, 2, t => t.Length * 1.8);
        string[] Texts() => DrawingDimensions.Create(doc.AllEntities().ToList(), Point2.Zero, true, true, paper, doc.Dimensions).Texts.Select(t => t.Text).ToArray();
        Assert.Single(Texts(), t => t == "Ø 40");
        Assert.Contains("2× Ø 12", Texts());
        // One of two dimensioned by hand: the number of both is still worth having.
        doc.Dimensions.Add(new DrawingDimension { Kind = DrawingDimensionKind.Diameter, Anchors = { DimensionAnchor.To(doc.AllEntities().ElementAt(1), DimensionAnchor.PointsOf(doc.AllEntities().ElementAt(1)).Single(p => p.Kind == AnchorKind.Center)) } });
        Assert.Contains("2× Ø 12", Texts());
    }

    [Fact]
    public void The_print_options_are_kept_in_the_settings()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bamcam-{Guid.NewGuid():N}.json");
        try
        {
            var s = new AppSettings();
            s.Print.Paper = PaperSize.A3;
            s.Print.AutomaticDimensions = true;
            s.Print.DecimalPlaces = 1;
            s.Save(path);
            var back = AppSettings.Load(path, out var error);
            Assert.Null(error);
            Assert.Equal((PaperSize.A3, true, 1), (back.Print.Paper, back.Print.AutomaticDimensions, back.Print.DecimalPlaces));
            // Settings of an older version have none.
            File.WriteAllText(path, "{\"Print\":null}");
            Assert.Equal(PaperSize.A4, AppSettings.Load(path, out _).Print.Paper);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
