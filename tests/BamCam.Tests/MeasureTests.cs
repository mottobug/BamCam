using BamCam.Core.Cad;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>The geometry of the measure tool: shortest distances, angles, the segment clicked on.</summary>
public class MeasureTests
{
    private static Path2 Line(double x0, double y0, double x1, double y1) => Path2.FromPoints([new(x0, y0), new(x1, y1)], false);

    private static Path2 Circle(double cx, double cy, double r) =>
        new([new Vertex(new Point3(cx + r, cy, 0), 1), new Vertex(new Point3(cx - r, cy, 0), 1)], true);

    [Fact]
    public void Two_lines_apart_measure_between_their_nearest_ends()
    {
        var (d, a, b) = Measure.Between(Line(0, 0, 10, 0), Line(13, 4, 20, 10));
        Assert.Equal(5, d, 9);
        Assert.Equal(new Point2(10, 0), a);
        Assert.Equal(new Point2(13, 4), b);
    }

    [Fact]
    public void Crossing_objects_are_0_apart()
    {
        Assert.Equal(0, Measure.Between(Line(-20, 0, 20, 0), Circle(0, 0, 10)).Distance, 9);
    }

    [Fact]
    public void Circles_are_measured_along_the_line_of_their_centres()
    {
        // Radius 10 at the origin, radius 5 at (30, 40): centres 50 apart.
        var (d, a, b) = Measure.Between(Circle(0, 0, 10), Circle(30, 40, 5));
        Assert.Equal(35, d, 6);
        Assert.Equal(6, a.X, 6);
        Assert.Equal(8, a.Y, 6);
        Assert.Equal(27, b.X, 6);
        Assert.Equal(36, b.Y, 6);
    }

    [Fact]
    public void A_line_and_a_circle_meet_on_the_normal_through_the_centre()
    {
        var (d, a, b) = Measure.Between(Line(-50, 20, 50, 20), Circle(0, 0, 10));
        Assert.Equal(10, d, 6);
        Assert.Equal(new Point2(0, 20), a);
        Assert.Equal(0, b.X, 6);
        Assert.Equal(10, b.Y, 6);
    }

    [Fact]
    public void Angle_and_parallel_distance_of_lines()
    {
        var x = new Segment(new Point3(0, 0, 0), new Point3(10, 0, 0), 0);
        var diagonal = new Segment(new Point3(0, 5, 0), new Point3(10, 15, 0), 0);
        var parallel = new Segment(new Point3(3, 7, 0), new Point3(-4, 7, 0), 0);
        Assert.Equal(45, Measure.Angle(x, diagonal)!.Value, 9);
        Assert.Equal(0, Measure.Angle(x, parallel)!.Value, 9);
        Assert.Equal(7, Measure.ParallelDistance(x, parallel), 9);
        var arc = new Segment(new Point3(0, 0, 0), new Point3(10, 0, 0), 1);
        Assert.Null(Measure.Angle(x, arc));
    }

    [Fact]
    public void The_segment_clicked_on_is_found_and_the_polyline_knows_its_length()
    {
        // 10 × 10 square with a rounded corner (radius 5) at the top right.
        var poly = new PolylineEntity { Closed = true };
        poly.Points.AddRange([
            new Vertex(new Point3(0, 0, 0)), new Vertex(new Point3(10, 0, 0)), new Vertex(new Point3(10, 5, 0), 0.41421356237),
            new Vertex(new Point3(5, 10, 0)), new Vertex(new Point3(0, 10, 0)),
        ]);
        var (_, segment) = Measure.NearestSegment(poly, new Point2(9, 9))!.Value;
        Assert.True(segment.IsArc);
        Assert.Equal(5, segment.ToArc().Radius, 6);
        Assert.False(Measure.NearestSegment(poly, new Point2(5, -1))!.Value.Segment.IsArc);
        Assert.Equal(10 + 5 + 5 + 10 + 2.5 * Math.PI, poly.Length, 6);
    }
}
