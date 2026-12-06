using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>
/// Trimming a sketch line where it only touches a circle (tangent): the touching point is a cut, and the new end is
/// held so that the sketch stays solvable ("point on circle" there would be a double point the solver cannot use).
/// </summary>
public class SketchTrimTangentTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(6e-12)]   // beside the circle by a rounding error, as in a real drawing
    [InlineData(-7e-11)]  // a hair into it
    public void A_vertical_line_touching_a_circle_is_cut_at_the_touching_point(double miss)
    {
        // A circle of radius 1.5 at (14, 19) and a vertical line on its left side from y = 33 down to y = 17.5.
        var s = Sketch.CreateNew();
        var circle = s.AddCircle(new Point2(14, 19), 1.5);
        var line = s.AddLine(new Point2(12.5 - miss, 33), new Point2(12.5 - miss, 17.5));

        // Clicked below the circle: only the part below the touching point goes.
        var piece = SketchEditing.PieceAt(s, line.Id, new Point2(12.5, 18))!;
        Assert.False(piece.Whole);
        Assert.Equal(circle.Id, piece.FromCutter);
        var made = SketchEditing.Trim(s, piece);

        Assert.Equal(19, s.P(line.Points[1]).Y, 6);
        Assert.Equal(33, s.P(line.Points[0]).Y, 6);
        // Held level with the centre, not "on the circle".
        var hold = s.Constraints.Single(c => made.Contains(c.Id));
        Assert.Equal(ConstraintKind.Horizontal, hold.Kind);
        Assert.NotEqual(SketchStatus.OverConstrained, SketchSolver.Solve(s).Status);
    }

    [Fact]
    public void A_slanted_line_touching_a_circle_ends_at_the_foot_of_the_centre()
    {
        // A circle of radius 5 at the origin and the line x + y = 5·√2, which touches it at (√12.5, √12.5).
        var s = Sketch.CreateNew();
        var circle = s.AddCircle(new Point2(0, 0), 5);
        var k = 5 * Math.Sqrt(2);
        var line = s.AddLine(new Point2(k + 5, -5), new Point2(-5, k + 5));
        var touch = new Point2(5 / Math.Sqrt(2), 5 / Math.Sqrt(2));

        // Clicked on the upper left part: it goes, the line ends at the touching point.
        var piece = SketchEditing.PieceAt(s, line.Id, new Point2(-2, k + 2))!;
        Assert.False(piece.Whole);
        SketchEditing.Trim(s, piece);
        Assert.True(s.P(line.Points[1]).AlmostEquals(touch, 1e-6));

        // A construction line from the centre to the end, square to the line, holds it; the sketch still solves.
        Assert.Contains(s.Constraints, c => c.Kind == ConstraintKind.Perpendicular && c.Refs.Contains(line.Id));
        var result = SketchSolver.Solve(s);
        Assert.NotEqual(SketchStatus.OverConstrained, result.Status);
        Assert.True(s.P(line.Points[1]).AlmostEquals(touch, 1e-6));
        _ = circle;
    }

    [Fact]
    public void An_arc_is_cut_where_a_tangent_line_ends_a_little_beside_the_touching_point()
    {
        // An arc of radius 1.5 round (14, 19) from its left (12.5, 19) counter-clockwise round to the top, and a
        // vertical line touching it on the right whose end, held on the arc, sits 3e-5 above the touching point (as
        // the solver leaves it).
        var s = Sketch.CreateNew();
        var arc = s.AddArc(new Point2(14, 19), new Point2(12.5, 19), new Point2(14, 20.5));
        s.AddLine(new Point2(15.5 - 1.5e-11, 19 + 2.85e-5), new Point2(15.5 - 1.5e-11, 33));

        // Clicked on the upper right quarter: it goes, the arc ends at the touching point.
        var piece = SketchEditing.PieceAt(s, arc.Id, new Point2(15.06, 20.06))!;
        Assert.False(piece.Whole);
        SketchEditing.Trim(s, piece);
        Assert.True(s.P(arc.Points[2]).AlmostEquals(new Point2(15.5, 19), 1e-4));
        Assert.True(s.P(arc.Points[1]).AlmostEquals(new Point2(12.5, 19), 1e-9));
        Assert.NotEqual(SketchStatus.OverConstrained, SketchSolver.Solve(s).Status);
    }

    [Fact]
    public void Two_circles_touching_cut_each_other_once()
    {
        var s = Sketch.CreateNew();
        var a = s.AddCircle(new Point2(0, 0), 3);
        var b = s.AddCircle(new Point2(5 + 1e-11, 0), 2);
        var cuts = SketchEditing.Cuts(s, a).Where(c => c.Cutter == b.Id).ToList();
        var cut = Assert.Single(cuts);
        Assert.True(cut.At.AlmostEquals(new Point2(3, 0), 1e-6));
    }
}
