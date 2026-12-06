using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>
/// A constraint that adds something but repeats part of older ones (collinear for two horizontal lines) is taken; the
/// older ones it makes needless go. A dimension is never dropped for it.
/// </summary>
public class SketchPartlyGivenTests
{
    [Fact]
    public void Two_horizontal_lines_can_be_made_collinear()
    {
        var s = Sketch.CreateNew();
        var a = s.AddLine(new Point2(0, 17), new Point2(8, 17));
        var b = s.AddLine(new Point2(10, 17.8), new Point2(16, 17.8));
        s.AddConstraint(ConstraintKind.Horizontal, [a.Id]);
        var horizontal = s.AddConstraint(ConstraintKind.Horizontal, [b.Id]);
        SketchSolver.Solve(s);

        var collinear = s.AddConstraint(ConstraintKind.Collinear, [a.Id, b.Id]);
        var r = SketchCommands.Settle(s, [collinear.Id], out var message);

        Assert.NotNull(s.Constraint(collinear.Id));
        Assert.Null(s.Constraint(horizontal.Id));
        Assert.NotNull(message);
        Assert.NotEqual(SketchStatus.OverConstrained, r.Status);
        Assert.Equal(s.P(a.Points[0]).Y, s.P(b.Points[0]).Y, 6);
        Assert.Equal(s.P(a.Points[0]).Y, s.P(b.Points[1]).Y, 6);
    }

    [Fact]
    public void A_constraint_that_adds_nothing_is_still_refused()
    {
        var s = Sketch.CreateNew();
        var a = s.AddLine(new Point2(0, 0), new Point2(8, 0));
        s.AddConstraint(ConstraintKind.Horizontal, [a.Id]);
        SketchSolver.Solve(s);

        var again = s.AddConstraint(ConstraintKind.Horizontal, [a.Id]);
        SketchCommands.Settle(s, [again.Id], out var message);

        Assert.Null(s.Constraint(again.Id));
        Assert.NotNull(message);
        Assert.Single(s.Constraints, c => c.Kind == ConstraintKind.Horizontal);
    }

    [Fact]
    public void A_dimension_is_not_dropped_for_a_new_constraint()
    {
        // The vertical distance of the two lines is dimensioned: collinear contradicts it and is refused.
        var s = Sketch.CreateNew();
        var a = s.AddLine(new Point2(0, 17), new Point2(8, 17));
        var b = s.AddLine(new Point2(10, 18), new Point2(16, 18));
        s.AddConstraint(ConstraintKind.Horizontal, [a.Id]);
        s.AddConstraint(ConstraintKind.Horizontal, [b.Id]);
        s.AddConstraint(ConstraintKind.VerticalDistance, [a.Points[0], b.Points[0]]).Expression = "1";
        SketchSolver.Solve(s);

        var collinear = s.AddConstraint(ConstraintKind.Collinear, [a.Id, b.Id]);
        SketchCommands.Settle(s, [collinear.Id], out _);

        Assert.Null(s.Constraint(collinear.Id));
        Assert.Equal(3, s.Constraints.Count);
        Assert.Contains(s.Constraints, c => c.Kind == ConstraintKind.VerticalDistance);
    }
}
