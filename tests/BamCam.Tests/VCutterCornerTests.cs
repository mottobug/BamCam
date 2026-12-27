using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>
/// Corner overcut with a V-cutter: it rises into the corners and makes them sharp (wished for in the cnc-aus-holz.at forum).
/// </summary>
public class VCutterCornerTests
{
    private const double Depth = 3;

    private static Path2 Box(double x, double y, double w, double h) => Path2.FromPoints([new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)], true);

    /// <summary>A profile with a tool 6 wide at the surface and 3 deep, i.e. a V-cutter of 90 degrees.</summary>
    private static (Toolpath Paths, ProfileOp Op, CadDocument Doc) Cut(Action<ProfileOp>? change, params Path2[] shapes)
    {
        var doc = CadDocument.CreateNew();
        var op = new ProfileOp { Name = "profile" };
        foreach (var shape in shapes) op.PrimitiveIds.Add(doc.AddEntity(new PolylineEntity(shape)).Id);
        op.InsideOutside.Set(InsideOutside.Inside);
        op.ToolProfile.Set(ToolProfile.VCutter);
        op.ToolDiameter.Set(2 * Depth);
        op.TargetDepth.Set(-Depth);
        op.DepthIncrement.Set(Depth);
        op.CornerOvercut.Set(true);
        change?.Invoke(op);
        doc.ActivePart.Operations.Add(op);
        return (ToolpathGenerator.Generate(doc, op), op, doc);
    }

    private static List<Point3> Points(Toolpath tp) =>
        tp.DisplaySegments().SelectMany(s => Enumerable.Range(0, 41).Select(i => s.Item1 + (s.Item2 - s.Item1) * (i / 40.0))).ToList();

    /// <summary>The cone, as wide at the surface as the tip is deep, never cuts beyond the outline, and it reaches every inside corner.</summary>
    private static void SharpAndWithin(Toolpath tp, bool outside, IEnumerable<Point2> corners, params Path2[] shapes)
    {
        foreach (var p in Points(tp).Where(p => p.Z < -1e-6))
        {
            Assert.Equal(!outside, shapes.Any(s => s.Contains(p.XY)));
            Assert.True(shapes.Min(s => s.DistanceTo(p.XY)) > -p.Z - 0.01, $"{p} cuts into the wall");
        }
        var ends = tp.Moves.Where(m => m.Kind == MoveKind.Feed).Select(m => m.To).ToList();
        Assert.All(corners, c => Assert.Contains(ends, e => Point2.Distance(e.XY, c) < 0.005 && Math.Abs(e.Z) < 1e-6));
    }

    [Fact]
    public void The_way_into_a_corner_rises_to_the_surface_and_back()
    {
        var (tp, _, _) = Cut(null, Box(0, 0, 30, 20));
        var moves = tp.Moves;
        var at = moves.FindIndex(m => Point2.Distance(m.To.XY, new Point2(30, 20)) < 1e-3);
        Assert.Equal(0, moves[at].To.Z, 9);
        foreach (var m in new[] { moves[at - 1], moves[at + 1] })
        {
            Assert.True(Point2.Distance(m.To.XY, new Point2(27, 17)) < 1e-3);
            Assert.Equal(-Depth, m.To.Z, 9);
        }
    }

    public static TheoryData<string, bool> Ways()
    {
        var data = new TheoryData<string, bool>();
        foreach (var way in new[] { "plain", "levels", "level first", "mixed", "spiral", "steep spiral", "arcs", "square tabs", "triangle tabs", "spiral and tabs", "wide", "whole pocket", "climb" })
            // Inside, a lead-in arc at a corner starts in the wall beside it, with or without an overcut.
            foreach (var outside in way == "arcs" ? new[] { true } : [false, true])
                data.Add(way, outside);
        return data;
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void Corners_get_sharp_without_cutting_into_the_wall(string way, bool outside)
    {
        // Inside three boxes off the grid; outside two plates with a notch, whose inside corners are at the notch.
        Path2 Plate(double x) => Path2.FromPoints([new(x, 0), new(x + 60, 0), new(x + 60, 40), new(x + 45, 40), new(x + 45, 20), new(x + 15, 20), new(x + 15, 40), new(x, 40)], true);
        Path2[] shapes = outside ? [Plate(0), Plate(100)] : [Box(0.12345678, 0, 30, 20), Box(50, 3.3333333, 18, 26), Box(80, 0, 40, 25)];
        var corners = outside ? new[] { 15.0, 45, 115, 145 }.Select(x => new Point2(x, 20)) : shapes.SelectMany(s => s.Vertices.Select(v => v.XY));
        for (var first = 0; first < 4; first++)
        {
            var turned = shapes.Select(s => new Path2(s.Vertices.Skip(first).Concat(s.Vertices.Take(first)).ToList(), true)).ToArray();
            var (tp, _, _) = Cut(op =>
            {
                if (outside) op.InsideOutside.Set(InsideOutside.Outside);
                if (way is "levels" or "level first" or "mixed" or "spiral" or "steep spiral" or "square tabs" or "triangle tabs" or "spiral and tabs" or "wide") op.DepthIncrement.Set(1);
                if (way == "level first") op.CutOrdering.Set(CutOrdering.LevelFirst);
                if (way == "mixed") op.MillingDirection.Set(MillingDirection.Mixed);
                if (way == "climb") op.MillingDirection.Set(MillingDirection.Climb);
                if (way.Contains("spiral")) op.LeadInMove.Set(new LeadMove { LeadMoveType = LeadMoveType.Spiral, SpiralAngle = way == "steep spiral" ? 20 : 0 });
                if (way == "arcs") op.LeadInMove.Set(new LeadMove { LeadMoveType = LeadMoveType.Tangent, TangentRadius = 1 });
                if (way.Contains("tabs"))
                    op.HoldingTabs.Set(new HoldingTabSettings
                    {
                        TabMethod = TabMethod.Automatic, TabStyle = way == "triangle tabs" ? TabStyle.Triangle : TabStyle.Square,
                        Width = 2, Height = 1.5, MinimumTabs = 9, MaximumTabs = 9, SizeThreshold = 0,
                    });
                if (way == "wide") op.CutWidth.Set(9);
                if (way == "whole pocket") op.CutWidth.Set(14);
            }, turned);
            SharpAndWithin(tp, outside, corners, shapes);
        }
    }

    [Fact]
    public void Slanted_and_wide_corners_get_sharp_too()
    {
        Point2[] shape = [new(0, 0), new(60, 0), new(80, 25), new(50, 40), new(15, 30)];
        var path = Path2.FromPoints(shape, true);
        SharpAndWithin(Cut(null, path).Paths, false, shape, path);
    }

    [Fact]
    public void Other_tools_stay_at_their_depth_and_the_direction_has_no_effect_with_a_V_cutter()
    {
        var (tp, op, _) = Cut(o => o.ToolProfile.Set(ToolProfile.EndMill), Box(0, 0, 30, 20));
        Assert.Empty(tp.SharpCorners);
        Assert.All(tp.DisplaySegments().Where(s => !s.Item1.XY.AlmostEquals(s.Item2.XY, 1e-6)), s => Assert.Equal(s.Item1.Z, s.Item2.Z, 9));
        Assert.Null(op.InactiveReason(nameof(ProfileOp.OvercutDirection)));
        var along = Cut(o => o.OvercutDirection.Set(OvercutDirection.LongerSide), Box(0, 0, 30, 20));
        Assert.NotNull(along.Op.InactiveReason(nameof(ProfileOp.OvercutDirection)));
        Assert.Equal(4, along.Paths.SharpCorners.Count);
        SharpAndWithin(along.Paths, false, Box(0, 0, 30, 20).Vertices.Select(v => v.XY), Box(0, 0, 30, 20));
    }

    [Fact]
    public void A_diameter_that_does_not_fit_the_angle_is_reported()
    {
        var library = new ToolLibrary { Name = "VCutterCornerTests" };
        library.Tools.Add(new ToolDefinition { Index = 7, Name = "V 90", Diameter = 12, ToolProfile = ToolProfile.VCutter, VeeAngle = 90 });
        CamLibraries.ToolLibraries.Add(library);
        try
        {
            List<string> Warnings(double diameter)
            {
                var (_, op, doc) = Cut(o => { o.ToolNumber.Set(7); o.ToolDiameter.Set(diameter); }, Box(0, 0, 30, 20));
                doc.Machining.ToolLibrary = library.Name;
                return ToolpathGenerator.Generate(doc, op).Warnings;
            }
            Assert.Empty(Warnings(6));
            Assert.Contains("90", Assert.Single(Warnings(12)));
        }
        finally { CamLibraries.ToolLibraries.Remove(library); }
    }

    /// <summary>With several outlines the way back out of the corner at the start of the first was lost: a slant into the wall.</summary>
    [Theory]
    [InlineData(OvercutDirection.Diagonal)]
    [InlineData(OvercutDirection.LongerSide)]
    public void The_tool_comes_back_out_of_every_corner(OvercutDirection direction)
    {
        Path2[] shapes = [Box(0, 0, 30, 20), Box(40, 0, 30, 20), Box(80, 0, 18, 26)];
        foreach (var mode in Enum.GetValues<OptimisationMode>())
        {
            var (tp, _, _) = Cut(o => { o.ToolProfile.Set(ToolProfile.EndMill); o.OvercutDirection.Set(direction); o.OptimisationMode.Set(mode); }, shapes);
            // Along the walls or straight in and out of the corners, nothing else.
            foreach (var s in tp.DisplaySegments().Where(s => s.Item3 != MoveKind.Rapid && !s.Item1.XY.AlmostEquals(s.Item2.XY, 1e-6)))
            {
                var d = s.Item2.XY - s.Item1.XY;
                var straight = Math.Min(Math.Abs(d.X), Math.Abs(d.Y)) < 1e-3;
                Assert.True(straight || (direction == OvercutDirection.Diagonal && Math.Abs(Math.Abs(d.X) - Math.Abs(d.Y)) < 1e-3), $"{s.Item1} to {s.Item2}");
            }
        }
    }
}
