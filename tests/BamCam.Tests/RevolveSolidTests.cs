using BamCam.Core.Cad;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Draw ▸ Surface ▸ Revolve Solid: outlines turned round an axis as a closed body, e.g. a turned part for 3D printing.</summary>
public class RevolveSolidTests
{
    private static Path2 Rect(double x0, double y0, double x1, double y1) =>
        Path2.FromPoints([new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)], closed: true);

    /// <summary>The volume enclosed (positive when the triangles face outwards).</summary>
    internal static double Volume(SurfaceEntity s)
    {
        var v = s.Vertices;
        double sum = 0;
        for (var i = 0; i + 2 < s.Faces.Count; i += 3)
            sum += Point3.Dot(v[s.Faces[i]], Point3.Cross(v[s.Faces[i + 1]], v[s.Faces[i + 2]])) / 6;
        return sum;
    }

    /// <summary>Every edge belongs to exactly two triangles, running opposite ways: a closed, consistently turned body.</summary>
    internal static void AssertClosed(SurfaceEntity s)
    {
        var edges = new Dictionary<(string, string), int>();
        // + 0.0 turns -0 into 0, which would be another key.
        string Key(Point3 p) => $"{Math.Round(p.X, 6) + 0.0},{Math.Round(p.Y, 6) + 0.0},{Math.Round(p.Z, 6) + 0.0}";
        for (var i = 0; i + 2 < s.Faces.Count; i += 3)
        {
            var t = new[] { s.Vertices[s.Faces[i]], s.Vertices[s.Faces[i + 1]], s.Vertices[s.Faces[i + 2]] };
            for (var k = 0; k < 3; k++)
            {
                var e = (Key(t[k]), Key(t[(k + 1) % 3]));
                edges[e] = edges.GetValueOrDefault(e) + 1;
            }
        }
        Assert.All(edges, e =>
        {
            Assert.Equal(1, e.Value);
            Assert.Equal(1, edges.GetValueOrDefault((e.Key.Item2, e.Key.Item1)));
        });
    }

    [Fact]
    public void A_rectangle_below_the_axis_becomes_a_cylinder()
    {
        // As a lathe drawing: the profile below the X axis, 10 long and radius 5.
        var body = SurfaceBuilder.RevolveSolid([Rect(0, -5, 10, 0)], Point2.Zero, new Point2(1, 0), out var notes);
        Assert.Empty(notes);
        AssertClosed(body);
        Assert.Equal(Math.PI * 25 * 10, Volume(body), 0.005 * Math.PI * 250);
        // Round the X axis: Y and Z from -5 to 5, X from 0 to 10.
        Assert.Equal(5, body.Vertices.Max(p => p.Z), 3);
        Assert.Equal(-5, body.Vertices.Min(p => p.Y), 3);
        Assert.Equal(10, body.Vertices.Max(p => p.X), 6);
    }

    [Fact]
    public void A_bore_gives_a_tube()
    {
        // Outside radius 10 with a bore of radius 4 right through: the profile from radius 4 to 10.
        var tube = SurfaceBuilder.RevolveSolid([Rect(0, -10, 20, -4)], Point2.Zero, new Point2(1, 0), out _);
        AssertClosed(tube);
        Assert.Equal(Math.PI * (100 - 16) * 20, Volume(tube), 0.005 * Math.PI * 84 * 20);
        // A hole inside the profile (a groove ring inside the material) is hollow.
        var hollow = SurfaceBuilder.RevolveSolid([Rect(0, -10, 20, 0), Rect(5, -8, 15, -6)], Point2.Zero, new Point2(1, 0), out _);
        AssertClosed(hollow);
        Assert.Equal(Math.PI * (100 * 20 - (64 - 36) * 10), Volume(hollow), 0.005 * Math.PI * 2000);
    }

    [Fact]
    public void A_silhouette_drawn_on_both_sides_turns_one_side_and_says_so()
    {
        var body = SurfaceBuilder.RevolveSolid([Rect(0, -5, 10, 5)], Point2.Zero, new Point2(1, 0), out var notes);
        Assert.NotEmpty(notes);
        AssertClosed(body);
        Assert.Equal(Math.PI * 25 * 10, Volume(body), 0.005 * Math.PI * 250);
    }

    [Fact]
    public void An_open_profile_is_closed_down_to_the_axis()
    {
        // As a turned part is drawn: only the outside (radius 5 for 10, then 3 for 6), and a bore of radius 2 from the
        // face 4 deep as one chain with the face. Closed down to the axis at both ends: the material between them.
        var outside = Path2.FromPoints([new(0, -2), new(0, -5), new(-10, -5), new(-10, -3), new(-16, -3)], closed: false);
        var bore = Path2.FromPoints([new(0, -2), new(-4, -2)], closed: false);
        var chain = Path2.FromPoints([new(-4, -2), new(0, -2), new(0, -5), new(-10, -5), new(-10, -3), new(-16, -3)], closed: false);
        var body = SurfaceBuilder.RevolveSolid([chain], Point2.Zero, new Point2(1, 0), out var notes);
        Assert.Single(notes);
        AssertClosed(body);
        var expected = Math.PI * (25 * 10 + 9 * 6 - 4 * 4);
        Assert.Equal(expected, Volume(body), 0.005 * expected);
        // The same as two separate open pieces: the area under the bore is taken away from that under the outside.
        var apart = SurfaceBuilder.RevolveSolid([outside, bore], Point2.Zero, new Point2(1, 0), out _);
        AssertClosed(apart);
        Assert.Equal(expected, Volume(apart), 0.005 * expected);
    }

    [Fact]
    public void Any_axis_in_the_plane()
    {
        // A rectangle beside the Y axis turned round it: a cylinder along Y.
        var body = SurfaceBuilder.RevolveSolid([Rect(0, 0, 3, 8)], new Point2(0, 0), new Point2(0, 1), out _);
        AssertClosed(body);
        Assert.Equal(Math.PI * 9 * 8, Volume(body), 0.005 * Math.PI * 72);
        Assert.Equal(8, body.Vertices.Max(p => p.Y), 6);
    }
}
