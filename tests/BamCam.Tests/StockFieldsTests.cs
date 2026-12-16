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

    [Fact]
    public void A_bar_for_turning_is_its_diameter_length_and_face_allowance()
    {
        // A bar of 30 mm, 64 long, standing out 2 beyond the face at X 0: the stock of the turning examples.
        var stock = new Stock { BarLength = 64, FaceAllowance = 2, Diameter = 30 };
        Assert.Equal(new Point3(-62, -15, -15), stock.PMin);
        Assert.Equal(new Point3(2, 15, 15), stock.PMax);
        // A thicker bar stays round the axis; the face allowance keeps the length, the length keeps the end at the face.
        stock.Diameter = 40;
        stock.FaceAllowance = 1;
        Assert.Equal(new Point3(-63, -20, -20), stock.PMin);
        Assert.Equal(new Point3(1, 20, 20), stock.PMax);
        stock.BarLength = 50;
        Assert.Equal((-49.0, 1.0, 40.0, 20.0), (stock.PMin.X, stock.PMax.X, stock.Diameter, stock.SurfaceZ));
    }

    [Fact]
    public void Auto_values_show_what_the_stock_gives_now()
    {
        // Saved with the radius of a 30 mm bar; the bar is 40 now: the properties show 20, as the toolpath uses it.
        var doc = CadDocument.CreateNew();
        doc.Machining.Stock = new Stock { BarLength = 64, FaceAllowance = 2, Diameter = 40 };
        var turning = new LatheOp();
        turning.StockSurface.Value = 15;
        turning.StockSurface.State = ParamState.Auto;
        var pocket = new PocketOp();
        pocket.TargetDepth.State = ParamState.Auto;
        doc.ActivePart.Operations.Add(turning);
        doc.ActivePart.Operations.Add(pocket);
        Assert.Equal(20.0, turning.AutoValue(doc, nameof(MachineOp.StockSurface)));
        Assert.Equal(-20.0, pocket.AutoValue(doc, nameof(DepthOp.TargetDepth)));
        // A value of its own stays.
        turning.StockSurface.Set(5);
        Assert.Null(turning.AutoValue(doc, nameof(MachineOp.StockSurface)));
    }

    [Theory]
    [InlineData(nameof(Stock.Diameter), true, false)]
    [InlineData(nameof(Stock.BarLength), true, false)]
    [InlineData(nameof(Stock.FaceAllowance), true, false)]
    [InlineData(nameof(Stock.Corner), false, true)]
    [InlineData(nameof(Stock.Thickness), false, true)]
    [InlineData(nameof(Stock.Material), true, true)]
    public void A_turned_part_shows_the_bar_a_milled_one_the_block(string name, bool turned, bool milled)
    {
        Assert.Equal(turned, Stock.Shows(name, turned: true));
        Assert.Equal(milled, Stock.Shows(name, turned: false));
    }
}
