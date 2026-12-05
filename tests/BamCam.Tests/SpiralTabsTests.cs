using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Holding tabs with a spiral entry: the ramp down must lift over the tabs as the flat laps do.</summary>
public class SpiralTabsTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void The_spiral_ramp_does_not_cut_through_a_holding_tab(double spiralAngle)
    {
        var doc = CadDocument.CreateNew();
        var rect = doc.AddEntity(RectEntity.FromCorners(new(0, 0), new(60, 40)));
        var op = new ProfileOp { Name = "Profile1" };
        op.PrimitiveIds.Add(rect.Id);
        op.InsideOutside.Set(InsideOutside.Outside);
        op.TargetDepth.Set(-6);
        op.DepthIncrement.Set(2);
        op.ToolDiameter.Set(2);
        op.LeadInMove.Set(new LeadMove(LeadMoveType.Spiral, spiralAngle));
        op.HoldingTabs.Set(new HoldingTabSettings(TabMethod.Manual, 4, 1.5, 4, 4, 0, 0, false, TabStyle.Square));
        // One tab early in the lap (bottom edge) and one late (left edge), wherever the lap starts.
        op.Tabs.Add(HoldingTabTools.CreateTab(rect.Id, rect.ToPaths().First(), new Point2(30, -5)));
        op.Tabs.Add(HoldingTabTools.CreateTab(rect.Id, rect.ToPaths().First(), new Point2(-5, 20)));
        doc.ActivePart.Operations.Add(op);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        const double tabTop = -6 + 1.5;

        // Every cutting move along an edge that passes the middle of a tab is there at the top of the tab or higher:
        // the bottom edge (y = -1) at x = 30, the left edge (x = -1) at y = 20.
        foreach (var (horizontal, line, at) in new[] { (true, -1.0, 30.0), (false, -1.0, 20.0) })
        {
            double Along(Point3 p) => horizontal ? p.X : p.Y;
            double Across(Point3 p) => horizontal ? p.Y : p.X;
            var crossings = 0;
            Point3? from = null;
            foreach (var m in tp.Moves)
            {
                if (from is { } a && m.Kind != MoveKind.Rapid)
                {
                    var b = m.To;
                    if (Math.Abs(Across(a) - line) < 0.01 && Math.Abs(Across(b) - line) < 0.01 &&
                        Math.Min(Along(a), Along(b)) < at && Math.Max(Along(a), Along(b)) > at)
                    {
                        crossings++;
                        var z = a.Z + (b.Z - a.Z) * (at - Along(a)) / (Along(b) - Along(a));
                        Assert.True(z >= tabTop - 1e-6, $"through the tab at z {z:0.###}: {a} -> {b}");
                    }
                }
                from = m.To;
            }
            Assert.True(crossings >= 3, $"{crossings} passes over the tab");
        }
    }
}
