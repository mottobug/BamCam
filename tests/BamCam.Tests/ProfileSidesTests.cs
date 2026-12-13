using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>The side a new profile takes from the drawing: holes inside, outlines outside.</summary>
public class ProfileSidesTests
{
    private static Entity Rect(CadDocument doc, double x0, double y0, double x1, double y1) =>
        doc.AddEntity(RectEntity.FromCorners(new Point2(x0, y0), new Point2(x1, y1), 0));

    [Fact]
    public void Holes_in_a_plate_are_cut_inside_and_its_outline_outside()
    {
        var doc = new CadDocument();
        var plate = Rect(doc, 0, 0, 100, 60);
        var hole = doc.AddEntity(new CircleEntity { Center = new Point3(20, 30, 0), Diameter = 10 });
        var window = Rect(doc, 50, 10, 90, 50);
        // An island in the window is an outline again; a line is no hole.
        var island = Rect(doc, 60, 20, 80, 40);
        var line = doc.AddEntity(new PolylineEntity(Path2.FromPoints([new(10, 10), new(30, 10)], closed: false)));

        var (holes, rest) = ProfileSides.Split(doc, [plate, hole, window, island, line]);

        Assert.Equal([hole, window], holes);
        Assert.Equal([plate, island, line], rest);
    }

    [Fact]
    public void A_shape_on_its_own_and_one_inside_a_hidden_outline_are_no_holes()
    {
        var doc = new CadDocument();
        var plate = Rect(doc, 0, 0, 100, 60);
        var hole = doc.AddEntity(new CircleEntity { Center = new Point3(20, 30, 0), Diameter = 10 });
        Assert.Equal([hole], ProfileSides.Split(doc, [hole]).Holes);

        plate.Hidden = true;
        Assert.Empty(ProfileSides.Split(doc, [hole]).Holes);
        // Beside the plate: not in it.
        plate.Hidden = false;
        var beside = doc.AddEntity(new CircleEntity { Center = new Point3(150, 30, 0), Diameter = 10 });
        Assert.Empty(ProfileSides.Split(doc, [beside]).Holes);
    }

    [Fact]
    public void A_frame_round_the_part_does_not_turn_its_outline_into_a_hole()
    {
        // Holes and outline selected together, with a sheet drawn round the part: the outline stays the outline.
        var doc = new CadDocument();
        Rect(doc, -50, -50, 200, 150);
        var plate = Rect(doc, 0, 0, 100, 60);
        var hole = doc.AddEntity(new CircleEntity { Center = new Point3(20, 30, 0), Diameter = 10 });
        var window = Rect(doc, 50, 10, 90, 50);

        var (holes, others) = ProfileSides.Split(doc, [plate, hole, window]);

        Assert.Equal([hole, window], holes);
        Assert.Equal([plate], others);
        // Selected on their own, the drawing round them counts: here plate and sheet round the holes (an even number).
        Assert.Empty(ProfileSides.Split(doc, [hole, window]).Holes);
    }
}
