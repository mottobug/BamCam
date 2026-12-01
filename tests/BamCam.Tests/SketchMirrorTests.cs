using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>Mirror in the sketch mode: copies held by Symmetric constraints follow the originals.</summary>
public class SketchMirrorTests
{
    [Fact]
    public void The_mirrored_copy_adds_no_freedom_and_follows_the_original()
    {
        var s = Sketch.CreateNew();
        // Vertical construction line through x = 0 as the axis.
        var axis = s.AddLine(new(0, -10), new(0, 20), construction: true);
        // Half a profile: a line starting on the axis, a line down, an arc and a circle.
        var top = s.AddLine(new(0, 10), new(20, 10));
        var side = s.AddLine(new(20, 10), new(20, 0));
        var arc = s.AddArc(new(10, 0), new(15, 0), new(5, 0));
        var circle = s.AddCircle(new(10, 5), 2);
        var fixes = new List<int>();
        foreach (var p in new[] { axis.Points[0], axis.Points[1], top.Points[0], top.Points[1], side.Points[0], side.Points[1], arc.Points[0], arc.Points[1], circle.Points[0] })
            fixes.AddRange(SketchCommands.AddConstraint(s, ConstraintKind.Fix, [p], out _));
        fixes.AddRange(SketchCommands.AddConstraint(s, ConstraintKind.Horizontal, [arc.Points[0], arc.Points[2]], out _));
        var radius = SketchCommands.AddDimension(s, [circle.Id], ConstraintKind.Radius, out _)!;
        var before = SketchSolver.Solve(s);
        Assert.Equal(SketchStatus.FullyConstrained, before.Status);

        var made = SketchCommands.Mirror(s, [top.Id, side.Id, arc.Id, circle.Id, axis.Id], axis.Id, out var error);
        Assert.Null(error);
        var copies = made.Select(s.Geo).Where(g => g != null).Cast<SketchGeometry>().ToList();
        Assert.Equal(4, copies.Count);
        var r = SketchCommands.Settle(s, made.Where(id => s.Constraint(id) != null).ToList(), out error);
        Assert.Null(error);
        Assert.Equal(SketchStatus.FullyConstrained, r.Status);

        // The copies lie mirrored: x negated.
        var topCopy = copies[0];
        Assert.True(s.P(topCopy.Points[0]).AlmostEquals(new(0, 10), 1e-9));
        Assert.True(s.P(topCopy.Points[1]).AlmostEquals(new(-20, 10), 1e-9));
        // The point on the axis is joined to the original's.
        Assert.Contains(s.Constraints, c => c.Kind == ConstraintKind.Coincident && c.Refs.SequenceEqual([top.Points[0], topCopy.Points[0]]));
        // The arc runs the other way: counter-clockwise from the copy of the end to that of the start.
        var arcCopy = copies[2];
        Assert.True(s.P(arcCopy.Points[1]).AlmostEquals(new(-5, 0), 1e-9));
        Assert.True(s.P(arcCopy.Points[2]).AlmostEquals(new(-15, 0), 1e-9));
        Assert.Equal(Math.PI, Sketch.ArcSweep(s.P(arcCopy.Points[0]), s.P(arcCopy.Points[1]), s.P(arcCopy.Points[2])), 9);

        // Change the original: the copy follows.
        var cornerFix = s.Constraints.Single(c => c.Kind == ConstraintKind.Fix && c.Refs[0] == top.Points[1]);
        cornerFix.Data = [25, 10];
        s.Constraints.Single(c => c.Kind == ConstraintKind.Fix && c.Refs[0] == side.Points[0]).Data = [25, 10];
        s.Constraints.Single(c => c.Kind == ConstraintKind.Fix && c.Refs[0] == side.Points[1]).Data = [25, 0];
        radius.Expression = "3";
        Assert.True(SketchSolver.Solve(s).Solved);
        Assert.True(s.P(topCopy.Points[1]).AlmostEquals(new(-25, 10), 1e-6));
        Assert.Equal(3, s.CircleOf(copies[3]).Radius, 6);
        Assert.True(s.P(copies[3].Points[0]).AlmostEquals(new(-10, 5), 1e-6));
    }

    [Theory]
    [InlineData(15, 0, 5, 0, 10, 0)]     // both ends off the axis, the radius at right angles to it at the ends
    [InlineData(10, 5, 10, -5, 5, 0)]    // ends where the radius runs along the axis
    [InlineData(0, 3, 6, 3, 3, 3)]       // one end on the axis
    [InlineData(0, 0, 0, 10, 5, 5)]      // both ends on the axis
    [InlineData(0, -5, 0, 5, 0, 0)]      // a half circle with its diameter on the axis
    public void A_mirrored_arc_adds_no_freedom_and_repeats_nothing(double sx, double sy, double ex, double ey, double cx, double cy)
    {
        var s = Sketch.CreateNew();
        var axis = s.AddLine(new(0, -10), new(0, 20), construction: true);
        var arc = s.AddArc(new(cx, cy), new(sx, sy), new(ex, ey));
        var before = SketchSolver.Solve(s).DegreesOfFreedom;
        var made = SketchCommands.Mirror(s, [arc.Id], axis.Id, out var error);
        Assert.Null(error);
        var r = SketchCommands.Settle(s, made.Where(id => s.Constraint(id) != null).ToList(), out error);
        Assert.Null(error);
        Assert.Empty(r.Redundant);
        Assert.Empty(r.Conflicting);
        Assert.Equal(before, r.DegreesOfFreedom);
        var copy = s.Geo(made.First(id => s.Geo(id) != null))!;
        Assert.True(s.P(copy.Points[0]).AlmostEquals(new(-s.P(arc.Points[0]).X, s.P(arc.Points[0]).Y), 1e-9));
    }

    [Fact]
    public void Only_the_axis_selected_gives_a_reason()
    {
        var s = Sketch.CreateNew();
        var axis = s.AddLine(new(0, 0), new(0, 10), construction: true);
        Assert.Empty(SketchCommands.Mirror(s, [axis.Id], axis.Id, out var error));
        Assert.NotNull(error);
    }
}
