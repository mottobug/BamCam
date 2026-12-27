using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Triangle holding tabs keep their shape in every lap (reported in the cnc-aus-holz.at forum).</summary>
public class TriangleTabsTests
{
    private const double Top = -2;

    /// <summary>A profile outside round 100 x 60, 6 mm deep, with one tab 4 mm high; the tool centre runs 3 mm beside it.</summary>
    private static Toolpath Cut(LeadMoveType lead, double tabX, double angle = 0, Point2? start = null, MillingDirection direction = MillingDirection.Conventional)
    {
        var doc = CadDocument.CreateNew();
        var e = doc.AddEntity(new PolylineEntity(Path2.FromPoints([new Point2(0, 0), new Point2(100, 0), new Point2(100, 60), new Point2(0, 60)], true, 0)));
        var op = new ProfileOp { Name = "P" };
        op.PrimitiveIds.Add(e.Id);
        op.InsideOutside.Set(InsideOutside.Outside);
        op.MillingDirection.Set(direction);
        op.ToolDiameter.Set(6);
        op.StockSurface.Set(0);
        op.TargetDepth.Set(-6);
        op.DepthIncrement.Set(2);
        op.LeadInMove.Set(new LeadMove(lead, angle));
        if (start is { } s) op.StartPoint.Set(new OptionalPoint(s.ToPoint3()));
        op.HoldingTabs.Set(new HoldingTabSettings(TabMethod.Manual, 6, 4, 1, 1, 0, 0, false, TabStyle.Triangle));
        op.Tabs.Add(HoldingTabTools.CreateTab(e.Id, e.ToPaths().First(), new Point2(tabX, 0)));
        doc.ActivePart.Operations.Add(op);
        return ToolpathGenerator.Generate(doc, op);
    }

    /// <summary>The cutting moves along the lower side, as (x0, z0, x1, z1).</summary>
    private static List<(double X0, double Z0, double X1, double Z1)> LowerSide(Toolpath tp)
    {
        var result = new List<(double, double, double, double)>();
        var p = default(Point3);
        foreach (var m in tp.Moves)
        {
            if (m.Kind is not (MoveKind.Rapid or MoveKind.Feed or MoveKind.ArcCW or MoveKind.ArcCCW)) continue;
            if (Math.Abs(p.Y + 3) < 0.01 && Math.Abs(m.To.Y + 3) < 0.01) result.Add((p.X, p.Z, m.To.X, m.To.Z));
            p = m.To;
        }
        return result;
    }

    [Theory]
    [InlineData(LeadMoveType.None, 0, MillingDirection.Conventional)]
    [InlineData(LeadMoveType.Spiral, 0, MillingDirection.Conventional)]
    [InlineData(LeadMoveType.Spiral, 0, MillingDirection.Climb)]
    [InlineData(LeadMoveType.Spiral, 1, MillingDirection.Conventional)]
    [InlineData(LeadMoveType.Spiral, 5, MillingDirection.Conventional)]
    public void No_lap_steps_or_cuts_into_the_tab(LeadMoveType lead, double angle, MillingDirection direction)
    {
        var tp = Cut(lead, 40, angle, direction: direction);
        var moves = LowerSide(tp);
        // The tab reaches from 34 to 46 (width and tool), its top in the middle.
        Assert.Contains(moves, m => Math.Abs(m.X1 - 40) < 0.01 && Math.Abs(m.Z1 - Top) < 0.01);
        foreach (var (x0, z0, x1, z1) in moves)
        {
            Assert.False(Math.Abs(x0 - x1) < 1e-6 && x0 is > 33 and < 47 && Math.Abs(z0 - z1) > 1e-6, $"step at {x0}: {z0} to {z1}");
            for (var i = 0; i <= 10; i++)
            {
                var x = x0 + (x1 - x0) * i / 10;
                var z = z0 + (z1 - z0) * i / 10;
                var tab = -6 + 4 * Math.Max(0, 1 - Math.Abs(x - 40) / 6);
                Assert.True(z >= tab - 0.01, $"into the tab at {x}: {z} < {tab}");
            }
        }
    }

    [Theory]
    [InlineData(LeadMoveType.None)]
    [InlineData(LeadMoveType.Spiral)]
    public void A_tab_across_the_start_is_one_triangle(LeadMoveType lead)
    {
        // The loop starts at 38, within the tab: no cut goes below the triangle, not even the way in, and its top is there.
        var moves = LowerSide(Cut(lead, 40, start: new Point2(38, 0)));
        Assert.Contains(moves, m => Math.Abs(m.X1 - 40) < 0.01 && Math.Abs(m.Z1 - Top) < 0.01);
        foreach (var (x0, z0, x1, z1) in moves)
            foreach (var (x, z) in new[] { (x0, z0), (x1, z1) })
                Assert.True(z >= -6 + 4 * Math.Max(0, 1 - Math.Abs(x - 40) / 6) - 0.02, $"{x}: {z}\n" + string.Join("\n", moves));
        // The last lap follows both flanks down to the full depth.
        Assert.Contains(moves, m => Math.Abs(m.X1 - 46) < 0.01 && Math.Abs(m.Z1 + 6) < 0.01);
        Assert.Contains(moves, m => Math.Abs(m.X0 - 34) < 0.01 && Math.Abs(m.Z0 + 6) < 0.01);
    }
}
