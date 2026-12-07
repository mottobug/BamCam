using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Dxf;

namespace BamCam.Tests;

public class DxfExportTests
{
    private static CadDocument Drawing()
    {
        var doc = new CadDocument();
        doc.AddEntity(new CircleEntity { Center = new Point3(10, 10, 0), Diameter = 6 });
        doc.AddEntity(new PolylineEntity(new Path2([new Vertex(new Point3(0, 0, 0), 0.5), new Vertex(new Point3(20, 0, 0)), new Vertex(new Point3(20, 5, 0))], true)));
        doc.AddEntity(SplineEditing.FromAnchors([new(0, 30, 0), new(10, 40, 0), new(20, 30, 0), new(30, 40, 0)], closed: false));
        var points = new PointListEntity();
        points.Points.AddRange([new Point3(1, 2, 0), new Point3(3, 4, 0)]);
        doc.AddEntity(points);
        return doc;
    }

    private static CadDocument RoundTrip(CadDocument doc, DxfVersion version)
    {
        var file = Path.Combine(Path.GetTempPath(), $"bamcam-dxf-{Guid.NewGuid():N}.dxf");
        try
        {
            DxfWriter.Save(doc, file, version: version);
            var back = DxfReader.Load(file, out var warnings);
            Assert.Empty(warnings);
            return back;
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Dxf_2000_keeps_splines()
    {
        var doc = Drawing();
        var text = DxfWriter.ToString(doc, version: DxfVersion.R2000);
        Assert.Contains("AC1015", text);
        Assert.Contains("\r\nSPLINE\r\n", text);
        Assert.Contains("\r\nLWPOLYLINE\r\n", text);

        var back = RoundTrip(doc, DxfVersion.R2000);
        var original = doc.AllEntities().OfType<SplineEntity>().Single();
        var spline = Assert.Single(back.AllEntities().OfType<SplineEntity>());
        Assert.Equal(original.Degree, spline.Degree);
        Assert.Equal(original.Knots, spline.Knots);
        // Written with 10 decimals.
        Assert.All(original.ControlPoints.Zip(spline.ControlPoints), p => Assert.True(Point3.Distance(p.First, p.Second) < 1e-9));
        Assert.Single(back.AllEntities().OfType<CircleEntity>());
        Assert.Equal(2, back.AllEntities().OfType<PointListEntity>().Sum(p => p.Points.Count));
        var pline = Assert.Single(back.AllEntities().OfType<PolylineEntity>());
        Assert.True(pline.Closed);
        Assert.Equal(0.5, pline.Points[0].Bulge, 9);
    }

    [Fact]
    public void Dxf_2000_has_unique_handles_and_a_matching_handseed()
    {
        var lines = DxfWriter.ToString(Drawing(), version: DxfVersion.R2000).Split("\r\n");
        var handles = new List<string>();
        // Object handles come after the header (whose $HANDSEED is the next free handle).
        var headerEnd = Array.IndexOf(lines, "ENDSEC");
        for (var i = headerEnd + 1; i + 1 < lines.Length; i += 2)
            if (lines[i] is "5" or "105") handles.Add(lines[i + 1]);
        Assert.Equal(handles.Count, handles.Distinct().Count());
        var seed = Convert.ToInt32(lines[Array.IndexOf(lines, "$HANDSEED") + 2], 16);
        Assert.True(handles.All(h => Convert.ToInt32(h, 16) < seed));
    }

    [Fact]
    public void Dxf_R12_turns_splines_into_polylines()
    {
        var text = DxfWriter.ToString(Drawing(), version: DxfVersion.R12);
        Assert.Contains("AC1009", text);
        Assert.DoesNotContain("SPLINE", text);
        var back = RoundTrip(Drawing(), DxfVersion.R12);
        Assert.Empty(back.AllEntities().OfType<SplineEntity>());
        Assert.Equal(2, back.AllEntities().OfType<PolylineEntity>().Count());
    }

    [Fact]
    public void Spline_tolerance_controls_the_approximation()
    {
        // Without changing the global tolerance (other tests run in parallel).
        var s = SplineEditing.FromAnchors([new(0, 0, 0), new(10, 10, 0), new(20, 0, 0), new(30, 10, 0)], closed: false);
        var coarse = Nurbs.Flatten(s.Degree, s.ControlPoints, s.Weights, s.Knots, 0.1).Count;
        var fine = Nurbs.Flatten(s.Degree, s.ControlPoints, s.Weights, s.Knots, 0.0001).Count;
        Assert.True(fine > coarse, $"fine {fine} coarse {coarse}");
    }

    // ---------------------------------------------------------------- layer colours (reported in the cnc-aus-holz.at forum)

    private static CadDocument TwoLayers(RgbColor first, RgbColor second)
    {
        var doc = new CadDocument();
        var a = new Layer("layer1") { Color = first };
        var b = new Layer("layer2") { Color = second };
        doc.Layers.Add(a);
        doc.Layers.Add(b);
        doc.AddEntity(new PolylineEntity(Path2.FromPoints([new(0, 0), new(40, 0), new(40, 20)], false)), a);
        doc.AddEntity(new PolylineEntity(Path2.FromPoints([new(60, 0), new(100, 0), new(100, 20)], false)), b);
        return doc;
    }

    [Theory]
    [InlineData(DxfVersion.R12)]
    [InlineData(DxfVersion.R2000)]
    public void Layer_colours_of_the_table_come_back(DxfVersion version)
    {
        var back = RoundTrip(TwoLayers(new RgbColor(0, 0, 255), new RgbColor(0, 255, 0)), version);
        Assert.Equal(new RgbColor(0, 0, 255), back.Layers.Single(l => l.Name == "layer1").Color);
        Assert.Equal(new RgbColor(0, 255, 0), back.Layers.Single(l => l.Name == "layer2").Color);
    }

    [Fact]
    public void Dxf_2000_keeps_any_layer_colour_and_R12_the_nearest_of_the_table()
    {
        var colour = new RgbColor(200, 120, 40);
        Assert.Equal(colour, RoundTrip(TwoLayers(colour, RgbColor.White), DxfVersion.R2000).Layers.Single(l => l.Name == "layer1").Color);
        var nearest = RoundTrip(TwoLayers(colour, RgbColor.White), DxfVersion.R12).Layers.Single(l => l.Name == "layer1").Color;
        Assert.True(Math.Abs(nearest.R - 200) + Math.Abs(nearest.G - 120) + Math.Abs(nearest.B - 40) < 80, nearest.ToString());
    }

    [Fact]
    public void Every_index_colour_is_read_not_only_the_first_nine()
    {
        // A layer table as CamBam writes it (R12): layer 0 white, layer1 index 150 (a blue), layer2 index 94 (a green).
        string[] dxf =
        [
            "0", "SECTION", "2", "TABLES", "0", "TABLE", "2", "LAYER", "70", "3",
            "0", "LAYER", "2", "0", "70", "0", "62", "7", "6", "Continuous",
            "0", "LAYER", "2", "layer1", "70", "0", "62", "150", "6", "Continuous",
            "0", "LAYER", "2", "layer2", "70", "0", "62", "94", "6", "Continuous",
            "0", "ENDTAB", "0", "ENDSEC",
            "0", "SECTION", "2", "ENTITIES",
            "0", "LINE", "8", "layer1", "10", "0", "20", "0", "11", "10", "21", "0",
            "0", "LINE", "8", "layer2", "10", "0", "20", "5", "11", "10", "21", "5",
            "0", "ENDSEC", "0", "EOF",
        ];
        var doc = new DxfReader().Read(dxf);
        var blue = doc.Layers.Single(l => l.Name == "layer1").Color;
        var green = doc.Layers.Single(l => l.Name == "layer2").Color;
        Assert.True(blue.B > blue.R && blue.B > blue.G, blue.ToString());
        Assert.True(green.G > green.R && green.G > green.B, green.ToString());
    }
}