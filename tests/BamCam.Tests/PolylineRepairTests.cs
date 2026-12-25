using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Edit ▸ Polyline ▸ Repair.</summary>
public class PolylineRepairTests
{
    private const double Tol = 0.1;

    private static Path2 Pts(bool closed, params (double X, double Y)[] pts) =>
        Path2.FromPoints(pts.Select(p => new Point2(p.X, p.Y)).ToList(), closed);

    /// <summary>A circle of radius 10 as points, from one angle to another (degrees).</summary>
    private static List<Point2> Round(double from, double to, int steps, double radius = 10) => Enumerable.Range(0, steps + 1)
        .Select(i => (from + (to - from) * i / steps) * Math.PI / 180)
        .Select(a => new Point2(radius * Math.Cos(a), radius * Math.Sin(a))).ToList();

    [Fact]
    public void A_beginning_drawn_twice_along_a_curve_goes_and_the_gap_is_closed()
    {
        // From 40° back to 0°, over the same curve (other points, 0.01 beside) and on round to just before 0°.
        List<Point2> points = [.. Round(40, 0, 7, 10.01), .. Round(0, 359.7, 100)];
        var r = PolylineRepair.Repair(Path2.FromPoints(points, closed: false), Tol);
        Assert.Equal(1, r.Doubled);
        Assert.True(r.ClosedGap);
        Assert.True(r.Path.Closed);
        Assert.Equal(0, r.Crossings);
        Assert.InRange(r.Path.Length, 62.7, 62.9);
        Assert.InRange(Math.Abs(r.Path.SignedArea()), 313.5, 314.3);
        // The same at the end.
        points.Reverse();
        r = PolylineRepair.Repair(Path2.FromPoints(points, closed: false), Tol);
        Assert.True(r.Path.Closed);
        Assert.InRange(r.Path.Length, 62.7, 62.9);
    }

    [Fact]
    public void Spikes_go_also_where_one_segment_lies_on_several()
    {
        // Along the lower side to 30, back to 20 by way of 25, and up.
        var r = PolylineRepair.Repair(Pts(true, (0, 0), (30, 0), (25, 0), (20, 0), (20, 20), (0, 20)), Tol);
        Assert.Equal(80, r.Path.Length, 6);
        Assert.Equal(400, r.Path.SignedArea(), 6);
        Assert.Equal(4, r.Path.Count);
        // A spike out and back at a point of the side, wherever the outline starts.
        (double, double)[] pts = [(0, 0), (10, 0), (10, -8), (10, 0), (20, 0), (20, 20), (0, 20)];
        for (var s = 0; s < pts.Length; s++)
        {
            r = PolylineRepair.Repair(Pts(true, [.. pts.Skip(s), .. pts.Take(s)]), Tol);
            Assert.Equal(80, r.Path.Length, 6);
            Assert.Equal(400, r.Path.SignedArea(), 6);
        }
    }

    [Fact]
    public void A_spike_on_an_arc_goes_and_the_arc_stays()
    {
        // Half circle from (0,0) to (20,0) below, back on it to its lowest point, and from there on again.
        var quarter = Math.Tan(Math.PI / 8);
        var path = new Path2([new Vertex(new Point3(0, 0, 0), 1), new Vertex(new Point3(20, 0, 0), -quarter),
            new Vertex(new Point3(10, -10, 0)), new Vertex(new Point3(10, 30, 0))], false);
        var r = PolylineRepair.Repair(path, Tol);
        Assert.Equal(1, r.Doubled);
        Assert.Equal(5 * Math.PI + 40, r.Path.Length, 4);
        Assert.True(r.Path.HasArcs);
    }

    [Fact]
    public void An_end_running_on_over_the_beginning_is_taken_off()
    {
        var r = PolylineRepair.Repair(Pts(false, (0, 0), (20, 0), (20, 20), (0, 20), (0, 0), (6, 0)), Tol);
        Assert.True(r.Path.Closed);
        Assert.Equal(80, r.Path.Length, 6);
        Assert.Equal(4, r.Path.Count);
    }

    [Fact]
    public void Sound_shapes_stay_as_they_are()
    {
        foreach (var path in new[]
                 {
                     Pts(true, (0, 0), (20, 0), (20, 20), (0, 20)),
                     Pts(true, (0, 0), (50, 0), (0, 5)), // a sharp corner of 5.7°
                     Pts(true, (0, 0), (50, 0), (50, 0.3), (0, 0.3)), // a narrow slot
                     Pts(false, (0, 0), (50, 0), (0, 4)),
                     Pts(false, (0, 0), (50, 0)),
                     new CircleEntity { Center = new Point3(5, 5, 0), Diameter = 8 }.ToPaths().First(),
                 })
        {
            var r = PolylineRepair.Repair(path, Tol);
            Assert.False(r.Changed);
            Assert.Same(path, r.Path);
            Assert.Equal(0, r.Crossings);
        }
    }

    [Fact]
    public void What_is_not_clear_is_only_reported()
    {
        var doc = new CadDocument();
        var wide = doc.AddEntity(new PolylineEntity(Pts(false, (0, 0), (20, 0), (20, 20), (0, 20), (0, 3))));
        var eight = doc.AddEntity(new PolylineEntity(Pts(true, (100, 0), (120, 20), (120, 0), (100, 20))));
        var ramp = new Path2([new Vertex(new Point3(200, 0, 0)), new Vertex(new Point3(220, 0, -5)), new Vertex(new Point3(200, 0, -10))], false);
        var helix = doc.AddEntity(new PolylineEntity(ramp));
        var r = PolylineRepair.Find(doc, [wide, eight, helix], Tol);
        Assert.False(r.Changes);
        Assert.Equal((wide, 3.0), Assert.Single(r.Open));
        Assert.Equal((eight, 1), Assert.Single(r.Crossing));
        Assert.Same(helix, Assert.Single(r.Skipped));
    }

    [Fact]
    public void Leftovers_leave_the_drawing_and_the_operations()
    {
        var doc = new CadDocument();
        var square = doc.AddEntity(new PolylineEntity(Pts(false, (0, 0), (20, 0), (20, 20), (0, 20), (0, 0.05))));
        var tiny = doc.AddEntity(new PolylineEntity(Pts(false, (50, 0), (50.2, 0))));
        var on = doc.AddEntity(new PolylineEntity(Pts(false, (5, 0.02), (12, 0.02))));
        var guide = doc.AddEntity(new PolylineEntity(Pts(false, (20, 3), (20, 9))));
        var beside = doc.AddEntity(new PolylineEntity(Pts(false, (5, 1), (12, 1))));
        var other = new Layer("Other");
        doc.Layers.Add(other);
        var elsewhere = doc.AddEntity(new PolylineEntity(Pts(false, (5, 0), (12, 0))), other);
        var plasma = new PlasmaOp { Name = "plasma" };
        plasma.PrimitiveIds.AddRange([square.Id, tiny.Id, on.Id]);
        var engrave = new EngraveOp { Name = "engrave" };
        engrave.PrimitiveIds.Add(guide.Id);
        doc.ActivePart.Operations.Add(plasma);
        doc.ActivePart.Operations.Add(engrave);

        var r = PolylineRepair.Find(doc, [square, tiny, on, guide, beside, elsewhere], Tol);
        Assert.False(((PolylineEntity)square).Closed); // nothing done yet
        r.Apply(doc);
        Assert.True(((PolylineEntity)square).Closed);
        Assert.Equal([tiny, on], r.Leftovers);
        // All the engraving has: it stays, though it lies on the square.
        Assert.Same(guide, Assert.Single(r.Kept));
        Assert.Equal([square, guide, beside, elsewhere], doc.AllEntities().ToList());
        Assert.Equal([square.Id], plasma.PrimitiveIds);
        Assert.Equal([guide.Id], engrave.PrimitiveIds);
    }
}
