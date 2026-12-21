using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>
/// Coolant, air blast, minimum quantity lubrication and dust extraction chosen per operation and switched with the
/// commands of the post processor (reported in the cnc-aus-holz.at forum).
/// </summary>
public class AuxiliaryDevicesTests
{
    private static readonly PostProcessorDefinition Post = new()
    {
        Name = "Test", Rapid = "{$g0} {$_x} {$_y} {$_z}", FeedMove = "{$g1} {$_f} {$_x} {$_y} {$_z}",
        ExtractionOn = "M64 P0", ExtractionOff = "M65 P0",
    };

    private static (CadDocument Doc, Dictionary<MachineOp, Toolpath> Paths) Drawing(params (int Tool, MachineAuxiliary Devices)[] ops)
    {
        var doc = CadDocument.CreateNew();
        var paths = new Dictionary<MachineOp, Toolpath>();
        var i = 0;
        foreach (var (tool, devices) in ops)
        {
            var op = new ProfileOp { Name = $"Op{++i}" };
            op.ToolNumber.Set(tool);
            op.Auxiliaries.Set(devices);
            doc.ActivePart.Operations.Add(op);
            var tp = new Toolpath();
            tp.Moves.Add(Move.Rapid(new Point3(i * 10, 0, 5)));
            tp.Moves.Add(Move.Line(new Point3(i * 10, 0, -1), 300));
            paths[op] = tp;
        }
        return (doc, paths);
    }

    private static List<string> Lines(CadDocument doc, Dictionary<MachineOp, Toolpath> paths, PostProcessorDefinition? post = null) =>
        GCodePoster.Post(doc, paths, post ?? Post).Text.Split("\r\n").Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    /// <summary>The lines of the program from the comment naming an operation up to the next one.</summary>
    private static List<string> Section(List<string> lines, string op, string? next)
    {
        var from = lines.FindIndex(l => l.Contains(op));
        var to = next == null ? lines.Count : lines.FindIndex(l => l.Contains(next));
        return lines[from..to];
    }

    [Fact]
    public void Devices_are_switched_on_after_the_spindle_and_off_only_when_no_longer_wanted()
    {
        var (doc, paths) = Drawing((1, MachineAuxiliary.Flood | MachineAuxiliary.Extraction), (1, MachineAuxiliary.Extraction), (2, MachineAuxiliary.Flood));
        var lines = Lines(doc, paths);

        var first = Section(lines, "Op1", "Op2");
        var spindle = first.FindIndex(l => l.StartsWith("M3"));
        Assert.True(spindle >= 0, string.Join("\n", first));
        Assert.Equal(["M8", "M64 P0"], first.Skip(spindle + 1).Take(2));
        Assert.StartsWith("G0", first[spindle + 3]);

        // The second wants the extraction only: the coolant goes off, the extraction stays on.
        var second = Section(lines, "Op2", "Op3");
        Assert.Contains("M9", second);
        Assert.DoesNotContain("M64 P0", second);
        Assert.DoesNotContain("M65 P0", second);

        // A tool change: everything off before it, the coolant on again after the spindle.
        var third = Section(lines, "Op3", null);
        var change = third.FindIndex(l => l.EndsWith(" M6"));
        Assert.True(third.IndexOf("M65 P0") is var off && off >= 0 && off < change, string.Join("\n", third));
        Assert.True(third.IndexOf("M8") > change);
        // At the end: off before the spindle stops.
        var stop = third.LastIndexOf("M5");
        Assert.Equal("M9", third[stop - 1]);
        Assert.Equal(1, third.Count(l => l == "M9"));
    }

    [Fact]
    public void A_device_that_stays_on_is_switched_on_again_after_a_shared_off_command()
    {
        // M9 ends both: the air blast goes off, so the coolant is switched on again.
        var (doc, paths) = Drawing((1, MachineAuxiliary.Flood | MachineAuxiliary.Air), (1, MachineAuxiliary.Flood));
        var second = Section(Lines(doc, paths), "Op2", null);
        var off = second.IndexOf("M9");
        Assert.True(off >= 0);
        Assert.Equal("M8", second[off + 1]);
    }

    [Fact]
    public void Without_devices_the_program_has_no_device_commands()
    {
        var (doc, paths) = Drawing((1, MachineAuxiliary.None), (2, MachineAuxiliary.None));
        var lines = Lines(doc, paths);
        Assert.DoesNotContain(lines, l => l is "M7" or "M8" or "M9" || l.StartsWith("M64") || l.StartsWith("M65"));
    }

    [Fact]
    public void A_device_without_a_command_is_warned_about()
    {
        var (doc, paths) = Drawing((1, MachineAuxiliary.Mql | MachineAuxiliary.Flood));
        var result = GCodePoster.Post(doc, paths, Post);
        Assert.Contains(result.Warnings, w => w.Contains("Op1") && w.Contains("Minimum quantity lubrication"));
        Assert.DoesNotContain(result.Warnings, w => w.Contains("Flood coolant"));
    }

    [Fact]
    public void The_devices_of_an_operation_are_kept_in_the_drawing_file()
    {
        var (doc, _) = Drawing((1, MachineAuxiliary.Flood | MachineAuxiliary.Extraction), (1, MachineAuxiliary.None));
        var again = CbReader.Parse(CbWriter.ToString(doc));
        var ops = again.Parts.SelectMany(p => p.Operations).ToList();
        Assert.Equal(MachineAuxiliary.Flood | MachineAuxiliary.Extraction, ops[0].Auxiliaries.Value);
        Assert.Equal(MachineAuxiliary.None, ops[1].Auxiliaries.Value);
    }

    [Fact]
    public void The_commands_are_kept_in_the_post_processor_file()
    {
        var post = new PostProcessorDefinition { MqlOn = "M10", MqlOff = "M11" };
        var path = Path.Combine(Path.GetTempPath(), $"bamcam-aux-{Guid.NewGuid():N}.cbpp");
        try
        {
            CbppFile.Save(post, path);
            var again = CbppFile.Load(path);
            Assert.Equal(("M10", "M11"), again.Commands(MachineAuxiliary.Mql));
            Assert.Equal(("M8", "M9"), again.Commands(MachineAuxiliary.Flood));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
