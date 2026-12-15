using BamCam.Core.Cad;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Rotate about X, Y or Z with a typed angle (reported in the cnc-aus-holz.at forum).</summary>
public class RotateAxisTests
{
    private static void Near(Point3 expected, Point3 actual)
    {
        Assert.Equal(expected.X, actual.X, 9);
        Assert.Equal(expected.Y, actual.Y, 9);
        Assert.Equal(expected.Z, actual.Z, 9);
    }

    [Fact]
    public void Positive_angles_turn_counter_clockwise_by_the_right_hand_rule()
    {
        var o = new Point3(0, 0, 0);
        Near(new Point3(0, 0, 1), Matrix4.Rotation('X', 90, o).Transform(new Point3(0, 1, 0)));
        Near(new Point3(1, 0, 0), Matrix4.Rotation('Y', 90, o).Transform(new Point3(0, 0, 1)));
        Near(new Point3(0, 1, 0), Matrix4.Rotation('Z', 90, o).Transform(new Point3(1, 0, 0)));
    }

    [Fact]
    public void The_axis_goes_through_the_centre()
    {
        var m = Matrix4.Rotation('y', 90, new Point3(10, 0, 5));
        Near(new Point3(10, 0, 4), m.Transform(new Point3(11, 0, 5)));
        Near(new Point3(10, 7, 5), m.Transform(new Point3(10, 7, 5)));
    }

    [Fact]
    public void A_polyline_turned_about_Y_stands_upright()
    {
        var line = new PolylineEntity(Path2.FromPoints([new(0, 0), new(10, 0)], closed: false));
        line.ApplyTransform(Matrix4.Rotation('Y', -90, new Point3(0, 0, 0)));
        var path = line.ToPaths().Single();
        Near(new Point3(0, 0, 0), path.Vertices[0].Point);
        Near(new Point3(0, 0, 10), path.Vertices[1].Point);
    }

    [Fact]
    public void Objects_with_arcs_are_turned_about_X_or_Y_only_where_they_stay_arcs()
    {
        // A circle turned about Y by 90° would have a diameter of 0.
        var o = new Point3(0, 0, 0);
        var tilt = Matrix4.Rotation('Y', 90, o);
        Assert.True(NumericTransform.CanApply(new PolylineEntity(Path2.FromPoints([new(0, 0), new(10, 0), new(10, 5)], closed: false)), tilt));
        Assert.True(NumericTransform.CanApply(new SurfaceEntity(), tilt));
        Assert.False(NumericTransform.CanApply(new CircleEntity { Diameter = 10 }, tilt));
        Assert.True(NumericTransform.CanApply(new CircleEntity { Diameter = 10 }, Matrix4.Rotation('Z', 30, o)));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(45)]
    public void A_rectangle_turned_about_X_keeps_its_height_in_Z(double angle)
    {
        // Reported in issue 60: the rectangle was squashed onto its projection (a line at 90°).
        var rect = RectEntity.FromCorners(new Point2(0, 0), new Point2(20, 10));
        rect.ApplyTransform(Matrix4.Rotation('X', angle, Point3.Zero));
        var a = angle * Math.PI / 180;
        var corners = rect.ToPaths().Single().Vertices.Select(v => v.Point).ToList();
        Assert.Equal(4, corners.Count);
        // The far side (y 10) turns up into Z: y 10·cos, z 10·sin; X stays.
        Assert.Contains(corners, p => Math.Abs(p.X - 20) < 1e-9 && Math.Abs(p.Y - 10 * Math.Cos(a)) < 1e-9 && Math.Abs(p.Z - 10 * Math.Sin(a)) < 1e-9);
        var box = rect.Bounds();
        Assert.Equal(10 * Math.Sin(a), box.Max.Z - box.Min.Z, 9);
        // Turned back, it is the rectangle again.
        rect.ApplyTransform(Matrix4.Rotation('X', -angle, Point3.Zero));
        var back = rect.Bounds();
        Assert.Equal(10, back.Max.Y - back.Min.Y, 9);
        Assert.Equal(0, back.Max.Z - back.Min.Z, 9);
    }
}
