using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>Convert Entities: drawing objects taken into a sketch, fixed there and following them.</summary>
public class SketchExternalTests
{
    private static Point2 Same(Point2 p) => p;

    /// <summary>A 40 × 20 polyline with a corner rounded by radius 5, and a circle of radius 4.</summary>
    private static (PolylineEntity Outline, CircleEntity Hole) Objects(CadDocument doc)
    {
        var outline = new PolylineEntity { Closed = true };
        outline.Points.AddRange([
            new Vertex(new Point3(0, 0, 0)), new Vertex(new Point3(40, 0, 0)), new Vertex(new Point3(40, 15, 0), 0.41421356237),
            new Vertex(new Point3(35, 20, 0)), new Vertex(new Point3(0, 20, 0)),
        ]);
        var hole = new CircleEntity { Center = new Point3(10, 10, 0), Diameter = 8 };
        doc.AddEntity(outline);
        doc.AddEntity(hole);
        return (outline, hole);
    }

    [Fact]
    public void Taken_over_geometry_is_fully_determined_without_repeating_constraints()
    {
        var doc = CadDocument.CreateNew();
        var (outline, hole) = Objects(doc);
        var s = Sketch.CreateNew();
        var made = SketchExternal.TakeOver(s, outline, Same, out var error);
        Assert.Null(error);
        made.AddRange(SketchExternal.TakeOver(s, hole, Same, out _));
        Assert.Equal(4, s.Geometry.Count(g => g.Kind == SketchGeometryKind.Line));
        Assert.Single(s.Geometry, g => g.Kind == SketchGeometryKind.Arc);
        Assert.Single(s.Geometry, g => g.Kind == SketchGeometryKind.Circle);
        var r = SketchSolver.Solve(s);
        Assert.True(r.Solved);
        Assert.Empty(r.Redundant);
        Assert.Equal(SketchStatus.FullyConstrained, r.Status);
        var circle = s.Geometry.Single(g => g.Kind == SketchGeometryKind.Circle);
        Assert.Equal(4, circle.Radius, 9);
        Assert.Equal(new Point2(10, 10), s.P(circle.Points[0]));
        // The outlines of the sketch are those of the objects.
        Assert.Equal(2, s.Outlines().Count);
    }

    [Fact]
    public void Taken_over_geometry_follows_its_objects()
    {
        var doc = CadDocument.CreateNew();
        var (outline, hole) = Objects(doc);
        var s = Sketch.CreateNew();
        SketchExternal.TakeOver(s, outline, Same, out _);
        SketchExternal.TakeOver(s, hole, Same, out _);
        // A line of the sketch's own, dimensioned to the taken-over circle.
        var own = s.AddLine(new(60, 0), new(60, 30));
        var circle = s.Geometry.Single(g => g.Kind == SketchGeometryKind.Circle);
        s.AddConstraint(ConstraintKind.Distance, [circle.Points[0], own.Points[0]], expression: "50");
        Assert.True(SketchSolver.Solve(s).Solved);

        // The objects change: the outline moves, the hole grows.
        outline.ApplyTransform(Matrix4.Translation(5, 3, 0));
        hole.Diameter = 12;
        var moved = SketchExternal.Update(s, id => doc.AllEntities().FirstOrDefault(e => e.Id == id), Same, out var missing);
        Assert.Equal(0, missing);
        Assert.Equal(6, moved);
        var r = SketchSolver.Solve(s);
        Assert.True(r.Solved);
        Assert.Empty(r.Redundant);
        Assert.Equal(6, circle.Radius, 9);
        var first = s.Geometry.First(g => g.Kind == SketchGeometryKind.Line);
        Assert.Equal(new Point2(5, 3), s.P(first.Points[0]));
        var arc = s.Geometry.Single(g => g.Kind == SketchGeometryKind.Arc);
        Assert.Equal(40, s.P(arc.Points[0]).X, 6);
        Assert.Equal(18, s.P(arc.Points[0]).Y, 6);

        // The hole deleted: its circle stays where it was.
        doc.RemoveEntity(hole);
        SketchExternal.Update(s, id => doc.AllEntities().FirstOrDefault(e => e.Id == id), Same, out missing);
        Assert.Equal(1, missing);
    }
}
