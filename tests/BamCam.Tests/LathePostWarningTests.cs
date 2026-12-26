using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;

namespace BamCam.Tests;

/// <summary>A post processor for lathes writes no Y: posting a milling operation with it warns, as the shape would collapse to a line.</summary>
public class LathePostWarningTests
{
    private static IReadOnlyList<string> Warnings(string post, MachineOp op, double y)
    {
        var doc = CadDocument.CreateNew();
        op.Name = "Op1";
        doc.ActivePart.Operations.Add(op);
        var tp = new Toolpath();
        tp.Moves.Add(Move.Rapid(new Point3(0, 0, 5)));
        tp.Moves.Add(Move.Line(new Point3(0, 0, -1), 300));
        tp.Moves.Add(Move.Line(new Point3(10, y, -1), 300));
        tp.Moves.Add(Move.Line(new Point3(20, 2 * y, -1), 300));
        var definition = PostProcessorDefinition.BuiltIn().Single(p => p.Name == post);
        return GCodePoster.Post(doc, new Dictionary<MachineOp, Toolpath> { [op] = tp }, definition).Warnings
            .Where(w => w.Contains(definition.Name)).ToList();
    }

    [Fact]
    public void MillingInY_WarnsOnce() => Assert.Contains("Op1", Assert.Single(Warnings("LinuxCNC Turn", new ProfileOp(), 10)));

    /// <summary>On the axis nothing is lost.</summary>
    [Fact]
    public void WithoutYMoves_DoesNotWarn() => Assert.Empty(Warnings("LinuxCNC Turn", new ProfileOp(), 0));

    [Fact]
    public void PostForMilling_DoesNotWarn() => Assert.Empty(Warnings("LinuxCNC", new ProfileOp(), 10));

    /// <summary>A plasma post has no drilling cycle: the warning says that the holes are missing, not that it is one for lathes.</summary>
    [Theory]
    [InlineData("GRBL Plasma", "has no drilling cycle")]
    [InlineData("LinuxCNC Turn", null)] // its drilling cycles write Y
    [InlineData("LinuxCNC", null)]
    public void Holes_WarnWithTheRightReason(string post, string? reason)
    {
        var doc = CadDocument.CreateNew();
        var op = new DrillOp { Name = "Holes" };
        doc.ActivePart.Operations.Add(op);
        var tp = new Toolpath();
        tp.Moves.Add(Move.Drill(new Point3(10, 10, -5), 100, new DrillCycle(2, 1, 0)));
        tp.Moves.Add(Move.Drill(new Point3(20, 10, -5), 100, new DrillCycle(2, 1, 0)));
        var definition = PostProcessorDefinition.BuiltIn().Single(p => p.Name == post);
        var warnings = GCodePoster.Post(doc, new Dictionary<MachineOp, Toolpath> { [op] = tp }, definition).Warnings;
        if (reason == null) Assert.Empty(warnings);
        else Assert.Contains(reason, Assert.Single(warnings));
    }
}
