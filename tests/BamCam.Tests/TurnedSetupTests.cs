using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Simulation;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Two setups in one drawing: the operations of a part whose 3D profiles are turned over are simulated from below.</summary>
public class TurnedSetupTests
{
    private static Path2 Rect(double x1, double y1, double x2, double y2) =>
        Path2.FromPoints([new Point2(x1, y1), new Point2(x2, y1), new Point2(x2, y2), new Point2(x1, y2)], closed: true);

    private static T Add<T>(Part part, int id, double tool, double surface, double target) where T : DepthOp, new()
    {
        var op = new T { Name = typeof(T).Name };
        op.PrimitiveIds.Add(id);
        op.ToolDiameter.Set(tool);
        op.StockSurface.Set(surface);
        op.TargetDepth.Set(target);
        op.ClearancePlane.Set(surface + 5);
        part.Operations.Add(op);
        return op;
    }

    [Fact]
    public void A_hole_of_the_turned_setup_is_drilled_from_below()
    {
        var doc = CadDocument.CreateNew();
        var plate = doc.AddEntity(SurfaceBuilder.ExtrudeSolid([Rect(-15, -10, 15, 10)], 10)).Id;
        var above = doc.AddEntity(new CircleEntity { Center = new Point3(-8, 0, 0), Diameter = 3 }).Id;
        // Turned over about X, the hole at Y 5 is cut at Y -5 of the plate.
        var below = doc.AddEntity(new CircleEntity { Center = new Point3(8, 5, 0), Diameter = 3 }).Id;
        doc.Parts.Clear();
        var stock = new Stock { PMin = new Point3(-20, -15, 0), PMax = new Point3(20, 15, 10) };
        var top = new Part { Name = "Top", Stock = stock.Clone() };
        var bottom = new Part { Name = "Bottom", Stock = stock.Clone() };
        doc.Parts.Add(top);
        doc.Parts.Add(bottom);
        Add<DrillOp>(top, above, 3, 10, -2);
        var profile = Add<Profile3DOp>(bottom, plate, 4, 0, -4);
        profile.BackFace.Set(true);
        profile.Profile3DMethod.Set(Profile3DMethod.WaterlineRough);
        profile.BoundaryMethod.Set(BoundaryMethod.BoundingBox);
        profile.BoundaryMargin.Set(8);
        Add<DrillOp>(bottom, below, 3, 0, -6);

        var jobs = doc.Parts.SelectMany(p => p.Operations).Select(o => (Op: o, Toolpath: ToolpathGenerator.Generate(doc, o))).ToList();
        var field = MillingSimulation.Create(doc, jobs, 0.25);
        // The hole from above goes on below the stock, which ends at Z 0 all the same.
        Assert.Equal(0, field.Bottom, 6);
        var moves = MillingSimulation.Moves(doc, jobs, 0.05);
        Assert.All(moves, m => Assert.Equal(m.Op != jobs[0].Op, m.FromBelow));
        // Back from the turned setup to the first one: the underside is whole again.
        foreach (var m in moves.Where(m => !m.FromBelow)) MillingSimulation.Cut(field, m);
        var firstSetup = field.Snapshot();
        foreach (var m in moves.Where(m => m.FromBelow)) MillingSimulation.Cut(field, m);
        Assert.Contains(field.Low, z => z > 1);
        field.Restore(firstSetup);
        Assert.All(field.Low, z => Assert.Equal(0, z, 6));
        foreach (var m in moves.Where(m => m.FromBelow)) MillingSimulation.Cut(field, m);
        MillingSimulation.SetTargets(field, doc, jobs.Select(j => j.Op));

        int Cell(double x, double y) => (int)Math.Floor((y - field.Y0) / field.Cell) * field.Nx + (int)Math.Floor((x - field.X0) / field.Cell);
        Assert.Equal(0, field.Z[Cell(-8, 0)], 3);
        Assert.Equal(6, field.Low[Cell(8, -5)], 3);
        Assert.Equal(10, field.Z[Cell(8, -5)], 3);
        Assert.Equal(6, field.TargetLow[Cell(8, -5)], 3);
        Assert.Equal(0, field.Low[Cell(8, 5)], 3);
        Assert.Equal(4, field.Low[Cell(18, 0)], 3);
    }

    [Fact]
    public void Waterline_roughing_goes_down_a_cavity_without_going_up()
    {
        var doc = CadDocument.CreateNew();
        var hole = Rect(-4, -4, 4, 4).Reversed();
        var body = doc.AddEntity(SurfaceBuilder.ExtrudeSolid([Rect(-20, -20, 20, 20), hole], 10)).Id;
        var area = doc.AddEntity(new CircleEntity { Diameter = 10 }).Id;
        var op = Add<Profile3DOp>(doc.ActivePart, body, 4, 10, 0);
        op.Profile3DMethod.Set(Profile3DMethod.WaterlineRough);
        op.DepthIncrement.Set(1);
        op.BoundaryMethod.Set(BoundaryMethod.SelectedShapes);
        op.BoundaryShapes.Add(area);
        var path = ToolpathGenerator.Generate(doc, op);
        Assert.Contains(path.Moves, m => Math.Abs(m.To.Z) < 1e-9);
        // The way up at the end belongs to the G-code, not to the toolpath.
        Assert.Equal(0, path.Moves.Zip(path.Moves.Skip(1)).Count(p => p.Second.Kind == MoveKind.Rapid && p.Second.To.Z > p.First.To.Z + 1e-6));
    }

    /// <summary>A block 20 × 10 × 10 in a stock from Z -3 to 12 and 4 beside it, roughed in a part of its own from below.</summary>
    private static (CadDocument Doc, Profile3DOp Op) Block(bool turned)
    {
        var doc = CadDocument.CreateNew();
        var body = doc.AddEntity(SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 20, 10)], 10)).Id;
        doc.Machining.Stock.PMin = new Point3(-4, -4, -3);
        doc.Machining.Stock.PMax = new Point3(24, 14, 12);
        var op = Add<Profile3DOp>(doc.ActivePart, body, 4, 12, 0);
        op.BackFace.Set(turned);
        op.Profile3DMethod.Set(Profile3DMethod.WaterlineRough);
        op.DepthIncrement.Set(3);
        op.BoundaryMethod.Set(BoundaryMethod.Stock);
        op.StockSurface.State = ParamState.Auto;
        return (doc, op);
    }

    [Fact]
    public void Automatic_heights_are_those_of_the_stock_as_it_lies()
    {
        var (doc, op) = Block(turned: true);
        op.TargetDepth.State = ParamState.Auto;
        var drill = Add<DrillOp>(doc.ActivePart, doc.AddEntity(new CircleEntity { Center = new Point3(5, -5, 0), Diameter = 3 }).Id, 3, 0, 0);
        drill.StockSurface.State = drill.TargetDepth.State = ParamState.Auto;
        foreach (var o in new DepthOp[] { op, drill })
        {
            Assert.Equal(3.0, o.AutoValue(doc, nameof(MachineOp.StockSurface)));
            Assert.Equal(-12.0, o.AutoValue(doc, nameof(DepthOp.TargetDepth)));
        }
        op.BackFace.Set(false);
        Assert.Equal(12.0, op.AutoValue(doc, nameof(MachineOp.StockSurface)));
        Assert.Equal(12.0, drill.AutoValue(doc, nameof(MachineOp.StockSurface)));
        Assert.Equal(-3.0, drill.AutoValue(doc, nameof(DepthOp.TargetDepth)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Boundary_method_stock_clears_the_stock_and_follows_it(bool turned)
    {
        var (doc, op) = Block(turned);
        op.TargetDepth.Set(turned ? -4 : 3);
        foreach (var wider in new[] { 0.0, 7.0, -3.0 }) // the last one leaves 1 mm beside the block, less than the radius of the tool
        {
            // Only on one side in Y: turned about X, this side is the other one for the tool.
            doc.Machining.Stock.PMax = new Point3(24, 14 + wider, 12);
            var jobs = new[] { ((MachineOp)op, ToolpathGenerator.Generate(doc, op)) };
            Assert.Empty(jobs[0].Item2.Warnings);
            var field = MillingSimulation.Create(doc, jobs, 0.25);
            foreach (var m in MillingSimulation.Moves(doc, jobs, 0.05)) MillingSimulation.Cut(field, m);
            for (var i = 0; i < field.Nx; i++)
            for (var j = 0; j < field.Ny; j++)
            {
                var c = field.CellCentre(i, j);
                var inStock = c.X > -4 && c.X < 24 && c.Y > -4 && c.Y < 14 + wider;
                var beside = c.X < -0.3 || c.X > 20.3 || c.Y < -0.3 || c.Y > 10.3;
                if (!inStock || !beside) continue;
                if (turned) Assert.True(field.LowAt(i, j) > 4 - 1e-3, $"left at {c}");
                else Assert.True(field[i, j] < 3 + 1e-3, $"left at {c}");
            }
        }
    }

    [Fact]
    public void Boundary_method_stock_is_a_rectangle_of_that_size_for_CamBam()
    {
        var (doc, op) = Block(turned: true);
        foreach (var margin in new[] { 0.0, 1.5 })
        {
            if (margin > 0) op.BoundaryMargin.Set(margin);
            var text = CbWriter.ToXml(doc).ToString();
            Assert.Contains("bamcam=\"Stock\">BoundingBox<", text);
            Assert.DoesNotContain(">Stock<", text);
            var read = Read(text);
            Assert.Equal(BoundaryMethod.Stock, read.BoundaryMethod.Value);
            Assert.Equal(margin, read.BoundaryMargin.Value);
            Assert.Equal(op.BoundaryMargin.State, read.BoundaryMargin.State);
            // Saved by CamBam the attributes are gone: the rectangle round the surfaces with 4 more, as far as the stock, and the tool radius of 2.
            var camBam = Read(System.Text.RegularExpressions.Regex.Replace(text, " bamcam(State)?=\"[^\"]*\"", ""));
            Assert.Equal(BoundaryMethod.BoundingBox, camBam.BoundaryMethod.Value);
            Assert.Equal(6 + margin, camBam.BoundaryMargin.Value, 6);
        }

        static Profile3DOp Read(string xml)
        {
            var file = Path.Combine(Path.GetTempPath(), $"bamcam-{Guid.NewGuid():N}.cb");
            try
            {
                File.WriteAllText(file, xml);
                return CbReader.Load(file).Parts.SelectMany(p => p.Operations).OfType<Profile3DOp>().Single();
            }
            finally
            {
                File.Delete(file);
            }
        }
    }

    [Fact]
    public void Without_stock_the_bounding_box_limits_and_a_warning_says_so()
    {
        var (doc, op) = Block(turned: false);
        doc.Machining.Stock.PMin = doc.Machining.Stock.PMax = Point3.Zero;
        op.StockSurface.Set(12);
        Assert.Contains(ToolpathGenerator.Generate(doc, op).Warnings, w => w.Contains("no stock"));
    }

    [Fact]
    public void Walls_of_a_part_undercut_from_below_end_at_its_underside()
    {
        // A stock from Z -8 to 10, cut away round a square down to -3 from above and up to 8 from below; the square itself
        // is cut up to 6 from below: a plate from 6 to 10.
        var field = new HeightField(0, 0, 1, 20, 20, 10, -8);
        for (var j = 0; j < 20; j++)
        for (var i = 0; i < 20; i++)
        {
            var inside = i is >= 5 and < 15 && j is >= 5 and < 15;
            field.Z[j * 20 + i] = inside ? 10 : -3;
            field.Low[j * 20 + i] = inside ? 6 : 8;
        }
        var mesh = MillingSimulation.ToSurface(field);
        // Nothing of the faces that touch the plate lies below it.
        for (var k = 0; k + 2 < mesh.Faces.Count; k += 3)
        {
            var face = mesh.Faces.GetRange(k, 3).Select(v => mesh.Vertices[v]).ToList();
            if (face.Any(p => p.X is > 5 and < 15 && p.Y is > 5 and < 15)) Assert.All(face, p => Assert.InRange(p.Z, 6 - 1e-4, 10 + 1e-4));
        }
    }

    [Fact]
    public void Level_cuts_from_below_are_as_wide_as_the_tool()
    {
        var doc = CadDocument.CreateNew();
        var op = Add<Profile3DOp>(doc.ActivePart, 0, 4, 0, -4);
        op.ToolProfile.Set(ToolProfile.BallNose);
        var tool = MillingSimulation.ToolOf(doc, op);
        var level = new HeightField(0, 0, 0.1, 200, 100, 10, 0);
        MillingSimulation.Cut(level, new MillingSimulation.Step(new Point3(5, 5, 4), new Point3(15, 5, 4), tool, op, FromBelow: true));
        // A hair out of level: sampled along the way.
        var sampled = new HeightField(0, 0, 0.1, 200, 100, 10, 0);
        MillingSimulation.Cut(sampled, new MillingSimulation.Step(new Point3(5, 5, 4), new Point3(15, 5, 4 + 1e-6), tool, op, FromBelow: true));
        for (var k = 0; k < level.Low.Length; k++) Assert.InRange(level.Low[k] - sampled.Low[k], -1e-4, 0.12);
        Assert.Equal(4, level.LowAt(100, 50), 2);
        Assert.Equal(0, level.LowAt(100, 75));
    }
}
