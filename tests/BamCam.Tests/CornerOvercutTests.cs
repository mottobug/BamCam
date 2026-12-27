using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Corner overcut of a profile (reported in the cnc-aus-holz.at forum: some pockets missed one corner).</summary>
public class CornerOvercutTests
{
    // The second and third lie off the grid the offsets are rounded to: their start fell beside the corner.
    [Theory]
    [InlineData(10, 10, 20, 15)]
    [InlineData(6.25511024, 0.27249918, 8.73860165, 16.13536712)]
    [InlineData(3.37908980, 4.47469850, 10.65192019, 10.19192886)]
    public void Every_inside_corner_is_reached(double x, double y, double w, double h)
    {
        Point2[] corners = [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)];
        foreach (var direction in Enum.GetValues<MillingDirection>())
            for (var first = 0; first < 4; first++)
                foreach (var reversed in new[] { false, true })
                {
                    var points = corners.Skip(first).Concat(corners.Take(first)).ToList();
                    if (reversed) points.Reverse();
                    var doc = CadDocument.CreateNew();
                    var shape = doc.AddEntity(new PolylineEntity(Path2.FromPoints(points, true)));
                    var op = new ProfileOp { Name = "inside" };
                    op.PrimitiveIds.Add(shape.Id);
                    op.InsideOutside.Set(InsideOutside.Inside);
                    op.MillingDirection.Set(direction);
                    op.ToolDiameter.Set(3);
                    op.TargetDepth.Set(-5);
                    op.DepthIncrement.Set(5);
                    op.CornerOvercut.Set(true);
                    doc.ActivePart.Operations.Add(op);

                    var cuts = ToolpathGenerator.Generate(doc, op).DisplaySegments()
                        .Where(s => s.Item3 != MoveKind.Rapid && s.Item2.Z < -4.9).ToList();
                    Assert.All(corners, c => Assert.Equal(1.5, cuts.Min(s => Path2.DistanceToSegment(c, s.Item1.XY, s.Item2.XY)), 0.01));
                }
    }

    /// <summary>The ends of the overcuts of a profile, with the tool centre: where the path turns back.</summary>
    private static (List<Point2> Tips, ProfileOp Op, CadDocument Doc) Tips(InsideOutside side, OvercutDirection direction, bool reversed, params Point2[] shape)
    {
        var doc = CadDocument.CreateNew();
        var entity = doc.AddEntity(new PolylineEntity(Path2.FromPoints(reversed ? shape.Reverse() : shape, true)));
        var op = new ProfileOp { Name = "profile" };
        op.PrimitiveIds.Add(entity.Id);
        op.InsideOutside.Set(side);
        op.ToolDiameter.Set(4);
        op.TargetDepth.Set(-5);
        op.DepthIncrement.Set(5);
        op.CornerOvercut.Set(true);
        op.OvercutDirection.Set(direction);
        doc.ActivePart.Operations.Add(op);
        var at = ToolpathGenerator.Generate(doc, op).DisplaySegments().Where(s => s.Item3 != MoveKind.Rapid && s.Item1.Z < -4.9 && s.Item2.Z < -4.9)
            .Where(s => Point2.Distance(s.Item1.XY, s.Item2.XY) > 1e-3).ToList();
        var tips = at.Zip(at.Skip(1)).Where(p => Point2.Dot((p.First.Item2.XY - p.First.Item1.XY).Normalized(), (p.Second.Item2.XY - p.Second.Item1.XY).Normalized()) < -0.999)
            .Select(p => p.First.Item2.XY).ToList();
        return (tips, op, doc);
    }

    private static void SamePoints(IEnumerable<Point2> expected, List<Point2> actual)
    {
        var left = expected.ToList();
        Assert.Equal(left.Count, actual.Count);
        Assert.All(left, e => Assert.Contains(actual, a => Point2.Distance(a, e) < 0.01));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_slot_is_overcut_along_the_chosen_side(bool reversed)
    {
        // 30 wide and 12 high, the lower side drawn in two pieces, each shorter than the height.
        Point2[] slot = [new(0, 0), new(10, 0), new(20, 0), new(30, 0), new(30, 12), new(0, 12)];
        SamePoints([new(0, 2), new(30, 2), new(30, 10), new(0, 10)], Tips(InsideOutside.Inside, OvercutDirection.LongerSide, reversed, slot).Tips);
        SamePoints([new(2, 0), new(28, 0), new(28, 12), new(2, 12)], Tips(InsideOutside.Inside, OvercutDirection.ShorterSide, reversed, slot).Tips);
    }

    [Fact]
    public void All_corners_of_a_square_are_overcut_the_same_way()
    {
        Point2[] square = [new(0, 0), new(20, 0), new(20, 20), new(0, 20)];
        SamePoints([new(0, 2), new(20, 2), new(20, 18), new(0, 18)], Tips(InsideOutside.Inside, OvercutDirection.LongerSide, false, square).Tips);
        SamePoints([new(2, 0), new(18, 0), new(18, 20), new(2, 20)], Tips(InsideOutside.Inside, OvercutDirection.ShorterSide, false, square).Tips);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_notch_is_measured_on_the_drawn_shape(bool reversed)
    {
        // A notch 11 wide and 10 deep: on the offset path its bottom (7) is shorter than its walls (8).
        Point2[] plate = [new(0, 0), new(40, 0), new(40, 30), new(25, 30), new(25, 20), new(14, 20), new(14, 30), new(0, 30)];
        SamePoints([new(14, 22), new(25, 22)], Tips(InsideOutside.Outside, OvercutDirection.LongerSide, reversed, plate).Tips);
        SamePoints([new(16, 20), new(23, 20)], Tips(InsideOutside.Outside, OvercutDirection.ShorterSide, reversed, plate).Tips);
    }

    [Fact]
    public void A_slanted_corner_is_touched_and_only_one_side_is_cut()
    {
        Point2[] shape = [new(0, 0), new(60, 0), new(75, 25), new(15, 25)];
        foreach (var direction in new[] { OvercutDirection.LongerSide, OvercutDirection.ShorterSide })
        {
            var tips = Tips(InsideOutside.Inside, direction, false, shape).Tips;
            Assert.Equal(4, tips.Count);
            Assert.All(shape, c => Assert.Equal(2, tips.Min(t => Point2.Distance(t, c)), 0.01));
        }
    }

    [Fact]
    public void The_direction_is_kept_in_the_drawing_and_only_counts_with_the_overcut()
    {
        var (_, op, doc) = Tips(InsideOutside.Inside, OvercutDirection.ShorterSide, false, new(0, 0), new(30, 0), new(30, 12), new(0, 12));
        var again = CbReader.Parse(CbWriter.ToString(doc)).ActivePart.Operations.OfType<ProfileOp>().Single();
        Assert.Equal(OvercutDirection.ShorterSide, again.OvercutDirection.Value);
        Assert.Null(op.InactiveReason(nameof(ProfileOp.OvercutDirection)));
        op.CornerOvercut.Set(false);
        Assert.NotNull(op.InactiveReason(nameof(ProfileOp.OvercutDirection)));
    }
}
