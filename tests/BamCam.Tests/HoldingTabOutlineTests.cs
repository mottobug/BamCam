using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Sketching;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>
/// Holding tabs on an object with several outlines (the panels of a box, a sketch): each tab belongs to one outline
/// (reported in issue 53, where every tab ended up on the first panel).
/// </summary>
public class HoldingTabOutlineTests
{
    /// <summary>One sketch with two rectangles 40 × 20 side by side: (0, 0) and (60, 0).</summary>
    private static (CadDocument Doc, ProfileOp Op) TwoPanels(TabMethod method)
    {
        var s = Sketch.CreateNew();
        foreach (var x in new[] { 0.0, 60 })
        {
            Point2[] p = [new(x, 0), new(x + 40, 0), new(x + 40, 20), new(x, 20)];
            var lines = Enumerable.Range(0, 4).Select(i => s.AddLine(p[i], p[(i + 1) % 4])).ToArray();
            for (var i = 0; i < 4; i++) s.AddConstraint(ConstraintKind.Coincident, [lines[i].Points[1], lines[(i + 1) % 4].Points[0]]);
        }
        var sketch = new SketchEntity();
        sketch.SetSketch(s);
        var doc = CadDocument.CreateNew();
        doc.AddEntity(sketch);
        var op = new ProfileOp();
        op.PrimitiveIds.Add(sketch.Id);
        op.InsideOutside.Set(InsideOutside.Outside);
        op.ToolDiameter.Set(4);
        op.TargetDepth.Set(-3);
        op.DepthIncrement.Set(3);
        op.HoldingTabs.Set(new HoldingTabSettings(method, Width: 4, Height: 1, MinimumTabs: 2, MaximumTabs: 2));
        doc.ActivePart.Operations.Add(op);
        return (doc, op);
    }

    /// <summary>X of the cuts at the target depth that are lifted onto a tab (Z above the target).</summary>
    private static List<double> TabXs(Toolpath tp) =>
        tp.Moves.Where(m => m.Kind == MoveKind.Feed && m.To.Z > -3 + 0.5 && m.To.Z < -1).Select(m => m.To.X).ToList();

    [Fact]
    public void Automatic_tabs_are_kept_for_every_outline()
    {
        var (doc, op) = TwoPanels(TabMethod.Automatic);
        var tp = ToolpathGenerator.Generate(doc, op);

        Assert.Equal(2, tp.TabPlacements.Count(t => t.Outline == 0));
        Assert.Equal(2, tp.TabPlacements.Count(t => t.Outline == 1));
        // Shown on both panels, not all on the first.
        var markers = HoldingTabTools.Markers(doc, op, tp);
        Assert.Equal(2, markers.Count(m => m.SourcePoint.X < 50));
        Assert.Equal(2, markers.Count(m => m.SourcePoint.X > 50));
    }

    [Fact]
    public void A_tab_put_on_the_second_outline_stays_there()
    {
        var (doc, op) = TwoPanels(TabMethod.Manual);
        var shape = HoldingTabTools.NearestShape(doc, op, new Point2(80, 21))!.Value;
        Assert.Equal(1, shape.Outline);
        op.Tabs.Add(HoldingTabTools.CreateTab(shape.Id, shape.Outline, shape.Path, new Point2(80, 21)));

        var tp = ToolpathGenerator.Generate(doc, op);
        var lifted = TabXs(tp);
        Assert.NotEmpty(lifted);
        Assert.All(lifted, x => Assert.InRange(x, 60, 100));
        Assert.All(HoldingTabTools.Markers(doc, op, tp), m => Assert.InRange(m.SourcePoint.X, 60, 100));

        // Saved and read again: still on the second outline.
        var again = CbReader.Parse(CbWriter.ToString(doc));
        var op2 = again.Parts.SelectMany(p => p.Operations).OfType<ProfileOp>().Single();
        Assert.Equal(1, Assert.Single(op2.Tabs).Outline);
        Assert.All(TabXs(ToolpathGenerator.Generate(again, op2)), x => Assert.InRange(x, 60, 100));
    }
}
