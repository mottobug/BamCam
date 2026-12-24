using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Lines and arcs whose ends meet become outlines (Edit ▸ Join, reading a DXF file).</summary>
public class OutlineJoinTests
{
    private readonly CadDocument _doc = CadDocument.CreateNew();

    private LineEntity Line(double x1, double y1, double x2, double y2, double z = 0, Layer? layer = null)
    {
        var line = new LineEntity();
        line.Points.AddRange([new(x1, y1, z), new(x2, y2, z)]);
        return _doc.AddEntity(line, layer);
    }

    private OutlineJoin Join(double tolerance = 0.001)
    {
        var join = OutlineJoin.Find(_doc.AllEntities().ToList(), tolerance);
        join.Apply(_doc);
        return join;
    }

    [Fact]
    public void Lines_and_an_arc_in_any_order_and_direction_become_one_closed_outline()
    {
        // A slot open to the right, closed by a half circle; the pieces mixed and turned round.
        Line(0, 0, 20, 0);
        Line(0, 10, 0, 0);
        _doc.AddEntity(new PolylineEntity(new Path2([new Vertex(new Point3(20, 0, 0), 1), new Vertex(new Point3(20, 10, 0))], false)));
        Line(0, 10, 20, 10);
        var join = Join();
        Assert.Equal((4, 1, 1, 0), (join.Pieces, join.Outlines, join.Closed, join.Open));
        var outline = Assert.IsType<PolylineEntity>(Assert.Single(_doc.AllEntities()));
        Assert.True(outline.Closed);
        Assert.Equal(4, outline.Points.Count);
        Assert.Equal(200 + Math.PI * 25 / 2, Math.Abs(outline.LocalPath.SignedArea()), 6);
        // The direction of the first piece.
        Assert.Equal((0.0, 20.0), (outline.Points[0].Point.X, outline.Points[1].Point.X));
    }

    [Fact]
    public void Circles_and_closed_outlines_stay_what_they_are()
    {
        var circle = _doc.AddEntity(new CircleEntity { Center = new Point3(5, 5, 0), Diameter = 4 });
        var rect = _doc.AddEntity(RectEntity.FromCorners(new Point2(0, 0), new Point2(10, 10)));
        var alone = Line(30, 0, 40, 0);
        Assert.Equal(0, Join().Outlines);
        Assert.Equal([circle, rect, alone], _doc.AllEntities());
    }

    [Fact]
    public void Layers_and_heights_are_kept_apart()
    {
        var other = new Layer("Other");
        _doc.Layers.Add(other);
        Line(0, 0, 10, 0);
        Line(10, 0, 10, 10, layer: other);
        Line(10, 0, 20, 0, z: -5);
        Assert.Equal(0, Join().Outlines);
        Line(10, 10, 0, 10, layer: other);
        Assert.Equal(1, Join().Outlines);
        Assert.IsType<PolylineEntity>(Assert.Single(other.Entities));
    }

    [Fact]
    public void Where_three_ends_meet_the_outlines_end()
    {
        Line(0, 0, 10, 0);
        Line(10, 0, 20, 5);
        Line(10, 0, 10, 10);
        Line(10, 10, 0, 10);
        var join = Join();
        Assert.Equal((2, 1, 1), (join.Pieces, join.Open, join.Junctions));
        Assert.Equal(3, _doc.AllEntities().Count());
    }

    [Fact]
    public void An_outline_going_straight_on_is_not_cut_by_a_piece_that_abuts()
    {
        // A rectangle whose lower and upper edges are split where a dividing line meets them; that line is an arc.
        Line(0, 0, 10, 0);
        Line(10, 0, 30, 0);
        Line(30, 0, 30, 10);
        Line(30, 10, 10, 10);
        Line(10, 10, 0, 10);
        Line(0, 10, 0, 0);
        var divider = _doc.AddEntity(new PolylineEntity(new Path2([new Vertex(new Point3(10, 0, 0), 0.3), new Vertex(new Point3(10, 10, 0))], false)));
        var join = Join();
        Assert.Equal((6, 1, 1, 0), (join.Pieces, join.Outlines, join.Closed, join.Junctions));
        Assert.Contains(divider, _doc.AllEntities());
    }

    [Fact]
    public void An_arc_goes_on_smoothly_into_its_line()
    {
        // A quarter circle into a tangent line, a third line abutting at the same point.
        _doc.AddEntity(new PolylineEntity(new Path2([new Vertex(new Point3(0, 0, 0), Math.Tan(Math.PI / 8)), new Vertex(new Point3(10, 10, 0))], false)));
        Line(10, 30, 10, 10);
        var abutting = Line(10, 10, 25, 12);
        var join = Join();
        Assert.Equal((2, 1, 0), (join.Pieces, join.Open, join.Junctions));
        Assert.Contains(abutting, _doc.AllEntities());
    }

    [Fact]
    public void A_line_drawn_twice_does_not_keep_the_outline_open()
    {
        Line(0, 0, 10, 0);
        Line(10, 0, 10, 10);
        Line(10, 10, 0, 0);
        var twice = Line(10, 0, 0, 0);
        var join = Join();
        Assert.Equal((1, 1, 0), (join.Closed, join.Doubled, join.Junctions));
        Assert.Contains(twice, _doc.AllEntities());
        Assert.Equal(2, _doc.AllEntities().Count());
    }

    [Fact]
    public void The_tolerance_decides_over_a_gap()
    {
        Line(0, 0, 10, 0);
        Line(10.05, 0, 20, 0);
        Assert.Equal(0, Join().Outlines);
        Assert.Equal(1, Join(0.1).Open);
    }

    [Fact]
    public void An_open_polyline_whose_ends_meet_is_closed()
    {
        _doc.AddEntity(new PolylineEntity(new Path2([new Vertex(new Point3(0, 0, 0)), new Vertex(new Point3(10, 0, 0)), new Vertex(new Point3(10, 10, 0)), new Vertex(new Point3(0, 0, 0))], false)));
        Assert.Equal(1, Join().Closed);
        Assert.Equal(3, Assert.IsType<PolylineEntity>(Assert.Single(_doc.AllEntities())).Points.Count);
    }

    [Fact]
    public void Operations_get_the_outline_and_it_keeps_the_place_of_its_first_piece()
    {
        var a = Line(0, 0, 10, 0);
        var circle = _doc.AddEntity(new CircleEntity { Center = new Point3(50, 5, 0), Diameter = 4 });
        var b = Line(10, 0, 10, 10);
        var op = new ProfileOp();
        op.PrimitiveIds.AddRange([b.Id, circle.Id, a.Id]);
        _doc.ActivePart.Operations.Add(op);
        Join();
        Assert.Equal([a.Id, circle.Id], _doc.AllEntities().Select(e => e.Id));
        Assert.Equal([a.Id, circle.Id], op.PrimitiveIds);
    }

    [Fact]
    public void Many_pieces_are_joined_quickly()
    {
        // 500 outlines of 80 lines, all lines mixed.
        var lines = new List<(Point2 A, Point2 B)>();
        for (var n = 0; n < 500; n++)
            for (var i = 0; i < 80; i++)
            {
                Point2 At(int k) => new Point2(n % 25 * 30, n / 25 * 30) + Point2.FromAngle(k % 80 * Math.PI / 40, 10);
                lines.Add((At(i), At(i + 1)));
            }
        foreach (var (a, b) in lines.OrderBy(l => (l.A.X * 7919 + l.A.Y * 104729) % 1.0))
        {
            var line = new LineEntity { Id = _doc.Layers[0].EntityCount + 1 };
            line.Points.AddRange([new(a.X, a.Y, 0), new(b.X, b.Y, 0)]);
            _doc.AddLoadedEntity(line, _doc.Layers[0]);
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var join = Join();
        Assert.Equal((40000, 500, 500), (join.Pieces, join.Outlines, join.Closed));
        Assert.True(watch.Elapsed.TotalSeconds < 5, $"{watch.Elapsed.TotalSeconds:0.0} s");
    }
}
