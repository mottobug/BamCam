using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>Trim, extend, offset, patterns, slot, polygon, tangent arc, concentric and collinear in the sketch.</summary>
public class SketchEditingTests
{
    private static SketchSolveResult Settle(Sketch s, IEnumerable<int> made)
    {
        var r = SketchCommands.Settle(s, made.Where(id => s.Constraint(id) != null).ToList(), out var error);
        Assert.Null(error);
        Assert.Empty(r.Redundant);
        Assert.Empty(r.Conflicting);
        return r;
    }

    /// <summary>A rectangle 0..40 x 0..20, fully constrained.</summary>
    private static (Sketch S, SketchGeometry[] Lines, SketchConstraint Width) Rectangle()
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
        var width = s.AddConstraint(ConstraintKind.Distance, [lines[0].Id], expression: "40");
        made.Add(width.Id);
        made.Add(s.AddConstraint(ConstraintKind.Distance, [lines[1].Id], expression: "20").Id);
        var r = Settle(s, made);
        Assert.Equal(SketchStatus.FullyConstrained, r.Status);
        return (s, lines, width);
    }

    [Fact]
    public void Concentric_and_collinear()
    {
        var s = Sketch.CreateNew();
        var a = s.AddCircle(new(0, 0), 5);
        var b = s.AddCircle(new(1, 0.5), 2);
        var made = SketchCommands.AddConstraint(s, ConstraintKind.Concentric, [a.Id, b.Id], out var error);
        Assert.Null(error);
        Settle(s, made);
        Assert.True(s.P(a.Points[0]).AlmostEquals(s.P(b.Points[0]), 1e-9));

        var l1 = s.AddLine(new(0, 10), new(10, 10));
        var l2 = s.AddLine(new(15, 11), new(25, 12));
        made = SketchCommands.AddConstraint(s, ConstraintKind.Collinear, [l1.Id, l2.Id], out error);
        Assert.Null(error);
        Settle(s, made);
        Assert.Equal(0, Sketch.SignedDistance(s.P(l2.Points[0]), s.P(l1.Points[0]), s.P(l1.Points[1])), 9);
        Assert.Equal(0, Sketch.SignedDistance(s.P(l2.Points[1]), s.P(l1.Points[0]), s.P(l1.Points[1])), 9);
    }

    [Fact]
    public void A_slot_has_five_degrees_of_freedom()
    {
        var s = Sketch.CreateNew();
        var before = SketchSolver.Solve(s).DegreesOfFreedom;
        var added = new List<int>();
        SketchEditing.AddSlot(s, new(0, 0), new(30, 10), 4, false, added);
        var r = Settle(s, added);
        Assert.Equal(before + 5, r.DegreesOfFreedom);
        Assert.Single(s.Outlines());
        Assert.True(s.Outlines()[0].Closed);
    }

    [Fact]
    public void A_polygon_has_four_degrees_of_freedom()
    {
        var s = Sketch.CreateNew();
        var before = SketchSolver.Solve(s).DegreesOfFreedom;
        var added = new List<int>();
        SketchEditing.AddPolygon(s, new(0, 0), new(10, 0), 6, false, added);
        var r = Settle(s, added);
        Assert.Equal(before + 4, r.DegreesOfFreedom);
        var outline = Assert.Single(s.Outlines());
        Assert.Equal(6, outline.Count);
    }

    [Fact]
    public void A_tangent_arc_goes_on_from_a_line()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new(0, 0), new(10, 0));
        var added = new List<int>();
        var made = SketchEditing.AddTangentArc(s, line.Points[1], new(20, 10), false, added);
        Assert.NotNull(made);
        var (arc, far) = made!.Value;
        Settle(s, added);
        // Turning left: centre above the end of the line, the arc ending at the clicked point.
        Assert.True(s.P(arc.Points[0]).AlmostEquals(new(10, 10), 1e-6));
        Assert.True(s.P(far).AlmostEquals(new(20, 10), 1e-6));
        // Tangent: the radius at the joint is at right angles to the line.
        Assert.Equal(0, Point2.Dot(s.P(arc.Points[1]) - s.P(arc.Points[0]), new Point2(1, 0)), 6);
        // From the end of that arc on.
        var next = SketchEditing.AddTangentArc(s, far, new(10, 20), false, added);
        Assert.NotNull(next);
        Settle(s, added);
    }

    [Fact]
    public void Trim_cuts_a_line_back_to_the_crossing_line()
    {
        var s = Sketch.CreateNew();
        var h = s.AddLine(new(0, 0), new(20, 0));
        var v = s.AddLine(new(10, -5), new(10, 5));
        var piece = SketchEditing.PieceAt(s, h.Id, new(15, 0));
        Assert.NotNull(piece);
        Assert.False(piece!.Whole);
        var made = SketchEditing.Trim(s, piece);
        Settle(s, made);
        Assert.True(s.P(h.Points[1]).AlmostEquals(new(10, 0), 1e-9));
        Assert.Contains(s.Constraints, c => c.Kind == ConstraintKind.PointOnObject && c.Refs.SequenceEqual([h.Points[1], v.Id]));
    }

    [Fact]
    public void Trim_out_of_the_middle_leaves_two_lines_in_line()
    {
        var s = Sketch.CreateNew();
        var h = s.AddLine(new(0, 0), new(30, 0));
        s.AddLine(new(10, -5), new(10, 5));
        s.AddLine(new(20, -5), new(20, 5));
        var lines = s.Geometry.Count(g => g.Kind == SketchGeometryKind.Line);
        var made = SketchEditing.Trim(s, SketchEditing.PieceAt(s, h.Id, new(15, 0))!);
        Settle(s, made);
        Assert.Equal(lines + 1, s.Geometry.Count(g => g.Kind == SketchGeometryKind.Line));
        Assert.True(s.P(h.Points[1]).AlmostEquals(new(10, 0), 1e-9));
        Assert.Contains(s.Constraints, c => c.Kind == ConstraintKind.Collinear);
    }

    [Fact]
    public void Trim_turns_a_circle_into_an_arc_and_deletes_a_line_without_crossings()
    {
        var s = Sketch.CreateNew();
        var circle = s.AddCircle(new(0, 0), 10);
        s.AddLine(new(-20, 0), new(20, 0));
        var made = SketchEditing.Trim(s, SketchEditing.PieceAt(s, circle.Id, new(0, -10))!);
        Settle(s, made);
        Assert.Equal(SketchGeometryKind.Arc, circle.Kind);
        // The upper half is left: from (10, 0) counter-clockwise to (−10, 0).
        Assert.True(s.P(circle.Points[1]).AlmostEquals(new(10, 0), 1e-9));
        Assert.True(s.P(circle.Points[2]).AlmostEquals(new(-10, 0), 1e-9));

        var lone = s.AddLine(new(50, 50), new(60, 50));
        var piece = SketchEditing.PieceAt(s, lone.Id, new(55, 50))!;
        Assert.True(piece.Whole);
        SketchEditing.Trim(s, piece);
        Assert.Null(s.Geo(lone.Id));
    }

    [Fact]
    public void Extend_runs_a_line_on_to_the_next_line()
    {
        var s = Sketch.CreateNew();
        var h = s.AddLine(new(0, 0), new(5, 0));
        var v = s.AddLine(new(12, -5), new(12, 5));
        var made = SketchEditing.Extend(s, h.Id, new(4, 0), out var error);
        Assert.Null(error);
        Settle(s, made);
        Assert.True(s.P(h.Points[1]).AlmostEquals(new(12, 0), 1e-9));
        Assert.Contains(s.Constraints, c => c.Kind == ConstraintKind.PointOnObject && c.Refs.SequenceEqual([h.Points[1], v.Id]));
        // Nothing beyond the start.
        Assert.Empty(SketchEditing.Extend(s, h.Id, new(0.5, 0), out error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Offset_of_a_rectangle_follows_it_and_adds_no_freedom()
    {
        var (s, lines, width) = Rectangle();
        var made = SketchEditing.Offset(s, lines.Select(l => l.Id).ToList(), "3", new(-1, 10), out var error);
        Assert.Null(error);
        var r = Settle(s, made);
        Assert.Equal(SketchStatus.FullyConstrained, r.Status);
        var outlines = s.Outlines().OrderByDescending(o => o.SignedArea()).ToList();
        Assert.Equal(2, outlines.Count);
        Assert.Equal(46 * 26, Math.Abs(outlines[0].SignedArea()), 6);
        // The original wider: the copy follows.
        width.Expression = "50";
        Assert.True(SketchSolver.Solve(s).Solved);
        Assert.Equal(56 * 26, Math.Abs(s.Outlines().Max(o => Math.Abs(o.SignedArea()))), 6);
        // The offset dimension changed.
        s.Constraints.Single(c => c.Kind == ConstraintKind.Offset).Expression = "5";
        Assert.True(SketchSolver.Solve(s).Solved);
        Assert.Equal(60 * 30, Math.Abs(s.Outlines().Max(o => Math.Abs(o.SignedArea()))), 6);
    }

    [Fact]
    public void Offset_inside_a_slot_keeps_its_arcs_tangent()
    {
        var s = Sketch.CreateNew();
        var added = new List<int>();
        var slot = SketchEditing.AddSlot(s, new(0, 0), new(30, 0), 5, false, added);
        Settle(s, added);
        var before = SketchSolver.Solve(s).DegreesOfFreedom;
        var made = SketchEditing.Offset(s, slot.Take(4).Select(g => g.Id).ToList(), "2", new(15, 0), out var error);
        Assert.Null(error);
        var r = Settle(s, made);
        Assert.Equal(before, r.DegreesOfFreedom);
        var inner = s.Outlines().MinBy(o => Math.Abs(o.SignedArea()))!;
        Assert.Equal(30 * 6 + Math.PI * 9, Math.Abs(inner.SignedArea()), 4);
    }

    [Fact]
    public void Offset_of_an_open_chain_and_a_circle()
    {
        var s = Sketch.CreateNew();
        var a = s.AddLine(new(0, 0), new(20, 0));
        var b = s.AddLine(new(20, 0), new(20, 10));
        var circle = s.AddCircle(new(50, 0), 5);
        var join = SketchCommands.AddConstraint(s, ConstraintKind.Coincident, [a.Points[1], b.Points[0]], out _);
        Settle(s, join);
        var before = SketchSolver.Solve(s).DegreesOfFreedom;
        // Above-left of the corner: inside the L.
        var made = SketchEditing.Offset(s, [a.Id, b.Id], "2", new(15, 3), out var error);
        Assert.Null(error);
        var r = Settle(s, made);
        Assert.Equal(before, r.DegreesOfFreedom);
        var copies = made.Select(s.Geo).Where(g => g is { Kind: SketchGeometryKind.Line }).Cast<SketchGeometry>().ToList();
        Assert.True(s.P(copies[0].Points[0]).AlmostEquals(new(0, 2), 1e-9));
        Assert.True(s.P(copies[0].Points[1]).AlmostEquals(new(18, 2), 1e-9));
        Assert.True(s.P(copies[1].Points[1]).AlmostEquals(new(18, 10), 1e-9));

        made = SketchEditing.Offset(s, [circle.Id], "1", new(60, 0), out error);
        Assert.Null(error);
        Settle(s, made);
        Assert.Equal(6, s.Geometry.Last(g => g.Kind == SketchGeometryKind.Circle).Radius, 9);
    }

    [Fact]
    public void A_linear_pattern_follows_its_spacing()
    {
        var s = Sketch.CreateNew();
        var circle = s.AddCircle(new(0, 0), 2);
        var arc = s.AddArc(new(0, 10), new(3, 10), new(0, 13));
        var before = SketchSolver.Solve(s).DegreesOfFreedom;
        var made = SketchEditing.LinearPattern(s, [circle.Id, arc.Id], 4, "10", 0, out var error);
        Assert.Null(error);
        var r = Settle(s, made);
        Assert.Equal(before, r.DegreesOfFreedom);
        Assert.Equal(4, s.Geometry.Count(g => g.Kind == SketchGeometryKind.Circle));
        Assert.Contains(s.Geometry, g => g.Kind == SketchGeometryKind.Circle && s.P(g.Points[0]).AlmostEquals(new(30, 0), 1e-9));
        // A wider spacing moves the copies.
        s.Constraints.Single(c => c.Kind == ConstraintKind.Distance).Expression = "12";
        Assert.True(SketchSolver.Solve(s).Solved);
        var centres = s.Geometry.Where(g => g.Kind == SketchGeometryKind.Circle).Select(g => s.P(g.Points[0])).ToList();
        Assert.True((centres[^1] - centres[0]).AlmostEquals(new(36, 0), 1e-6));
    }

    [Fact]
    public void A_circular_pattern_spaces_the_copies_round()
    {
        var s = Sketch.CreateNew();
        var circle = s.AddCircle(new(20, 0), 3);
        var line = s.AddLine(new(25, 0), new(30, 2));
        var before = SketchSolver.Solve(s).DegreesOfFreedom;
        var made = SketchEditing.CircularPattern(s, [circle.Id, line.Id], 6, "360", new(0, 0), Sketch.OriginId, out var error);
        Assert.Null(error);
        var r = Settle(s, made);
        Assert.Equal(before, r.DegreesOfFreedom);
        Assert.Equal(6, s.Geometry.Count(g => g.Kind == SketchGeometryKind.Circle));
        Assert.Contains(s.Geometry, g => g.Kind == SketchGeometryKind.Circle && s.P(g.Points[0]).AlmostEquals(new(-20, 0), 1e-6));
        Assert.Equal("60", s.Constraints.Single(c => c.Kind == ConstraintKind.Angle).Expression);
    }
}
