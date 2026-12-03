using BamCam.Core.Geometry;
using BamCam.Core.Model;
using System.Xml.Linq;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Regions in .cb files as CamBam writes them (issue 49).</summary>
public class CbRegionTests
{
    private static readonly string File = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../examples_to_test/Region.cb"));

    private static void AssertRegion(CadDocument doc)
    {
        var region = Assert.IsType<RegionEntity>(Assert.Single(doc.AllEntities()));
        Assert.Equal(4, region.Id);
        Assert.True(region.Outer.Closed);
        Assert.Equal([new Point2(-53, 0), new Point2(0, 0), new Point2(0, 41), new Point2(-53, 41)], region.Outer.Points.Select(v => v.XY));
        Assert.Equal(2, region.Holes.Count);
        // The holes are circles of three arcs.
        Assert.All(region.Holes, h =>
        {
            Assert.True(h.Closed);
            Assert.Equal(3, h.Points.Count);
            Assert.All(h.Points, v => Assert.Equal(0.57735026918962573, v.Bulge, 12));
        });
        Assert.Equal(3, region.ToPaths().Count());
    }

    [Fact]
    public void A_region_from_CamBam_is_read_with_its_holes()
    {
        AssertRegion(CbReader.Load(File));
    }

    [Fact]
    public void A_region_is_saved_as_a_region_and_read_again()
    {
        var xml = CbWriter.ToXml(CbReader.Load(File));
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        var entity = Assert.Single(xml.Descendants("entity"));
        Assert.Equal("Region", (string?)entity.Attribute(xsi + "type"));
        Assert.NotNull(entity.Element("OuterCurve"));
        Assert.Equal(2, entity.Element("HoleCurves")!.Elements("Polyline").Count());
        // No loose polylines any more.
        Assert.Empty(xml.Descendants("pline"));
        AssertRegion(CbReader.Parse(xml.ToString()));
    }
}
