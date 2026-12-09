using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>The stock given as a corner, a size and its surface instead of the two corners PMin and PMax.</summary>
public class StockFieldsTests
{
    [Fact]
    public void A_stock_150_by_150_to_the_left_of_the_origin()
    {
        var stock = new Stock { Corner = new Point2(-150, 0), Width = 150, Length = 150, Thickness = 20, Surface = 0 };
        Assert.Equal(new Point3(-150, 0, -20), stock.PMin);
        Assert.Equal(new Point3(0, 150, 0), stock.PMax);
    }

    [Fact]
    public void Moving_the_corner_or_the_surface_keeps_the_size()
    {
        var stock = new Stock { PMin = new Point3(0, 0, -10), PMax = new Point3(100, 60, 0) };
        stock.Corner = new Point2(-50, 5);
        stock.Surface = 3;
        Assert.Equal(new Point3(-50, 5, -7), stock.PMin);
        Assert.Equal(new Point3(50, 65, 3), stock.PMax);
        Assert.Equal((100.0, 60.0, 10.0), (stock.Width, stock.Length, stock.Thickness));
    }

    [Fact]
    public void The_file_still_has_the_two_corners()
    {
        var doc = CadDocument.CreateNew();
        doc.Machining.Stock = new Stock { Corner = new Point2(-150, 0), Width = 150, Length = 150, Thickness = 20 };
        var xml = CbWriter.ToString(doc);
        Assert.Contains("<PMin>-150,0,-20</PMin>", xml);
        Assert.Contains("<PMax>0,150</PMax>", xml);
        var again = CbReader.Parse(xml).Machining.Stock;
        Assert.Equal((-150.0, 150.0, 150.0, 20.0), (again.Corner.X, again.Width, again.Length, again.Thickness));
    }
}
