using BamCam.Core.Cad;
using BamCam.Core.Geometry;

namespace BamCam.Tests;

/// <summary>Draw ▸ Surface ▸ Extrude Solid with rounded edges at the top and the bottom.</summary>
public class ExtrudeEdgeRadiusTests
{
    private static Path2 Rect(double x0, double y0, double x1, double y1) =>
        Path2.FromPoints([new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)], closed: true);

    [Fact]
    public void The_top_edges_of_a_block_are_rounded()
    {
        // A block 20 x 20 x 10 with radius 2 at the top: the top face 16 x 16, the walls straight up to 8.
        var body = SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 20, 20)], 10, 2, 0, out var error);
        Assert.Null(error);
        RevolveSolidTests.AssertClosed(body!);
        var top = body!.Vertices.Where(p => Math.Abs(p.Z - 10) < 1e-9).ToList();
        Assert.Equal(2, top.Min(p => p.X), 6);
        Assert.Equal(18, top.Max(p => p.X), 6);
        Assert.Equal(0, body.Vertices.Min(p => p.X), 6);
        Assert.Equal(10, body.Vertices.Max(p => p.Z), 9);
        // Each of the four edges loses (1 − π/4) r² of its section along its length (the corners a little less).
        var full = 20 * 20 * 10.0;
        var loss = 80 * (1 - Math.PI / 4) * 4;
        Assert.InRange(RevolveSolidTests.Volume(body), full - loss * 1.05, full - loss * 0.85);
    }

    [Fact]
    public void Top_and_bottom_with_a_hole_stay_closed()
    {
        // A plate with a round hole, rounded 1 at the top and 0.5 at the bottom: the hole's edges are rounded too.
        var hole = Path2.FromPoints(Enumerable.Range(0, 64).Select(k => new Point2(15 + 4 * Math.Cos(-2 * Math.PI * k / 64), 10 + 4 * Math.Sin(-2 * Math.PI * k / 64))), closed: true);
        var body = SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 30, 20), hole], 5, 1, 0.5, out var error);
        Assert.Null(error);
        RevolveSolidTests.AssertClosed(body!);
        var volume = RevolveSolidTests.Volume(body!);
        Assert.True(volume > 0);
        Assert.True(volume < (30 * 20 - Math.PI * 16) * 5);
        // At the top the hole is wider by the radius.
        var top = body!.Vertices.Where(p => Math.Abs(p.Z - 5) < 1e-9 && Math.Abs(p.X - 15) < 6 && Math.Abs(p.Y - 10) < 6).ToList();
        Assert.Equal(5, top.Min(p => Point2.Distance(p.XY, new Point2(15, 10))), 1);
    }

    [Fact]
    public void Without_radius_it_is_the_plain_solid()
    {
        var plain = SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 20, 20)], 10);
        var same = SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 20, 20)], 10, 0, 0, out _);
        Assert.Equal(plain.Faces.Count, same!.Faces.Count);
        Assert.Equal(4000, RevolveSolidTests.Volume(same), 6);
    }

    [Fact]
    public void Radii_that_do_not_fit_give_a_reason()
    {
        // Higher than the body.
        Assert.Null(SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 20, 20)], 3, 2, 2, out var error));
        Assert.False(string.IsNullOrEmpty(error));
        // A strip 3 wide with radius 2 at the top: it would close.
        Assert.Null(SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 3, 40)], 10, 2, 0, out error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}
