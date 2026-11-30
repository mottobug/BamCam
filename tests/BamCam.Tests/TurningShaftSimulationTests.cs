using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>The turning simulation of examples_to_test/Shaft (turning).cb.</summary>
public class TurningShaftSimulationTests
{
    [Fact]
    public void Turning_with_only_the_nose_known_leaves_no_skin_on_the_stock()
    {
        // The first roughing cut takes 1 mm off the stock radius 15 with a 0.8 mm nose and no tool of the library: the
        // simulation swept only the nose and left 0.2 mm of the stock all along, which hid the turned part in 3D.
        var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../examples_to_test"));
        var doc = CbReader.Load(Path.Combine(dir, "Shaft (turning).cb"));
        var toolpaths = doc.Parts.SelectMany(p => p.Operations).ToDictionary(op => op, op => ToolpathGenerator.Generate(doc, op));
        var remaining = TurningSimulation.Remaining(doc, toolpaths);

        // One section on each side of the axis, nothing loose beside it.
        Assert.Equal(2, remaining.Count);
        var upper = remaining.Single(p => p.Flatten(0.05).Average(v => v.Y) > 0).Flatten(0.05);
        // Turned to radius 14 between Z -37 and -56, to 11 between -22 and -34, the stock (15) only behind -56.
        double HighestBetween(double z0, double z1) => upper.Where(v => v.X > z0 && v.X < z1).DefaultIfEmpty(new Point2(0, 0)).Max(v => v.Y);
        Assert.InRange(HighestBetween(-56, -37), 13.9, 14.05);
        Assert.InRange(HighestBetween(-34, -22.02), 10.9, 11.05);
        Assert.InRange(HighestBetween(-62.1, -56.5), 14.95, 15.05);
    }
}
