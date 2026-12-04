using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>A profile on a sketch: outlines inside others are holes, cut on the other side.</summary>
public class ProfileSketchHolesTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_outside_profile_cuts_the_plate_outside_and_its_holes_inside(bool collisionDetection)
    {
        // A plate 80 × 50 with a hole of radius 6 at (20, 25).
        var s = Sketch.CreateNew();
        Point2[] p = [new(0, 0), new(80, 0), new(80, 50), new(0, 50)];
        var lines = Enumerable.Range(0, 4).Select(i => s.AddLine(p[i], p[(i + 1) % 4])).ToArray();
        for (var i = 0; i < 4; i++) s.AddConstraint(ConstraintKind.Coincident, [lines[i].Points[1], lines[(i + 1) % 4].Points[0]]);
        s.AddCircle(new Point2(20, 25), 6);
        var sketch = new SketchEntity();
        sketch.SetSketch(s);
        var doc = CadDocument.CreateNew();
        doc.AddEntity(sketch);
        var op = new ProfileOp();
        op.PrimitiveIds.Add(sketch.Id);
        op.InsideOutside.Set(InsideOutside.Outside);
        op.ToolDiameter.Set(4);
        op.TargetDepth.Set(-2);
        op.DepthIncrement.Set(2);
        op.CollisionDetection.Set(collisionDetection);
        doc.ActivePart.Operations.Add(op);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = tp.Moves.Where(m => m.Kind != MoveKind.Rapid && Math.Abs(m.To.Z + 2) < 1e-6).Select(m => m.To.XY).ToList();
        // The hole: the tool runs inside it, 2 from its edge (4 from the centre); none runs outside it.
        Assert.Contains(cuts, q => Math.Abs(Point2.Distance(q, new Point2(20, 25)) - 4) < 0.05);
        Assert.DoesNotContain(cuts, q => Math.Abs(Point2.Distance(q, new Point2(20, 25)) - 8) < 0.05);
        // The plate: outside it.
        Assert.Contains(cuts, q => Math.Abs(q.X - 82) < 0.05 && q.Y >= 0 && q.Y <= 50);
        Assert.DoesNotContain(cuts, q => Math.Abs(q.X - 78) < 0.05 && q.Y > 5 && q.Y < 45);
    }
}
