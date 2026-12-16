using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>
/// Join Shapes of an operation (reported in the cnc-aus-holz.at forum): open objects whose ends meet are machined as one
/// shape, without joining them in the drawing.
/// </summary>
public class JoinShapesTests
{
    /// <summary>
    /// A line (0,0)→(40,0), a half circle round (40,10) up to (40,20) and a spline drawn from (0,0) to (40,20): their ends
    /// meet, the spline the other way round. Together a closed outline.
    /// </summary>
    private static (CadDocument Doc, T Op, Entity Line, Entity Arc, Entity Spline) Setup<T>(T op, bool join, params int[] order)
        where T : MachineOp
    {
        var doc = CadDocument.CreateNew();
        var line = new LineEntity();
        line.Points.AddRange([new Point3(0, 0, 0), new Point3(40, 0, 0)]);
        var arc = new ArcEntity { Center = new Point3(40, 10, 0), Radius = 10, StartAngle = -90, Sweep = 180 };
        var spline = new SplineEntity(3, [new(0, 0, 0), new(-10, 15, 0), new(20, 30, 0), new(40, 20, 0)]);
        Entity[] all = [line, arc, spline];
        foreach (var e in all) doc.AddEntity(e);
        op.Name = "Op";
        op.PrimitiveIds.AddRange((order.Length > 0 ? order : [0, 1, 2]).Select(i => all[i].Id));
        op.ToolDiameter.Set(4);
        op.StockSurface.Set(0);
        op.ClearancePlane.Set(5);
        if (join) op.JoinShapes.Set(true);
        doc.ActivePart.Operations.Add(op);
        return (doc, op, line, arc, spline);
    }

    private static Toolpath Generate(CadDocument doc, MachineOp op)
    {
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.True(tp.Warnings.Count == 0, string.Join("; ", tp.Warnings));
        return tp;
    }

    /// <summary>How often the tool goes down into the material (a feed move from above the stock to below it).</summary>
    private static int Plunges(Toolpath tp)
    {
        var count = 0;
        var z = double.MaxValue;
        foreach (var m in tp.Moves.Where(m => m.IsMotion))
        {
            if (m.Kind != MoveKind.Rapid && z >= -1e-9 && m.To.Z < -1e-9) count++;
            z = m.To.Z;
        }
        return count;
    }

    [Fact]
    public void Off_by_default_each_object_is_its_own_shape()
    {
        var (doc, op, _, _, _) = Setup(new EngraveOp(), join: false);
        Assert.False(op.JoinShapes.Value);
        var shapes = op.SourcePaths(doc).ToList();
        Assert.Equal(3, shapes.Count);
        Assert.All(shapes, s => Assert.False(s.Path.Closed));
        op.TargetDepth.Set(-1);
        Assert.Equal(3, Plunges(Generate(doc, op)));
    }

    [Fact]
    public void Line_arc_and_spline_in_a_row_are_cut_in_one_go()
    {
        var (doc, op, line, _, _) = Setup(new EngraveOp(), join: true);
        var shape = Assert.Single(op.SourcePaths(doc));
        // The row closes and belongs to its first object; it runs the way the line was drawn.
        Assert.True(shape.Path.Closed);
        Assert.Same(line, shape.Entity);
        Assert.True(shape.Path.Vertices[0].XY.AlmostEquals(new Point2(0, 0), 1e-6));
        Assert.True(shape.Path.Vertices[1].XY.AlmostEquals(new Point2(40, 0), 1e-6));
        op.TargetDepth.Set(-1);
        Assert.Equal(1, Plunges(Generate(doc, op)));
    }

    [Fact]
    public void The_row_runs_the_way_of_its_first_object_in_the_list()
    {
        // The arc first: the row goes up the arc from (40,0) to (40,20), the line is put before it.
        var (doc, op, _, arc, _) = Setup(new EngraveOp(), join: true, 1, 0, 2);
        var shape = Assert.Single(op.SourcePaths(doc));
        Assert.Same(arc, shape.Entity);
        var start = shape.Path.Vertices.FindIndex(v => v.XY.AlmostEquals(new Point2(40, 0), 1e-6));
        Assert.True(start >= 0);
        var before = shape.Path.Vertices[(start + shape.Path.Count - 1) % shape.Path.Count].XY;
        var next = shape.Path.Vertices[(start + 1) % shape.Path.Count].XY;
        Assert.True(before.AlmostEquals(new Point2(0, 0), 1e-6), $"{before}");
        Assert.True(next.AlmostEquals(new Point2(40, 20), 1e-6), $"{next}");
    }

    [Fact]
    public void A_closed_row_is_profiled_outside_with_holding_tabs()
    {
        var (doc, op, line, _, _) = Setup(new ProfileOp(), join: true);
        op.TargetDepth.Set(-2);
        op.DepthIncrement.Set(2);
        op.InsideOutside.Set(InsideOutside.Outside);
        var tp = Generate(doc, op);
        Assert.Equal(1, Plunges(tp));
        var cuts = tp.DisplaySegments(0.001).Where(s => s.Kind != MoveKind.Rapid && Math.Abs(s.To.Z + 2) < 1e-9).Select(s => s.To).ToList();
        // Outside the outline by the tool radius: right of the half circle (x 50) and below the line (y 0).
        Assert.Equal(52, cuts.Max(p => p.X), 1);
        Assert.Equal(-2, cuts.Min(p => p.Y), 1);

        // Holding tabs see the same outline, under the id of the line.
        var outline = Assert.Single(HoldingTabTools.SourceShapes(doc, op));
        Assert.Equal(line.Id, outline.Id);
        Assert.Equal(0, outline.Outline);
        Assert.True(outline.Path.Closed);
    }

    [Fact]
    public void Ends_that_do_not_meet_stay_apart()
    {
        var (doc, op, _, _, spline) = Setup(new EngraveOp(), join: true);
        // The spline moved away: line and arc are one shape, the spline another.
        ((SplineEntity)spline).SetControlPoints([new(0, 0.01, 0), new(-10, 15.01, 0), new(20, 30.01, 0), new(40, 20.01, 0)]);
        var shapes = op.SourcePaths(doc).ToList();
        Assert.Equal(2, shapes.Count);
        Assert.All(shapes, s => Assert.False(s.Path.Closed));
    }

    [Fact]
    public void The_switch_is_saved_in_drawings()
    {
        var (doc, op, _, _, _) = Setup(new ProfileOp(), join: true);
        var again = CbReader.Parse(CbWriter.ToString(doc)).Parts.SelectMany(p => p.Operations).Single();
        Assert.True(again.JoinShapes.Value);
        Assert.Equal(ParamState.Value, again.JoinShapes.State);

        op.JoinShapes.State = ParamState.Default;
        Assert.DoesNotContain("JoinShapes", CbWriter.ToString(doc));
    }
}
