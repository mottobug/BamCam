using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Face milling (reported in the cnc-aus-holz.at forum): zigzag or rings, beyond the edge of the area.</summary>
public class FaceMillingTests
{
    private static (CadDocument Doc, FaceMillingOp Op) Stock(FacePattern pattern, bool selectRect = false)
    {
        var doc = CadDocument.CreateNew();
        doc.Machining.Stock = new Stock { PMin = new Point3(0, 0, -10), PMax = new Point3(100, 50, 0) };
        var op = new FaceMillingOp();
        op.ToolDiameter.Set(20);
        op.TargetDepth.Set(-1);
        op.DepthIncrement.Set(0.5);
        op.Pattern.Set(pattern);
        if (selectRect)
        {
            var rect = doc.AddEntity(RectEntity.FromCorners(new Point2(10, 10), new Point2(50, 30), 0));
            op.PrimitiveIds.Add(rect.Id);
        }
        doc.ActivePart.Operations.Add(op);
        return (doc, op);
    }

    private static List<Point3> Cuts(Toolpath tp, double z) =>
        tp.Moves.Where(m => m.Kind != MoveKind.Rapid && Math.Abs(m.To.Z - z) < 1e-6).Select(m => m.To).ToList();

    [Fact]
    public void Zigzag_faces_the_stock_beyond_its_edges_at_each_level()
    {
        var (doc, op) = Stock(FacePattern.ZigZag);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        foreach (var z in new[] { -0.5, -1.0 })
        {
            var cuts = Cuts(tp, z);
            Assert.NotEmpty(cuts);
            // Lines a tool radius inside the edges in Y (10 and 40), at most 12 apart; ends 12 beyond X 0 and 100.
            var ys = cuts.Select(p => Math.Round(p.Y, 6)).Distinct().Order().ToList();
            Assert.Equal(10, ys[0], 6);
            Assert.Equal(40, ys[^1], 6);
            Assert.All(ys.Zip(ys.Skip(1)), d => Assert.True(d.Second - d.First <= 12 + 1e-6));
            Assert.Equal(-12, cuts.Min(p => p.X), 3);
            Assert.Equal(112, cuts.Max(p => p.X), 3);
        }
    }

    [Fact]
    public void Spiral_goes_from_the_outside_inwards()
    {
        var (doc, op) = Stock(FacePattern.Spiral);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp, -0.5);
        // The first ring 12 outside the stock, the last near the middle line y = 25.
        Assert.True(cuts[0].X < 0 || cuts[0].X > 100 || cuts[0].Y < 0 || cuts[0].Y > 50);
        var last = cuts[^1];
        Assert.InRange(last.Y, 25 - 9, 25 + 9);
        // Every point of the stock is within a tool radius of a cut at the level.
        var feeds = new List<(Point2 From, Point2 To)>();
        for (var i = 1; i < tp.Moves.Count; i++)
            if (tp.Moves[i].Kind != MoveKind.Rapid && Math.Abs(tp.Moves[i].To.Z + 0.5) < 1e-6 && Math.Abs(tp.Moves[i - 1].To.Z + 0.5) < 1e-6)
                feeds.Add((tp.Moves[i - 1].To.XY, tp.Moves[i].To.XY));
        for (var x = 0.0; x <= 100; x += 5)
        for (var y = 0.0; y <= 50; y += 5)
            Assert.True(feeds.Any(m => DistanceToSegment(new Point2(x, y), m.From, m.To) <= 10 + 1e-6), $"({x}, {y}) not faced");
    }

    [Fact]
    public void A_selected_shape_is_faced_instead_of_the_stock()
    {
        var (doc, op) = Stock(FacePattern.ZigZag, selectRect: true);
        var tp = ToolpathGenerator.Generate(doc, op);
        var cuts = Cuts(tp, -1);
        Assert.Equal(10 - 12, cuts.Min(p => p.X), 3);
        Assert.Equal(50 + 12, cuts.Max(p => p.X), 3);
        Assert.Equal(20, cuts.Min(p => p.Y), 6);
        Assert.Equal(20, cuts.Max(p => p.Y), 6); // 20 high, the tool 20: one line in the middle
    }

    [Fact]
    public void Without_stock_or_shapes_it_says_so()
    {
        var doc = CadDocument.CreateNew();
        var op = new FaceMillingOp();
        op.ToolDiameter.Set(10);
        doc.ActivePart.Operations.Add(op);
        Assert.NotEmpty(ToolpathGenerator.Generate(doc, op).Warnings);
    }

    private static double DistanceToSegment(Point2 p, Point2 a, Point2 b)
    {
        var d = b - a;
        var t = d.LengthSquared < 1e-18 ? 0 : Math.Clamp(Point2.Dot(p - a, d) / d.LengthSquared, 0, 1);
        return Point2.Distance(p, a + d * t);
    }
}
