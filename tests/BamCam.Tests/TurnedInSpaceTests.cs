using BamCam.App.Controls;
using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;
using BamCam.IO.Dxf;

namespace BamCam.Tests;

/// <summary>
/// Circles and arcs turned out of the XY plane keep their values and a matrix beside them, as in CamBam (reported in the
/// cnc-aus-holz.at forum).
/// </summary>
public class TurnedInSpaceTests
{
    private static Matrix4 About(char axis, double degrees) => Matrix4.Rotation(axis, degrees, Point3.Zero);

    private static void Box(BoundingBox b, double x0, double x1, double y0, double y1, double z0, double z1)
    {
        foreach (var (expected, actual) in new[] { (x0, b.Min.X), (x1, b.Max.X), (y0, b.Min.Y), (y1, b.Max.Y), (z0, b.Min.Z), (z1, b.Max.Z) })
            Assert.InRange(actual, expected - 0.002, expected + 0.002);
    }

    private static PolylineEntity Slot() => new(new Path2(
        [new Vertex(new Point3(0, 0, 0)), new Vertex(new Point3(20, 0, 0), 1), new Vertex(new Point3(20, 10, 0)), new Vertex(new Point3(0, 10, 0), 1)], true));

    [Fact]
    public void A_circle_turned_about_X_stands_upright_and_stays_a_circle()
    {
        var c = new CircleEntity { Center = new Point3(5, 0, 0), Diameter = 20 };
        c.ApplyTransform(About('X', 90));
        Assert.Equal(20, c.Diameter);
        Box(c.Bounds(), -5, 15, 0, 0, -10, 10);
        // Every point is on the circle in space.
        Assert.All(c.ToPaths().Single().Vertices, v => Assert.Equal(10, Point3.Distance(v.Point, new Point3(5, 0, 0)), 9));
        Assert.Equal("X 90°, Y 0°, Z 0°", c.TurnedInSpace);
        // Moved, it goes along; turned back, it is a plain circle again.
        c.ApplyTransform(Matrix4.Translation(0, 0, 7));
        Box(c.Bounds(), -5, 15, 0, 0, -3, 17);
        c.ApplyTransform(Matrix4.Translation(0, 0, -7) * About('X', -90));
        Assert.True(c.Transform.IsIdentity);
        Assert.Equal(20, c.Diameter, 9);
        Assert.Equal("", c.TurnedInSpace);
        Assert.True(c.ToPaths().Single().HasArcs);
    }

    [Fact]
    public void Arcs_polylines_rounded_rectangles_and_regions_turn_too()
    {
        var arc = new ArcEntity { Radius = 10, StartAngle = 0, Sweep = 180 };
        arc.ApplyTransform(About('X', 90));
        Box(arc.Bounds(), -10, 10, 0, 0, 0, 10);
        Assert.Equal(180, arc.Sweep);

        var slot = Slot();
        slot.ApplyTransform(About('X', 90));
        Box(slot.Bounds(), -5, 25, 0, 0, 0, 10);
        Assert.Equal(4, slot.Points.Count);

        var rect = new RectEntity { Width = 20, Height = 10, CornerRadius = 2 };
        rect.ApplyTransform(About('Y', -90));
        Box(rect.Bounds(), 0, 0, 0, 10, 0, 20);

        var region = new RegionEntity { Outer = Slot() };
        region.Holes.Add(new PolylineEntity(new CircleEntity { Center = new Point3(10, 5, 0), Diameter = 4 }.ToPaths().Single()));
        region.ApplyTransform(About('X', 90));
        Box(region.Bounds(), -5, 25, 0, 0, 0, 10);
        region.ApplyTransform(About('X', -90));
        Assert.Equal(4, region.Outer.Points.Count);
    }

    [Fact]
    public void The_bounds_of_a_circle_above_the_plane_lie_at_its_height()
    {
        // They reached down to 0, and a turn about the centre of the selection went round a point below the circle.
        var c = new CircleEntity { Center = new Point3(1, 2, 7), Diameter = 20 };
        Box(c.Bounds(), -9, 11, -8, 12, 7, 7);
        c.ApplyTransform(Matrix4.Rotation('X', 90, c.Bounds().Center));
        Box(c.Bounds(), -9, 11, 2, 2, -3, 17);
    }

    [Fact]
    public void A_circle_scaled_unevenly_is_an_ellipse()
    {
        var c = new CircleEntity { Diameter = 20 };
        c.ApplyTransform(Matrix4.Scale(2, 1, 1));
        Box(c.Bounds(), -20, 20, -10, 10, 0, 0);
        Assert.Equal("X 0°, Y 0°, Z 0°; 2 × 1 × 1", c.TurnedInSpace);
    }

    [Fact]
    public void Quarter_turns_with_the_rounding_of_a_file_keep_the_arcs()
    {
        // As CamBam writes them, with single precision.
        var quarter = Matrix4.FromArray([-4.37113882867379E-08, -1, 0, 0, 1, -4.37113882867379E-08, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]);
        var half = Matrix4.FromArray([-1, 0, 8.74227765734759E-08, 0, 0, 1, 0, 0, -8.74227765734759E-08, 0, -1, 0, 0, 0, 0, 1]);
        foreach (var m in new[] { quarter, half })
            Assert.True(new CircleEntity { Diameter = 20, Transform = m }.ToPaths().Single().HasArcs);
    }

    [Fact]
    public void The_turn_is_kept_in_the_file()
    {
        var doc = CadDocument.CreateNew();
        doc.AddEntity(new CircleEntity { Diameter = 20 }).ApplyTransform(About('X', 90));
        doc.AddEntity(new ArcEntity { Radius = 10, Sweep = 180 }).ApplyTransform(About('X', 90));
        doc.AddEntity(Slot()).ApplyTransform(About('X', 90));
        var back = CbReader.Parse(CbWriter.ToString(doc)).AllEntities().ToList();
        Assert.Equal(20, Assert.IsType<CircleEntity>(back[0]).Diameter);
        Box(back[0].Bounds(), -10, 10, 0, 0, -10, 10);
        Assert.Equal(10, Assert.IsType<ArcEntity>(back[1]).Radius);
        Box(back[1].Bounds(), -10, 10, 0, 0, 0, 10);
        Box(back[2].Bounds(), -5, 25, 0, 0, 0, 10);
    }

    [Theory]
    [InlineData(DxfVersion.R12)]
    [InlineData(DxfVersion.R2000)]
    public void A_DXF_file_has_it_as_lines_in_space(DxfVersion version)
    {
        var doc = CadDocument.CreateNew();
        doc.AddEntity(new CircleEntity { Diameter = 20 }).ApplyTransform(About('X', 90));
        var path = Path.Combine(Path.GetTempPath(), $"bamcam-turned-{Guid.NewGuid():N}.dxf");
        try
        {
            DxfWriter.Save(doc, path, version: version);
            Box(CadOps.Bounds(DxfReader.Load(path, out _, out _).AllEntities()), -10, 10, 0, 0, -10, 10);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Exploded_it_gives_arcs_turned_the_same_way()
    {
        var slot = Slot();
        slot.ApplyTransform(About('X', 90));
        var parts = CadOps.Explode(slot);
        Assert.Equal(4, parts.Count);
        Assert.Equal(2, parts.OfType<ArcEntity>().Count());
        Box(CadOps.Bounds(parts), -5, 25, 0, 0, 0, 10);
        Assert.Equal(4, slot.Points.Count);
    }

    [Fact]
    public void Snapping_finds_the_centre_and_the_drawn_corners_only()
    {
        var c = new CircleEntity { Center = new Point3(5, 3, 0), Diameter = 20 };
        c.ApplyTransform(Matrix4.Rotation('X', 30, new Point3(5, 3, 0)));
        var snap = Assert.Single(ObjectSnap.Points(c, SnapKinds.All));
        Assert.Equal(new Point2(5, 3), new Point2(Math.Round(snap.Point.X, 9), Math.Round(snap.Point.Y, 9)));
        var slot = Slot();
        slot.ApplyTransform(About('X', 30));
        Assert.Equal(4, ObjectSnap.Points(slot, SnapKinds.All).Count());
    }

    [Fact]
    public void The_properties_show_the_turn_only_when_there_is_one()
    {
        var c = new CircleEntity { Diameter = 20 };
        var grid = new PropertyGrid { SelectedObject = c };
        Assert.False(grid.HasRowForDiagnostics(nameof(Entity.TurnedInSpace)));
        c.ApplyTransform(About('X', 90));
        grid.Refresh();
        Assert.True(grid.HasRowForDiagnostics(nameof(Entity.TurnedInSpace)));
        // The diameter can still be changed.
        Assert.True(grid.SetForDiagnostics("Diameter", "30"));
        Box(c.Bounds(), -15, 15, 0, 0, -15, 15);
    }

    [Fact]
    public void A_profile_runs_round_the_ellipse_seen_from_above()
    {
        var doc = CadDocument.CreateNew();
        var c = doc.AddEntity(new CircleEntity { Diameter = 40 });
        c.ApplyTransform(About('X', 60));
        var op = new ProfileOp { Name = "p" };
        op.PrimitiveIds.Add(c.Id);
        op.ToolDiameter.Set(2);
        op.TargetDepth.Set(-1);
        op.DepthIncrement.Set(1);
        doc.ActivePart.Operations.Add(op);
        // Along the whole way: the arcs fitted to the ellipse have their highest point between their ends.
        var cut = ToolpathGenerator.Generate(doc, op).DisplaySegments(0.001).Where(s => s.Kind != MoveKind.Rapid).ToList();
        Assert.NotEmpty(cut);
        // Half axes 20 and 20·cos 60° = 10, the tool radius outside.
        Assert.InRange(cut.Max(s => s.To.X), 20.98, 21.02);
        Assert.InRange(cut.Max(s => s.To.Y), 10.98, 11.02);

        // Standing upright it has no area: no crash, whatever comes out.
        c.ApplyTransform(About('X', 30));
        ToolpathGenerator.Generate(doc, op);
    }
}
