using BamCam.App.Services;
using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

public class PrintTests
{
    private static BoundingBox Box(double w, double h) => new(new Point3(0, 0, 0), new Point3(w, h, 0));

    [Fact]
    public void Fit_to_page_uses_one_page_and_the_better_orientation()
    {
        // 400 x 100 mm on A4 with 10 mm margin: landscape (277 x 190 area) fits better than portrait (190 x 277).
        var layout = PrintLayout.Create(Box(400, 100), PaperSize.A4, PaperOrientation.Auto, PrintScale.FitToPage, 1, 10, 0);
        Assert.Single(layout.Pages);
        Assert.Equal(297, layout.PaperWidth);
        Assert.Equal(277.0 / 400, layout.Scale, 9);
    }

    [Fact]
    public void True_size_splits_large_drawings_into_tiles()
    {
        // 500 x 200 mm at 1:1 on A4 landscape (277 x 190 area): 2 columns x 2 rows; portrait would need 3 x 1.
        var layout = PrintLayout.Create(Box(500, 200), PaperSize.A4, PaperOrientation.Landscape, PrintScale.TrueSize, 1, 10, 0);
        Assert.Equal(1, layout.Scale);
        Assert.Equal(4, layout.Pages.Count);
        // The tiles cover the drawing without gaps and are as large as the printable area.
        var all = layout.Pages.Aggregate(BoundingBox.Empty, (b, p) => b.Union(p.Window));
        Assert.True(all.Min.X <= 0 && all.Min.Y <= 0 && all.Max.X >= 500 && all.Max.Y >= 200);
        Assert.All(layout.Pages, p => Assert.Equal(277, p.Window.Width, 9));

        var auto = PrintLayout.Create(Box(500, 200), PaperSize.A4, PaperOrientation.Auto, PrintScale.TrueSize, 1, 10, 0);
        Assert.Equal(3, auto.Pages.Count); // portrait: 3 columns x 1 row is fewer pages
    }

    [Fact]
    public void Neighbouring_pages_share_a_strip_with_marks_at_the_same_place()
    {
        // 500 x 300 mm at 1:1 on A4 landscape (277 x 190): 2 x 2 pages with 10 mm in common.
        var layout = PrintLayout.Create(Box(500, 300), PaperSize.A4, PaperOrientation.Landscape, PrintScale.TrueSize, 1, 10, 0, overlap: 10);
        Assert.Equal(4, layout.Pages.Count);
        var (first, right, below) = (layout.Pages[0].Window, layout.Pages[1].Window, layout.Pages[2].Window);
        Assert.Equal(10, first.Max.X - right.Min.X, 9);
        Assert.Equal(10, below.Max.Y - first.Min.Y, 9);
        Assert.All(layout.Pages, p => Assert.Equal((277.0, 190.0), (Math.Round(p.Window.Width, 9), Math.Round(p.Window.Height, 9))));
        var all = layout.Pages.Aggregate(BoundingBox.Empty, (b, p) => b.Union(p.Window));
        Assert.True(all.Min.X <= 0 && all.Min.Y <= 0 && all.Max.X >= 500 && all.Max.Y >= 300);

        // Two marks on each of the 4 seams, in the middle of the strip, inside both pages.
        var marks = layout.Marks();
        Assert.Equal(["A", "B", "C", "D", "E", "F", "G", "H"], marks.Select(m => m.Name));
        Assert.All(marks, m =>
        {
            foreach (var w in new[] { layout.Pages[m.First].Window, layout.Pages[m.Second].Window })
                Assert.True(m.At.X > w.Min.X + 4 && m.At.X < w.Max.X - 4 && m.At.Y > w.Min.Y + 4 && m.At.Y < w.Max.Y - 4);
        });
        Assert.Equal((first.Max.X + right.Min.X) / 2, marks[0].At.X, 9);
    }

    [Fact]
    public void The_strip_can_take_another_page_but_never_splits_what_fits_on_one()
    {
        PrintLayout At(double width, double overlap) => PrintLayout.Create(Box(width, 100), PaperSize.A4, PaperOrientation.Landscape, PrintScale.TrueSize, 1, 10, 0, overlap);
        Assert.Single(At(277, 10).Pages);
        Assert.Empty(At(277, 10).Marks());
        Assert.Equal(2, At(554, 0).Pages.Count);
        Assert.Equal(3, At(554, 10).Pages.Count);
        // A nonsense strip does not run away.
        Assert.InRange(At(554, 5000).Pages.Count, 3, 6);
        Assert.Single(PrintLayout.Create(Box(5000, 100), PaperSize.A4, PaperOrientation.Auto, PrintScale.FitToPage, 1, 10, 0, 10).Pages);
    }

    [Fact]
    public void Options_of_a_split_drawing_show_only_where_it_can_be_split()
    {
        var o = new PrintOptions();
        Assert.False(o.Shows(nameof(o.Overlap)) || o.Shows(nameof(o.Ruler)) || o.Shows(nameof(o.Factor)));
        o.Scale = PrintScale.TrueSize;
        Assert.True(o.Shows(nameof(o.Overlap)) && o.Shows(nameof(o.Marks)) && !o.Shows(nameof(o.Factor)));
        o.Scale = PrintScale.Custom;
        Assert.True(o.Shows(nameof(o.Factor)));
    }

    [Fact]
    public void Custom_factor_scales_the_tiles()
    {
        var layout = PrintLayout.Create(Box(500, 200), PaperSize.A4, PaperOrientation.Landscape, PrintScale.Custom, 0.5, 10, 0);
        var page = Assert.Single(layout.Pages); // 250 x 100 on paper fits
        Assert.Equal(277 / 0.5, page.Window.Width, 9);
    }

    [Fact]
    public void Pdf_has_one_page_per_tile()
    {
        var doc = new CadDocument { Name = "Print test" };
        doc.AddEntity(RectEntity.FromCorners(new Point2(0, 0), new Point2(500, 200), 5));
        doc.AddEntity(new CircleEntity { Center = new Point3(250, 100, 0), Diameter = 80 });
        var path = Path.Combine(Path.GetTempPath(), $"bamcam-{Guid.NewGuid():N}.pdf");
        try
        {
            var options = new PrintOptions { Scale = PrintScale.TrueSize, Orientation = PaperOrientation.Landscape };
            var pages = PdfPrint.Write(doc, new Dictionary<MachineOp, Toolpath>(), options, path);
            Assert.True(pages >= 4);
            var bytes = File.ReadAllBytes(path);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
            var text = System.Text.Encoding.Latin1.GetString(bytes);
            Assert.Equal(pages, System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page\b").Count);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
