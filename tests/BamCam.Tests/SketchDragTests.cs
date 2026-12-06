using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>
/// Dragging a point whose position is partly fixed: it follows the cursor as far as the constraints let it, instead of
/// staying where it was (the cursor is never exactly where a dimension wants the point).
/// </summary>
public class SketchDragTests
{
    /// <summary>A vertical line 40 to the right of the origin (a distance dimension), optionally of a fixed length.</summary>
    private static (Sketch S, SketchGeometry Line) Sketch40(bool length)
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new Point2(40, 70), new Point2(40, 120));
        s.AddConstraint(ConstraintKind.Vertical, [line.Id]);
        s.AddConstraint(ConstraintKind.Distance, [Sketch.OriginId, line.Id], [1]).Expression = "40";
        if (length) s.AddConstraint(ConstraintKind.Distance, [line.Id]).Expression = "50";
        SketchSolver.Solve(s);
        return (s, line);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_end_point_follows_the_cursor_up_and_down_beside_its_fixed_x(bool length)
    {
        var (s, line) = Sketch40(length);
        var end = line.Points[0];
        // The cursor 0.3 beside the line, 15 lower.
        var result = SketchSolver.Solve(s, new Dictionary<int, Point2> { [end] = new(40.3, 55) });
        Assert.NotEqual(SketchStatus.OverConstrained, result.Status);
        Assert.Equal(40, s.P(end).X, 6);
        Assert.Equal(55, s.P(end).Y, 6);
        if (length)
        {
            // The other end goes along: the length stays 50.
            Assert.Equal(105, s.P(line.Points[1]).Y, 6);
        }
        else
            Assert.Equal(120, s.P(line.Points[1]).Y, 6);
    }

    [Fact]
    public void A_point_that_can_go_anywhere_still_goes_exactly_under_the_cursor()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new Point2(0, 0), new Point2(10, 5));
        SketchSolver.Solve(s, new Dictionary<int, Point2> { [line.Points[1]] = new(12.3, 7.7) });
        Assert.True(s.P(line.Points[1]).AlmostEquals(new Point2(12.3, 7.7), 1e-9));
    }
}
