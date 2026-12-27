using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Dxf;

namespace BamCam.Tests;

/// <summary>
/// Objects of a DXF file with an extrusion direction (210, 220, 230), whose coordinates are in their own axes (reported in
/// the cnc-aus-holz.at forum: circles drawn from below in Rhino came out on the other side of X 0).
/// </summary>
public class DxfExtrusionTests
{
    private static readonly string[] Below = ["210", "0", "220", "0", "230", "-1"];

    private static CadDocument Read(string[] entities, string[]? blocks = null) => new DxfReader().Read(
    [
        "0", "SECTION", "2", "BLOCKS", .. blocks ?? [], "0", "ENDSEC",
        "0", "SECTION", "2", "ENTITIES", .. entities, "0", "ENDSEC", "0", "EOF",
    ]);

    private static T One<T>(params string[] entity) where T : Entity => Assert.IsType<T>(Read(entity).AllEntities().Single());

    private static void Same(Point3 expected, Point3 actual) => Assert.True(Point3.Distance(expected, actual) < 1e-9, $"{actual} instead of {expected}");

    private static void Box(BoundingBox b, double x0, double y0, double z0, double x1, double y1, double z1)
    {
        foreach (var (expected, actual) in new[] { (x0, b.Min.X), (y0, b.Min.Y), (z0, b.Min.Z), (x1, b.Max.X), (y1, b.Max.Y), (z1, b.Max.Z) })
            Assert.Equal(expected, actual, 0.002);
    }

    [Fact]
    public void A_circle_from_below_is_a_flat_circle_at_its_place()
    {
        var c = One<CircleEntity>(["0", "CIRCLE", "8", "0", "10", "109", "20", "-70", "30", "3", "40", "1.6", .. Below]);
        Same(new Point3(-109, -70, -3), c.Center);
        Assert.Equal(3.2, c.Diameter, 9);
        Assert.True(c.Transform.IsIdentity);
        // The usual direction, given as such, changes nothing.
        Same(new Point3(109, -70, 0), One<CircleEntity>("0", "CIRCLE", "8", "0", "10", "109", "20", "-70", "30", "0", "40", "1.6", "210", "0", "220", "0", "230", "1").Center);
    }

    [Fact]
    public void An_arc_from_below_keeps_its_shape()
    {
        // From 0 to 90 degrees about (10, 20): in the drawing from (-15, 20) to (-10, 25).
        var path = One<ArcEntity>(["0", "ARC", "8", "0", "10", "10", "20", "20", "30", "0", "40", "5", "50", "0", "51", "90", .. Below]).ToPaths().Single();
        Same(new Point3(-15, 20, 0), path.StartPoint);
        Same(new Point3(-10, 25, 0), path.Vertices[^1].Point);
        Box(One<ArcEntity>(["0", "ARC", "8", "0", "10", "10", "20", "20", "30", "0", "40", "5", "50", "0", "51", "90", .. Below]).Bounds(), -15, 20, 0, -10, 25, 0);
    }

    [Fact]
    public void Polylines_from_below_are_mirrored_with_their_arcs()
    {
        // A line from (0, 0) to (20, 0) and a half circle back to the left side at (20, 10).
        string[] light = ["0", "LWPOLYLINE", "8", "0", "90", "3", "70", "0", "10", "0", "20", "0", "10", "20", "20", "0", "42", "1", "10", "20", "20", "10", .. Below];
        Box(One<PolylineEntity>(light).Bounds(), -25, 0, 0, 0, 10, 0);
        string[] Old(string flags) =>
        [
            "0", "POLYLINE", "8", "0", "66", "1", "70", flags, .. Below,
            "0", "VERTEX", "8", "0", "10", "0", "20", "0", "30", "0", "0", "VERTEX", "8", "0", "10", "20", "20", "5", "30", "0", "0", "SEQEND",
        ];
        Box(One<PolylineEntity>(Old("0")).Bounds(), -20, 0, 0, 0, 5, 0);
        // A polyline in space is in the axes of the drawing, as a line is.
        Box(One<PolylineEntity>(Old("8")).Bounds(), 0, 0, 0, 20, 5, 0);
        Box(One<LineEntity>(["0", "LINE", "8", "0", "10", "0", "20", "0", "30", "0", "11", "20", "21", "5", "31", "0", .. Below]).Bounds(), 0, 0, 0, 20, 5, 0);
    }

    [Fact]
    public void Half_an_ellipse_from_below_is_on_the_other_side()
    {
        string[] half = ["0", "ELLIPSE", "8", "0", "10", "0", "20", "0", "30", "0", "11", "10", "21", "0", "31", "0", "40", "0.5", "41", "0", "42", "3.141592653589793"];
        Box(One<PolylineEntity>(half).Bounds(), -10, 0, 0, 10, 5, 0);
        Box(One<PolylineEntity>([.. half, .. Below]).Bounds(), -10, -5, 0, 10, 0, 0);
    }

    [Fact]
    public void A_block_put_in_from_below_goes_with_its_insertion_point()
    {
        string[] block = ["0", "BLOCK", "8", "0", "2", "Hole", "70", "0", "10", "0", "20", "0", "30", "0",
            "0", "CIRCLE", "8", "0", "10", "5", "20", "1", "30", "0", "40", "2", "0", "ENDBLK"];
        var c = Assert.IsType<CircleEntity>(Read(["0", "INSERT", "8", "0", "2", "Hole", "10", "100", "20", "50", "30", "0", .. Below], block).AllEntities().Single());
        Same(new Point3(-105, 51, 0), c.Center);
        Assert.True(c.Transform.IsIdentity);
    }

    [Fact]
    public void A_circle_facing_X_stands_upright()
    {
        // Its axes by the rule of the format: X along Y, Y along Z.
        var c = One<CircleEntity>("0", "CIRCLE", "8", "0", "10", "3", "20", "4", "30", "7", "40", "2", "210", "1", "220", "0", "230", "0");
        Box(c.Bounds(), 7, 1, 2, 7, 5, 6);
        Assert.Equal(4, c.Diameter, 9);
    }
}
