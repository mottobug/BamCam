using BamCam.Core.Geometry;

namespace BamCam.Tests;

/// <summary>Mass properties: areas with holes, plates and closed meshes, against the textbook formulas.</summary>
public class MassPropertiesTests
{
    private static Path2 Rect(double x0, double y0, double x1, double y1) =>
        Path2.FromPoints([new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)], true);

    private static Path2 Circle(double cx, double cy, double r) =>
        new([new Vertex(new Point3(cx + r, cy, 0), 1), new Vertex(new Point3(cx - r, cy, 0), 1)], true);

    [Fact]
    public void Rectangle_has_the_moments_of_the_formulas()
    {
        var a = MassProperties.Area([Rect(10, 20, 110, 70)])!;
        Assert.Equal(5000, a.Area, 6);
        Assert.Equal(300, a.Perimeter, 6);
        Assert.Equal(60, a.Centroid.X, 6);
        Assert.Equal(45, a.Centroid.Y, 6);
        // b h³ / 12 about the axis parallel to X, h b³ / 12 about Y.
        Assert.Equal(100 * Math.Pow(50, 3) / 12, a.Ix, 3);
        Assert.Equal(50 * Math.Pow(100, 3) / 12, a.Iy, 3);
        Assert.Equal(0, a.Sxy, 3);
        var (angle, max, min) = a.Principal();
        // The largest moment is about the axis along Y (across the long side).
        Assert.Equal(90, angle, 6);
        Assert.Equal(a.Iy, max, 3);
        Assert.Equal(a.Ix, min, 3);
    }

    [Fact]
    public void A_ring_takes_the_hole_away()
    {
        var a = MassProperties.Area([Circle(0, 0, 10), Circle(0, 0, 5)])!;
        Assert.Equal(Math.PI * (100 - 25), a.Area, 3);
        Assert.Equal(2 * Math.PI * 15, a.Perimeter, 6);
        Assert.Equal(Math.PI / 4 * (Math.Pow(10, 4) - Math.Pow(5, 4)), a.Ix, 0);
        Assert.Equal(1, a.Shapes);
        Assert.Equal(1, a.Holes);
        Assert.Equal(0, a.Centroid.X, 6);
    }

    [Fact]
    public void A_tilted_rectangle_has_its_principal_axis_along_its_long_side()
    {
        // 40 × 10, turned by 30°.
        var r = Rect(-20, -5, 20, 5);
        r = r.Transformed(Matrix4.RotationZ(Math.PI / 6));
        var (angle, max, min) = MassProperties.Area([r])!.Principal();
        Assert.Equal(40 * Math.Pow(10, 3) / 12, min, 3);
        Assert.Equal(10 * Math.Pow(40, 3) / 12, max, 3);
        // The largest moment is about the axis across the long side.
        Assert.Equal(-60, angle, 6);
    }

    private static List<(Point3, Point3, Point3)> Box(double a, double b, double c)
    {
        Point3 P(int i) => new((i & 1) * a, ((i >> 1) & 1) * b, ((i >> 2) & 1) * c);
        int[][] faces = [[0, 2, 3, 1], [4, 5, 7, 6], [0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5]];
        var tris = new List<(Point3, Point3, Point3)>();
        foreach (var f in faces)
        {
            tris.Add((P(f[0]), P(f[1]), P(f[2])));
            tris.Add((P(f[0]), P(f[2]), P(f[3])));
        }
        return tris;
    }

    [Fact]
    public void A_box_mesh_has_volume_centroid_and_inertia()
    {
        var s = MassProperties.Solid(Box(10, 20, 30))!;
        Assert.Equal(6000, s.Volume, 6);
        Assert.Equal(2 * (200 + 300 + 600), s.SurfaceArea, 6);
        Assert.Equal(5, s.Centroid.X, 6);
        Assert.Equal(10, s.Centroid.Y, 6);
        Assert.Equal(15, s.Centroid.Z, 6);
        // V (b² + c²) / 12 per unit density.
        Assert.Equal(6000 * (400 + 900) / 12.0, s.Ixx, 3);
        Assert.Equal(6000 * (100 + 900) / 12.0, s.Iyy, 3);
        Assert.Equal(6000 * (100 + 400) / 12.0, s.Izz, 3);
        Assert.Equal(0, s.Ixy, 3);
        // The same with the triangles turned inside out.
        var inverted = MassProperties.Solid(Box(10, 20, 30).Select(t => (t.Item1, t.Item3, t.Item2)).ToList())!;
        Assert.Equal(6000, inverted.Volume, 6);
        Assert.Equal(s.Izz, inverted.Izz, 3);
    }

    [Fact]
    public void An_open_mesh_has_no_volume()
    {
        var open = Box(10, 10, 10).Skip(2).ToList();
        Assert.Null(MassProperties.Solid(open));
        Assert.Equal(500, MassProperties.SurfaceArea(open), 6);
    }

    [Fact]
    public void A_plate_is_the_same_as_the_box_mesh()
    {
        var plate = MassProperties.Plate(MassProperties.Area([Rect(0, 0, 10, 20)])!, 30);
        var box = MassProperties.Solid(Box(10, 20, 30))!;
        Assert.Equal(box.Volume, plate.Volume, 6);
        Assert.Equal(box.SurfaceArea, plate.SurfaceArea, 6);
        Assert.Equal(box.Ixx, plate.Ixx, 3);
        Assert.Equal(box.Iyy, plate.Iyy, 3);
        Assert.Equal(box.Izz, plate.Izz, 3);
        // From the outlines (Z 0) downwards.
        Assert.Equal(-15, plate.Centroid.Z, 6);
        Assert.Equal(new[] { box.Ixx, box.Iyy, box.Izz }.OrderByDescending(v => v), box.Principal(), new ToleranceComparer());
    }

    private sealed class ToleranceComparer : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) < 1e-6 * Math.Max(1, Math.Abs(x));
        public int GetHashCode(double obj) => 0;
    }
}
