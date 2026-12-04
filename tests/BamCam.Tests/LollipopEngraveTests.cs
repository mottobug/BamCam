using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>3D engraving with a lollipop cutter (issue 16, part 1).</summary>
public class LollipopEngraveTests
{
    private const double Ball = 3; // radius 1.5
    private const double Depth = 0.3;

    /// <summary>A mesh of quads (corners counter-clockwise seen from outside), each split into triangles with a grid of n × n.</summary>
    private static SurfaceEntity Quads(int n, params Point3[][] quads)
    {
        var s = new SurfaceEntity();
        foreach (var q in quads)
        {
            Point3 At(double u, double v) => q[0] * ((1 - u) * (1 - v)) + q[1] * (u * (1 - v)) + q[2] * (u * v) + q[3] * ((1 - u) * v);
            var first = s.Vertices.Count;
            for (var j = 0; j <= n; j++)
            for (var i = 0; i <= n; i++)
                s.Vertices.Add(At((double)i / n, (double)j / n));
            int V(int i, int j) => first + j * (n + 1) + i;
            for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
            {
                s.Faces.AddRange([V(i, j), V(i + 1, j), V(i + 1, j + 1)]);
                s.Faces.AddRange([V(i, j), V(i + 1, j + 1), V(i, j + 1)]);
            }
        }
        return s;
    }

    private static Point3 P(double x, double y, double z) => new(x, y, z);

    /// <summary>A block from x = <paramref name="wallTop"/> / <paramref name="wallBottom"/> (its −X face, leaning) to x = 20, y −10..10, z −20..0.</summary>
    private static SurfaceEntity Block(double wallTop = 0, double wallBottom = 0) => Quads(8,
        [P(wallBottom, 10, -20), P(wallBottom, -10, -20), P(wallTop, -10, 0), P(wallTop, 10, 0)], // −X face
        [P(wallTop, -10, 0), P(20, -10, 0), P(20, 10, 0), P(wallTop, 10, 0)], // top
        [P(20, -10, -20), P(20, 10, -20), P(20, 10, 0), P(20, -10, 0)], // +X face
        [P(wallBottom, -10, -20), P(20, -10, -20), P(20, -10, 0), P(wallTop, -10, 0)], // −Y face
        [P(20, 10, -20), P(wallBottom, 10, -20), P(wallTop, 10, 0), P(20, 10, 0)], // +Y face
        [P(wallBottom, 10, -20), P(20, 10, -20), P(20, -10, -20), P(wallBottom, -10, -20)]); // bottom

    private static (CadDocument Doc, LollipopEngraveOp Op) Setup(SurfaceEntity surface, Path2 line, EngraveDirection direction, double neckLength = 12)
    {
        var doc = CadDocument.CreateNew();
        doc.AddEntity(surface);
        var polyline = doc.AddEntity(new PolylineEntity(line));
        var op = new LollipopEngraveOp { Name = "Lollipop" };
        op.PrimitiveIds.AddRange([surface.Id, polyline.Id]);
        op.ToolDiameter.Set(Ball);
        op.EngraveDepth.Set(Depth);
        op.NeckDiameter.Set(2);
        op.NeckLength.Set(neckLength);
        op.ShankDiameter.Set(6);
        op.Direction.Set(direction);
        op.ClearancePlane.Set(10);
        doc.ActivePart.Operations.Add(op);
        return (doc, op);
    }

    private static List<Point3> Cuts(Toolpath tp) => tp.Moves.Where(m => m.Kind != MoveKind.Rapid).Select(m => m.To).ToList();

    [Fact]
    public void From_above_on_a_flat_top_the_tip_is_the_depth_down()
    {
        var (doc, op) = Setup(Block(), Path2.FromPoints([new(5, -5), new(15, -5)], false), EngraveDirection.Above);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp).Where(p => Math.Abs(p.Y + 5) < 1e-6 && p.X > 5.5 && p.X < 14.5).ToList();
        Assert.NotEmpty(cuts);
        Assert.All(cuts, p => Assert.Equal(-Depth, p.Z, 6));
    }

    [Fact]
    public void From_the_side_the_ball_follows_a_vertical_wall_with_its_side()
    {
        // Seen from the left the X of the line runs along −Y and its Y is the height: a line at the height −10.
        var (doc, op) = Setup(Block(), Path2.FromPoints([new(-5, -10), new(5, -10)], false), EngraveDirection.Left);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp).Where(p => p.Y > -4.5 && p.Y < 4.5 && Math.Abs(p.Z + 10 + Ball / 2) < 1e-6).ToList();
        Assert.NotEmpty(cuts);
        // The centre stays the radius less the depth off the wall, at x = 0.
        Assert.All(cuts, p => Assert.Equal(-(Ball / 2 - Depth), p.X, 6));
        Assert.Equal(5, Cuts(tp).Where(p => Math.Abs(p.Z + 10 + Ball / 2) < 1e-6).Max(p => Math.Abs(p.Y)), 1);
    }

    [Fact]
    public void Where_the_shank_would_hit_the_wall_the_points_are_left_out()
    {
        // A short neck: the shank (diameter 6) would reach down beside the wall below its top.
        var (doc, op) = Setup(Block(), Path2.FromPoints([new(-5, -10), new(5, -10)], false), EngraveDirection.Left, neckLength: 4);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Contains(tp.Warnings, w => w.Contains("would hit the model"));
        Assert.DoesNotContain(tp.Moves, m => m.Kind != MoveKind.Rapid && m.To.Z < -5);
    }

    [Fact]
    public void Under_a_small_overhang_the_tool_leaves_sideways_before_going_up()
    {
        // The wall leans out by 0.2 at the top: the ball under it cannot go straight up. The neck reaches above the block.
        var (doc, op) = Setup(Block(wallTop: -0.2), Path2.FromPoints([new(-5, -15), new(5, -15)], false), EngraveDirection.Left, neckLength: 16);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.True(tp.Warnings.Count == 0, string.Join(" / ", tp.Warnings));
        var moves = tp.Moves;
        // The end of the line: the ball centre the radius less the depth off the wall (at x about −0.05 there).
        var lastCut = moves.FindLastIndex(m => m.Kind != MoveKind.Rapid && Math.Abs(m.To.Y + 5) < 1e-6 && Math.Abs(m.To.X + 1.25) < 0.05);
        Assert.True(lastCut >= 0);
        var up = moves.FindIndex(lastCut, m => m.Kind == MoveKind.Rapid);
        if (up < 0) up = moves.Count; // the last retract is left to the next operation
        // Before the rapid up the tool moved away from the wall (−X) at the cutting height.
        var before = moves[up - 1].To;
        Assert.True(before.X < moves[lastCut].To.X - 0.3, $"{moves[lastCut].To} -> {before}");
        Assert.True(before.Z < -10);
        // From there straight up is free: further out than the overhang plus the ball.
        Assert.True(before.X < -0.2 - Ball / 2 + 1e-6);
    }

    [Fact]
    public void Without_surfaces_or_lines_it_says_so()
    {
        var doc = CadDocument.CreateNew();
        var op = new LollipopEngraveOp { Name = "Lollipop" };
        op.ToolDiameter.Set(Ball);
        op.PrimitiveIds.Add(doc.AddEntity(new PolylineEntity(Path2.FromPoints([new(0, 0), new(5, 0)], false))).Id);
        doc.ActivePart.Operations.Add(op);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Contains(tp.Warnings, w => w.Contains("select the surfaces"));
        Assert.Empty(tp.Moves);
    }

    [Fact]
    public void The_operation_is_saved_and_read_again()
    {
        var (doc, op) = Setup(Block(), Path2.FromPoints([new(5, -5), new(15, -5)], false), EngraveDirection.Right);
        op.NeckDiameter.Set(1.5);
        var path = Path.Combine(Path.GetTempPath(), "bamcam-lollipop-" + Guid.NewGuid().ToString("N") + ".cb");
        try
        {
            BamCam.IO.Cb.CbWriter.Save(doc, path);
            var read = BamCam.IO.Cb.CbReader.Load(path);
            var back = Assert.IsType<LollipopEngraveOp>(Assert.Single(read.ActivePart.Operations));
            Assert.Equal(EngraveDirection.Right, back.Direction.Value);
            Assert.Equal(1.5, back.NeckDiameter.Value);
            Assert.Equal(ToolProfile.BallNose, back.ToolProfile.Value);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
