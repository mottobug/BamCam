using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>
/// The side a new profile most likely cuts, from the drawing. When selected outlines lie inside each other, only the
/// selection counts: an outline inside an odd number of the others is a hole (cut inside), the outermost one and an
/// island in a hole are outlines (cut outside), whatever is drawn round them (a sheet, the stock). Else an outline inside
/// an odd number of closed outlines of the drawing is a hole; hidden objects and layers do not count.
/// </summary>
public static class ProfileSides
{
    /// <summary>
    /// Splits <paramref name="selected"/> into holes and the rest (outlines, open shapes, objects without a closed
    /// outline), each in the order given.
    /// </summary>
    public static (List<Entity> Holes, List<Entity> Others) Split(CadDocument doc, IReadOnlyList<Entity> selected)
    {
        static List<(Entity Entity, List<Path2> Paths, BoundingBox Box)> Outlines(IEnumerable<Entity> entities) => entities
            .Where(e => e is not PointListEntity and not SurfaceEntity)
            .Select(e => (Entity: e, Paths: e.ToPaths().Where(p => p.Closed && p.Count > 0).ToList(), Box: e.Bounds()))
            .Where(x => x.Paths.Count > 0)
            .ToList();
        // Outlines of the selection inside each other: the selection alone says what is a hole, so that a frame drawn
        // round the part (a sheet, the stock, a copy on another layer) does not turn its outline into a hole.
        var chosen = Outlines(selected);
        var nested = chosen.Any(x => Around(x.Entity, chosen) > 0);
        var holes = new List<Entity>();
        var rest = new List<Entity>();
        if (nested)
        {
            foreach (var e in selected)
                (Around(e, chosen) % 2 == 1 ? holes : rest).Add(e);
            return (holes, rest);
        }
        // Not inside each other: the outlines of the drawing round each one (an odd number: a hole).
        var drawing = Outlines(doc.Layers.Where(l => l.Visible).SelectMany(l => l.Entities).Where(e => !e.Hidden));
        foreach (var e in selected)
            (Around(e, drawing) % 2 == 1 ? holes : rest).Add(e);
        return (holes, rest);
    }

    /// <summary>The number of closed outlines of the other objects that <paramref name="e"/>'s first closed outline lies in.</summary>
    private static int Around(Entity e, List<(Entity Entity, List<Path2> Paths, BoundingBox Box)> others)
    {
        if (e is PointListEntity or SurfaceEntity) return 0;
        if (e.ToPaths().FirstOrDefault(p => p.Closed && p.Count > 0) is not { } path) return 0;
        var at = path.Vertices[0].XY;
        var box = e.Bounds();
        var around = 0;
        foreach (var (other, paths, otherBox) in others)
        {
            if (ReferenceEquals(other, e) || !Encloses(otherBox, box)) continue;
            foreach (var p in paths)
                if (p.Contains(at, 0)) around++;
        }
        return around;
    }

    /// <summary>Whether <paramref name="outer"/> holds <paramref name="inner"/> in X and Y (a shape inside can only be in a larger one).</summary>
    private static bool Encloses(BoundingBox outer, BoundingBox inner) =>
        !outer.IsEmpty && outer.Min.X <= inner.Min.X + 1e-9 && outer.Min.Y <= inner.Min.Y + 1e-9 &&
        outer.Max.X >= inner.Max.X - 1e-9 && outer.Max.Y >= inner.Max.Y - 1e-9;
}
