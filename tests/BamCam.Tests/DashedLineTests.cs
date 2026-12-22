using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Edit ▸ Convert To ▸ Dashed Line: real dashes that keep the line they were made of.</summary>
public class DashedLineTests
{
    private static readonly Path2 Line100 = Path2.FromPoints([new(0, 0), new(100, 0)], false);

    private static double[] Lengths(IEnumerable<Path2> paths) => paths.Select(p => Math.Round(p.Length, 6)).ToArray();

    [Fact]
    public void Exact_lengths_cut_the_last_dash_off()
    {
        var d = DashedLineEntity.Dashes([Line100], DashedLineStyle.Dash, 20, 10, fit: false);
        Assert.Equal([20.0, 20, 20, 10], Lengths(d));
        Assert.Equal([0.0, 30, 60, 90], d.Select(p => p.StartPoint.X));
    }

    [Theory]
    [InlineData(DashedLineStyle.Dash)]
    [InlineData(DashedLineStyle.DashDot)]
    [InlineData(DashedLineStyle.Dot)]
    [InlineData(DashedLineStyle.LongShortDash)]
    [InlineData(DashedLineStyle.DashTwoDots)]
    public void Fitted_an_open_line_begins_and_ends_with_the_same_whole_piece(DashedLineStyle style)
    {
        var d = DashedLineEntity.Dashes([Line100], style, 7, 3, fit: true);
        Assert.True(d.Count > 5);
        Assert.Equal(0, d[0].StartPoint.X, 9);
        Assert.Equal(100, d[^1].EndPoint.X, 9);
        Assert.Equal(d[0].Length, d[^1].Length, 6);
        // Hardly stretched, and the gaps all the same.
        var first = style switch { DashedLineStyle.Dot => 0.7, DashedLineStyle.LongShortDash => 14, _ => 7 };
        Assert.InRange(d[0].Length / first, 0.8, 1.25);
        var gaps = d.Zip(d.Skip(1), (a, b) => Math.Round(b.StartPoint.X - a.EndPoint.X, 6)).Distinct().ToList();
        Assert.Single(gaps);
    }

    [Fact]
    public void The_styles_have_their_patterns()
    {
        double[] First(DashedLineStyle s, int n) => Lengths(DashedLineEntity.Dashes([Line100], s, 10, 2, fit: false).Take(n));
        Assert.Equal([10.0, 1, 10, 1], First(DashedLineStyle.DashDot, 4));
        Assert.Equal([1.0, 1, 1], First(DashedLineStyle.Dot, 3));
        Assert.Equal([20.0, 10, 20], First(DashedLineStyle.LongShortDash, 3));
        Assert.Equal([10.0, 1, 1, 10], First(DashedLineStyle.DashTwoDots, 4));
    }

    [Fact]
    public void A_circle_gives_even_arcs_all_round()
    {
        var circle = new CircleEntity { Diameter = 50 };
        var d = DashedLineEntity.From(circle, DashedLineStyle.Dash, 5, 2.5, true)!.ToPaths().ToList();
        Assert.Equal((int)Math.Round(Math.PI * 50 / 7.5), d.Count);
        Assert.All(d, p => Assert.True(!p.Closed && p.HasArcs));
        Assert.Single(d.Select(p => Math.Round(p.Length, 6)).Distinct());
        Assert.All(d.SelectMany(p => p.Vertices), v => Assert.Equal(25, v.XY.Length, 9));
        // The last gap before the start is as long as the others.
        Assert.Equal(Point2.Distance(d[0].EndPoint.XY, d[1].StartPoint.XY), Point2.Distance(d[^1].EndPoint.XY, d[0].StartPoint.XY), 6);
    }

    [Fact]
    public void Lengths_that_make_no_sense_leave_the_line_continuous()
    {
        foreach (var (dash, gap) in new[] { (0.0, 1.0), (1, 0), (-1, 1), (double.NaN, 1), (1e-4, 1e-4) })
            Assert.Equal([100.0], Lengths(DashedLineEntity.Dashes([Line100], DashedLineStyle.Dash, dash, gap, true)));
        // Shorter than a dash: one piece.
        Assert.Equal([100.0], Lengths(DashedLineEntity.Dashes([Line100], DashedLineStyle.Dash, 500, 20, true)));
        Assert.Equal([100.0], Lengths(DashedLineEntity.Dashes([Line100], DashedLineStyle.Dash, 500, 20, false)));
    }

    [Fact]
    public void Style_and_lengths_can_be_changed_later_also_after_saving()
    {
        var doc = CadDocument.CreateNew();
        var made = DashedLineEntity.From(new CircleEntity { Center = new Point3(5, 6, 7), Diameter = 40 }, DashedLineStyle.DashDot, 6, 2, true)!;
        doc.AddEntity(made);
        made.ApplyTransform(Matrix4.Translation(10, 0, 0));
        var xml = CbWriter.ToString(doc);
        // CamBam sees polylines.
        Assert.Contains("<pline", xml);
        var back = Assert.IsType<DashedLineEntity>(Assert.Single(CbReader.Parse(xml).AllEntities()));
        Assert.Equal((DashedLineStyle.DashDot, 6.0, 2.0, true), (back.Style, back.DashLength, back.Gap, back.FitToLength));
        Assert.Equal(Lengths(made.ToPaths()), Lengths(back.ToPaths()));
        back.Style = DashedLineStyle.Continuous;
        back.Invalidate();
        var whole = Assert.Single(back.ToPaths());
        Assert.True(whole.Closed);
        Assert.Equal(Math.PI * 40, whole.Length, 6);
        Assert.Equal(new Point3(15, 6, 7), back.Bounds().Center with { X = Math.Round(back.Bounds().Center.X, 9), Y = Math.Round(back.Bounds().Center.Y, 9) });
        // Dashing a dashed line starts from its line, not from the dashes.
        var again = DashedLineEntity.From(made, DashedLineStyle.Continuous, 1, 1, true)!;
        Assert.Equal(Math.PI * 40, Assert.Single(again.ToPaths()).Length, 6);
    }

    [Fact]
    public void An_engraving_cuts_the_dashes_and_lifts_over_the_gaps()
    {
        var doc = CadDocument.CreateNew();
        var line = doc.AddEntity(new PolylineEntity(Line100));
        var op = new EngraveOp { Name = "e" };
        op.PrimitiveIds.Add(line.Id);
        op.TargetDepth.Set(-1);
        op.DepthIncrement.Set(1);
        doc.ActivePart.Operations.Add(op);
        // As the command does: in the place of the line, with its id.
        var dashed = DashedLineEntity.From(line, DashedLineStyle.Dash, 20, 10, false)!;
        dashed.Id = line.Id;
        doc.RemoveEntity(line);
        doc.AddEntity(dashed);
        Assert.Equal(line.Id, dashed.Id);
        var cut = ToolpathGenerator.Generate(doc, op).DisplaySegments().Where(s => s.Kind == MoveKind.Feed && s.To.Z < -0.99 && s.From.Z < -0.99).ToList();
        Assert.Equal(70, cut.Sum(s => Point3.Distance(s.From, s.To)), 6);
    }

    [Fact]
    public void Points_and_meshes_have_no_lines_to_dash()
    {
        Assert.Null(DashedLineEntity.From(new PointListEntity { Points = { Point3.Zero } }, DashedLineStyle.Dash, 1, 1, true));
        Assert.Null(DashedLineEntity.From(new SurfaceEntity(), DashedLineStyle.Dash, 1, 1, true));
    }
}
