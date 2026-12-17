using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>Constraints and dimensions made from a selection in the sketch mode.</summary>
public class SketchCommandsTests
{
    [Fact]
    public void Horizontal_on_a_line_and_coincident_on_two_points()
    {
        var s = Sketch.CreateNew();
        var a = s.AddLine(new(0, 0), new(10, 1));
        var b = s.AddLine(new(10.5, 1.2), new(12, 8));
        var made = SketchCommands.AddConstraint(s, ConstraintKind.Horizontal, [a.Id], out var error);
        Assert.Null(error);
        Assert.Single(made);
        made = SketchCommands.AddConstraint(s, ConstraintKind.Coincident, [a.Points[1], b.Points[0]], out error);
        Assert.Null(error);
        var r = SketchCommands.Settle(s, made, out error);
        Assert.Null(error);
        Assert.True(r.Solved);
        Assert.True(s.P(a.Points[1]).AlmostEquals(s.P(b.Points[0]), 1e-9));
        Assert.Equal(s.P(a.Points[0]).Y, s.P(a.Points[1]).Y, 9);
    }

    [Fact]
    public void Point_and_line_with_coincident_puts_the_point_on_the_line()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new(0, 0), new(20, 0));
        var p = s.AddPointGeometry(new(5, 3));
        var made = SketchCommands.AddConstraint(s, ConstraintKind.Coincident, [p.Id, line.Id], out _);
        Assert.Equal(ConstraintKind.PointOnObject, s.Constraint(Assert.Single(made))!.Kind);
        SketchCommands.Settle(s, made, out _);
        Assert.Equal(0, Sketch.SignedDistance(s.P(p.Points[0]), s.P(line.Points[0]), s.P(line.Points[1])), 9);
    }

    [Fact]
    public void Wrong_selection_gives_a_reason()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new(0, 0), new(20, 0));
        Assert.Empty(SketchCommands.AddConstraint(s, ConstraintKind.Tangent, [line.Id], out var error));
        Assert.False(string.IsNullOrEmpty(error));
        Assert.Null(SketchCommands.AddDimension(s, [], null, out error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Dimension_chooses_by_selection_and_measures()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new(0, 0), new(30, 40));
        var circle = s.AddCircle(new(100, 0), 7);
        var arc = s.AddArc(new(0, 100), new(5, 100), new(0, 105));
        var other = s.AddLine(new(0, 0), new(10, 0));

        var length = SketchCommands.AddDimension(s, [line.Id], null, out _)!;
        Assert.Equal(ConstraintKind.Distance, length.Kind);
        Assert.Equal("50", length.Expression);

        var diameter = SketchCommands.AddDimension(s, [circle.Id], null, out _)!;
        Assert.Equal(ConstraintKind.Diameter, diameter.Kind);
        Assert.Equal("14", diameter.Expression);

        var radius = SketchCommands.AddDimension(s, [arc.Id], null, out _)!;
        Assert.Equal(ConstraintKind.Radius, radius.Kind);
        Assert.Equal("5", radius.Expression);

        var angle = SketchCommands.AddDimension(s, [other.Id, line.Id], null, out _)!;
        Assert.Equal(ConstraintKind.Angle, angle.Kind);
        Assert.Equal(53.1301, double.Parse(angle.Expression!, System.Globalization.CultureInfo.InvariantCulture), 4);

        var horizontal = SketchCommands.AddDimension(s, [line.Id], ConstraintKind.HorizontalDistance, out _)!;
        Assert.Equal("30", horizontal.Expression);
    }

    [Fact]
    public void Dimension_that_over_constrains_becomes_a_reference()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new(0, 0), new(30, 0));
        s.AddConstraint(ConstraintKind.Coincident, [line.Points[0], Sketch.OriginId]);
        s.AddConstraint(ConstraintKind.Horizontal, [line.Id]);
        s.AddConstraint(ConstraintKind.Distance, [line.Id], expression: "30");
        SketchSolver.Solve(s);
        var extra = SketchCommands.AddDimension(s, [line.Id], ConstraintKind.HorizontalDistance, out _)!;
        var r = SketchCommands.Settle(s, [extra.Id], out var error);
        Assert.NotNull(error);
        Assert.True(extra.Reference);
        Assert.Equal(SketchStatus.FullyConstrained, r.Status);
    }

    [Fact]
    public void Constraint_that_repeats_others_is_not_added()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new(0, 0), new(30, 0));
        s.AddConstraint(ConstraintKind.Horizontal, [line.Id]);
        SketchSolver.Solve(s);
        var made = SketchCommands.AddConstraint(s, ConstraintKind.Horizontal, [line.Id], out _);
        SketchCommands.Settle(s, made, out var error);
        Assert.NotNull(error);
        Assert.Single(s.Constraints);
    }

    [Fact]
    public void Midpoint_replaces_a_point_on_the_same_line()
    {
        var s = Sketch.CreateNew();
        var vertical = s.AddLine(new(0, 0), new(0, 40));
        var horizontal = s.AddLine(new(0, 10), new(30, 10));
        var on = s.AddConstraint(ConstraintKind.PointOnObject, [horizontal.Points[0], vertical.Id]);
        s.AddConstraint(ConstraintKind.Horizontal, [horizontal.Id]);
        SketchSolver.Solve(s);
        var made = SketchCommands.AddConstraint(s, ConstraintKind.Midpoint, [horizontal.Points[0], vertical.Id], out _);
        var r = SketchCommands.Settle(s, made, out var error);
        Assert.Null(error);
        Assert.True(r.Solved);
        Assert.Null(s.Constraint(on.Id));
        Assert.NotNull(s.Constraint(Assert.Single(made)));
        var middle = (s.P(vertical.Points[0]) + s.P(vertical.Points[1])) / 2;
        Assert.True(s.P(horizontal.Points[0]).AlmostEquals(middle, 1e-9));
        Assert.Equal(middle.Y, s.P(horizontal.Points[1]).Y, 9);
    }

    [Fact]
    public void Coincident_with_an_end_replaces_a_point_on_that_line()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new(0, 0), new(40, 0));
        var p = s.AddPointGeometry(new(10, 0));
        var on = s.AddConstraint(ConstraintKind.PointOnObject, [p.Points[0], line.Id]);
        SketchSolver.Solve(s);
        var made = SketchCommands.AddConstraint(s, ConstraintKind.Coincident, [line.Points[1], p.Points[0]], out _);
        var r = SketchCommands.Settle(s, made, out var error);
        Assert.Null(error);
        Assert.True(r.Solved);
        Assert.Null(s.Constraint(on.Id));
        Assert.True(s.P(p.Points[0]).AlmostEquals(s.P(line.Points[1]), 1e-9));
    }

    [Fact]
    public void Refused_midpoint_keeps_the_point_on_the_line()
    {
        var s = Sketch.CreateNew();
        var vertical = s.AddLine(new(0, 0), new(0, 40));
        var p = s.AddPointGeometry(new(0, 10));
        var on = s.AddConstraint(ConstraintKind.PointOnObject, [p.Points[0], vertical.Id]);
        s.AddConstraint(ConstraintKind.Fix, [p.Points[0]], [0, 10]);
        s.AddConstraint(ConstraintKind.Fix, [vertical.Points[0]], [0, 0]);
        s.AddConstraint(ConstraintKind.Fix, [vertical.Points[1]], [0, 40]);
        SketchSolver.Solve(s);
        var made = SketchCommands.AddConstraint(s, ConstraintKind.Midpoint, [p.Points[0], vertical.Id], out _);
        SketchCommands.Settle(s, made, out var error);
        Assert.NotNull(error);
        Assert.NotNull(s.Constraint(on.Id));
        Assert.Null(s.Constraint(Assert.Single(made)));
    }

    /// <summary>A fully constrained 60 x 30 rectangle with its lower left corner on the origin.</summary>
    private static (Sketch S, SketchGeometry[] Lines) Rectangle()
    {
        var s = Sketch.CreateNew();
        Point2[] p = [new(0, 0), new(60, 0), new(60, 30), new(0, 30)];
        var l = new SketchGeometry[4];
        for (var i = 0; i < 4; i++) l[i] = s.AddLine(p[i], p[(i + 1) % 4]);
        for (var i = 0; i < 4; i++) s.AddConstraint(ConstraintKind.Coincident, [l[i].Points[1], l[(i + 1) % 4].Points[0]]);
        s.AddConstraint(ConstraintKind.Horizontal, [l[0].Id]);
        s.AddConstraint(ConstraintKind.Horizontal, [l[2].Id]);
        s.AddConstraint(ConstraintKind.Vertical, [l[1].Id]);
        s.AddConstraint(ConstraintKind.Vertical, [l[3].Id]);
        s.AddConstraint(ConstraintKind.Coincident, [l[0].Points[0], Sketch.OriginId]);
        s.AddConstraint(ConstraintKind.Distance, [l[0].Id], expression: "60");
        s.AddConstraint(ConstraintKind.Distance, [l[1].Id], expression: "30");
        Assert.Equal(SketchStatus.FullyConstrained, SketchSolver.Solve(s).Status);
        return (s, l);
    }

    [Fact]
    public void Fillet_all_corners_keeps_the_rectangle_determined()
    {
        var (s, l) = Rectangle();
        var corners = l.Select(x => x.Points[0]).ToList();
        var made = SketchCommands.RoundCorners(s, corners, "5", chamfer: false, out var error);
        Assert.Null(error);
        Assert.NotEmpty(made);
        var r = SketchCommands.Settle(s, made, out error);
        Assert.Null(error);
        Assert.True(r.Solved);
        Assert.Equal(SketchStatus.FullyConstrained, r.Status);
        var outline = Assert.Single(s.Outlines());
        Assert.True(outline.Closed);
        Assert.Equal(2 * (60 + 30) - 8 * 5 + 2 * Math.PI * 5, outline.Length, 6);
        // The corner on the origin stays there as a construction point; the rounded outline starts 5 from it.
        Assert.Equal(0, outline.Flatten(0.001).Min(p => p.X), 6);
        Assert.Equal(0, outline.Flatten(0.001).Min(p => p.Y), 6);
    }

    [Fact]
    public void Fillet_radius_follows_a_variable()
    {
        var (s, l) = Rectangle();
        s.Variables.Add(new SketchVariable { Name = "R", Expression = "4" });
        var made = SketchCommands.RoundCorners(s, [l[1].Points[0]], "R", chamfer: false, out _);
        SketchCommands.Settle(s, made, out _);
        s.Variables[0].Expression = "8";
        Assert.True(SketchSolver.Solve(s).Solved);
        var arc = s.Geometry.Single(g => g.Kind == SketchGeometryKind.Arc);
        Assert.Equal(8, s.CircleOf(arc).Radius, 7);
        Assert.Equal(60 - 8, s.P(l[0].Points[1]).X, 7);
    }

    [Fact]
    public void Chamfer_cuts_the_same_length_off_both_lines()
    {
        var (s, l) = Rectangle();
        var made = SketchCommands.RoundCorners(s, [l[1].Id, l[2].Id], "3", chamfer: true, out var error);
        Assert.Null(error);
        var r = SketchCommands.Settle(s, made, out error);
        Assert.Null(error);
        Assert.Equal(SketchStatus.FullyConstrained, r.Status);
        Assert.True(s.P(l[1].Points[1]).AlmostEquals(new Point2(60, 27), 1e-7));
        Assert.True(s.P(l[2].Points[0]).AlmostEquals(new Point2(57, 30), 1e-7));
        Assert.Equal(2 * 90 - 6 + 3 * Math.Sqrt(2), Assert.Single(s.Outlines()).Length, 6);
    }

    /// <summary>A quarter disc: a line along X, the arc of radius 20 round the origin, a line down Y.</summary>
    private static (Sketch S, SketchGeometry Bottom, SketchGeometry Arc, SketchGeometry Left) QuarterDisc()
    {
        var s = Sketch.CreateNew();
        var bottom = s.AddLine(new(0, 0), new(20, 0));
        var arc = s.AddArc(new(0, 0), new(20, 0), new(0, 20));
        var left = s.AddLine(new(0, 20), new(0, 0));
        s.AddConstraint(ConstraintKind.Coincident, [bottom.Points[1], arc.Points[1]]);
        s.AddConstraint(ConstraintKind.Coincident, [arc.Points[2], left.Points[0]]);
        s.AddConstraint(ConstraintKind.Coincident, [left.Points[1], bottom.Points[0]]);
        s.AddConstraint(ConstraintKind.Coincident, [arc.Points[0], bottom.Points[0]]);
        return (s, bottom, arc, left);
    }

    [Fact]
    public void Fillet_between_a_line_and_an_arc_touches_both()
    {
        var (s, bottom, arc, _) = QuarterDisc();
        var made = SketchCommands.RoundCorners(s, [bottom.Id, arc.Id], "3", chamfer: false, out var error);
        Assert.Null(error);
        var r = SketchCommands.Settle(s, made, out error);
        Assert.Null(error);
        Assert.True(r.Solved);
        var round = s.Geometry.Last(g => g.Kind == SketchGeometryKind.Arc);
        var (center, radius) = s.CircleOf(round);
        // Inside the disc: 3 above the line and 3 inside the arc of radius 20.
        Assert.Equal(3, radius, 6);
        Assert.True(center.AlmostEquals(new Point2(Math.Sqrt(17 * 17 - 9), 3), 1e-6), $"{center}");
        // The arc keeps its centre and radius, its end moves to where the round touches it.
        Assert.Equal(20, s.CircleOf(arc).Radius, 6);
        Assert.True(s.P(arc.Points[1]).AlmostEquals(center * (20.0 / 17), 1e-6), $"{s.P(arc.Points[1])}");
        Assert.True(s.P(bottom.Points[1]).AlmostEquals(new Point2(center.X, 0), 1e-6));
        Assert.True(Assert.Single(s.Outlines()).Closed);
    }

    [Fact]
    public void Chamfer_between_a_line_and_an_arc_cuts_the_same_distance_from_the_corner()
    {
        var (s, bottom, arc, _) = QuarterDisc();
        var made = SketchCommands.RoundCorners(s, [bottom.Points[1]], "4", chamfer: true, out var error);
        Assert.Null(error);
        Assert.True(SketchCommands.Settle(s, made, out _).Solved);
        Assert.True(s.P(bottom.Points[1]).AlmostEquals(new Point2(16, 0), 1e-6));
        var onArc = s.P(arc.Points[1]);
        Assert.Equal(4, Point2.Distance(onArc, new Point2(20, 0)), 6);
        Assert.Equal(20, onArc.Length, 6);
        Assert.True(onArc.Y > 0);
    }

    [Fact]
    public void Fillet_between_two_arcs_lies_inside_both()
    {
        // A lens of two arcs of radius 10, their centres 10 apart; the corners at (5, ±8.66).
        var s = Sketch.CreateNew();
        var h = Math.Sqrt(75);
        var right = s.AddArc(new(0, 0), new(5, -h), new(5, h));
        var left = s.AddArc(new(10, 0), new(5, h), new(5, -h));
        s.AddConstraint(ConstraintKind.Coincident, [right.Points[2], left.Points[1]]);
        s.AddConstraint(ConstraintKind.Coincident, [left.Points[2], right.Points[1]]);
        var made = SketchCommands.RoundCorners(s, [right.Points[2]], "1", chamfer: false, out var error);
        Assert.Null(error);
        Assert.True(SketchCommands.Settle(s, made, out error).Solved, error);
        var round = s.Geometry.Last(g => g.Kind == SketchGeometryKind.Arc);
        var (center, radius) = s.CircleOf(round);
        Assert.Equal(1, radius, 6);
        // 9 from both centres.
        Assert.True(center.AlmostEquals(new Point2(5, Math.Sqrt(81 - 25)), 1e-6), $"{center}");
        Assert.Equal(10, s.CircleOf(right).Radius, 6);
        Assert.Equal(10, s.CircleOf(left).Radius, 6);
        Assert.True(Assert.Single(s.Outlines()).Closed);
    }

    [Fact]
    public void Fillet_where_a_line_runs_on_into_an_arc_gives_a_reason()
    {
        // A line going on smoothly into an arc has no corner to round.
        var s = Sketch.CreateNew();
        var line = s.AddLine(new(0, 0), new(10, 0));
        var arc = s.AddArc(new(10, 5), new(10, 0), new(15, 5));
        s.AddConstraint(ConstraintKind.Coincident, [line.Points[1], arc.Points[1]]);
        Assert.Empty(SketchCommands.RoundCorners(s, [line.Points[1]], "1", chamfer: false, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Fillet_too_large_or_without_corner_gives_a_reason()
    {
        var (s, l) = Rectangle();
        Assert.Empty(SketchCommands.RoundCorners(s, [l[0].Points[0]], "40", chamfer: false, out var error));
        Assert.False(string.IsNullOrEmpty(error));
        Assert.Empty(SketchCommands.RoundCorners(s, [l[0].Id], "2", chamfer: false, out error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Tangent_data_keeps_the_side_and_the_kind_of_touching()
    {
        var s = Sketch.CreateNew();
        var big = s.AddCircle(new(0, 0), 10);
        var inside = s.AddCircle(new(3, 0), 6);
        var outside = s.AddCircle(new(18, 0), 7);
        Assert.Equal(-1, SketchCommands.TangentData(s, big.Id, inside.Id)[0]);
        Assert.Equal(1, SketchCommands.TangentData(s, big.Id, outside.Id)[0]);
        var made = SketchCommands.AddConstraint(s, ConstraintKind.Tangent, [big.Id, inside.Id], out _);
        var r = SketchCommands.Settle(s, made, out _);
        Assert.True(r.Solved);
        var (c1, r1) = s.CircleOf(big);
        var (c2, r2) = s.CircleOf(inside);
        Assert.Equal(Math.Abs(r1 - r2), Point2.Distance(c1, c2), 7);
    }

    [Fact]
    public void A_dimension_formula_uses_another_dimension_by_its_name()
    {
        var s = Sketch.CreateNew();
        var a = s.AddLine(new(0, 0), new(10, 0));
        var b = s.AddLine(new(0, 20), new(8, 20));
        var first = SketchCommands.AddDimension(s, [a.Id], null, out _)!;
        var second = SketchCommands.AddDimension(s, [b.Id], null, out _)!;
        Assert.Equal("d1", first.Name);
        Assert.Equal("d2", second.Name);

        second.Expression = "d1 / 3";
        var r = SketchCommands.Settle(s, [first.Id, second.Id], out var error);
        Assert.Null(error);
        Assert.Empty(r.ExpressionErrors);
        Assert.Equal(10.0 / 3, s.Measure(second), 7);

        // Changing the first one changes the second one.
        first.Expression = "12";
        SketchSolver.Solve(s);
        Assert.Equal(4, s.Measure(second), 7);

        // The name alone takes the value (as "=" in SolidWorks).
        second.Expression = "d1";
        SketchSolver.Solve(s);
        Assert.Equal(12, s.Measure(second), 7);

        // A reference dimension gives its measured value; a variable can use dimensions too.
        var c = s.AddLine(new(0, 40), new(6, 40));
        var reference = SketchCommands.AddDimension(s, [c.Id], null, out _)!;
        reference.Reference = true;
        s.Variables.Add(new SketchVariable { Name = "Half", Expression = $"{reference.Name} / 2" });
        Assert.Equal(3, s.NamedValues(out _)["Half"], 7);
    }

    [Fact]
    public void A_selection_fits_a_constraint_completely_partly_or_not_at_all()
    {
        var s = Sketch.CreateNew();
        var a = s.AddLine(new(0, 0), new(10, 0));
        var b = s.AddLine(new(0, 20), new(8, 25));
        var circle = s.AddCircle(new(30, 0), 5);
        int p1 = a.Points[0], p2 = b.Points[1];
        SketchCommands.Fit Fit(ConstraintKind? kind, params int[] sel) => SketchCommands.FitOf(s, kind, false, sel);
        SketchCommands.Fit Dim(ConstraintKind? kind, params int[] sel) => SketchCommands.FitOf(s, kind, true, sel);

        // Nothing selected: every constraint can be chosen first.
        Assert.Equal(SketchCommands.Fit.Partial, Fit(ConstraintKind.Parallel));
        Assert.Equal(SketchCommands.Fit.Complete, Fit(ConstraintKind.Horizontal, b.Id));
        Assert.Equal(SketchCommands.Fit.Partial, Fit(ConstraintKind.Horizontal, p1));
        Assert.Equal(SketchCommands.Fit.Complete, Fit(ConstraintKind.Horizontal, p1, p2));
        Assert.Equal(SketchCommands.Fit.Partial, Fit(ConstraintKind.Parallel, a.Id));
        Assert.Equal(SketchCommands.Fit.Complete, Fit(ConstraintKind.Parallel, a.Id, b.Id));
        Assert.Equal(SketchCommands.Fit.No, Fit(ConstraintKind.Parallel, circle.Id));
        Assert.Equal(SketchCommands.Fit.Complete, Fit(ConstraintKind.Tangent, a.Id, circle.Id));
        Assert.Equal(SketchCommands.Fit.Partial, Fit(ConstraintKind.Midpoint, p2));
        Assert.Equal(SketchCommands.Fit.Complete, Fit(ConstraintKind.Midpoint, p2, a.Id));
        Assert.Equal(SketchCommands.Fit.No, Fit(ConstraintKind.Midpoint, p2, circle.Id));
        Assert.Equal(SketchCommands.Fit.Partial, Fit(ConstraintKind.Symmetric, p1, p2));
        Assert.Equal(SketchCommands.Fit.Complete, Fit(ConstraintKind.Coincident, p2, circle.Id));

        // Dimensions: one line is complete (its length), one point waits for a second point or a line.
        Assert.Equal(SketchCommands.Fit.Complete, Dim(null, a.Id));
        Assert.Equal(SketchCommands.Fit.Partial, Dim(null, p1));
        Assert.Equal(SketchCommands.Fit.Complete, Dim(null, a.Id, b.Id));
        Assert.Equal(SketchCommands.Fit.No, Dim(ConstraintKind.Radius, a.Id));
        Assert.Equal(SketchCommands.Fit.Complete, Dim(ConstraintKind.Radius, circle.Id));

        // What fits completely can be added.
        Assert.NotEmpty(SketchCommands.AddConstraint(s, ConstraintKind.Midpoint, [p2, a.Id], out _));
        Assert.False(string.IsNullOrEmpty(SketchCommands.WhatToPick(ConstraintKind.Parallel, false)));
        Assert.False(string.IsNullOrEmpty(SketchCommands.WhatToPick(null, true)));
    }

    [Fact]
    public void Dimensions_that_refer_to_each_other_are_an_error()
    {
        var s = Sketch.CreateNew();
        var a = s.AddLine(new(0, 0), new(10, 0));
        var b = s.AddLine(new(0, 20), new(8, 20));
        var first = SketchCommands.AddDimension(s, [a.Id], null, out _)!;
        var second = SketchCommands.AddDimension(s, [b.Id], null, out _)!;
        first.Expression = "d2 * 2";
        second.Expression = "d1 / 3";
        var r = SketchSolver.Solve(s);
        Assert.Contains(first.Id, r.ExpressionErrors.Keys);
        Assert.Contains(second.Id, r.ExpressionErrors.Keys);
    }

    [Fact]
    public void Dimensions_of_older_sketches_get_names_in_the_order_they_were_made()
    {
        var s = Sketch.CreateNew();
        var a = s.AddLine(new(0, 0), new(10, 0));
        var b = s.AddLine(new(0, 20), new(8, 20));
        SketchCommands.AddDimension(s, [b.Id], null, out _);
        SketchCommands.AddDimension(s, [a.Id], null, out _);
        // Saved before dimensions had names.
        foreach (var c in s.Constraints) c.Name = null;
        var loaded = Sketch.Deserialize(s.Serialize());
        Assert.Equal(["d1", "d2"], loaded.Constraints.Where(c => c.IsDimension).OrderBy(c => c.Id).Select(c => c.Name));
        // A new one takes the next number; a variable called d3 is skipped.
        loaded.Variables.Add(new SketchVariable { Name = "d3", Expression = "1" });
        Assert.Equal("d4", loaded.NextDimensionName());
    }
}
