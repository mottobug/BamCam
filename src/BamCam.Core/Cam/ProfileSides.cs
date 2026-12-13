using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>
/// The side a new profile most likely cuts, from the drawing: a closed outline inside an odd number of closed outlines
/// of other objects is a hole (cut inside), else it is a part's outline (cut outside); an island in a hole counts as an
/// outline again. Objects on hidden layers and hidden objects do not count.
/// </summary>
public static class ProfileSides
{
    /// <summary>
    /// Splits <paramref name="selected"/> into holes and the rest (outlines, open shapes, objects without a closed
    /// outline), each in the order given.
    /// </summary>
    public static (List<Entity> Holes, List<Entity> Others) Split(CadDocument doc, IReadOnlyList<Entity> selected)
    {
        var others = doc.Layers.Where(l => l.Visible).SelectMany(l => l.Entities).Where(e => !e.Hidden && e is not PointListEntity and not SurfaceEntity)
            .Select(e => (Entity: e, Paths: e.ToPaths().Where(p => p.Closed && p.Count > 0).ToList(), Box: e.Bounds()))
            .Where(x => x.Paths.Count > 0)
            .ToList();
        var holes = new List<Entity>();
        var rest = new List<Entity>();
        foreach (var e in selected)
            (IsHole(e, others) ? holes : rest).Add(e);
        return (holes, rest);
    }

    private static bool IsHole(Entity e, List<(Entity Entity, List<Path2> Paths, BoundingBox Box)> others)
    {
        if (e is PointListEntity or SurfaceEntity) return false;
        if (e.ToPaths().FirstOrDefault(p => p.Closed && p.Count > 0) is not { } path) return false;
        var at = path.Vertices[0].XY;
        var box = e.Bounds();
        var around = 0;
        foreach (var (other, paths, otherBox) in others)
        {
            if (ReferenceEquals(other, e) || !Encloses(otherBox, box)) continue;
            foreach (var p in paths)
                if (p.Contains(at, 0)) around++;
        }
        return around % 2 == 1;
    }

    /// <summary>Whether <paramref name="outer"/> holds <paramref name="inner"/> in X and Y (a shape inside can only be in a larger one).</summary>
    private static bool Encloses(BoundingBox outer, BoundingBox inner) =>
        !outer.IsEmpty && outer.Min.X <= inner.Min.X + 1e-9 && outer.Min.Y <= inner.Min.Y + 1e-9 &&
        outer.Max.X >= inner.Max.X - 1e-9 && outer.Max.Y >= inner.Max.Y - 1e-9;
}
