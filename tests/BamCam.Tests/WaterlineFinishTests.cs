using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Simulation;

namespace BamCam.Tests;

/// <summary>Waterline finishing of a model whose outline grows further down: each level follows its own outline.</summary>
public class WaterlineFinishTests
{
    // A block of which only one side slopes: the outlines of all levels have the same number of points and agree around the
    // start at the other end, so the lower levels were once cut along the outline of the first level, through the slope.
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Each_level_goes_around_the_slope_at_its_height(double angle)
    {
        var turn = Matrix4.RotationZ(Angles.ToRadians(angle));
        var doc = CadDocument.CreateNew();
        var body = new SurfaceEntity();
        // Top 40 x 20 at Z 20, bottom 60 x 20 at Z 0.
        foreach (var p in new Point3[] { new(0, 0, 0), new(60, 0, 0), new(60, 20, 0), new(0, 20, 0), new(0, 0, 20), new(40, 0, 20), new(40, 20, 20), new(0, 20, 20) })
            body.Vertices.Add(turn.Transform(p));
        body.Faces.AddRange([0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7]);
        doc.AddEntity(body);
        var op = new Profile3DOp { Name = "finish" };
        op.PrimitiveIds.Add(body.Id);
        op.ToolDiameter.Set(4);
        op.ToolProfile.Set(ToolProfile.EndMill);
        op.StockSurface.Set(20);
        op.TargetDepth.Set(0);
        op.DepthIncrement.Set(2);
        op.BoundaryMargin.Set(5);
        op.Profile3DMethod.Set(Profile3DMethod.WaterlineFinish);
        op.MaxCrossoverDistance.Set(0); // no way across to the next level among the moves of a level
        doc.ActivePart.Operations.Add(op);

        var path = ToolpathGenerator.Generate(doc, op);
        var direction = turn.Transform(new Point3(1, 0, 0));
        // The slope runs out by 1 for each 1 down; the tool's centre passes a radius beyond it.
        for (var z = 18; z >= 0; z -= 2)
        {
            var reach = path.Moves.Where(m => Math.Abs(m.To.Z - z) < 1e-6).Max(m => Point3.Dot(m.To, direction));
            Assert.Equal(40 + (20 - z) + 2, reach, 0.02);
        }
    }

    /// <summary>A frustum: a square of half side <paramref name="bottom"/> at Z 0 and <paramref name="top"/> at Z <paramref name="height"/>.</summary>
    private static SurfaceEntity Frustum(double x, double y, double bottom, double top, double height)
    {
        var body = new SurfaceEntity();
        foreach (var (h, z) in new[] { (bottom, 0.0), (top, height) })
            body.Vertices.AddRange([new Point3(x - h, y - h, z), new Point3(x + h, y - h, z), new Point3(x + h, y + h, z), new Point3(x - h, y + h, z)]);
        body.Faces.AddRange([0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7]);
        return body;
    }

    // Two hills of 45 degrees that grow together further down: a ball nose must come down to the slopes (it once kept its
    // whole radius from the outline of each level and left 0.8 of a 4 mm tool), go from level to level without going up,
    // cut the common foot only after both hills, and never touch the model on the way.
    [Theory]
    [InlineData(ToolProfile.BallNose, 0)]
    [InlineData(ToolProfile.BullNose, 1)]
    public void Round_tools_reach_the_slopes_and_stay_in_the_cut(ToolProfile profile, double cornerRadius)
    {
        var doc = CadDocument.CreateNew();
        var hills = new[] { Frustum(0, 0, 12, 2, 10), Frustum(14, 0, 10, 2, 8) };
        foreach (var h in hills) doc.AddEntity(h);
        doc.Machining.Stock.PMin = new Point3(-20, -20, 0);
        doc.Machining.Stock.PMax = new Point3(32, 20, 10);
        var op = new Profile3DOp { Name = "finish" };
        op.PrimitiveIds.AddRange(hills.Select(h => h.Id));
        op.ToolDiameter.Set(4);
        op.ToolProfile.Set(profile);
        op.CornerRadius.Set(cornerRadius);
        op.StockSurface.Set(10);
        op.TargetDepth.Set(0);
        op.DepthIncrement.Set(0.4);
        op.BoundaryMargin.Set(5);
        op.Profile3DMethod.Set(Profile3DMethod.WaterlineFinish);
        doc.ActivePart.Operations.Add(op);

        var path = ToolpathGenerator.Generate(doc, op);
        // One way up between the hills, one at the end.
        var ups = path.Moves.Zip(path.Moves.Skip(1)).Count(p => p.Second.Kind == MoveKind.Rapid && p.Second.To.Z > p.First.To.Z + 1e-6);
        Assert.True(ups <= 3, $"{ups} times up");

        var jobs = new List<(MachineOp, Toolpath)> { (op, path) };
        var field = MillingSimulation.Create(doc, jobs, 0.1);
        foreach (var move in MillingSimulation.Moves(doc, jobs, 0.01)) MillingSimulation.Cut(field, move);
        var mesh = new Mesh(MeshOutlines.Triangles(hills), 4);
        for (var j = 0; j < field.Ny; j++)
            for (var i = 0; i < field.Nx; i++)
            {
                var at = field.CellCentre(i, j);
                if (mesh.DropCutter(at.X, at.Y, 1e-4, CutterShape.Flat) is not { } z) continue;
                Assert.True(field[i, j] > z - 0.11, $"cut to {field[i, j]:0.###} instead of {z:0.###} at {at}");
                // The slope of the first hill away from the second one, its edges and the foot.
                if (at.X is > -9.5 and < -3 && Math.Abs(at.Y) < -at.X - 1)
                    Assert.True(field[i, j] < z + 0.2, $"left {field[i, j] - z:0.###} at {at}");
            }
    }
}
