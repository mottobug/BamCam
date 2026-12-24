using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>How the workpiece lies while an operation cuts it: as drawn, or turned over (3D profiles with Back Face).</summary>
public static class PartSetup
{
    /// <summary>
    /// The 3D profile that says how the part lies when the operation is cut with it turned over, or null for the top side:
    /// a 3D profile with Back Face itself. Any other operation (a drill, a pocket) belongs to the setup of its part: when
    /// all 3D profiles of the part are turned over in the same way, it is cut in that position too.
    /// </summary>
    public static Profile3DOp? BackFaceOf(CadDocument doc, MachineOp op)
    {
        if (op is Profile3DOp own) return own.TurnedOver ? own : null;
        var profiles = doc.Parts.FirstOrDefault(p => p.Operations.Contains(op))?.Operations.OfType<Profile3DOp>().ToList();
        return profiles is { Count: > 0 } && profiles.All(p => p.TurnedOver && p.FlipAxis.Value == profiles[0].FlipAxis.Value &&
            Math.Abs(p.BackFaceZeroZ.Value - profiles[0].BackFaceZeroZ.Value) < 1e-9) ? profiles[0] : null;
    }

    /// <summary>
    /// A point of a back face toolpath in drawing coordinates, and back: the 3D profile (see <see cref="BackFaceOf"/>; null
    /// for the top side, which changes nothing) turns the model 180° about the flip axis with Back Face Zero Z becoming
    /// Z = 0, which is its own inverse.
    /// </summary>
    public static Point3 TurnOver(Profile3DOp? side, Point3 p)
    {
        if (side is not { } b) return p;
        var zz = b.BackFaceZeroZ.Value;
        return b.FlipAxis.Value == FlipAxis.X ? new Point3(p.X, -p.Y, zz - p.Z) : new Point3(-p.X, p.Y, zz - p.Z);
    }

    /// <summary>
    /// The stock of an operation (of its part, else of the machining options) in the coordinates of its toolpath: turned
    /// over with the part for the back face, so that its surface is the side that then lies on top.
    /// </summary>
    public static Stock StockOf(CadDocument doc, MachineOp op)
    {
        var part = doc.Parts.FirstOrDefault(p => p.Operations.Contains(op));
        var stock = part is { Stock.IsEmpty: false } ? part.Stock : doc.Machining.Stock;
        // On a rotary axis the stock is a bar round the axis, whatever side of the model is cut.
        if (stock.IsEmpty || op.RotaryIndex.Value || part is { Rotary.Wrap: true } || BackFaceOf(doc, op) is not { } side) return stock;
        Point3 a = TurnOver(side, stock.PMin), b = TurnOver(side, stock.PMax);
        var turned = stock.Clone();
        turned.PMin = new Point3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
        turned.PMax = new Point3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
        return turned;
    }

    /// <summary>
    /// The Boundary Margin with which the bounding box of the surfaces covers what Boundary Method Stock with the margin of
    /// the operation does: for CamBam, which knows no stock boundary.
    /// </summary>
    public static double BoundingBoxMargin(CadDocument doc, Profile3DOp op)
    {
        var margin = op.BoundaryMargin.Value;
        var stock = StockOf(doc, op);
        var side = op.TurnedOver ? op : null;
        var points = op.PrimitiveIds.Select(doc.FindEntity).OfType<SurfaceEntity>()
            .SelectMany(s => s.WorldVertices()).Select(p => TurnOver(side, op.MOPTransform.Value.Transform(p))).ToList();
        if (stock.IsEmpty || points.Count == 0) return margin;
        var box = BoundingBox.FromPoints(points);
        var beyond = new[] { box.Min.X - stock.PMin.X, box.Min.Y - stock.PMin.Y, stock.PMax.X - box.Max.X, stock.PMax.Y - box.Max.Y }.Max();
        return Math.Round(Math.Max(0, beyond) + op.EffectiveToolDiameter(doc) / 2 + margin, 4);
    }
}
