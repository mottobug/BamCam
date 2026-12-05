using BamCam.Core.Cad;
using BamCam.Core.Geometry;

namespace BamCam.Tests;

/// <summary>Text along a curve: the direction of the guide turns smoothly, so that bent letters get no waves.</summary>
public class TextOnPathSmoothTests
{
    private static double AngleDegrees(Point2 a, Point2 b) => Math.Abs(Math.Atan2(Point2.Cross(a, b), Point2.Dot(a, b))) * 180 / Math.PI;

    [Fact]
    public void On_a_circle_the_direction_does_not_jump_between_the_pieces()
    {
        // A circle flattened coarsely: pieces about 10° apart.
        var circle = Path2.FromPoints(Enumerable.Range(0, 36).Select(i => new Point2(50 * Math.Cos(i * Math.PI / 18), 50 * Math.Sin(i * Math.PI / 18))), true);
        var guide = new TextOnPath.Sampler(circle);
        var largest = 0.0;
        for (var s = 0.05; s < guide.Length; s += 0.1)
            largest = Math.Max(largest, AngleDegrees(guide.At(s).Tangent, guide.At(s + 0.1).Tangent));
        // 0.1 along a radius of 50 turns by 0.11°; the pieces themselves are 10° apart.
        Assert.True(largest < 0.5, $"{largest:0.###}°");
    }

    [Fact]
    public void A_corner_stays_a_corner()
    {
        var corner = Path2.FromPoints([new(0, 0), new(40, 0), new(40, 40)], false);
        var guide = new TextOnPath.Sampler(corner);
        Assert.Equal(0, AngleDegrees(guide.At(39).Tangent, new Point2(1, 0)), 6);
        Assert.Equal(0, AngleDegrees(guide.At(41).Tangent, new Point2(0, 1)), 6);
    }
}
