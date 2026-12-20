using System.Globalization;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>A lathe tool in front of the centre (X−): negative X words, arcs and compensation turned round.</summary>
[Collection(GlobalLibrariesCollection.Name)]
public sealed class LatheToolSideTests : IDisposable
{
    private readonly List<ToolLibrary> _tools = [.. CamLibraries.ToolLibraries];
    private readonly ToolLibrary _lib = new() { Name = "BamCam-Lathe-mm" };

    public LatheToolSideTests()
    {
        CamLibraries.ToolLibraries.Clear();
        CamLibraries.ToolLibraries.Add(_lib);
    }

    public void Dispose()
    {
        CamLibraries.ToolLibraries.Clear();
        CamLibraries.ToolLibraries.AddRange(_tools);
    }

    private static readonly PostProcessorDefinition Post = new()
    {
        ClearancePlaneAxis = "X", LatheXMode = LatheXMode.Diameter,
        Rapid = "{$g0} {$_x} {$_z}", FeedMove = "{$g1} {$_f} {$_x} {$_z}",
        ArcCW = "{$g2} {$_f} {$_x} {$_z} {$i} {$k}", ArcCCW = "{$g3} {$_f} {$_x} {$_z} {$i} {$k}",
    };

    /// <summary>The G-code lines of a finishing pass over a shaft with a rounded step, with a tool on the given side.</summary>
    private List<string> Lines(LatheToolSide side, NoseCompensation compensation = NoseCompensation.Computed)
    {
        _lib.Tools.Clear();
        _lib.Tools.Add(new ToolDefinition { Index = 1, Name = "turning", Diameter = 0.8, ToolProfile = ToolProfile.Lathe, LatheToolType = LatheToolType.Turning, LatheSide = side });
        var doc = new CadDocument();
        doc.Machining.MachiningOrigin = new OptionalPoint(new Point3(40, 0, 0));
        // Below the axis (drawing Y = -radius): radius 4, a quarter round up to radius 6, then on to the chuck.
        var profile = new Path2([new Vertex(new Point3(40, -4, 0)), new Vertex(new Point3(30, -4, 0), Math.Tan(Math.PI / 8)),
            new Vertex(new Point3(28, -6, 0)), new Vertex(new Point3(10, -6, 0))], false);
        var entity = doc.AddEntity(new PolylineEntity(profile));
        var op = new LatheOp { Name = "finish" };
        op.PrimitiveIds.Add(entity.Id);
        op.ToolNumber.Set(1);
        op.StockSurface.Set(8);
        op.ClearancePlane.Set(10);
        op.RoughingFinishing.Set(RoughingFinishing.Finishing);
        op.NoseCompensation.Set(compensation);
        doc.ActivePart.Operations.Add(op);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        Assert.Contains(tp.Moves, m => m.IsArc);
        return GCodePoster.Post(doc, new Dictionary<MachineOp, Toolpath> { [op] = tp }, Post).Text.Split("\r\n").ToList();
    }

    private static double? Word(string line, char reg) =>
        line.Split(' ').FirstOrDefault(w => w.Length > 1 && w[0] == reg) is { } w ? double.Parse(w[1..], CultureInfo.InvariantCulture) : null;

    [Fact]
    public void In_front_of_the_centre_X_is_negative_and_arcs_turn_round()
    {
        var behind = Lines(LatheToolSide.PositiveX);
        var front = Lines(LatheToolSide.NegativeX);
        Assert.Equal(behind.Count, front.Count);
        Assert.Contains(behind, l => Word(l, 'X') is > 0);
        for (var i = 0; i < behind.Count; i++)
        {
            // The same move: X mirrored across the axis, Z the same, G2 and G3 swapped, I mirrored.
            Assert.Equal(-(Word(behind[i], 'X') ?? 0), Word(front[i], 'X') ?? 0, 6);
            Assert.Equal(Word(behind[i], 'Z'), Word(front[i], 'Z'));
            Assert.Equal(-(Word(behind[i], 'I') ?? 0), Word(front[i], 'I') ?? 0, 6);
            if (behind[i].StartsWith("G2 ")) Assert.StartsWith("G3 ", front[i]);
            if (behind[i].StartsWith("G3 ")) Assert.StartsWith("G2 ", front[i]);
        }
        Assert.Contains(front, l => l.StartsWith("G2 ") || l.StartsWith("G3 "));
    }

    [Fact]
    public void In_front_of_the_centre_the_compensation_turns_round()
    {
        var behind = Lines(LatheToolSide.PositiveX, NoseCompensation.Machine);
        var front = Lines(LatheToolSide.NegativeX, NoseCompensation.Machine);
        Assert.Contains(behind, l => l.Contains("G42"));
        Assert.Contains(front, l => l.Contains("G41"));
        Assert.DoesNotContain(front, l => l.Contains("G42"));
    }

    [Fact]
    public void The_side_is_kept_in_the_tool_library()
    {
        var lib = new ToolLibrary { Name = "side" };
        lib.Tools.Add(new ToolDefinition { Index = 3, Name = "front", ToolProfile = ToolProfile.Lathe, LatheSide = LatheToolSide.NegativeX });
        lib.Tools.Add(new ToolDefinition { Index = 4, Name = "behind", ToolProfile = ToolProfile.Lathe });
        var file = Path.Combine(Path.GetTempPath(), $"bamcam-side-{Guid.NewGuid():N}.xml");
        try
        {
            LibraryFiles.SaveTools(lib, file);
            var back = LibraryFiles.LoadTools(file);
            Assert.Equal(LatheToolSide.NegativeX, back.Tools.Single(t => t.Index == 3).LatheSide);
            Assert.Equal(LatheToolSide.PositiveX, back.Tools.Single(t => t.Index == 4).LatheSide);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
