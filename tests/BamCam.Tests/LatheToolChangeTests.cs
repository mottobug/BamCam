using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;

namespace BamCam.Tests;

/// <summary>
/// After a tool change on a lathe the machine may stand anywhere: the next moves name X and Z, also where they are the
/// same as before (X was left out, so the grooving tool went along Z at the X of the tool change).
/// </summary>
[Collection(GlobalLibrariesCollection.Name)]
public class LatheToolChangeTests
{
    private static readonly PostProcessorDefinition Post = PostProcessorDefinition.BuiltIn().Single(p => p.Name == "LinuxCNC Turn");

    private static List<string> GCode(params TurningOp[] ops) => GCode(Post, ops);

    private static List<string> GCode(PostProcessorDefinition post, params TurningOp[] ops)
    {
        var doc = new CadDocument();
        doc.Machining.ToolLibrary = CamLibraries.ToolLibraries.FirstOrDefault()?.Name ?? "";
        doc.Machining.Stock.PMin = new Point3(-40, -7, 0);
        doc.Machining.Stock.PMax = new Point3(3, 7, 0);
        var shaft = doc.AddEntity(new PolylineEntity(Path2.FromPoints([new(-30, 5), new(-10, 5), new(-10, 6), new(0, 6)], false)));
        var paths = new Dictionary<MachineOp, Toolpath>();
        foreach (var op in ops)
        {
            op.PrimitiveIds.Add(shaft.Id);
            op.ToolDiameter.Set(2);
            doc.ActivePart.Operations.Add(op);
        }
        foreach (var op in ops)
        {
            paths[op] = ToolpathGenerator.Generate(doc, op);
            Assert.True(paths[op].Moves.Count > 0, string.Join("; ", paths[op].Warnings));
        }
        return GCodePoster.Post(doc, paths, post).Text.Split("\r\n").Where(l => l.Length > 0).ToList();
    }

    private static T Op<T>(int tool, double stock = 7, double clearance = 9) where T : TurningOp, new()
    {
        var op = new T { Name = $"T{tool}" };
        op.ToolNumber.Set(tool);
        op.StockSurface.Set(stock);
        op.ClearancePlane.Set(clearance);
        return op;
    }

    /// <summary>The first two moves after the change to a tool.</summary>
    private static List<string> After(List<string> lines, int tool)
    {
        var at = lines.IndexOf($"T{tool} M6 G43");
        Assert.True(at >= 0, string.Join("\n", lines));
        return lines.Skip(at + 1).Where(l => l.StartsWith("G0 ") || l.StartsWith("G1 ")).Take(2).ToList();
    }

    [Fact]
    public void X_then_Z_are_output_after_every_tool_change()
    {
        var lines = GCode(Op<LatheOp>(1), Op<LatheDrillOp>(6), Op<LatheGrooveOp>(3));
        foreach (var tool in new[] { 1, 6, 3 })
        {
            var next = After(lines, tool);
            Assert.Equal("G0 X18.0", next[0]);
            Assert.StartsWith("G0 Z", next[1]);
        }
        // Nothing moves before the first tool is in.
        Assert.DoesNotContain(lines.TakeWhile(l => l != "T1 M6 G43"), l => l.StartsWith("G0 "));
        // The turning tool leaves the part before it is changed.
        Assert.Equal("G0 X18.0", lines.Take(lines.IndexOf("T6 M6 G43")).Last(l => l.StartsWith("G0 ") || l.StartsWith("G1 ")));
    }

    [Fact]
    public void The_same_tool_goes_on_without_words_repeated()
    {
        var lines = GCode(Op<LatheOp>(1), Op<LatheOp>(1));
        Assert.Single(lines, l => l.Contains("M6"));
        for (var i = 1; i < lines.Count; i++)
            Assert.False(lines[i].StartsWith("G0 ") && lines[i] == lines[i - 1], lines[i]);
    }

    [Fact]
    public void Into_a_bore_Z_comes_first()
    {
        LatheOp Bore(int tool)
        {
            var bore = Op<LatheOp>(tool, stock: 4, clearance: 2);
            bore.TurningSide.Set(TurningSide.Internal);
            return bore;
        }
        foreach (var lines in new[] { GCode(Bore(2)), GCode(Op<LatheOp>(1), Bore(2)) })
        {
            var next = After(lines, 2);
            Assert.StartsWith("G0 Z", next[0]);
            Assert.StartsWith("G0 X", next[1]);
        }
    }

    /// <summary>Follows the rapid moves and feeds: X must not change its sign while Z is beside or in the part.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void To_the_other_side_of_the_centre_the_way_leads_past_the_front(bool toolChange, bool bore)
    {
        var tools = CamLibraries.ToolLibraries.ToList();
        try
        {
            CamLibraries.ToolLibraries.Clear();
            var lib = new ToolLibrary { Name = "Gang" };
            ToolDefinition Tool(int index, LatheToolSide side) =>
                new() { Index = index, Name = $"{index}", Diameter = 2, ToolProfile = ToolProfile.Lathe, LatheSide = side };
            lib.Tools.AddRange([Tool(1, LatheToolSide.PositiveX), Tool(3, LatheToolSide.NegativeX), Tool(4, LatheToolSide.PositiveX)]);
            CamLibraries.ToolLibraries.Add(lib);
            var post = PostProcessorDefinition.BuiltIn().Single(p => p.Name == "LinuxCNC Turn");
            if (!toolChange) post.ToolChange = "";
            TurningOp second = Op<LatheGrooveOp>(3);
            if (bore)
            {
                second = Op<LatheOp>(3, stock: 4, clearance: 2);
                ((LatheOp)second).TurningSide.Set(TurningSide.Internal);
            }
            var lines = GCode(post, Op<LatheOp>(1), second, Op<LatheOp>(4));
            double? x = null, z = null;
            var crossings = 0;
            foreach (var line in lines)
            {
                if (line.StartsWith("T3 ") || line.StartsWith("T4 "))
                {
                    Assert.True(z > 3, $"tool change at Z {z}");
                    (x, z) = (null, null);
                    continue;
                }
                if (!line.StartsWith("G0 ") && !line.StartsWith("G1 ") && !line.StartsWith("G2 ") && !line.StartsWith("G3 ")) continue;
                double? Word(char reg) => line.Split(' ').FirstOrDefault(w => w[0] == reg) is { } w ? double.Parse(w[1..], System.Globalization.CultureInfo.InvariantCulture) : null;
                var (nextX, nextZ) = (Word('X') ?? x, Word('Z') ?? z);
                if (x is { } from && nextX is { } to && from * to < 0 && Math.Min(Math.Abs(from), Math.Abs(to)) > 3) // roughing runs a little past the axis
                {
                    crossings++;
                    Assert.True(z > 3 && nextZ == z, $"crosses the centre at Z {z}: {line}");
                }
                (x, z) = (nextX, nextZ);
            }
            if (!toolChange) Assert.Equal(2, crossings);
            if (toolChange)
                foreach (var tool in new[] { 3, 4 })
                {
                    var next = After(lines, tool);
                    Assert.Equal("G0 Z5.0", next[0]);
                    Assert.StartsWith(tool == 3 ? "G0 X-" : "G0 X1", next[1]);
                }
        }
        finally
        {
            CamLibraries.ToolLibraries.Clear();
            CamLibraries.ToolLibraries.AddRange(tools);
        }
    }
}
