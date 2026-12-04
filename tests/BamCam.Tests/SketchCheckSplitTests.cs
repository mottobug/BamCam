using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>Check sketch, split, segment and scale in the sketch.</summary>
public class SketchCheckSplitTests
{
    /// <summary>A closed rectangle 0..40 x 0..20 of four joined lines.</summary>
    private static (Sketch S, SketchGeometry[] Lines) Rectangle()
    {
        var s = Sketch.CreateNew();
        Point2[] p = [new(0, 0), new(40, 0), new(40, 20), new(0, 20)];
        var lines = Enumerable.Range(0, 4).Select(i => s.AddLine(p[i], p[(i + 1) % 4])).ToArray();
        for (var i = 0; i < 4; i++) s.AddConstraint(ConstraintKind.Coincident, [lines[i].Points[1], lines[(i + 1) % 4].Points[0]]);
        Assert.True(SketchSolver.Solve(s).Solved);
        return (s, lines);
    }

    [Fact]
    public void A_closed_outline_has_no_issues()
    {
        var (s, _) = Rectangle();
        s.AddCircle(new Point2(20, 10), 5);
        Assert.Empty(SketchCheck.Run(s));
    }

    [Fact]
    public void Open_ends_crossings_branches_and_duplicates_are_found()
    {
        var (s, lines) = Rectangle();
        // A line across the rectangle and beyond it: it crosses the right side, its far end is open.
        s.AddLine(new Point2(20, 10), new Point2(60, 10));
        // The bottom twice.
        s.AddLine(new Point2(0, 0), new Point2(40, 0));
        // Construction geometry does not count.
        s.AddLine(new Point2(-10, -10), new Point2(50, 30), construction: true);
        var issues = SketchCheck.Run(s);
        Assert.Contains(issues, i => i.Kind == SketchIssueKind.Crossing && Point2.Distance(i.At, new Point2(40, 10)) < 1e-6);
        Assert.Equal(2, issues.Count(i => i.Kind == SketchIssueKind.OpenEnd));
        Assert.Contains(issues, i => i.Kind == SketchIssueKind.Duplicate && i.Geometry.Contains(lines[0].Id));
        // The doubled bottom makes three ends meet at both its corners.
        Assert.Equal(2, issues.Count(i => i.Kind == SketchIssueKind.Branch));
    }

    [Fact]
    public void Overlapping_lines_are_found()
    {
        var (s, _) = Rectangle();
        s.AddLine(new Point2(10, 20), new Point2(30, 20));
        Assert.Contains(SketchCheck.Run(s), i => i.Kind == SketchIssueKind.Overlap);
    }

    [Fact]
    public void Splitting_a_line_keeps_the_outline_closed()
    {
        var (s, lines) = Rectangle();
        var made = SketchEditing.Split(s, lines[0].Id, new Point2(15, 0.3), out var error);
        Assert.Null(error);
        Assert.Equal(5, s.Geometry.Count(g => g.Kind == SketchGeometryKind.Line));
        var r = SketchCommands.Settle(s, made.Where(id => s.Constraint(id) != null).ToList(), out _);
        Assert.True(r.Solved);
        Assert.Equal(new Point2(15, 0), s.P(lines[0].Points[1]));
        Assert.Empty(SketchCheck.Run(s));
        Assert.Single(s.Outlines());
        // On an end there is nothing to split.
        Assert.Empty(SketchEditing.Split(s, lines[1].Id, new Point2(40, 0), out error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Splitting_a_circle_twice_gives_two_arcs()
    {
        var s = Sketch.CreateNew();
        var circle = s.AddCircle(new Point2(0, 0), 10);
        SketchEditing.Split(s, circle.Id, new Point2(10, 0), out _);
        Assert.Equal(SketchGeometryKind.Arc, circle.Kind);
        var made = SketchEditing.Split(s, circle.Id, new Point2(-10, 0), out var error);
        Assert.Null(error);
        Assert.Equal(2, s.Geometry.Count(g => g.Kind == SketchGeometryKind.Arc));
        Assert.True(SketchCommands.Settle(s, made.Where(id => s.Constraint(id) != null).ToList(), out _).Solved);
        Assert.Empty(SketchCheck.Run(s));
    }

    [Fact]
    public void Segment_points_stay_evenly_spread_when_the_line_changes()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new Point2(0, 0), new Point2(30, 0));
        var made = SketchEditing.Segment(s, line.Id, 3, out var error);
        Assert.Null(error);
        var points = made.Select(s.Geo).Where(g => g is { Kind: SketchGeometryKind.Point }).Select(g => g!.Points[0]).ToList();
        Assert.Equal(2, points.Count);
        // The line gets longer: the points follow.
        var dim = s.AddConstraint(ConstraintKind.Distance, [line.Id], expression: "60");
        s.AddConstraint(ConstraintKind.Fix, [line.Points[0]], [0, 0]);
        s.AddConstraint(ConstraintKind.Horizontal, [line.Id]);
        Assert.True(SketchSolver.Solve(s).Solved);
        Assert.Equal(20, s.P(points[0]).X, 6);
        Assert.Equal(40, s.P(points[1]).X, 6);
        _ = dim;
    }

    [Fact]
    public void Segment_points_on_an_arc()
    {
        var s = Sketch.CreateNew();
        var arc = s.AddArc(new Point2(0, 0), new Point2(10, 0), new Point2(-10, 0));
        var made = SketchEditing.Segment(s, arc.Id, 2, out _);
        var middle = s.Geo(made[0])!.Points[0];
        Assert.True(SketchSolver.Solve(s).Solved);
        Assert.Equal(0, s.P(middle).X, 6);
        Assert.Equal(10, s.P(middle).Y, 6);
    }

    [Fact]
    public void Scaling_scales_the_geometry_and_its_dimensions()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new Point2(10, 0), new Point2(30, 0));
        var circle = s.AddCircle(new Point2(20, 10), 4);
        var length = s.AddConstraint(ConstraintKind.Distance, [line.Id], expression: "20");
        var diameter = s.AddConstraint(ConstraintKind.Diameter, [circle.Id], expression: "8");
        s.Variables.Add(new SketchVariable { Name = "W", Expression = "20" });
        length.Expression = "W";
        SketchTransform.Apply(s, [line.Id, circle.Id], new Point2(10, 0), 0, default, false, out _, out var error, scale: 2);
        Assert.Null(error);
        Assert.Equal("(W) * 2", length.Expression);
        Assert.Equal("16", diameter.Expression);
        Assert.True(SketchSolver.Solve(s).Solved);
        Assert.Equal(new Point2(50, 0), s.P(line.Points[1]));
        Assert.Equal(8, circle.Radius, 9);
        Assert.Equal(new Point2(30, 20), s.P(circle.Points[0]));
    }
}

/// <summary>The picture in the background of a sketch.</summary>
public class SketchPictureTests
{
    [Fact]
    public void A_picture_is_saved_with_its_place()
    {
        var s = Sketch.CreateNew();
        Assert.DoesNotContain("Picture", s.Serialize());
        s.Picture = new SketchPicture { Data = "iVBORw0KGgo=", X = 10, Y = 5, Width = 40, Height = 20, Angle = 90, Opacity = 0.4 };
        var back = Sketch.Deserialize(s.Serialize());
        Assert.Equal(40, back.Picture!.Width);
        Assert.Equal(0.4, back.Picture.Opacity);
        // Turned by 90° about the lower left corner: the lower edge goes up.
        var corners = back.Picture.Corners();
        Assert.Equal(10, corners[1].X, 9);
        Assert.Equal(45, corners[1].Y, 9);
        Assert.Equal(-10, corners[3].X, 9);
    }
}
