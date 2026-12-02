using BamCam.Core.Geometry;

namespace BamCam.Tests;

/// <summary>Adding a point to a polyline in the edit mode (Shift + click on a segment; issue 47).</summary>
public class PathEditingTests
{
    [Fact]
    public void A_point_splits_a_line_segment_where_it_is_clicked()
    {
        var vertices = new List<Vertex> { new(new Point3(0, 0, 0)), new(new Point3(10, 0, 2)), new(new Point3(10, 10, 2)) };
        var index = PathEditing.InsertVertex(vertices, closed: false, new Point2(4, 0.1), tolerance: 0.5);
        Assert.Equal(1, index);
        Assert.Equal(4, vertices.Count);
        Assert.True(vertices[1].XY.AlmostEquals(new Point2(4, 0), 1e-9));
        // Z along the segment.
        Assert.Equal(0.8, vertices[1].Point.Z, 9);
    }

    [Fact]
    public void An_arc_is_split_into_two_arcs_of_the_same_circle()
    {
        // A half circle from (10, 0) counter-clockwise to (−10, 0), then back along the X axis (closed).
        var vertices = new List<Vertex> { new(new Point3(10, 0, 0), 1), new(new Point3(-10, 0, 0)) };
        var before = new Path2(vertices, true).SignedArea();
        var index = PathEditing.InsertVertex(vertices, closed: true, new Point2(0, 10.2), tolerance: 0.5);
        Assert.Equal(1, index);
        Assert.True(vertices[1].XY.AlmostEquals(new Point2(0, 10), 1e-9));
        // Two quarter circles.
        Assert.Equal(Math.Tan(Math.PI / 8), vertices[0].Bulge, 9);
        Assert.Equal(Math.Tan(Math.PI / 8), vertices[1].Bulge, 9);
        Assert.Equal(before, new Path2(vertices, true).SignedArea(), 9);
    }

    [Fact]
    public void Removing_the_added_point_of_an_arc_gives_the_arc_back()
    {
        var vertices = new List<Vertex> { new(new Point3(10, 0, 0), 1), new(new Point3(-10, 0, 0)) };
        var index = PathEditing.InsertVertex(vertices, closed: true, new Point2(0, 10), tolerance: 0.5);
        Assert.True(PathEditing.RemoveVertex(vertices, closed: true, index) == false);  // a closed one needs 3 points
        vertices.Add(new Vertex(new Point3(-10, -5, 0)));
        Assert.True(PathEditing.RemoveVertex(vertices, closed: true, index));
        Assert.Equal(1, vertices[0].Bulge, 9);
    }

    [Fact]
    public void Removing_a_corner_joins_its_neighbours_with_a_line()
    {
        var path = new List<Vertex> { new(new Point3(0, 0, 0)), new(new Point3(10, 0, 0), 0.5), new(new Point3(10, 10, 0)), new(new Point3(0, 10, 0)) };
        Assert.True(PathEditing.RemoveVertex(path, closed: false, 1));
        Assert.Equal(3, path.Count);
        Assert.Equal(0, path[0].Bulge);
        // The last point of an open polyline, and too few left.
        Assert.True(PathEditing.RemoveVertex(path, closed: false, 2));
        Assert.False(PathEditing.RemoveVertex(path, closed: false, 0));
        Assert.Equal(2, path.Count);
    }

    [Fact]
    public void The_closing_segment_and_misses()
    {
        var square = new List<Vertex> { new(new Point3(0, 0, 0)), new(new Point3(10, 0, 0)), new(new Point3(10, 10, 0)), new(new Point3(0, 10, 0)) };
        // The closing segment from (0, 10) to (0, 0).
        Assert.Equal(4, PathEditing.InsertVertex(square, closed: true, new Point2(0, 5), tolerance: 0.5));
        Assert.True(square[4].XY.AlmostEquals(new Point2(0, 5), 1e-9));
        // Too far away, or on a vertex: nothing added.
        Assert.Equal(-1, PathEditing.InsertVertex(square, closed: true, new Point2(5, 5), tolerance: 0.5));
        Assert.Equal(-1, PathEditing.InsertVertex(square, closed: true, new Point2(10.1, 0), tolerance: 0.5));
        Assert.Equal(5, square.Count);
    }
}
