using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>The flat faces of a mesh, their outlines and turning a body by them (Edit ▸ Surface).</summary>
public class FlatFacesTests
{
    private static Path2 Rect(double x1, double y1, double x2, double y2) =>
        new([new Vertex(new Point3(x1, y1, 0)), new Vertex(new Point3(x2, y1, 0)), new Vertex(new Point3(x2, y2, 0)), new Vertex(new Point3(x1, y2, 0))], true);

    private static Path2 Circle(double x, double y, double d) => new CircleEntity { Center = new Point3(x, y, 0), Diameter = d }.ToPaths().Single();

    /// <summary>A slot 30 long and 10 wide with round ends.</summary>
    private static Path2 Slot(double x, double y) => new([new Vertex(new Point3(x, y, 0)), new Vertex(new Point3(x + 20, y, 0), 1),
        new Vertex(new Point3(x + 20, y + 10, 0)), new Vertex(new Point3(x, y + 10, 0), 1)], true);

    private static List<Entity> Outlines(SurfaceEntity body) => new FlatFaces(MeshOutlines.Triangles([body])).OutlinesUp();

    [Fact]
    public void The_top_of_a_plate_gives_its_outline_with_circle_and_arcs()
    {
        var outlines = Outlines(SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 100, 60), Circle(20, 30, 12), Slot(50, 20)], 8));
        Assert.Equal(3, outlines.Count);
        var circle = Assert.Single(outlines.OfType<CircleEntity>());
        Assert.Equal((20, 30, 12, 8), (circle.Center.X, circle.Center.Y, circle.Diameter, circle.Center.Z), Near);
        var lines = outlines.OfType<PolylineEntity>().OrderBy(p => p.Points.Count(v => v.Bulge != 0)).ToList();
        Assert.Equal(4, lines[0].Points.Count);
        Assert.Equal(6000, Math.Abs(lines[0].LocalPath.SignedArea()), 3);
        Assert.Equal(200 + Math.PI * 25, Math.Abs(lines[1].LocalPath.SignedArea()), 2);
        Assert.Equal(4, lines[1].Points.Count);
        Assert.All(lines.SelectMany(l => l.Points), v => Assert.Equal(8, v.Point.Z, 6));
    }

    private static readonly IEqualityComparer<(double, double, double, double)> Near = EqualityComparer<(double, double, double, double)>.Create(
        (a, b) => Math.Abs(a.Item1 - b.Item1) + Math.Abs(a.Item2 - b.Item2) + Math.Abs(a.Item3 - b.Item3) + Math.Abs(a.Item4 - b.Item4) < 1e-3, _ => 0);

    [Fact]
    public void A_turned_body_gives_the_outlines_of_what_looks_up_now()
    {
        // The plate stood on its edge: first only the narrow side looks up, turned back the face with the hole.
        var plate = SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 100, 60), Circle(20, 30, 12)], 8);
        plate.ApplyTransform(Matrix4.RotationX(Math.PI / 2));
        plate.ApplyTransform(Matrix4.RotationZ(0.4));
        var side = Assert.IsType<PolylineEntity>(Assert.Single(Outlines(plate)));
        Assert.Equal(800, Math.Abs(side.LocalPath.SignedArea()), 3);

        var faces = new FlatFaces(MeshOutlines.Triangles([plate]));
        var big = Enumerable.Range(0, plate.Faces.Count / 3).Select(faces.FaceOf).MaxBy(f => f.Count)!;
        FlatFaces.TurnUp([plate], faces.NormalOf(big));
        var outlines = Outlines(plate);
        Assert.Equal(2, outlines.Count);
        Assert.Equal(12, Assert.Single(outlines.OfType<CircleEntity>()).Diameter, 3);
        Assert.Equal(6000, Math.Abs(Assert.Single(outlines.OfType<PolylineEntity>()).LocalPath.SignedArea()), 2);
    }

    [Fact]
    public void Turning_keeps_the_place_on_the_table()
    {
        var plate = SurfaceBuilder.ExtrudeSolid([Rect(10, 10, 110, 70)], 8);
        plate.ApplyTransform(Matrix4.Translation(0, 0, 5));
        FlatFaces.TurnUp([plate], new Point3(1, 0, 0));
        var box = plate.Bounds();
        Assert.Equal((60.0, 40.0, 5.0), (Math.Round((box.Min.X + box.Max.X) / 2, 6), Math.Round((box.Min.Y + box.Max.Y) / 2, 6), Math.Round(box.Min.Z, 6)));
        Assert.Equal((8.0, 60.0, 100.0), (Math.Round(box.Width, 6), Math.Round(box.Height, 6), Math.Round(box.Depth, 6)));
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(0, -1, 0)]
    [InlineData(0, 0, -1)]
    [InlineData(0, 0, 1)]
    [InlineData(0.36, -0.48, 0.8)]
    [InlineData(0.36, 0.48, -0.8)]
    public void Any_direction_is_turned_up_without_mirroring(double x, double y, double z)
    {
        var turn = FlatFaces.TurnUp(new Point3(x, y, z));
        var up = turn.Transform(new Point3(x, y, z));
        Assert.Equal((0.0, 0.0, 1.0), (Math.Round(up.X, 9) + 0.0, Math.Round(up.Y, 9) + 0.0, Math.Round(up.Z, 9)));
        var (a, b, c) = (turn.Transform(new Point3(1, 0, 0)), turn.Transform(new Point3(0, 1, 0)), turn.Transform(new Point3(0, 0, 1)));
        Assert.Equal(1, Point3.Dot(Point3.Cross(a, b), c), 9);
    }

    [Fact]
    public void The_uppermost_strip_of_a_lying_cylinder_is_no_flat_face()
    {
        // Drawn in 24 sides, one of them exactly on top.
        var points = Enumerable.Range(0, 24).Select(i => new Vertex((Point2.FromAngle((i + 0.5) * Math.PI / 12, 20)).ToPoint3())).ToList();
        var shaft = SurfaceBuilder.ExtrudeSolid([new Path2(points, true)], 100);
        shaft.ApplyTransform(Matrix4.RotationX(Math.PI / 2));
        Assert.Contains(MeshOutlines.Triangles([shaft]), t => Point3.Cross(t.B - t.A, t.C - t.A).Normalized().Z > 0.99999);
        Assert.Empty(Outlines(shaft));
        // Standing it is a circle.
        shaft.ApplyTransform(Matrix4.RotationX(-Math.PI / 2));
        Assert.Equal(40, Assert.IsType<CircleEntity>(Assert.Single(Outlines(shaft))).Diameter, 6);
    }

    [Fact]
    public void A_flat_top_with_rounded_edges_is_found()
    {
        var body = SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 40, 30)], 10, 3, 0, out var error);
        Assert.Null(error);
        var top = Assert.IsType<PolylineEntity>(Assert.Single(Outlines(body!)));
        Assert.Equal(34 * 24, Math.Abs(top.LocalPath.SignedArea()), 1);
        Assert.Equal(10, top.Points[0].Point.Z, 6);
        var boss = SurfaceBuilder.ExtrudeSolid([Circle(0, 0, 40)], 10, 5, 0, out _);
        Assert.Equal(30, Assert.IsType<CircleEntity>(Assert.Single(Outlines(boss!))).Diameter, 1);
    }

    [Fact]
    public void Polygons_stay_polygons()
    {
        var hexagon = Enumerable.Range(0, 6).Select(i => Point2.FromAngle(i * Math.PI / 3, 10)).ToList();
        var outline = Assert.IsType<PolylineEntity>(FlatFaces.Outline(hexagon, 0));
        Assert.Equal(6, outline.Points.Count);
        Assert.All(outline.Points, p => Assert.Equal(0, p.Bulge));
    }
}
