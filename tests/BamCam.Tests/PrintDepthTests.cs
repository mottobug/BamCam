using BamCam.App.Services;
using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>Depths of the operations on a printed drawing, printing a part of it, and no dimension twice.</summary>
public class PrintDepthTests
{
    private static readonly DimensionPaper Paper = new(1, 3, 2, t => t.Length * 1.8);

    private static string N(double v) => v.ToString("0.##", Tr.Culture);

    private static CircleEntity Hole(double x, double y, double d) => new() { Center = new Point3(x, y, 0), Diameter = d };

    private static T Op<T>(Part part, double depth, params Entity[] objects) where T : DepthOp, new()
    {
        var op = new T { Name = typeof(T).Name };
        op.PrimitiveIds.AddRange(objects.Select(o => o.Id));
        op.TargetDepth.Set(depth);
        op.ToolDiameter.Set(4);
        part.Operations.Add(op);
        return op;
    }

    /// <summary>A plate 160 x 100 x 12 from Z 0 down.</summary>
    private static CadDocument Plate()
    {
        var doc = CadDocument.CreateNew();
        doc.Machining.Stock.PMin = new Point3(0, 0, -12);
        doc.Machining.Stock.PMax = new Point3(160, 100, 0);
        return doc;
    }

    private static List<string> Texts(CadDocument doc, bool automatic = true) => DrawingDimensions
        .Create(doc.AllEntities().ToList(), Point2.Zero, true, automatic, Paper, doc.Dimensions, MachinedDepths.Of(doc)).Texts.Select(t => t.Text).ToList();

    [Fact]
    public void Holes_have_their_depth_behind_the_diameter()
    {
        var doc = Plate();
        var outline = doc.AddEntity(RectEntity.FromCorners(new(0, 0), new(160, 100)));
        var small = new[] { doc.AddEntity(Hole(10, 10, 6)), doc.AddEntity(Hole(150, 10, 6)), doc.AddEntity(Hole(10, 90, 6)) };
        var deep = doc.AddEntity(Hole(150, 90, 6));
        var free = doc.AddEntity(Hole(80, 50, 30));
        var pocket = doc.AddEntity(RectEntity.FromCorners(new(30, 30), new(50, 70)));
        Op<DrillOp>(doc.ActivePart, -10.5, small);
        Op<DrillOp>(doc.ActivePart, -12.4, deep);
        // The deepest counts: roughed, then finished deeper.
        Op<PocketOp>(doc.ActivePart, -4, pocket);
        Op<ProfileOp>(doc.ActivePart, -5, pocket);
        Op<ProfileOp>(doc.ActivePart, -12, outline);
        var texts = Texts(doc);
        Assert.Contains($"3× Ø 6, {N(10.5)} deep", texts);
        Assert.Contains("Ø 6, through", texts);
        Assert.Contains("Ø 30", texts); // no operation machines it
        Assert.Contains("5 deep", texts);
        // The edge of the part is cut through: nothing to say.
        Assert.DoesNotContain("through", texts);
        Assert.Single(texts, t => t.Contains("deep") && !t.Contains('Ø'));
        // Without the option nothing of it.
        Assert.DoesNotContain(DrawingDimensions.Create(doc.AllEntities().ToList(), Point2.Zero, true, true, Paper).Texts, t => t.Text.Contains("deep"));
    }

    [Fact]
    public void Drilled_points_get_the_drill_and_disabled_operations_do_not_count()
    {
        var doc = Plate();
        var points = doc.AddEntity(new PointListEntity { Points = { new Point3(10, 10, 0), new Point3(50, 10, 0) } });
        var op = Op<DrillOp>(doc.ActivePart, -8, points);
        Assert.Contains("2× Ø 4, 8 deep", Texts(doc));
        op.Enabled = false;
        Assert.DoesNotContain(Texts(doc), t => t.Contains("deep"));
    }

    [Fact]
    public void Auto_values_and_the_top_of_the_stock_count()
    {
        var doc = Plate();
        doc.Machining.Stock.PMin = new Point3(0, 0, -10);
        doc.Machining.Stock.PMax = new Point3(160, 100, 2);
        var a = doc.AddEntity(Hole(10, 10, 6));
        var b = doc.AddEntity(Hole(40, 10, 8));
        Op<DrillOp>(doc.ActivePart, -3, a);
        Op<DrillOp>(doc.ActivePart, 0, b).TargetDepth.State = ParamState.Auto;
        Assert.Contains("Ø 6, 5 deep", Texts(doc)); // from Z 2
        Assert.Contains("Ø 8, through", Texts(doc));
        // Without a stock the highest stock surface is the top, and nothing is known to go through.
        doc.Machining.Stock.PMin = doc.Machining.Stock.PMax = Point3.Zero;
        Assert.Contains("Ø 6, 3 deep", Texts(doc));
    }

    [Fact]
    public void Sketch_and_placed_diameters_get_it_too()
    {
        var doc = Plate();
        var s = Sketch.CreateNew();
        var circle = s.AddCircle(new Point2(40, 30), 6);
        s.AddCircle(new Point2(80, 30), 6);
        s.AddConstraint(ConstraintKind.Diameter, [circle.Id]).LabelX = 15;
        var sketch = new SketchEntity();
        sketch.SetSketch(s);
        doc.AddEntity(sketch);
        Op<PocketOp>(doc.ActivePart, -7, sketch);
        // Once; the second circle is the same.
        Assert.Equal(["Ø 12, 7 deep"], Texts(doc, automatic: false));

        doc = Plate();
        var hole = doc.AddEntity(Hole(20, 20, 9));
        Op<PocketOp>(doc.ActivePart, -2, hole);
        Assert.Empty(Texts(doc, automatic: false)); // nothing dimensioned
        doc.Dimensions.Add(new DrawingDimension { Kind = DrawingDimensionKind.Diameter, Label = new Point2(10, 10), Anchors = { DimensionAnchor.To(hole, DimensionAnchor.PointsOf(hole).Single(p => p.Kind == AnchorKind.Center)) } });
        Assert.Equal(["Ø 9, 2 deep"], Texts(doc, automatic: false));
        Assert.Single(Texts(doc), t => t.StartsWith('Ø') || t.Contains("× Ø"));
    }

    // ------------------------------------------------------------------ nothing twice

    [Fact]
    public void A_placed_length_replaces_the_overall_size_and_the_position()
    {
        var doc = CadDocument.CreateNew();
        var rect = doc.AddEntity(RectEntity.FromCorners(new(0, 0), new(160, 100)));
        doc.AddEntity(Hole(50, 40, 10));
        Assert.Equal(2, Texts(doc).Count(t => t == "160"));
        DimensionAnchor Corner(int i) => DimensionAnchor.To(rect, DimensionAnchor.PointsOf(rect).Where(p => p.Kind == AnchorKind.End).ElementAt(i));
        doc.Dimensions.Add(new DrawingDimension { Kind = DrawingDimensionKind.Distance, Label = new Point2(0, -12), Anchors = { Corner(0), Corner(1) } });
        Assert.Single(Texts(doc), t => t == "160");
        Assert.Equal(2, Texts(doc).Count(t => t == "100"));
        // Across the corners it says something else.
        doc.Dimensions[0].Anchors[1] = Corner(2);
        Assert.Equal(2, Texts(doc).Count(t => t == "160"));
    }

    // ------------------------------------------------------------------ what is printed

    [Fact]
    public void The_selection_or_a_part_can_be_printed_alone()
    {
        var doc = CadDocument.CreateNew();
        var small = doc.AddEntity(RectEntity.FromCorners(new(0, 0), new(20, 10)));
        var big = doc.AddEntity(RectEntity.FromCorners(new(0, 0), new(400, 300)));
        double Scale(PrintContent what, params int[] selected)
        {
            using var job = PdfPrint.Prepare(doc, new Dictionary<MachineOp, Toolpath>(), new PrintOptions { What = what }, selected);
            return job.Layout.Scale;
        }
        var all = Scale(PrintContent.Everything, small.Id);
        Assert.Equal(all, Scale(PrintContent.Selection, big.Id), 9);
        Assert.True(Scale(PrintContent.Selection, small.Id) > 10 * all);
        Assert.Throws<InvalidOperationException>(() => Scale(PrintContent.Selection));

        Assert.Throws<InvalidOperationException>(() => Scale(PrintContent.ActivePart));
        Op<PocketOp>(doc.ActivePart, -1, small);
        Assert.True(Scale(PrintContent.ActivePart) > 10 * all);
        // Hidden stays hidden.
        small.Hidden = true;
        Assert.Throws<InvalidOperationException>(() => Scale(PrintContent.Selection, small.Id));
    }

    [Fact]
    public void Only_for_this_time_everything_else_is_kept()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bamcam-{Guid.NewGuid():N}.json");
        try
        {
            var s = new AppSettings();
            (s.Print.What, s.Print.Depths) = (PrintContent.Selection, false);
            s.Save(path);
            var back = AppSettings.Load(path, out _).Print;
            Assert.Equal((PrintContent.Everything, false), (back.What, back.Depths));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
