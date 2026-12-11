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
    /// The material a profile with a tool of <paramref name="previous"/> diameter left beside the open
    /// <paramref name="line"/> (cut on its right side when <paramref name="right"/>, as an open profile is) that a tool of
    /// <paramref name="tool"/> diameter cuts: what the smaller tool sweeps and the larger one did not.
    /// </summary>
    public static List<Path2> OpenProfileRest(Path2 line, bool right, double previous, double tool, double clearance)
    {
        var (r, p) = (tool / 2, previous / 2);
        var small = Path2.FromPoints(Polygons.OffsetOpenSide(line, r + clearance, right), false);
        var large = Path2.FromPoints(Polygons.OffsetOpenSide(line, p + clearance, right), false);
        return Clean(Polygons.Difference(Polygons.OffsetOpenSquare([small], r), Polygons.OffsetOpenSquare([large], p)));
    }

    /// <summary>
    /// The areas a smaller tool clears like a pocket to take the rest of a pocket: the rest widened by the tool diameter
    /// (so the tool fits), inside the shape. Empty when the larger tool left nothing.
    /// </summary>
    public static List<Shape> PocketAreas(Shape shape, double previous, double tool, double clearance, double overlap = 0)
    {
        var rest = PocketRest(shape, previous, clearance);
        return rest.Count == 0 ? [] : Polygons.BuildShapes(Polygons.Intersection(shape.AllPaths(), Polygons.Offset(rest, tool + clearance + Math.Max(0, overlap))));
    }

    /// <summary>The areas a smaller tool clears like a pocket to take the rest of a profile, on the cut side of the outline.</summary>
    public static List<Shape> ProfileAreas(Path2 outline, bool outside, double previous, double tool, double clearance, double overlap = 0)
    {
        var rest = ProfileRest(outline, outside, previous, clearance);
        if (rest.Count == 0) return [];
        var ring = new[] { Polygons.EnsureOrientation(outline, ccw: true) };
        var side = outside ? Polygons.Difference(Polygons.Offset(ring, previous + tool + clearance + Math.Max(0, overlap) + 1), ring) : ring.ToList();
        return Polygons.BuildShapes(Polygons.Intersection(side, Polygons.Offset(rest, tool + clearance + Math.Max(0, overlap))));
    }

    /// <summary>
    /// The areas a smaller tool clears like a pocket to take the rest of an open profile: on the cut side of the open
    /// <paramref name="line"/> (its right side when <paramref name="right"/>), bounded by the line itself, so that the
    /// tool reaches into its inner corners but does not cross it.
    /// </summary>
    public static List<Shape> OpenProfileAreas(Path2 line, bool right, double previous, double tool, double clearance, double overlap = 0)
    {
        var rest = OpenProfileRest(line, right, previous, tool, clearance);
        if (rest.Count == 0) return [];
        var width = previous + tool + clearance + Math.Max(0, overlap) + 1;
        var flat = line.Flatten(Tolerance.Chord);
        var far = Polygons.OffsetOpenSide(line, width, right);
        far.Reverse();
        var side = Polygons.Union([Path2.FromPoints([.. flat, .. far], true)]);
        return Polygons.BuildShapes(Polygons.Intersection(side, Polygons.Offset(rest, tool + clearance + Math.Max(0, overlap))));
    }

    /// <summary>Removes slivers of numerical noise along walls the larger tool did reach.</summary>
    private static List<Path2> Clean(List<Path2> rest) =>
        rest.Count == 0 ? rest : Polygons.Offset(Polygons.Offset(rest, -Sliver), Sliver);
}
