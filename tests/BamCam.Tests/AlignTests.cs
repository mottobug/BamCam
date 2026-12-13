using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

public class AlignTests
{
    private static (CadDocument Doc, CircleEntity Small, RectEntity Big) Drawing()
    {
        var doc = new CadDocument();
        var small = doc.AddEntity(new CircleEntity { Center = new Point3(5, 5, 0), Diameter = 4 });   // x 3..7, y 3..7
        var big = doc.AddEntity(RectEntity.FromCorners(new Point2(20, 10), new Point2(40, 30), 0));   // x 20..40, y 10..30
        return (doc, small, big);
    }

    private static (double MinX, double MinY, double MaxX, double MaxY) Box(Entity e)
    {
        var b = e.Bounds();
        return (Math.Round(b.Min.X, 9), Math.Round(b.Min.Y, 9), Math.Round(b.Max.X, 9), Math.Round(b.Max.Y, 9));
    }

    [Fact]
    public void Aligns_to_the_last_selected_object_which_stays()
    {
        var (doc, small, big) = Drawing();
        Assert.True(Align.Apply(doc, [small, big], AlignEdge.Left, AlignReference.LastSelected));
        Assert.Equal((20.0, 3.0, 24.0, 7.0), Box(small));
        Assert.Equal((20.0, 10.0, 40.0, 30.0), Box(big));

        Assert.True(Align.Apply(doc, [small, big], AlignEdge.CenterY, AlignReference.LastSelected));
        Assert.Equal((20.0, 18.0, 24.0, 22.0), Box(small));
    }

    [Fact]
    public void Aligns_to_the_first_selected_object()
    {
        var (doc, small, big) = Drawing();
        Assert.True(Align.Apply(doc, [small, big], AlignEdge.Top, AlignReference.FirstSelected));
        Assert.Equal((20.0, -13.0, 40.0, 7.0), Box(big));
        Assert.Equal((3.0, 3.0, 7.0, 7.0), Box(small));
    }

    [Fact]
    public void Aligns_each_object_to_the_selection_extents_origin_or_stock()
    {
        var (doc, small, big) = Drawing();
        Assert.True(Align.Apply(doc, [small, big], AlignEdge.Right, AlignReference.Selection));
        Assert.Equal((36.0, 3.0, 40.0, 7.0), Box(small));
        Assert.Equal((20.0, 10.0, 40.0, 30.0), Box(big));

        Assert.True(Align.Apply(doc, [small], AlignEdge.CenterX, AlignReference.Origin));
        Assert.Equal((-2.0, 3.0, 2.0, 7.0), Box(small));

        Assert.False(Align.Apply(doc, [small], AlignEdge.Bottom, AlignReference.Stock)); // no stock
        doc.Machining.Stock = new Stock { PMin = new Point3(0, -5, -3), PMax = new Point3(50, 40, 0) };
        Assert.True(Align.Apply(doc, [small], AlignEdge.Bottom, AlignReference.Stock));
        Assert.Equal((-2.0, -5.0, 2.0, -1.0), Box(small));
    }

    [Fact]
    public void An_anchor_needs_a_second_object()
    {
        var (doc, small, _) = Drawing();
        Assert.False(Align.Apply(doc, [small], AlignEdge.Left, AlignReference.LastSelected));
    }

    [Fact]
    public void Aligns_x_and_y_in_one_step_and_leaves_an_axis_with_none()
    {
        // Reported in the cnc-aus-holz.at forum: X = 0 and Y = 0 took two steps.
        var (doc, small, big) = Drawing();
        Assert.True(Align.Apply(doc, [small, big], AlignX.Left, AlignY.Bottom, AlignZ.None, AlignReference.Origin));
        Assert.Equal((0.0, 0.0, 4.0, 4.0), Box(small));
        Assert.Equal((0.0, 0.0, 20.0, 20.0), Box(big));

        Assert.True(Align.Apply(doc, [small, big], AlignX.None, AlignY.Center, AlignZ.None, AlignReference.LastSelected));
        Assert.Equal((0.0, 8.0, 4.0, 12.0), Box(small));
        Assert.Equal((0.0, 0.0, 20.0, 20.0), Box(big));
    }

    [Fact]
    public void Aligns_z_to_the_stock_top()
    {
        var (doc, small, _) = Drawing();
        doc.Machining.Stock = new Stock { PMin = new Point3(0, 0, -10), PMax = new Point3(50, 50, 2) };
        Assert.True(Align.Apply(doc, [small], AlignX.None, AlignY.None, AlignZ.Top, AlignReference.Stock));
        Assert.Equal(2, small.Bounds().Max.Z, 9);
        Assert.Equal((3.0, 3.0, 7.0, 7.0), Box(small));
    }

    [Fact]
    public void A_distance_moves_further_from_the_edge_lined_up_and_along_an_axis_left_as_it_is()
    {
        // Reported in the cnc-aus-holz.at forum, as in CamBam's Align dialog: centred on Y and moved along X at once.
        var (doc, small, big) = Drawing();
        Assert.True(Align.Apply(doc, [small, big], AlignX.None, AlignY.Center, AlignZ.None, AlignReference.LastSelected, new Point3(5, 2, 0)));
        Assert.Equal((8.0, 20.0, 12.0, 24.0), Box(small));
        Assert.Equal((20.0, 10.0, 40.0, 30.0), Box(big));

        Assert.True(Align.Apply(doc, [small], AlignX.Left, AlignY.None, AlignZ.None, AlignReference.Origin, new Point3(1.5, 0, 0)));
        Assert.Equal((1.5, 20.0, 5.5, 24.0), Box(small));
    }

    [Fact]
    public void As_one_block_the_objects_keep_their_places_to_each_other()
    {
        // Reported in the cnc-aus-holz.at forum: a whole drawing with its lower left corner to the origin.
        var (doc, small, big) = Drawing();
        Assert.True(Align.Apply(doc, [small, big], AlignX.Left, AlignY.Bottom, AlignZ.None, AlignReference.Origin, together: true));
        // The box round both (3..40 × 3..30) moved by −3, −3: both moved alike.
        Assert.Equal((0.0, 0.0, 4.0, 4.0), Box(small));
        Assert.Equal((17.0, 7.0, 37.0, 27.0), Box(big));

        // Each on its own (as before) puts both into the corner.
        (doc, small, big) = Drawing();
        Assert.True(Align.Apply(doc, [small, big], AlignX.Left, AlignY.Bottom, AlignZ.None, AlignReference.Origin));
        Assert.Equal((0.0, 0.0, 4.0, 4.0), Box(small));
        Assert.Equal((0.0, 0.0, 20.0, 20.0), Box(big));
    }
}
