using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;

namespace BamCam.Tests;

/// <summary>
/// LinuxCNC keeps the length offset of the old tool at M6: G43 follows it, and the height is named again before the tool
/// moves in X and Y.
/// </summary>
[Collection(GlobalLibrariesCollection.Name)]
public class LinuxCncToolLengthTests
{
    private static List<string> GCode(string postName, params int[] tools)
    {
        var doc = new CadDocument();
        var line = doc.AddEntity(new PolylineEntity(Path2.FromPoints([new(0, 0), new(20, 0)], false)));
        var paths = new Dictionary<MachineOp, Toolpath>();
        foreach (var tool in tools)
        {
            var op = new EngraveOp { Name = $"Op{tool}" };
            op.ToolNumber.Set(tool);
            op.ToolDiameter.Set(2);
            op.ClearancePlane.Set(3);
            op.PrimitiveIds.Add(line.Id);
            doc.ActivePart.Operations.Add(op);
        }
        foreach (var op in doc.ActivePart.Operations) paths[op] = ToolpathGenerator.Generate(doc, op);
        var post = PostProcessorDefinition.BuiltIn().Single(p => p.Name == postName);
        return GCodePoster.Post(doc, paths, post).Text.Split("\r\n").Where(l => l.Length > 0).ToList();
    }

    [Fact]
    public void Every_tool_change_takes_the_length_of_the_new_tool_and_names_the_height_again()
    {
        var lines = GCode("LinuxCNC", 1, 2);
        var changes = lines.Select((l, i) => (Line: l, Index: i)).Where(x => x.Line.Contains("M6")).ToList();

        Assert.Equal(["T1 M6 G43", "T2 M6 G43"], changes.Select(c => c.Line));
        foreach (var (_, index) in changes) Assert.Equal("G0 Z3.0", lines[index + 1]);
    }

    [Fact]
    public void The_same_tool_again_is_no_change()
    {
        Assert.Single(GCode("LinuxCNC", 1, 1), l => l.Contains("G43"));
    }

    [Theory]
    [InlineData("Default")]
    [InlineData("Mach3")]
    [InlineData("Beamicon")]
    public void Other_posts_stay_as_they_are(string post)
    {
        var lines = GCode(post, 1, 2);
        Assert.Contains("T2 M6", lines);
        Assert.DoesNotContain(lines, l => l.Contains("G43"));
    }

    [Fact]
    public void Turning_takes_the_offsets_of_the_new_tool()
    {
        var post = PostProcessorDefinition.BuiltIn().Single(p => p.Name == "LinuxCNC Turn");
        Assert.EndsWith("T{$tool.index} M6 G43", post.ToolChange);
    }
}
