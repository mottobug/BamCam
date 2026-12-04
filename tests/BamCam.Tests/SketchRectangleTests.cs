using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>Centre and turned rectangles in the sketch.</summary>
public class SketchRectangleTests
{
    private static SketchSolveResult Settle(Sketch s, List<int> added)
    {
        var r = SketchCommands.Settle(s, added, out var error);
        Assert.Null(error);
        Assert.Empty(r.Redundant);
        Assert.Empty(r.Conflicting);
        return r;
    }

    [Fact]
    public void A_centre_rectangle_on_the_origin_is_fixed_by_width_and_height()
    {
        var s = Sketch.CreateNew();
        var added = new List<int>();
        var (lines, centre) = SketchEditing.AddRectangle(s, [new(-20, -10), new(20, -10), new(20, 10), new(-20, 10)], axisAligned: true, centre: true, false, added);
        added.Add(s.AddConstraint(ConstraintKind.Coincident, [centre!.Value, Sketch.OriginId]).Id);
        added.Add(s.AddConstraint(ConstraintKind.Distance, [lines[0].Id], expression: "50").Id);
        added.Add(s.AddConstraint(ConstraintKind.Distance, [lines[1].Id], expression: "30").Id);
        var r = Settle(s, added);
        Assert.Equal(SketchStatus.FullyConstrained, r.Status);
        // Wider and taller about the centre, which stays on the origin.
        Assert.Equal(-25, s.P(lines[0].Points[0]).X, 6);
        Assert.Equal(-15, s.P(lines[0].Points[0]).Y, 6);
        Assert.Equal(25, s.P(lines[2].Points[0]).X, 6);
        Assert.Equal(15, s.P(lines[2].Points[0]).Y, 6);
    }

    [Fact]
    public void A_turned_rectangle_keeps_its_right_angles()
    {
        var s = Sketch.CreateNew();
        var added = new List<int>();
        // 40 × 20, turned by 30°.
        var u = Point2.FromAngle(Math.PI / 6, 1);
        var n = new Point2(-u.Y, u.X);
        Point2[] corners = [new(0, 0), u * 40, u * 40 + n * 20, n * 20];
        var (lines, centre) = SketchEditing.AddRectangle(s, corners, axisAligned: false, centre: false, false, added);
        Assert.Null(centre);
        added.Add(s.AddConstraint(ConstraintKind.Distance, [lines[0].Id], expression: "60").Id);
        var r = Settle(s, added);
        // Free: position (2), angle (1) and width (1).
        Assert.Equal(4, r.DegreesOfFreedom);
        var d0 = s.P(lines[0].Points[1]) - s.P(lines[0].Points[0]);
        var d1 = s.P(lines[1].Points[1]) - s.P(lines[1].Points[0]);
        Assert.Equal(60, d0.Length, 6);
        Assert.Equal(0, Point2.Dot(d0, d1), 6);
        Assert.Equal(d0.Length, Point2.Distance(s.P(lines[2].Points[0]), s.P(lines[2].Points[1])), 6);
    }
}
