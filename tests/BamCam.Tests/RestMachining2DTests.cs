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

    /// <summary>Where the tool goes down to the depth (a move straight down that ends at Z -2).</summary>
    private static List<Point2> Plunges(Toolpath tp)
    {
        var moves = tp.Moves.Where(m => m.IsMotion).ToList();
        var result = new List<Point2>();
        for (var i = 1; i < moves.Count; i++)
            if (Math.Abs(moves[i].To.Z + 2) < 1e-6 && moves[i - 1].To.Z > -2 + 1e-6)
                result.Add(moves[i].To.XY);
        return result;
    }

    [Fact]
    public void An_open_profile_cuts_into_its_inner_corner()
    {
        // Reported in the cnc-aus-holz.at forum: open outlines always said the larger tool left nothing.
        var doc = CadDocument.CreateNew();
        var l = doc.AddEntity(new PolylineEntity(Path2.FromPoints([new(0, 40), new(0, 0), new(40, 0)], closed: false)));
        var op = Op<ProfileOp>(doc, l, tool: 2, previous: 6);
        op.InsideOutside.Set(InsideOutside.Inside); // left of the point order: the inner side of the corner
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp);
        Assert.NotEmpty(cuts);
        Assert.All(cuts, p => Assert.True(Point2.Distance(p, new Point2(0, 0)) < 6, $"{p} is not near the corner"));
        Assert.Contains(cuts, p => Point2.Distance(p, new Point2(1, 1)) < 0.05);

        // The outer side of the corner: the larger tool reached everything.
        op.InsideOutside.Set(InsideOutside.Outside);
        tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(Cuts(tp));
        Assert.Single(tp.Warnings);
    }

    [Fact]
    public void An_open_profile_cuts_the_notch_the_larger_tool_did_not_fit_into()
    {
        // The example from the cnc-aus-holz.at forum: a line with a notch 6 wide, cut beside it with 8 mm, then 2 mm.
        var doc = CadDocument.CreateNew();
        var line = doc.AddEntity(new PolylineEntity(Path2.FromPoints(
            [new(0, 0), new(20, 0), new(20, 8), new(26, 8), new(26, 0), new(50, 0)], closed: false)));
        var op = Op<ProfileOp>(doc, line, tool: 2, previous: 8);
        op.InsideOutside.Set(InsideOutside.Outside); // right of the point order: the side the notch opens to
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp);
        // Up to the bottom of the notch, along its walls; nothing far along the line.
        Assert.Contains(cuts, p => Math.Abs(p.Y - 7) < 0.05 && p.X > 20.9 && p.X < 25.1);
        Assert.Contains(cuts, p => Math.Abs(p.X - 21) < 0.05 && p.Y > 3);
        Assert.All(cuts, p => Assert.True(p.X > 10 && p.X < 36, $"{p} is far from the notch"));
    }

    [Fact]
    public void A_corner_at_the_start_of_the_outline_is_one_piece()
    {
        // Reported in the cnc-aus-holz.at forum: odd moves where the outline starts and ends. The rectangle starts in a
        // corner; its piece there came in two halves.
        var (doc, rect) = Drawing();
        var op = Op<ProfileOp>(doc, rect, tool: 2, previous: 6);
        op.InsideOutside.Set(InsideOutside.Inside);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Equal(4, Plunges(tp).Count);
    }

    [Fact]
    public void A_wider_cut_adds_passes_where_one_does_not_clear_the_rest()
    {
        // Reported in the cnc-aus-holz.at forum: Cut Width was ignored. A 12 mm tool leaves more in a corner than the
        // 2 mm wall pass takes; with a cut width of 4 the pass 2 from the walls comes near the corners, the one 3 away
        // does not.
        var (doc, rect) = Drawing();
        var op = Op<ProfileOp>(doc, rect, tool: 2, previous: 12);
        op.InsideOutside.Set(InsideOutside.Inside);
        op.StepOver.Set(0.5);
        Assert.DoesNotContain(Cuts(ToolpathGenerator.Generate(doc, op)), p => Math.Abs(p.X - 2) < 0.05 && p.Y < 8);
        op.CutWidth.Set(4);
        var cuts = Cuts(ToolpathGenerator.Generate(doc, op));
        Assert.Contains(cuts, p => Math.Abs(p.X - 2) < 0.05 && p.Y < 8);
        Assert.Contains(cuts, p => Point2.Distance(p, new Point2(1, 1)) < 0.05);
        Assert.DoesNotContain(cuts, p => Math.Abs(p.X - 3) < 0.05 && p.Y > 2.9 && p.Y < 8);
    }

    [Fact]
    public void The_overlap_reaches_further_into_what_the_larger_tool_cleared()
    {
        var (doc, rect) = Drawing();
        var op = Op<ProfileOp>(doc, rect, tool: 2, previous: 6);
        op.InsideOutside.Set(InsideOutside.Inside);
        double Reach() => Cuts(ToolpathGenerator.Generate(doc, op)).Where(p => p.X < 1.05 && p.Y < 20).Max(p => p.Y);
        op.RestOverlap.Set(0);
        var without = Reach();
        op.RestOverlap.Set(1);
        Assert.True(Reach() > without + 1.5, $"{Reach()} vs {without}");
    }

    [Fact]
    public void A_pocket_rest_goes_down_where_the_larger_tool_cleared()
    {
        // Reported in the cnc-aus-holz.at forum: the smaller tool should go down in the cleared area, not into the rest.
        var (doc, rect) = Drawing();
        var op = Op<PocketOp>(doc, rect, tool: 2, previous: 6);
        var plunges = Plunges(ToolpathGenerator.Generate(doc, op));
        Assert.NotEmpty(plunges);
        foreach (var p in plunges)
        {
            // The 6 mm tool's centre went everywhere in 3..57 × 3..37: a 2 mm tool within 2 of that is in cleared space.
            var nearest = new Point2(Math.Clamp(p.X, 3, 57), Math.Clamp(p.Y, 3, 37));
            Assert.True(Point2.Distance(p, nearest) <= 2 + 0.02, $"goes down at {p}, {Point2.Distance(p, nearest)} from what was cleared");
        }
    }

    /// <summary>
    /// Reported in the cnc-aus-holz.at forum: the tool still went down into the rest. With 1 mm after 6 mm, the inner
    /// rings lie wholly in the rest and too far from where the outer one ends for a link: the tool now goes along the
    /// outer ring at depth and over from there. Every move down, at every level, ends where the larger tool cleared.
    /// </summary>
    [Theory]
    [InlineData(6, 2, 2, 0.4, 0.25)]
    [InlineData(6, 2, 0.5, 0.4, 0.25)]
    [InlineData(2, 1, 0.5, 0.4, 0.25)]
    [InlineData(6, 1, 0.5, 0.4, 0.25)]
    [InlineData(6, 2, 0.5, 0.8, 0.25)]
    [InlineData(6, 2, 0.5, 0.4, 0)]
    [InlineData(10, 2, 0.5, 0.4, 0.5)]
    [InlineData(12, 6, 1, 0.4, 0.25)]
    public void A_pocket_rest_goes_down_only_where_the_larger_tool_cleared(double previous, double tool, double increment, double stepOver, double overlap)
    {
        var (doc, rect) = Drawing();
        var op = Op<PocketOp>(doc, rect, tool: tool, previous: previous);
        op.DepthIncrement.Set(increment);
        op.StepOver.Set(stepOver);
        op.RestOverlap.Set(overlap);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var moves = tp.Moves.Where(m => m.IsMotion).ToList();
        var (p, r) = (previous / 2, tool / 2);
        var downs = 0;
        for (var i = 1; i < moves.Count; i++)
        {
            var (a, b) = (moves[i - 1].To, moves[i].To);
            if (b.Z >= a.Z - 1e-6 || b.Z >= -1e-6) continue;
            downs++;
            // The larger tool's centre went everywhere in p..60-p × p..40-p: within p - r of that the smaller tool is in cleared space.
            var nearest = new Point2(Math.Clamp(b.X, p, 60 - p), Math.Clamp(b.Y, p, 40 - p));
            Assert.True(Point2.Distance(b.XY, nearest) <= p - r + 0.02, $"goes down at {b}, {Point2.Distance(b.XY, nearest):0.###} from what was cleared");
        }
        Assert.True(downs > 0);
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
