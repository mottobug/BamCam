using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>The dimension between two parallel lines is measured where the lines are, not out on their prolongation.</summary>
public class SketchParallelDistanceTests
{
    private static (Sketch S, SketchGeometry Left, SketchGeometry Right) Lines(double rightFrom, double rightTo)
    {
        var s = Sketch.CreateNew();
        var left = s.AddLine(new Point2(0, 0), new Point2(0, 50));
        var right = s.AddLine(new Point2(40, rightFrom), new Point2(40, rightTo));
        s.AddConstraint(ConstraintKind.Vertical, [left.Id]);
        s.AddConstraint(ConstraintKind.Vertical, [right.Id]);
        return (s, left, right);
    }

    [Fact]
    public void Overlapping_lines_measure_from_an_end_whose_foot_is_on_the_other_line()
    {
        var (s, left, right) = Lines(30, 80);
        var dim = SketchCommands.AddDimension(s, [right.Id, left.Id], null, out _)!;
        Assert.Equal(ConstraintKind.Distance, dim.Kind);
        Assert.Equal("40", dim.Expression);
        var point = s.P(dim.Refs[0]);
        var line = s.Geo(dim.Refs[1])!;
        var foot = point.Y;
        var (y0, y1) = (s.P(line.Points[0]).Y, s.P(line.Points[1]).Y);
        Assert.InRange(foot, Math.Min(y0, y1), Math.Max(y0, y1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lines_side_by_side_measure_between_their_nearest_ends(bool rightFirst)
    {
        // The left line from 0 to 50, the right one from 70 to 120: the nearest ends are 20 apart along them.
        var (s, left, right) = Lines(70, 120);
        var dim = SketchCommands.AddDimension(s, rightFirst ? [right.Id, left.Id] : [left.Id, right.Id], null, out _)!;
        Assert.Equal("40", dim.Expression);
        var y = s.P(dim.Refs[0]).Y;
        Assert.True(y is 50 or 70, $"measured from y = {y}");

        // The right line still moves up and down.
        var held = new Dictionary<int, Point2> { [right.Points[0]] = new(40, 90), [right.Points[1]] = new(40, 140) };
        SketchSolver.Solve(s, held);
        Assert.Equal(90, s.P(right.Points[0]).Y, 6);
        Assert.Equal(40, s.P(right.Points[0]).X, 6);
    }
}
