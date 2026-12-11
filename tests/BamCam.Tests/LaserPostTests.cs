using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;

namespace BamCam.Tests;

public class LaserPostTests
{
    /// <summary>Two 20 x 20 squares cut outside in two passes of 0.5, laser power 800.</summary>
    private static string[] Post(string post)
    {
        var doc = new CadDocument();
        var op = new ProfileOp { Name = "cut" };
        foreach (var x in new[] { 0.0, 40 })
        {
            var e = new PolylineEntity(Path2.FromPoints([new(x, 0), new(x + 20, 0), new(x + 20, 20), new(x, 20)], closed: true));
            doc.AddEntity(e);
            op.PrimitiveIds.Add(e.Id);
        }
        op.ToolDiameter.Set(0.1);
        op.TargetDepth.Set(-1);
        op.DepthIncrement.Set(0.5);
        op.ClearancePlane.Set(3);
        op.SpindleSpeed.Set(800);
        op.CutFeedrate.Set(1200);
        doc.ActivePart.Operations.Add(op);
        var tp = ToolpathGenerator.Generate(doc, op);
        var def = PostProcessorDefinition.BuiltIn().Single(p => p.Name == post);
        return GCodePoster.Post(doc, new Dictionary<MachineOp, Toolpath> { [op] = tp }, def).Text.Split("\r\n");
    }

    [Fact]
    public void Dynamic_laser_post_writes_no_Z_and_switches_on_once_with_M4()
    {
        var lines = Post("GRBL Laser");
        Assert.DoesNotContain(lines, l => l.Contains('Z'));
        Assert.Single(lines, l => l == "M4 S800");
        Assert.DoesNotContain(lines, l => l.StartsWith("M3 ") || l.StartsWith("T") || l.Contains("M6"));
        // No empty moves where the plunges and retracts were.
        Assert.DoesNotContain(lines, l => l.Trim() is "G0" or "G1" || l.StartsWith("G1 F") && !l.Contains('X') && !l.Contains('Y'));
        Assert.Equal("M5", lines[Array.FindLastIndex(lines, l => l.Length > 0) - 1]);
        // Two passes per square.
        Assert.True(lines.Count(l => l.StartsWith("G0 ")) >= 2);
        Assert.True(lines.Count(l => l.StartsWith("G1 ")) >= 8);
    }

    [Fact]
    public void M3_laser_post_switches_the_laser_on_and_off_around_each_cut()
    {
        var lines = Post("GRBL Laser M3");
        Assert.DoesNotContain(lines, l => l.Contains('Z'));
        Assert.DoesNotContain(lines, l => l.StartsWith("M4"));
        var on = lines.Count(l => l == "M3 S800");
        Assert.Equal(2, on);
        // Between each M3 and its M5 only feed moves, the laser is off on every rapid.
        var laserOn = false;
        foreach (var l in lines)
        {
            if (l == "M3 S800") laserOn = true;
            else if (l == "M5") laserOn = false;
            else if (l.StartsWith("G0")) Assert.False(laserOn, l);
        }
    }

    [Fact]
    public void A_laser_tool_with_a_milling_post_gives_a_warning()
    {
        foreach (var (post, warns) in new[] { ("GRBL", true), ("GRBL Laser", false), ("GRBL Laser M3", false) })
        {
            var (doc, op) = Square();
            op.ToolProfile.Set(ToolProfile.Laser);
            var tp = ToolpathGenerator.Generate(doc, op);
            var def = PostProcessorDefinition.BuiltIn().Single(p => p.Name == post);
            var warnings = GCodePoster.Post(doc, new Dictionary<MachineOp, Toolpath> { [op] = tp }, def).Warnings;
            Assert.Equal(warns, warnings.Any(w => w.Contains("laser")));
        }
    }

    [Fact]
    public void Laser_is_saved_as_an_end_mill_that_BamCam_reads_back_as_laser()
    {
        var (doc, op) = Square();
        op.ToolProfile.Set(ToolProfile.Laser);
        doc.ActivePart.ToolProfile = ToolProfile.Laser;
        doc.Machining.ToolProfile = ToolProfile.Laser;
        using var stream = new MemoryStream();
        IO.Cb.CbWriter.Save(doc, stream);
        // CamBam knows no laser: it reads an end mill (and ignores the attribute).
        var xml = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        Assert.DoesNotContain(">Laser<", xml);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(xml, "bamcam=\"Laser\"[^>]*>EndMill<").Count);
        stream.Position = 0;
        var back = IO.Cb.CbReader.Load(stream);
        Assert.Equal(ToolProfile.Laser, back.Parts[0].Operations[0].ToolProfile.Value);
        Assert.Equal(ToolProfile.Laser, back.Parts[0].ToolProfile);
        Assert.Equal(ToolProfile.Laser, back.Machining.ToolProfile);

        // An end mill stays an end mill.
        var (plain, _) = Square();
        using var s2 = new MemoryStream();
        IO.Cb.CbWriter.Save(plain, s2);
        Assert.DoesNotContain("bamcam=", System.Text.Encoding.UTF8.GetString(s2.ToArray()));
    }

    [Fact]
    public void Laser_tools_survive_the_tool_library_file()
    {
        var lib = new ToolLibrary { Name = "Laser-test" };
        lib.Tools.Add(new ToolDefinition { Index = 1, Name = "Laser 0.1", Diameter = 0.1, ToolProfile = ToolProfile.Laser });
        lib.Tools.Add(new ToolDefinition { Index = 2, Name = "Mill 3", Diameter = 3, ToolProfile = ToolProfile.BallNose });
        var path = Path.Combine(Path.GetTempPath(), $"bamcam-laser-{Guid.NewGuid():N}.xml");
        try
        {
            IO.Cb.LibraryFiles.SaveTools(lib, path);
            var back = IO.Cb.LibraryFiles.LoadTools(path);
            Assert.Equal(ToolProfile.Laser, back.Find(1)!.ToolProfile);
            Assert.Equal(ToolProfile.BallNose, back.Find(2)!.ToolProfile);
        }
        finally { File.Delete(path); }
    }

    private static (CadDocument Doc, ProfileOp Op) Square()
    {
        var doc = new CadDocument();
        var e = new PolylineEntity(Path2.FromPoints([new(0, 0), new(20, 0), new(20, 20), new(0, 20)], closed: true));
        doc.AddEntity(e);
        var op = new ProfileOp { Name = "cut" };
        op.PrimitiveIds.Add(e.Id);
        op.ToolDiameter.Set(0.1);
        op.TargetDepth.Set(-0.5);
        doc.ActivePart.Operations.Add(op);
        return (doc, op);
    }

    [Fact]
    public void Milling_posts_still_write_plunges_and_retracts()
    {
        var lines = Post("GRBL");
        Assert.Contains(lines, l => l.StartsWith("G1") && l.Contains('Z'));
        Assert.Contains(lines, l => l.StartsWith("G0 Z"));
    }
}
