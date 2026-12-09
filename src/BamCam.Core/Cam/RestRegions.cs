using BamCam.Core.Geometry;

namespace BamCam.Core.Cam;

/// <summary>
/// What a larger tool left (2D rest machining), for BamCam's pocket and profile and for plugins (the trochoidal
/// pocket and profile). The larger operation is assumed to have cut the same outlines with the same roughing clearance.
/// </summary>
public static class RestRegions
{
    /// <summary>Gaps narrower than this between what the larger tool reached and the wall are not worth a pass.</summary>
    public const double Sliver = 0.005;

    /// <summary>The material a pocket with a tool of <paramref name="previous"/> diameter left in <paramref name="shape"/>.</summary>
    public static List<Path2> PocketRest(Shape shape, double previous, double clearance)
    {
        var target = Polygons.InsetShape(shape, clearance).SelectMany(s => s.AllPaths()).ToList();
        var swept = Polygons.Offset(Polygons.InsetShape(shape, previous / 2 + clearance).SelectMany(s => s.AllPaths()), previous / 2);
        return Clean(Polygons.Difference(target, swept));
    }

    /// <summary>
    /// The material a profile with a tool of <paramref name="previous"/> diameter left beside <paramref name="outline"/>
    /// (in its concave corners), outside or inside it.
    /// </summary>
    public static List<Path2> ProfileRest(Path2 outline, bool outside, double previous, double clearance)
    {
        var sign = outside ? 1 : -1;
        var ring = new[] { Polygons.EnsureOrientation(outline, ccw: true) };
        var wall = Polygons.Offset(ring, sign * clearance);
        var previousPath = Polygons.Offset(ring, sign * (previous / 2 + clearance));
        var reached = Polygons.Offset(previousPath, -sign * previous / 2);
        return Clean(outside ? Polygons.Difference(reached, wall) : Polygons.Difference(wall, reached));
    }

    /// <summary>
    /// The areas a smaller tool clears like a pocket to take the rest of a pocket: the rest widened by the tool diameter
    /// (so the tool fits), inside the shape. Empty when the larger tool left nothing.
    /// </summary>
    public static List<Shape> PocketAreas(Shape shape, double previous, double tool, double clearance)
    {
        var rest = PocketRest(shape, previous, clearance);
        return rest.Count == 0 ? [] : Polygons.BuildShapes(Polygons.Intersection(shape.AllPaths(), Polygons.Offset(rest, tool + clearance)));
    }

    /// <summary>The areas a smaller tool clears like a pocket to take the rest of a profile, on the cut side of the outline.</summary>
    public static List<Shape> ProfileAreas(Path2 outline, bool outside, double previous, double tool, double clearance)
    {
        var rest = ProfileRest(outline, outside, previous, clearance);
        if (rest.Count == 0) return [];
        var ring = new[] { Polygons.EnsureOrientation(outline, ccw: true) };
        var side = outside ? Polygons.Difference(Polygons.Offset(ring, previous + tool + clearance + 1), ring) : ring.ToList();
        return Polygons.BuildShapes(Polygons.Intersection(side, Polygons.Offset(rest, tool + clearance)));
    }

    /// <summary>Removes slivers of numerical noise along walls the larger tool did reach.</summary>
    private static List<Path2> Clean(List<Path2> rest) =>
        rest.Count == 0 ? rest : Polygons.Offset(Polygons.Offset(rest, -Sliver), Sliver);
}
