using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Simulation;

namespace BamCam.Tests;

/// <summary>Waterline roughing down to a flat face that lies exactly at a level, also when a turned body has it off by rounding.</summary>
public class WaterlineFlatFaceTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1e-9)]
    [InlineData(-1e-9)]
    public void A_step_at_the_height_of_a_level_is_cleared(double off)
    {
        static Path2 Rect(double x1, double y1, double x2, double y2) =>
            new([new Vertex(new Point3(x1, y1, 0)), new Vertex(new Point3(x2, y1, 0)), new Vertex(new Point3(x2, y2, 0)), new Vertex(new Point3(x1, y2, 0))], true);
        var doc = CadDocument.CreateNew();
        var plate = SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 60, 30)], 10 + off);
        var block = SurfaceBuilder.ExtrudeSolid([Rect(0, 0, 15, 30)], 20);
        doc.AddEntity(plate);
        doc.AddEntity(block);
        doc.Machining.Stock.PMin = new Point3(-10, -10, 0);
        doc.Machining.Stock.PMax = new Point3(70, 40, 20);
        var op = new Profile3DOp { Name = "rough" };
        op.PrimitiveIds.AddRange([plate.Id, block.Id]);
        op.ToolDiameter.Set(8);
        op.ToolProfile.Set(ToolProfile.EndMill);
        op.StockSurface.Set(20);
        op.TargetDepth.Set(10);
        op.DepthIncrement.Set(2.5);
        op.BoundaryMargin.Set(5);
        op.Profile3DMethod.Set(Profile3DMethod.WaterlineRough);
        doc.ActivePart.Operations.Add(op);

        var jobs = new List<(MachineOp, Toolpath)> { (op, ToolpathGenerator.Generate(doc, op)) };
        var field = MillingSimulation.Create(doc, jobs, 0.5);
        foreach (var move in MillingSimulation.Moves(doc, jobs, 0.01)) MillingSimulation.Cut(field, move);
        for (var j = 0; j < field.Ny; j++)
            for (var i = 0; i < field.Nx; i++)
            {
                var at = field.CellCentre(i, j);
                if (at is { X: > 16 and < 59, Y: > 1 and < 29 }) Assert.Equal(10, field[i, j], 3);
                if (at is { X: > 0.5 and < 14.5, Y: > 0.5 and < 29.5 }) Assert.Equal(20, field[i, j], 3);
            }
    }
}
