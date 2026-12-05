using BamCam.App.Drawing;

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
}
