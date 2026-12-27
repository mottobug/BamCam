using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Issue 67: the remembered G-code file follows when a part or operation is renamed.</summary>
public class GCodeFileNameTests
{
    [Theory]
    [InlineData(@"C:\jobs\plate.Part1.Pocket1.nc", @"C:\jobs\plate.Part1.Rough.nc")]
    [InlineData("/jobs/plate.Part1.Pocket1.tap", "/jobs/plate.Part1.Rough.tap")]
    [InlineData("plate.Part1.Pocket1", "plate.Part1.Rough")]
    [InlineData("mine.nc", "mine.nc")]
    [InlineData("plate.Part1.Pocket10.nc", "plate.Part1.Pocket10.nc")]
    [InlineData("plate.Part1.Pocket1.v2.nc", "plate.Part1.Pocket1.v2.nc")]
    public void Only_a_suggested_name_follows(string file, string expected) =>
        Assert.Equal(expected, GCodeFileName.Follow(file, GCodeFileName.Stem("plate", "Part1", "Pocket1"), GCodeFileName.Stem("plate", "Part1", "Rough")));

    [Fact]
    public void Names_cannot_leave_the_folder() => Assert.Equal("a.b_c.6_8", GCodeFileName.Stem("a", "b/c", "6:8"));

    private readonly CbMeshStore meshes = new();

    private DocumentSession Session(string outFile)
    {
        var doc = new CadDocument { Name = "plate" };
        doc.Parts.Clear();
        doc.Parts.Add(new Part { Name = "Part1", OutFile = outFile });
        return new DocumentSession(doc) { Snapshot = d => CbWriter.ToSnapshot(d, meshes), Restore = s => CbReader.FromSnapshot(s, meshes) };
    }

    [Theory]
    [InlineData("plate.Part1.nc", "plate.Top.nc")]
    [InlineData("mine.nc", "mine.nc")]
    [InlineData("", "")]
    public void The_out_file_of_a_renamed_part_follows(string before, string after)
    {
        var session = Session(before);
        session.Execute("Rename", () => session.Document.Parts[0].Name = "Top");
        Assert.Equal(after, session.Document.Parts[0].OutFile);
        session.Undo();
        Assert.Equal(("Part1", before), (session.Document.Parts[0].Name, session.Document.Parts[0].OutFile));
        session.Redo();
        Assert.Equal(("Top", after), (session.Document.Parts[0].Name, session.Document.Parts[0].OutFile));
    }

    [Fact]
    public void Also_when_renamed_in_the_properties_and_after_an_undo()
    {
        var session = Session("plate.Part1.nc");
        session.Execute("Rename", () => session.Document.Parts[0].Name = "Top");
        session.Undo();
        session.BeginEdit();
        session.Document.Parts[0].Name = "Bottom";
        session.NotifyChanged();
        Assert.Equal("plate.Bottom.nc", session.Document.Parts[0].OutFile);
    }
}
