using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.StepImport;

namespace BamCam.Tests;

/// <summary>
/// The STEP/IGES import plugin: its reading of the helper's output, and with the helper itself (Open CASCADE) when
/// BAMCAM_OCCT names it, as in the build of the plugin.
/// </summary>
public class StepImportTests
{
    [Fact]
    public void The_output_of_the_helper_becomes_meshes_and_outlines()
    {
        const string output = """
            Some message of Open CASCADE before the output
            BAMCAM-OCCT 1
            MESH Solid1 4 2
            V 0 0 0
            V 10 0 0
            V 10 10 0
            V 0 10 0
            T 0 1 2
            T 0 2 3
            WARN something
            LOOP 5 4
            P 0 0 0
            P 10 0 0.414213562
            P 10 10 0
            P 0 10 0
            END
            """;
        var doc = OcctOutput.Parse(new StringReader(output), "Bodies", "Outlines");
        var surface = Assert.Single(doc.AllEntities().OfType<SurfaceEntity>());
        Assert.Equal(4, surface.Vertices.Count);
        Assert.Equal(6, surface.Faces.Count);
        Assert.Equal("Bodies", surface.Layer!.Name);
        var outline = Assert.Single(doc.AllEntities().OfType<PolylineEntity>());
        Assert.True(outline.Closed);
        Assert.Equal("Outlines", outline.Layer!.Name);
        var path = outline.ToPaths().Single();
        Assert.All(path.Vertices, v => Assert.Equal(5, v.Point.Z));
        Assert.Equal(0.414213562, path.Vertices[1].Bulge, 9);
    }

    [Fact]
    public void Without_the_header_nothing_is_read()
    {
        var doc = OcctOutput.Parse(new StringReader("MESH Solid1 1 0\nV 0 0 0\n"), "Bodies", "Outlines");
        Assert.Empty(doc.AllEntities());
    }

    /// <summary>The helper of the build, or null where there is none (then the test has nothing to check).</summary>
    private static string? Helper() =>
        Environment.GetEnvironmentVariable(OcctHelper.OverrideVariable) is { Length: > 0 } h && File.Exists(h) ? h : null;

    [Theory]
    [InlineData("sample.step")]
    [InlineData("sample.iges")]
    [InlineData("Prüfteil Größe.stp")]
    public void A_part_made_by_Open_CASCADE_reads_as_a_body_with_its_outlines(string name)
    {
        if (Helper() is not { } helper) return;
        var folder = Path.Combine(Path.GetTempPath(), "bamcam-step-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var file = Path.Combine(folder, name);
            OcctHelper.Run(helper, ["sample", file], german: false);
            var doc = OcctImport.Read(file, german: false);

            // A block 80 × 50 × 20 with a pocket 30 × 20, 5 deep, and a hole of diameter 12 at (60, 25).
            var body = Assert.Single(doc.AllEntities().OfType<SurfaceEntity>());
            var b = body.Bounds();
            Assert.Equal(0, b.Min.X, 3);
            Assert.Equal(80, b.Max.X, 3);
            Assert.Equal(50, b.Max.Y, 3);
            Assert.Equal(20, b.Max.Z, 3);

            var outlines = doc.AllEntities().OfType<PolylineEntity>().Select(p => p.ToPaths().Single()).ToList();
            // The top (outline, pocket opening, hole) at 20, the pocket floor at 15.
            Assert.Equal(3, outlines.Count(p => Math.Abs(p.Vertices[0].Point.Z - 20) < 1e-6));
            var floor = Assert.Single(outlines, p => Math.Abs(p.Vertices[0].Point.Z - 15) < 1e-6);
            Assert.Equal(600, Math.Abs(floor.SignedArea()), 3);
            // The hole stays a circle: arcs, not points.
            var hole = Assert.Single(outlines, p => p.Vertices.Any(v => Math.Abs(v.Bulge) > 1e-6));
            Assert.Equal(Math.PI * 36, Math.Abs(hole.SignedArea()), 3);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
