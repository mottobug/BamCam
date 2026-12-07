using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Sketching;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>
/// Operations on single outlines of a sketch: an operation keeps the outlines it machines by a geometry of each, so
/// that different outlines of one sketch can get different operations.
/// </summary>
public class SketchContourTests
{
    /// <summary>A plate 80 × 50 with a hole of radius 6 at (20, 25) and one of radius 4 at (60, 25), in one sketch.</summary>
    private static (CadDocument Doc, SketchEntity Sketch, Sketch S, SketchGeometry Big, SketchGeometry Small, SketchGeometry[] Plate) Drawing()
    {
        var s = Sketch.CreateNew();
        Point2[] p = [new(0, 0), new(80, 0), new(80, 50), new(0, 50)];
        var lines = Enumerable.Range(0, 4).Select(i => s.AddLine(p[i], p[(i + 1) % 4])).ToArray();
        for (var i = 0; i < 4; i++) s.AddConstraint(ConstraintKind.Coincident, [lines[i].Points[1], lines[(i + 1) % 4].Points[0]]);
        var big = s.AddCircle(new Point2(20, 25), 6);
        var small = s.AddCircle(new Point2(60, 25), 4);
        var sketch = new SketchEntity();
        sketch.SetSketch(s);
        var doc = CadDocument.CreateNew();
        doc.AddEntity(sketch);
        return (doc, sketch, s, big, small, lines);
    }

    private static List<Point2> Cuts(CadDocument doc, MachineOp op)
    {
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        return tp.Moves.Where(m => m.Kind != MoveKind.Rapid && Math.Abs(m.To.Z + 2) < 1e-6).Select(m => m.To.XY).ToList();
    }

    private static ProfileOp Profile(SketchEntity sketch, InsideOutside side)
    {
        var op = new ProfileOp();
        op.PrimitiveIds.Add(sketch.Id);
        op.InsideOutside.Set(side);
        op.ToolDiameter.Set(4);
        op.TargetDepth.Set(-2);
        op.DepthIncrement.Set(2);
        return op;
    }

    [Fact]
    public void Each_outline_knows_the_geometry_it_is_made_of()
    {
        var (_, sketch, _, big, small, plate) = Drawing();
        var contours = sketch.Contours();
        Assert.Equal(3, contours.Count);
        Assert.Contains(contours, c => c.Geometry.SetEquals(plate.Select(g => g.Id)) && c.Key == plate.Min(g => g.Id));
        Assert.Contains(contours, c => c.Geometry.SetEquals([big.Id]) && c.Key == big.Id);
        Assert.Contains(contours, c => c.Geometry.SetEquals([small.Id]));
        Assert.Equal(big.Id, sketch.ContourAt(new Point2(26, 25), 0.5));
        Assert.Equal(plate.Min(g => g.Id), sketch.ContourAt(new Point2(40, 0.2), 0.5));
        Assert.Null(sketch.ContourAt(new Point2(40, 25), 0.5));
    }

    [Fact]
    public void An_operation_on_one_hole_cuts_only_that_hole()
    {
        var (doc, sketch, _, big, _, _) = Drawing();
        var op = Profile(sketch, InsideOutside.Inside);
        op.Contours.Add(new ContourRef(sketch.Id, big.Id));
        doc.ActivePart.Operations.Add(op);

        var cuts = Cuts(doc, op);
        // Inside the big hole (4 from its centre), nowhere near the small one or the plate.
        Assert.Contains(cuts, q => Math.Abs(Point2.Distance(q, new Point2(20, 25)) - 4) < 0.05);
        Assert.DoesNotContain(cuts, q => Point2.Distance(q, new Point2(60, 25)) < 10);
        Assert.DoesNotContain(cuts, q => q.X > 30);
    }

    [Fact]
    public void An_operation_on_the_plate_only_cuts_it_outside_and_not_its_holes()
    {
        var (doc, sketch, _, _, _, plate) = Drawing();
        var op = Profile(sketch, InsideOutside.Outside);
        op.Contours.Add(new ContourRef(sketch.Id, plate[2].Id)); // any line of the plate stands for it
        doc.ActivePart.Operations.Add(op);

        var cuts = Cuts(doc, op);
        Assert.Contains(cuts, q => Math.Abs(q.X - 82) < 0.05 && q.Y >= 0 && q.Y <= 50);
        Assert.DoesNotContain(cuts, q => q.X > 5 && q.X < 75 && q.Y > 5 && q.Y < 45);
    }

    [Fact]
    public void The_chosen_outline_stays_when_the_sketch_is_changed_and_saved()
    {
        var (doc, sketch, s, big, _, _) = Drawing();
        var op = Profile(sketch, InsideOutside.Inside);
        op.Contours.Add(new ContourRef(sketch.Id, big.Id));
        doc.ActivePart.Operations.Add(op);

        // The hole moves and grows; another circle is added in the sketch.
        s.Point(big.Points[0])!.Position = new Point2(25, 30);
        big.Radius = 7;
        s.AddCircle(new Point2(40, 10), 3);
        sketch.SetSketch(s);

        var again = CbReader.Parse(CbWriter.ToString(doc));
        var op2 = again.Parts.SelectMany(p => p.Operations).OfType<ProfileOp>().Single();
        Assert.Equal([new ContourRef(sketch.Id, big.Id)], op2.Contours);
        var cuts = Cuts(again, op2);
        Assert.Contains(cuts, q => Math.Abs(Point2.Distance(q, new Point2(25, 30)) - 5) < 0.05);
        Assert.DoesNotContain(cuts, q => Point2.Distance(q, new Point2(40, 10)) < 6);
    }

    [Fact]
    public void A_slot_whose_lines_end_a_hair_beside_its_arcs_is_one_closed_outline()
    {
        // Two half circles of radius 1.5 round (14, 18) and (14, 32), and two vertical lines touching them, whose ends
        // the solver left 2.3e-5 along the tangent from the arc ends (as in Riemenspanner.cb).
        var s = Sketch.CreateNew();
        var bottom = s.AddArc(new Point2(14, 18), new Point2(12.5, 18), new Point2(15.5, 18));
        var top = s.AddArc(new Point2(14, 32), new Point2(15.5, 32), new Point2(12.5, 32));
        var right = s.AddLine(new Point2(15.5, 18 + 2.3e-5), new Point2(15.5, 32 + 2.3e-5));
        var left = s.AddLine(new Point2(12.5, 32 + 2.3e-5), new Point2(12.5, 18));
        var sketch = new SketchEntity();
        sketch.SetSketch(s);

        var contour = Assert.Single(sketch.Contours());
        Assert.True(contour.Path.Closed);
        Assert.True(contour.Geometry.SetEquals([bottom.Id, top.Id, right.Id, left.Id]));
    }

    [Fact]
    public void Without_chosen_outlines_the_whole_sketch_is_machined()
    {
        var (doc, sketch, _, _, _, _) = Drawing();
        var op = Profile(sketch, InsideOutside.Inside);
        doc.ActivePart.Operations.Add(op);
        Assert.Equal(3, op.PathsOf(sketch).Count());
        var xml = CbWriter.ToString(doc);
        Assert.DoesNotContain("BamCamContours", xml);
    }
}
