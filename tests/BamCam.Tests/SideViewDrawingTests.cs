using BamCam.App.Drawing;
using BamCam.Core.Geometry;

namespace BamCam.Tests;

/// <summary>Drawing tools draw in the XY plane: a view that sees it edge-on (XZ, YZ) cannot give points in it.</summary>
public class SideViewDrawingTests
{
    [Theory]
    [InlineData(0, 0, false)]                // top view
    [InlineData(0.6, -0.9, false)]           // isometric
    [InlineData(0, Math.PI / 2, true)]       // front view (XZ)
    [InlineData(Math.PI / 2, Math.PI / 2, true)] // side view (YZ)
    [InlineData(0, Math.PI / 2 - 0.2, false)] // tilted 79°: still usable
    public void The_xy_plane_is_seen_edge_on_only_in_side_views(double yaw, double pitch, bool edgeOn)
    {
        var view = new ViewTransform();
        view.SetRotation(yaw, pitch);
        Assert.Equal(edgeOn, view.SeesXYEdgeOn);
    }

    /// <summary>
    /// Cut widths in the top view only: the slightest rotation must not hide them, as it once did (cnc-aus-holz.at forum).
    /// </summary>
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(0.002, 0.002, true)]      // a tenth of a degree
    [InlineData(2.5, 0, true)]            // turned about Z
    [InlineData(-1, 0.16, true)]          // tilted 9°
    [InlineData(0, 0.21, false)]          // 12°
    [InlineData(0.6, -0.9, false)]        // isometric
    [InlineData(0, Math.PI / 2, false)]   // front view
    [InlineData(0, Math.PI, false)]       // from below
    public void Nearly_from_above_counts_as_the_top_view(double yaw, double pitch, bool near)
    {
        var view = new ViewTransform();
        view.SetRotation(yaw, pitch);
        Assert.Equal(near, view.IsNearTopView);
    }

    /// <summary>Cut widths are drawn through this matrix: it must match the view, also turned a little about Z (forum).</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.01, 0)]
    [InlineData(0.6, -0.9)]
    [InlineData(-2.5, 2.4)] // from below
    public void The_plane_matrix_maps_the_xy_plane_like_the_view(double yaw, double pitch)
    {
        var view = new ViewTransform { Scale = 3, Pan = new Avalonia.Point(40, 70) };
        view.SetRotation(yaw, pitch);
        foreach (var p in new[] { new Point2(0, 0), new Point2(12, -5), new Point2(-7, 30) })
        {
            var expected = view.ToScreen(p);
            var actual = new Avalonia.Point(p.X, p.Y).Transform(view.PlaneMatrix());
            Assert.Equal(expected.X, actual.X, 9);
            Assert.Equal(expected.Y, actual.Y, 9);
        }
    }

    [Theory]
    [InlineData(0, Math.PI / 2)]
    [InlineData(Math.PI / 2, -Math.PI / 2)]
    public void The_plane_matrix_can_be_inverted_in_side_views_too(double yaw, double pitch)
    {
        var view = new ViewTransform();
        view.SetRotation(yaw, pitch);
        Assert.True(view.PlaneMatrix().HasInverse);
    }
}
