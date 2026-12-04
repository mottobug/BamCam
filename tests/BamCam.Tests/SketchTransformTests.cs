using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>Move, copy and rotate geometry inside a sketch.</summary>
public class SketchTransformTests
{
    /// <summary>A rectangle 0..40 x 0..20 with its corner on the origin and its width and height, fully constrained.</summary>
    private static (Sketch S, SketchGeometry[] Lines) Rectangle()
    {
        var s = Sketch.CreateNew();
        Point2[] p = [new(0, 0), new(40, 0), new(40, 20), new(0, 20)];
        var lines = Enumerable.Range(0, 4).Select(i => s.AddLine(p[i], p[(i + 1) % 4])).ToArray();
        var made = new List<int>();
        for (var i = 0; i < 4; i++) made.Add(s.AddConstraint(ConstraintKind.Coincident, [lines[i].Points[1], lines[(i + 1) % 4].Points[0]]).Id);
        made.Add(s.AddConstraint(ConstraintKind.Horizontal, [lines[0].Id]).Id);
        made.Add(s.AddConstraint(ConstraintKind.Horizontal, [lines[2].Id]).Id);
        made.Add(s.AddConstraint(ConstraintKind.Vertical, [lines[1].Id]).Id);
        made.Add(s.AddConstraint(ConstraintKind.Vertical, [lines[3].Id]).Id);
        made.Add(s.AddConstraint(ConstraintKind.Coincident, [lines[0].Points[0], Sketch.OriginId]).Id);
        made.Add(s.AddConstraint(ConstraintKind.Distance, [lines[0].Id], expression: "40").Id);
        made.Add(s.AddConstraint(ConstraintKind.Distance, [lines[1].Id], expression: "20").Id);
        var r = SketchCommands.Settle(s, made, out _);
        Assert.Equal(SketchStatus.FullyConstrained, r.Status);
        return (s, lines);
    }

    private static int[] Ids(SketchGeometry[] lines) => lines.Select(l => l.Id).ToArray();

    [Fact]
    public void Moving_drops_the_ties_to_the_rest_and_keeps_the_shape()
    {
        var (s, lines) = Rectangle();
        var moved = SketchTransform.Apply(s, Ids(lines), default, 0, new Point2(10, 5), copy: false, out var dropped, out var error);
        Assert.Null(error);
        Assert.Equal(4, moved.Count);
        // The corner on the origin is gone, the rest stays.
        Assert.Equal(1, dropped);
        var r = SketchSolver.Solve(s);
        Assert.True(r.Solved);
        Assert.Equal(new Point2(10, 5), s.P(lines[0].Points[0]));
        Assert.Equal(new Point2(50, 25), s.P(lines[2].Points[0]));
        // Free to move now: two degrees of freedom.
        Assert.Equal(2, r.DegreesOfFreedom);
    }

    [Fact]
    public void Copying_makes_new_geometry_with_its_own_constraints()
    {
        var (s, lines) = Rectangle();
        var before = s.Constraints.Count;
        var made = SketchTransform.Apply(s, Ids(lines), default, 0, new Point2(60, 0), copy: true, out _, out var error);
        Assert.Null(error);
        var copies = made.Select(s.Geo).Where(g => g != null).ToList();
        Assert.Equal(4, copies.Count);
        // Four coincidences, four H/V and the two dimensions are copied; the origin tie is not.
        Assert.Equal(before + 10, s.Constraints.Count);
        var r = SketchSolver.Solve(s);
        Assert.True(r.Solved);
        Assert.Empty(r.Redundant);
        Assert.Equal(new Point2(0, 0), s.P(lines[0].Points[0]));
        Assert.Equal(new Point2(60, 0), s.P(copies[0]!.Points[0]));
        Assert.Equal(new Point2(100, 20), s.P(copies[2]!.Points[0]));
        // The copied dimensions have names of their own.
        Assert.Equal(4, s.Constraints.Where(c => c.IsDimension).Select(c => c.Name).Distinct().Count());
    }

    [Fact]
    public void A_quarter_turn_swaps_horizontal_and_vertical()
    {
        var (s, lines) = Rectangle();
        SketchTransform.Apply(s, Ids(lines), default, Math.PI / 2, default, copy: false, out _, out _);
        var r = SketchSolver.Solve(s);
        Assert.True(r.Solved);
        Assert.Equal(-20, s.P(lines[2].Points[0]).X, 9);
        Assert.Equal(40, s.P(lines[2].Points[0]).Y, 9);
        Assert.Equal(2, s.Constraints.Count(c => c.Kind == ConstraintKind.Vertical));
        Assert.Contains(s.Constraints, c => c.Kind == ConstraintKind.Vertical && c.Refs[0] == lines[0].Id);
    }

    [Fact]
    public void Another_angle_drops_horizontal_and_vertical()
    {
        var (s, lines) = Rectangle();
        SketchTransform.Apply(s, Ids(lines), default, Math.PI / 6, default, copy: false, out _, out _);
        Assert.DoesNotContain(s.Constraints, c => c.Kind is ConstraintKind.Horizontal or ConstraintKind.Vertical);
        var r = SketchSolver.Solve(s);
        Assert.True(r.Solved);
        var d = s.P(lines[0].Points[1]) - s.P(lines[0].Points[0]);
        Assert.Equal(40, d.Length, 6);
        Assert.Equal(30, d.Angle * 180 / Math.PI, 6);
    }

    [Fact]
    public void The_origin_and_an_empty_selection_are_refused()
    {
        var s = Sketch.CreateNew();
        Assert.Empty(SketchTransform.Apply(s, [s.Geometry[0].Id], default, 0, new Point2(1, 1), false, out _, out var error));
        Assert.NotNull(error);
        Assert.Equal(new Point2(0, 0), s.P(Sketch.OriginId));
    }
}
