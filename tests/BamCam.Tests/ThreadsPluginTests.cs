using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using Threads;

namespace BamCam.Tests;

/// <summary>The thread data plugin: the values of the standards, the holes and operations it adds.</summary>
public class ThreadsPluginTests
{
    private static ThreadSize Size(string standard, string name) =>
        ThreadData.Standards.Single(s => s.Key == standard).Sizes.Single(s => s.Name == name);

    [Theory]
    // Name, major, pitch, minor (nut), tapping drill, clearance medium (ISO 273).
    [InlineData("M", "M6", 6, 1, 4.917, 5.0, 6.6)]
    [InlineData("M", "M8", 8, 1.25, 6.647, 6.75, 9)]
    [InlineData("M", "M10", 10, 1.5, 8.376, 8.5, 11)]
    [InlineData("MF", "M10x1", 10, 1, 8.917, 9.0, 11)]
    public void Metric_threads_have_the_values_of_the_standards(string standard, string name, double major, double pitch, double minor, double drill, double clearance)
    {
        var s = Size(standard, name);
        Assert.Equal(major, s.Major, 6);
        Assert.Equal(pitch, s.Pitch, 6);
        Assert.Equal(minor, s.Minor, 3);
        Assert.Equal(drill, s.TapDrill, 6);
        Assert.Equal(clearance, s.Clearance(ClearanceFit.Medium), 6);
    }

    [Fact]
    public void Inch_and_pipe_threads_are_converted_to_millimetres()
    {
        var unc = Size("UNC", "1/4-20 UNC");
        Assert.Equal(6.35, unc.Major, 6);
        Assert.Equal(1.27, unc.Pitch, 6);
        Assert.Equal(20, unc.Tpi);
        // #10-32 UNF: 0.190 inch.
        Assert.Equal(0.19 * 25.4, Size("UNF", "#10-32 UNF").Major, 6);
        // G 1/4 (ISO 228-1): minor diameter 11.445 mm, 19 threads per inch.
        var g = Size("G", "G 1/4");
        Assert.Equal(11.445, g.Minor, 2);
        Assert.Equal(25.4 / 19, g.Pitch, 6);
        // Whitworth 1/2 BSW: minor diameter 0.3933 inch.
        Assert.Equal(0.3933 * 25.4, Size("BSW", "1/2 BSW").Minor, 1);
    }

    [Fact]
    public void Every_size_has_sensible_values()
    {
        foreach (var standard in ThreadData.Standards)
        {
            Assert.NotEmpty(standard.Sizes);
            foreach (var s in standard.Sizes)
            {
                Assert.True(s.Minor > 0 && s.Minor < s.TapDrill && s.TapDrill < s.Major, s.Name);
                Assert.True(s.Clearance(ClearanceFit.Fine) > s.Major, s.Name);
                Assert.True(s.Clearance(ClearanceFit.Fine) <= s.Clearance(ClearanceFit.Medium), s.Name);
                Assert.True(s.Clearance(ClearanceFit.Medium) <= s.Clearance(ClearanceFit.Coarse), s.Name);
            }
        }
    }

    [Fact]
    public void Holes_and_operations_are_added_at_the_selected_circles()
    {
        var doc = CadDocument.CreateNew();
        var a = doc.AddEntity(new CircleEntity { Center = new Point3(10, 20, 0), Diameter = 3 });
        var b = doc.AddEntity(new CircleEntity { Center = new Point3(40, 20, 0), Diameter = 3 });
        var holes = ThreadActions.Holes([a, b]);
        Assert.Equal(2, holes.Count);
        var m8 = Size("M", "M8");
        var created = ThreadActions.Add(doc, m8, holes,
            new ThreadOptions { CentrePoint = true, TappingHole = true, ClearanceHole = false, Drill = true, Operation = ThreadOperation.ThreadMilling, Depth = 12 },
            german: false);
        // A point list and two tapping holes.
        Assert.Single(created.OfType<PointListEntity>());
        var circles = created.OfType<CircleEntity>().ToList();
        Assert.Equal(2, circles.Count);
        Assert.All(circles, c => Assert.Equal(6.75, c.Diameter, 6));
        var drill = doc.ActivePart.Operations.OfType<DrillOp>().Single();
        Assert.Equal(6.75, drill.HoleDiameter.Value, 6);
        Assert.Equal(2, drill.PrimitiveIds.Count);
        var mill = doc.ActivePart.Operations.OfType<ThreadMillOp>().Single();
        Assert.Equal(8, mill.ThreadDiameter.Value, 6);
        Assert.Equal(1.25, mill.Pitch.Value, 6);
        Assert.Equal(-12, mill.TargetDepth.Value, 6);
        Assert.Equal((8 - m8.Minor) / 2, mill.ThreadDepth.Value, 6);
    }

    [Fact]
    public void Values_follow_the_units_of_the_drawing()
    {
        var doc = CadDocument.CreateNew();
        doc.Units = DrawingUnits.Inches;
        var tap = new TapOp();
        Assert.True(ThreadActions.SetThread(tap, Size("UNC", "1/4-20 UNC"), doc.Units));
        Assert.Equal(0.05, tap.Pitch.Value, 6);
        Assert.Equal(0.25, tap.ToolDiameter.Value, 6);
        Assert.False(ThreadActions.SetThread(new ProfileOp(), Size("M", "M6"), doc.Units));
    }
}
