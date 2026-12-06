using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>Trimming a line that something hangs on at its middle: the midpoint goes, the trim is done.</summary>
public class SketchTrimMidpointTests
{
    [Fact]
    public void A_line_with_a_point_at_its_middle_can_be_trimmed()
    {
        // A vertical line 0..17 with a horizontal construction line from its middle, fixed at y 8.5 by a dimension
        // from the origin; a horizontal line ends on it at y 13. The part above 13 goes.
        var s = Sketch.CreateNew();
        var line = s.AddLine(new Point2(10, 0), new Point2(10, 17));
        s.AddConstraint(ConstraintKind.Vertical, [line.Id]);
        s.AddConstraint(ConstraintKind.Fix, [line.Points[0]], [10, 0]);
        s.AddConstraint(ConstraintKind.Fix, [line.Points[1]], [10, 17]);
        var helper = s.AddLine(new Point2(10, 8.5), new Point2(5, 8.5), construction: true);
        var midpoint = s.AddConstraint(ConstraintKind.Midpoint, [helper.Points[0], line.Id]);
        var cutter = s.AddLine(new Point2(18, 13), new Point2(10, 13));
        s.AddConstraint(ConstraintKind.Horizontal, [cutter.Id]);
        s.AddConstraint(ConstraintKind.PointOnObject, [cutter.Points[1], line.Id]);
        SketchSolver.Solve(s);

        var piece = SketchEditing.PieceAt(s, line.Id, new Point2(10, 15))!;
        var made = SketchEditing.Trim(s, piece, out var note);
        var r = SketchCommands.Settle(s, made.Where(id => s.Constraint(id) != null).ToList(), out var error);

        Assert.Null(error);
        Assert.NotNull(note);
        Assert.Null(s.Constraint(midpoint.Id));
        Assert.Equal(13, s.P(line.Points[1]).Y, 6);
        Assert.NotEqual(SketchStatus.OverConstrained, r.Status);
    }
}
