using BamCam.App.Services;
using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>Dimensions on paper: those of sketches, and automatic ones for all other objects.</summary>
public class DrawingDimensionsTests
{
    private static readonly DimensionPaper Paper = new(1, 3, 2, t => t.Length * 1.8);

    private static DrawingDimensions Automatic(params Entity[] entities) => DrawingDimensions.Create(entities, Point2.Zero, true, true, Paper);

    private static CircleEntity Hole(double x, double y, double d) => new() { Center = new Point3(x, y, 0), Diameter = d };

    private static string N(double v) => v.ToString("0.##", Tr.Culture);

    /// <summary>The values of the row below (upright) or the column on the left.</summary>
    private static string[] Row(DrawingDimensions d, bool upright) =>
        d.Texts.Where(t => !t.Clear && t.Upright == upright && (upright ? t.At.Y < 0 : t.At.X < 0)).Select(t => t.Text).ToArray();

    [Fact]
    public void A_plate_gets_size_positions_and_diameters_with_their_number()
    {
        var d = Automatic(RectEntity.FromCorners(new(0, 0), new(160, 100), 8), Hole(12, 12, 6), Hole(148, 12, 6), Hole(12, 88, 6), Hole(148, 88, 6), Hole(50, 50, 28.5));
        var texts = d.Texts.Select(t => t.Text).ToList();
        Assert.Contains("4× Ø 6", texts);
        Assert.Contains("Ø " + N(28.5), texts);
        Assert.Contains("4× R 8", texts);
        // Edges, not the ends of the roundings (8, 152).
        Assert.Equal(["0", "12", "50", "148", "160"], Row(d, upright: true));
        Assert.Equal(["0", "12", "50", "88", "100"], Row(d, upright: false));
        // The overall size above and on the right.
        Assert.Contains(d.Texts, t => t is { Text: "160", Upright: false } && t.At.Y > 100);
        Assert.Contains(d.Texts, t => t is { Text: "100", Upright: true } && t.At.X > 160);
        Assert.Equal(Point2.Zero, d.Zero);
    }

    [Fact]
    public void Positions_count_from_the_zero_point()
    {
        var d = DrawingDimensions.Create([RectEntity.FromCorners(new(0, 0), new(40, 20))], new Point2(20, 20), true, true, Paper);
        Assert.Equal(["-20", "0", "20"], Row(d, upright: true));
        Assert.Equal(["-20", "0"], Row(d, upright: false));
        // Far away it is not drawn, but still what they count from.
        d = DrawingDimensions.Create([RectEntity.FromCorners(new(0, 0), new(40, 20))], new Point2(-500, 0), true, true, Paper);
        Assert.Null(d.Zero);
        Assert.Equal(["500", "540"], Row(d, upright: true));
    }

    [Fact]
    public void A_slot_gives_its_ends_radii_and_a_slanted_edge_both_its_corners()
    {
        var slot = new PolylineEntity(new Path2([new Vertex(new Point3(10, 0, 0)), new Vertex(new Point3(50, 0, 0), 1), new Vertex(new Point3(50, 12, 0)), new Vertex(new Point3(10, 12, 0), 1)], true));
        var d = Automatic(slot);
        Assert.Contains("2× R 6", d.Texts.Select(t => t.Text));
        Assert.Equal(["0", "10", "50"], Row(d, upright: true));
        Assert.Equal(["0", "6", "12"], Row(d, upright: false));

        d = Automatic(new PolylineEntity(Path2.FromPoints([new(0, 0), new(30, 0), new(18, 17), new(0, 17)], true)));
        Assert.Equal(["0", "18", "30"], Row(d, upright: true));
        Assert.Equal(["0", "17"], Row(d, upright: false));
    }

    [Fact]
    public void Of_a_free_form_only_its_size_is_given()
    {
        var wave = Path2.FromPoints(Enumerable.Range(0, 200).Select(i => new Point2(i, 50 + 10 * Math.Sin(i * 0.1))), false);
        var d = Automatic(new PolylineEntity(wave));
        Assert.True(Row(d, upright: true).Length <= 3, string.Join(" ", Row(d, upright: true)));
        Assert.True(Row(d, upright: false).Length <= 3);
        Assert.False(d.TooMany);
        // A dashed line is dimensioned as the line it was made of, not dash by dash.
        d = Automatic(DashedLineEntity.From(RectEntity.FromCorners(new(0, 0), new(400, 300)), DashedLineStyle.Dash, 3, 2, true)!);
        Assert.Equal(["0", "400"], Row(d, upright: true));
    }

    [Fact]
    public void Too_many_positions_are_left_out_and_reported()
    {
        var d = Automatic([.. Enumerable.Range(0, DrawingDimensions.MaxPositions + 5).Select(i => Hole(i * 7, 10, 3))]);
        Assert.True(d.TooMany);
        Assert.Empty(Row(d, upright: true));
        Assert.Contains($"{DrawingDimensions.MaxPositions + 5}× Ø 3", d.Texts.Select(t => t.Text));
    }

    [Fact]
    public void Close_values_are_moved_apart_as_little_as_possible()
    {
        var spread = DrawingDimensions.Spread([0, 10, 10.5, 11, 30], 4);
        Assert.Equal([0, 6.5, 10.5, 14.5, 30], spread.Select(v => Math.Round(v, 9)));
        Assert.All(DrawingDimensions.Spread([1, 1, 1, 2, 5, 5.1], 3).Zip(DrawingDimensions.Spread([1, 1, 1, 2, 5, 5.1], 3).Skip(1)), p => Assert.True(p.Second - p.First >= 3 - 1e-9));
    }

    // ------------------------------------------------------------------ sketches

    private static (SketchEntity Entity, Sketch Sketch) Plate()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new Point2(0, 0), new Point2(80, 0));
        var circle = s.AddCircle(new Point2(40, 30), 6);
        var c = s.AddConstraint(ConstraintKind.Distance, [line.Id]);
        (c.Expression, c.LabelY) = ("Width / 2 + 40", -12);
        var r = s.AddConstraint(ConstraintKind.Diameter, [circle.Id]);
        (r.LabelX, r.LabelY) = (15, 10);
        var entity = new SketchEntity();
        entity.SetSketch(s);
        return (entity, s);
    }

    [Fact]
    public void Sketch_dimensions_print_their_value_where_they_were_placed()
    {
        var (entity, _) = Plate();
        entity.ApplyTransform(Matrix4.Translation(100, 200));
        var d = DrawingDimensions.Create([entity], Point2.Zero, sketches: true, automatic: false, Paper);
        // The value only, without name and formula.
        Assert.Equal(["80", "Ø 12"], d.Texts.Select(t => t.Text));
        Assert.Equal(new Point2(140, 188), d.Texts[0].At);
        Assert.Equal(new Point2(155, 240), d.Texts[1].At);
        Assert.Contains(d.Arrows, a => Point2.Distance(a.Tip, new Point2(180, 188)) < 1e-9 && a.Direction.X > 0.99);
    }

    [Fact]
    public void A_sketch_with_dimensions_gets_no_automatic_ones_beside_them()
    {
        var (entity, sketch) = Plate();
        Assert.Equal(2, Automatic(entity).Texts.Count);
        // Without dimensions of its own it is dimensioned like any other object.
        sketch.Constraints.RemoveAll(c => c.IsDimension);
        var bare = new SketchEntity();
        bare.SetSketch(sketch);
        Assert.Contains("Ø 12", Automatic(bare).Texts.Select(t => t.Text));
        // Switched off, the sketch counts as an object too.
        Assert.Empty(DrawingDimensions.Create([entity], Point2.Zero, false, false, Paper).Texts);
    }

    [Theory]
    [InlineData(PrintScale.FitToPage)]
    [InlineData(PrintScale.TrueSize)]
    public void The_page_has_room_for_the_dimensions(PrintScale scale)
    {
        var doc = new CadDocument { Name = "Dimensions" };
        doc.AddEntity(RectEntity.FromCorners(new(0, 0), new(170, 100)));
        doc.AddEntity(Hole(30, 30, 8));
        int Pages(bool automatic)
        {
            var path = Path.Combine(Path.GetTempPath(), $"bamcam-{Guid.NewGuid():N}.pdf");
            try
            {
                return PdfPrint.Write(doc, new Dictionary<MachineOp, Toolpath>(),
                    new PrintOptions { Scale = scale, Orientation = PaperOrientation.Portrait, AutomaticDimensions = automatic }, path);
            }
            finally
            {
                File.Delete(path);
            }
        }
        Assert.Equal(1, Pages(false));
        // 170 mm fit on the 190 mm of a page at 1:1, with the numbers on the sides it takes a second one.
        Assert.Equal(scale == PrintScale.TrueSize ? 2 : 1, Pages(true));
    }
}
