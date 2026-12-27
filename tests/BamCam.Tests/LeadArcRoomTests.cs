using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Lead arcs that start in an inside corner cut into the wall beside it; now the path starts where they have room.</summary>
public class LeadArcRoomTests
{
    private const double Radius = 3;

    private static readonly LeadMove Arc = new() { LeadMoveType = LeadMoveType.Tangent, TangentRadius = 2 };

    private static Path2 Box(double x, double y, double w, double h) => Path2.FromPoints([new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)], true);

    private static Toolpath Cut<T>(T op, Action<T>? change, params Path2[] shapes) where T : AreaOp
    {
        var doc = CadDocument.CreateNew();
        foreach (var shape in shapes) op.PrimitiveIds.Add(doc.AddEntity(new PolylineEntity(shape)).Id);
        op.ToolDiameter.Set(2 * Radius);
        op.TargetDepth.Set(-3);
        op.DepthIncrement.Set(3);
        op.LeadInMove.Set(Arc);
        op.LeadOutMove.Set(Arc);
        change?.Invoke(op);
        doc.ActivePart.Operations.Add(op);
        return ToolpathGenerator.Generate(doc, op);
    }

    private static List<Point2> Points(Toolpath tp) => tp.DisplaySegments().Where(s => s.Item3 != MoveKind.Rapid)
        .SelectMany(s => Enumerable.Range(0, 11).Select(i => s.Item1.XY + (s.Item2.XY - s.Item1.XY) * (i / 10.0))).ToList();

    private static int Arcs(Toolpath tp) => tp.Moves.Count(m => m.Kind is MoveKind.ArcCW or MoveKind.ArcCCW);

    [Theory]
    [InlineData("plain")]
    [InlineData("levels")]
    [InlineData("mixed")]
    [InlineData("climb")]
    [InlineData("tabs")]
    [InlineData("wide")]
    [InlineData("start point")]
    [InlineData("lead-in only")]
    [InlineData("lead-out only")]
    public void Inside_profiles_stay_off_the_wall_and_keep_their_arcs(string way)
    {
        Path2[] shapes = [Box(0.1234567, 0, 40, 30), Box(60, 5, 20, 30)];
        for (var first = 0; first < 4; first++)
        {
            var turned = shapes.Select(s => new Path2(s.Vertices.Skip(first).Concat(s.Vertices.Take(first)).ToList(), true)).ToArray();
            var tp = Cut(new ProfileOp(), op =>
            {
                op.InsideOutside.Set(InsideOutside.Inside);
                if (way is "levels" or "mixed" or "tabs") op.DepthIncrement.Set(1);
                if (way == "mixed") op.MillingDirection.Set(MillingDirection.Mixed);
                if (way == "climb") op.MillingDirection.Set(MillingDirection.Climb);
                if (way == "tabs") op.HoldingTabs.Set(new HoldingTabSettings { TabMethod = TabMethod.Automatic, Width = 3, Height = 1.5, MinimumTabs = 3, MaximumTabs = 3, SizeThreshold = 0 });
                if (way == "wide") op.CutWidth.Set(12);
                if (way == "start point") op.StartPoint.Set(new OptionalPoint(new Point3(40, 30, 0)));
                if (way == "lead-in only") op.LeadOutMove.Set(LeadMove.None);
                if (way == "lead-out only") op.LeadInMove.Set(LeadMove.None);
            }, turned);
            Assert.Empty(tp.Warnings);
            Assert.True(Arcs(tp) >= (way.EndsWith("only") ? 2 : 4), $"{Arcs(tp)} arcs");
            Assert.All(Points(tp), p => Assert.True(shapes.Any(s => s.Contains(p) && s.DistanceTo(p) > Radius - 0.02), $"{p}"));
            // The whole wall is still cut.
            var cut = Points(tp);
            Assert.All(shapes.SelectMany(s => s.Vertices.Select(v => (v.XY, Middle: s.Bounds().Center.XY))), c =>
                Assert.Contains(cut, p => Point2.Distance(p, c.XY + new Point2(Math.Sign(c.Middle.X - c.XY.X), Math.Sign(c.Middle.Y - c.XY.Y)) * Radius) < 0.02));
        }
    }

    [Fact]
    public void The_start_moves_only_as_far_as_needed()
    {
        // From the corner (3, 3) by the radius of the arc.
        var tp = Cut(new ProfileOp(), op => op.InsideOutside.Set(InsideOutside.Inside), Box(0, 0, 40, 30));
        var start = tp.Moves.First(m => m.Kind is MoveKind.ArcCW or MoveKind.ArcCCW).To.XY;
        Assert.Equal(2, Point2.Distance(start, new Point2(3, 3)), 0.01);
        // Outside there is room at a corner: the start stays where it was.
        var outside = Cut(new ProfileOp(), null, Box(0, 0, 40, 30));
        var without = Cut(new ProfileOp(), op => { op.LeadInMove.Set(LeadMove.None); op.LeadOutMove.Set(LeadMove.None); }, Box(0, 0, 40, 30));
        Assert.True(outside.Moves.First(m => m.Kind is MoveKind.ArcCW or MoveKind.ArcCCW).To.XY.AlmostEquals(without.Moves[0].To.XY, 1e-6));
    }

    [Fact]
    public void A_notch_of_an_outside_profile_counts_as_a_corner_too()
    {
        // Starts in the notch.
        var plate = Path2.FromPoints([new(20, 20), new(20, 40), new(0, 40), new(0, 0), new(60, 0), new(60, 40), new(40, 40), new(40, 20)], true);
        var tp = Cut(new ProfileOp(), op => op.StartPoint.Set(new OptionalPoint(new Point3(23, 23, 0))), plate);
        Assert.Empty(tp.Warnings);
        Assert.All(Points(tp), p => Assert.True(!plate.Contains(p) && plate.DistanceTo(p) > Radius - 0.02, $"{p}"));
    }

    [Fact]
    public void An_arc_that_fits_nowhere_is_left_out_and_reported()
    {
        // The tool centre has 2 mm across, the arc needs 5 each way.
        var tp = Cut(new ProfileOp(), op =>
        {
            op.InsideOutside.Set(InsideOutside.Inside);
            op.LeadInMove.Set(Arc with { TangentRadius = 5 });
            op.LeadOutMove.Set(LeadMove.None);
        }, Box(0, 0, 8, 8));
        Assert.Single(tp.Warnings);
        Assert.Equal(0, Arcs(tp));
        Assert.All(Points(tp), p => Assert.True(Box(0, 0, 8, 8).DistanceTo(p) > Radius - 0.02));
    }

    [Theory]
    [InlineData(RegionFillStyle.InsideOutsideOffsets)]
    [InlineData(RegionFillStyle.OutsideOffsets)]
    [InlineData(RegionFillStyle.InsideOffsets)]
    [InlineData(RegionFillStyle.HorizontalHatch)]
    [InlineData(RegionFillStyle.VerticalHatch)]
    public void Pockets_stay_off_walls_and_islands(RegionFillStyle style)
    {
        var (outer, island) = (Box(0, 0, 50, 40), Box(20, 15, 10, 10));
        var tp = Cut(new PocketOp(), op => { op.RegionFillStyle.Set(style); op.DepthIncrement.Set(1.5); }, outer, island);
        Assert.All(Points(tp), p => Assert.True(outer.Contains(p) && !island.Contains(p) && outer.DistanceTo(p) > Radius - 0.02 && island.DistanceTo(p) > Radius - 0.02, $"{p}"));
    }
}
