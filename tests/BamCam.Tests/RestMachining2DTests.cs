using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>2D rest machining (reported in the cnc-aus-holz.at forum): only what a larger tool left.</summary>
public class RestMachining2DTests
{
    /// <summary>A 60 × 40 rectangle with sharp corners at the origin.</summary>
    private static (CadDocument Doc, RectEntity Rect) Drawing()
    {
        var doc = CadDocument.CreateNew();
        var rect = doc.AddEntity(RectEntity.FromCorners(new Point2(0, 0), new Point2(60, 40), 0));
        return (doc, rect);
    }

    private static T Op<T>(CadDocument doc, Entity e, double tool, double previous) where T : AreaOp, new()
    {
        var op = new T();
        op.PrimitiveIds.Add(e.Id);
        op.ToolDiameter.Set(tool);
        op.TargetDepth.Set(-2);
        op.DepthIncrement.Set(2);
        switch (op)
        {
            case PocketOp p: p.PreviousToolDiameter.Set(previous); break;
            case ProfileOp p: p.PreviousToolDiameter.Set(previous); break;
        }
        doc.ActivePart.Operations.Add(op);
        return op;
    }

    private static List<Point2> Cuts(Toolpath tp) =>
        tp.Moves.Where(m => m.Kind != MoveKind.Rapid && Math.Abs(m.To.Z + 2) < 1e-6).Select(m => m.To.XY).ToList();

    private static readonly Point2[] Corners = [new(0, 0), new(60, 0), new(60, 40), new(0, 40)];

    [Fact]
    public void A_pocket_after_a_larger_tool_cuts_only_the_corners()
    {
        var (doc, rect) = Drawing();
        var op = Op<PocketOp>(doc, rect, tool: 2, previous: 6);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp);
        Assert.NotEmpty(cuts);
        // Every cut near a corner (the 6 mm tool left a radius 3 there), none in the middle or along the walls.
        Assert.All(cuts, p => Assert.True(Corners.Min(c => Point2.Distance(p, c)) < 4.5, $"{p} is not near a corner"));
        // Into each corner: the 2 mm tool reaches 1 from both walls.
        foreach (var c in Corners)
            Assert.Contains(cuts, p => Point2.Distance(p, c) < Math.Sqrt(2) + 0.05);
    }

    [Fact]
    public void An_inside_profile_after_a_larger_tool_cuts_only_into_the_corners()
    {
        var (doc, rect) = Drawing();
        var op = Op<ProfileOp>(doc, rect, tool: 2, previous: 6);
        op.InsideOutside.Set(InsideOutside.Inside);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp);
        Assert.NotEmpty(cuts);
        Assert.All(cuts, p => Assert.True(Corners.Min(c => Point2.Distance(p, c)) < 5, $"{p} is not near a corner"));
        foreach (var c in Corners)
            Assert.Contains(cuts, p => Point2.Distance(p, c) < Math.Sqrt(2) + 0.05);
    }

    [Fact]
    public void An_outside_profile_of_a_convex_shape_leaves_nothing_to_do()
    {
        var (doc, rect) = Drawing();
        var op = Op<ProfileOp>(doc, rect, tool: 2, previous: 6);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(Cuts(tp));
        Assert.Single(tp.Warnings); // nothing left for this tool
    }

    [Fact]
    public void A_previous_tool_not_larger_cuts_as_usual_with_a_warning()
    {
        var (doc, rect) = Drawing();
        var op = Op<PocketOp>(doc, rect, tool: 6, previous: 6);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Single(tp.Warnings);
        // The whole pocket: rings down to the middle line.
        Assert.Contains(Cuts(tp), p => Math.Abs(p.Y - 20) < 3 && p.X > 15 && p.X < 45);
    }

    [Fact]
    public void Clipped_pieces_keep_the_direction_of_their_line()
    {
        Point2[] line = [new(0, 0), new(10, 0), new(10, 10), new(0, 10), new(0, 0)];
        var box = Path2.FromPoints([new(8, -1), new(12, -1), new(12, 2), new(8, 2)], true);
        var piece = Assert.Single(Polygons.ClipOpen([line], [box]));
        Assert.Equal(8, piece[0].X, 6);
        Assert.Equal(10, piece[^1].X, 6);
        Assert.Equal(2, piece[^1].Y, 6);
    }

    [Fact]
    public void An_outside_profile_cuts_into_the_inner_corner_only()
    {
        var doc = CadDocument.CreateNew();
        var l = doc.AddEntity(new PolylineEntity(Path2.FromPoints(
            [new(0, 0), new(40, 0), new(40, 20), new(20, 20), new(20, 40), new(0, 40)], closed: true)));
        var op = Op<ProfileOp>(doc, l, tool: 2, previous: 6);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp);
        Assert.NotEmpty(cuts);
        Assert.All(cuts, p => Assert.True(Point2.Distance(p, new Point2(20, 20)) < 5, $"{p} is not near the inner corner"));
        Assert.Contains(cuts, p => Point2.Distance(p, new Point2(21, 21)) < 0.05);
    }
}
