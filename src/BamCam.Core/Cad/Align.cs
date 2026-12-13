using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cad;

/// <summary>Which edge or centre line of the objects is aligned.</summary>
public enum AlignEdge { Left, CenterX, Right, Top, CenterY, Bottom }

/// <summary>Alignment along X in one step of several axes (None: not moved along X).</summary>
public enum AlignX { None, Left, Center, Right }

/// <summary>Alignment along Y (None: not moved along Y).</summary>
public enum AlignY { None, Bottom, Center, Top }

/// <summary>Alignment along Z (None: not moved along Z).</summary>
public enum AlignZ { None, Bottom, Center, Top }

/// <summary>What the objects are aligned to.</summary>
public enum AlignReference
{
    /// <summary>The object selected last (it stays where it is).</summary>
    LastSelected,
    /// <summary>The object selected first (it stays where it is).</summary>
    FirstSelected,
    /// <summary>The extents of all selected objects.</summary>
    Selection,
    /// <summary>The extents of the whole drawing.</summary>
    Drawing,
    /// <summary>The drawing origin (0, 0).</summary>
    Origin,
    /// <summary>The stock of the machining options.</summary>
    Stock,
}

/// <summary>Aligning objects by their bounding boxes (as CamBam's Align Toolbar plugin).</summary>
public static class Align
{
    /// <summary>
    /// Moves each object of <paramref name="selected"/> (in selection order) so that its <paramref name="edge"/> lines
    /// up with that of the reference; the anchor object of First/LastSelected is not moved. Returns false (nothing
    /// moved) when the reference is missing (no stock, fewer than two objects for an anchor).
    /// </summary>
    public static bool Apply(CadDocument doc, IReadOnlyList<Entity> selected, AlignEdge edge, AlignReference reference)
    {
        if (selected.Count == 0) return false;
        Entity? anchor = reference switch
        {
            AlignReference.LastSelected => selected[^1],
            AlignReference.FirstSelected => selected[0],
            _ => null,
        };
        if (anchor != null && selected.Count < 2) return false;
        BoundingBox target;
        switch (reference)
        {
            case AlignReference.Origin:
                target = new BoundingBox(Point3.Zero, Point3.Zero);
                break;
            case AlignReference.Stock:
                var stock = doc.ActivePart.Stock.IsEmpty ? doc.Machining.Stock : doc.ActivePart.Stock;
                if (stock.IsEmpty) return false;
                target = new BoundingBox(stock.PMin, stock.PMax);
                break;
            case AlignReference.Drawing:
                target = CadOps.Bounds(doc.AllEntities());
                break;
            case AlignReference.Selection:
                target = CadOps.Bounds(selected);
                break;
            default:
                target = anchor!.Bounds();
                break;
        }
        if (target.IsEmpty) return false;
        foreach (var e in selected)
        {
            if (e == anchor) continue;
            var box = e.Bounds();
            if (box.IsEmpty) continue;
            var d = Offset(box, target, edge);
            if (d.Length > 1e-12) e.ApplyTransform(Matrix4.Translation(d.X, d.Y));
        }
        return true;
    }

    /// <summary>Displacement that brings <paramref name="box"/>'s edge onto that of <paramref name="target"/>.</summary>
    public static Point2 Offset(BoundingBox box, BoundingBox target, AlignEdge edge) => edge switch
    {
        AlignEdge.Left => new Point2(target.Min.X - box.Min.X, 0),
        AlignEdge.Right => new Point2(target.Max.X - box.Max.X, 0),
        AlignEdge.CenterX => new Point2((target.Min.X + target.Max.X - box.Min.X - box.Max.X) / 2, 0),
        AlignEdge.Bottom => new Point2(0, target.Min.Y - box.Min.Y),
        AlignEdge.Top => new Point2(0, target.Max.Y - box.Max.Y),
        _ => new Point2(0, (target.Min.Y + target.Max.Y - box.Min.Y - box.Max.Y) / 2),
    };

    /// <summary>
    /// Aligns along several axes in one step (as CamBam's Align dialog): each object of <paramref name="selected"/> is
    /// moved so that its bounding box lines up with the reference in X, Y and Z as chosen (None leaves that axis).
    /// Returns false (nothing moved) when the reference is missing. <paramref name="distance"/> (reported in the
    /// cnc-aus-holz.at forum, as in CamBam's Align dialog) moves them that much further along each axis: away from the
    /// edge or centre lined up, or, on an axis left as it is, from where they are. <paramref name="together"/> moves the
    /// objects as one block instead: the box round all of them (but the anchor) is lined up, and they keep their places
    /// to each other (e.g. a whole drawing with its lower left corner to the origin).
    /// </summary>
    public static bool Apply(CadDocument doc, IReadOnlyList<Entity> selected, AlignX x, AlignY y, AlignZ z, AlignReference reference,
        Point3 distance = default, bool together = false)
    {
        if (selected.Count == 0) return false;
        var anchor = Anchor(selected, reference);
        if (anchor != null && selected.Count < 2) return false;
        if (Target(doc, selected, reference, anchor) is not { } target) return false;
        if (together)
        {
            var moving = selected.Where(e => e != anchor).ToList();
            var box = CadOps.Bounds(moving);
            if (box.IsEmpty) return true;
            var d = Offset(box, target, x, y, z) + distance;
            if (d.Length > 1e-12)
                foreach (var e in moving) e.ApplyTransform(Matrix4.Translation(d.X, d.Y, d.Z));
            return true;
        }
        foreach (var e in selected)
        {
            if (e == anchor) continue;
            var box = e.Bounds();
            if (box.IsEmpty) continue;
            var d = Offset(box, target, x, y, z) + distance;
            if (d.Length > 1e-12) e.ApplyTransform(Matrix4.Translation(d.X, d.Y, d.Z));
        }
        return true;
    }

    private static Entity? Anchor(IReadOnlyList<Entity> selected, AlignReference reference) => reference switch
    {
        AlignReference.LastSelected => selected[^1],
        AlignReference.FirstSelected => selected[0],
        _ => null,
    };

    /// <summary>The box the objects are aligned to; null when there is none (no stock, an empty drawing).</summary>
    private static BoundingBox? Target(CadDocument doc, IReadOnlyList<Entity> selected, AlignReference reference, Entity? anchor)
    {
        BoundingBox target;
        switch (reference)
        {
            case AlignReference.Origin:
                target = new BoundingBox(Point3.Zero, Point3.Zero);
                break;
            case AlignReference.Stock:
                var stock = doc.ActivePart.Stock.IsEmpty ? doc.Machining.Stock : doc.ActivePart.Stock;
                if (stock.IsEmpty) return null;
                target = new BoundingBox(stock.PMin, stock.PMax);
                break;
            case AlignReference.Drawing:
                target = CadOps.Bounds(doc.AllEntities());
                break;
            case AlignReference.Selection:
                target = CadOps.Bounds(selected);
                break;
            default:
                target = anchor!.Bounds();
                break;
        }
        return target.IsEmpty ? null : target;
    }

    /// <summary>Displacement that lines <paramref name="box"/> up with <paramref name="target"/> along the axes chosen.</summary>
    public static Point3 Offset(BoundingBox box, BoundingBox target, AlignX x, AlignY y, AlignZ z)
    {
        static double Along(double min, double max, double tMin, double tMax, int side) => side switch
        {
            1 => tMin - min,
            2 => (tMin + tMax - min - max) / 2,
            3 => tMax - max,
            _ => 0,
        };
        return new Point3(
            Along(box.Min.X, box.Max.X, target.Min.X, target.Max.X, (int)x),
            Along(box.Min.Y, box.Max.Y, target.Min.Y, target.Max.Y, (int)y),
            Along(box.Min.Z, box.Max.Z, target.Min.Z, target.Max.Z, (int)z));
    }
}
