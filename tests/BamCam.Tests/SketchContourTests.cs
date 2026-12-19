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
    public void A_chosen_outline_is_kept_by_all_its_edges_and_survives_deleting_one()
    {
        var (doc, sketch, s, _, _, plate) = Drawing();
        var key = plate.Min(g => g.Id);
        var refs = ContourRef.ForKeys(sketch, [key]);
        Assert.Equal(plate.Select(g => g.Id).Order(), refs.Select(r => r.Geometry));
        var op = Profile(sketch, InsideOutside.Outside);
        op.Contours.AddRange(refs);
        doc.ActivePart.Operations.Add(op);

        // The edge the outline was known by goes: the rest of the plate stays chosen (open now), the holes do not.
        s.Remove([plate[0].Id]);
        sketch.SetSketch(s);
        var path = Assert.Single(op.PathsOf(sketch));
        Assert.False(path.Closed);
        Assert.Equal(3, path.SegmentCount);
    }

    [Fact]
    public void An_outline_chosen_by_a_deleted_edge_is_reported()
    {
        // As drawings saved before: the outline known by one edge only, and that edge deleted in the sketch.
        var (doc, sketch, s, _, _, plate) = Drawing();
        var op = Profile(sketch, InsideOutside.Outside);
        op.Name = "Plate";
        op.Contours.Add(new ContourRef(sketch.Id, plate[0].Id));
        doc.ActivePart.Operations.Add(op);
        s.Remove([plate[0].Id]);
        sketch.SetSketch(s);
        Assert.Empty(op.PathsOf(sketch));
        var warning = Assert.Single(ToolpathGenerator.Generate(doc, op).Warnings);
        Assert.Contains($"sketch {sketch.Id}", warning);
        Assert.Contains("Primitive IDs", warning);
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

    // ---------------------------------------- single edges (Alt + click), e.g. the groove of a lathe profile

    /// <summary>
    /// A lathe profile in one sketch (drawing X = lathe Z + 40, Y = -radius): radius 10 from Z -40 to -20, a groove
    /// down to radius 6 from Z -20 to -12, radius 10 again up to the end at Z 2.
    /// </summary>
    private static (CadDocument Doc, SketchEntity Sketch, SketchGeometry[] Groove) LatheProfile()
    {
        var s = Sketch.CreateNew();
        Point2[] p = [new(0, -10), new(20, -10), new(20, -6), new(28, -6), new(28, -10), new(42, -10)];
        var lines = Enumerable.Range(0, p.Length - 1).Select(i => s.AddLine(p[i], p[i + 1])).ToArray();
        for (var i = 0; i < lines.Length - 1; i++) s.AddConstraint(ConstraintKind.Coincident, [lines[i].Points[1], lines[i + 1].Points[0]]);
        var sketch = new SketchEntity();
        sketch.SetSketch(s);
        var doc = CadDocument.CreateNew();
        doc.Machining.MachiningOrigin = new OptionalPoint(new Point3(40, 0, 0));
        doc.Machining.Stock = new Stock { PMin = new Point3(-40, -12, -12), PMax = new Point3(2, 12, 12) };
        doc.AddEntity(sketch);
        return (doc, sketch, lines[1..4]);
    }

    [Fact]
    public void Edges_next_to_each_other_are_one_path()
    {
        var (_, sketch, groove) = LatheProfile();
        // The whole profile is one outline; its edges can be picked one by one.
        Assert.Single(sketch.Contours());
        Assert.Equal(SketchEntity.EdgeKey(groove[1].Id), sketch.EdgeAt(new Point2(24, -6.2), 0.5));
        var paths = sketch.ChosenPaths(groove.Select(g => SketchEntity.EdgeKey(g.Id)));
        var path = Assert.Single(paths);
        Assert.False(path.Closed);
        Assert.Equal(4 + 8 + 4, path.Length, 6);
        // Edges apart from each other stay apart.
        Assert.Equal(2, sketch.ChosenPaths([SketchEntity.EdgeKey(groove[0].Id), SketchEntity.EdgeKey(groove[2].Id)]).Count);
    }

    [Fact]
    public void A_groove_on_the_edges_of_a_lathe_profile_is_cut_as_one_drawn_on_its_own()
    {
        var (doc, sketch, groove) = LatheProfile();
        LatheGrooveOp Groove(CadDocument d, int id)
        {
            var op = new LatheGrooveOp { Name = "groove" };
            op.PrimitiveIds.Add(id);
            op.ToolDiameter.Set(3);
            op.StockSurface.Set(10);
            op.ClearancePlane.Set(12);
            d.ActivePart.Operations.Add(op);
            return op;
        }
        var onEdges = Groove(doc, sketch.Id);
        onEdges.Contours.AddRange(groove.Select(g => new ContourRef(sketch.Id, g.Id, Edge: true)));

        // The same groove drawn as a polyline of its own.
        var alone = CadDocument.CreateNew();
        alone.Machining.MachiningOrigin = doc.Machining.MachiningOrigin;
        alone.Machining.Stock = doc.Machining.Stock;
        var polyline = alone.AddEntity(new PolylineEntity(Path2.FromPoints([new(20, -10), new(20, -6), new(28, -6), new(28, -10)], false)));
        var reference = Groove(alone, polyline.Id);

        var a = ToolpathGenerator.Generate(doc, onEdges);
        var b = ToolpathGenerator.Generate(alone, reference);
        Assert.Empty(a.Warnings);
        Assert.Equal(b.Moves.Select(m => (m.Kind, m.To)), a.Moves.Select(m => (m.Kind, m.To)));
        // The whole profile would make the groove as long as the part.
        var whole = Groove(doc, sketch.Id);
        Assert.NotEqual(b.Moves.Count, ToolpathGenerator.Generate(doc, whole).Moves.Count);
    }

    [Fact]
    public void Chosen_edges_are_saved_in_drawings()
    {
        var (doc, sketch, groove) = LatheProfile();
        var op = new LatheGrooveOp { Name = "groove" };
        op.PrimitiveIds.Add(sketch.Id);
        op.Contours.Add(new ContourRef(sketch.Id, groove[1].Id, Edge: true));
        op.Contours.Add(new ContourRef(sketch.Id, groove[0].Id));
        doc.ActivePart.Operations.Add(op);

        var again = CbReader.Parse(CbWriter.ToString(doc)).Parts.SelectMany(p => p.Operations).Single();
        Assert.Equal(op.Contours, again.Contours);
    }
}
