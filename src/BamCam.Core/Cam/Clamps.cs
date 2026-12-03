using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>
/// The clamps that hold the stock: the closed outlines on layers marked as clamps (<see cref="Layer.IsClamp"/>), with
/// the Z of their top. Rapid moves that would pass over them lower than that go up above them first
/// (<see cref="RaiseRapids"/>); cuts into them are reported (<see cref="CheckCuts"/>).
/// </summary>
public sealed class Clamps
{
    /// <summary>A clamp: its outline grown by the margin (flattened), the Z of its top and its layer.</summary>
    public sealed record Region(List<Point2> Outline, double Top, string Layer);

    public IReadOnlyList<Region> Regions { get; }

    private Clamps(List<Region> regions) => Regions = regions;

    /// <summary>
    /// The clamps of a drawing with their outlines grown by <paramref name="margin"/> (the tool radius and some
    /// room); null when no layer is marked as clamps or none has a closed outline.
    /// </summary>
    public static Clamps? Of(CadDocument doc, double margin)
    {
        var regions = new List<Region>();
        foreach (var layer in doc.Layers.Where(l => l.IsClamp))
        {
            var closed = layer.Entities.SelectMany(e => e.ToPaths()).Where(p => p.Closed && p.Count >= 2).ToList();
            if (closed.Count == 0) continue;
            var grown = margin > 0 ? Polygons.Offset(closed, margin, JoinStyle.Round) : Polygons.Union(closed);
            regions.AddRange(grown.Select(p => new Region(p.Flatten(0.05), layer.ClampHeight, layer.Name)));
        }
        return regions.Count == 0 ? null : new Clamps(regions);
    }

    /// <summary>The highest top of the clamps the straight move from a to b passes over (in XY), or null.</summary>
    public double? Over(Point2 a, Point2 b)
    {
        double? top = null;
        foreach (var r in Regions)
            if (Crosses(r.Outline, a, b) && (top is not { } t || r.Top > t)) top = r.Top;
        return top;
    }

    /// <summary>The clamps the move from a to b passes over below the given height (for the message).</summary>
    private IEnumerable<Region> Hit(Point2 a, Point2 b, double z) =>
        Regions.Where(r => z < r.Top - 1e-9 && Crosses(r.Outline, a, b));

    private static bool Crosses(List<Point2> polygon, Point2 a, Point2 b)
    {
        if (Inside(polygon, a) || Inside(polygon, b)) return true;
        var n = polygon.Count;
        for (var i = 0; i < n; i++)
            if (SegmentsCross(a, b, polygon[i], polygon[(i + 1) % n])) return true;
        return false;
    }

    private static bool Inside(List<Point2> polygon, Point2 p)
    {
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var a = polygon[i];
            var b = polygon[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    private static bool SegmentsCross(Point2 a, Point2 b, Point2 c, Point2 d)
    {
        static double Cross(Point2 o, Point2 p, Point2 q) => (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
        var d1 = Cross(c, d, a);
        var d2 = Cross(c, d, b);
        var d3 = Cross(a, b, c);
        var d4 = Cross(a, b, d);
        return (d1 > 0) != (d2 > 0) && (d3 > 0) != (d4 > 0);
    }

    /// <summary>
    /// Rapid moves of a toolpath that would pass over a clamp lower than its top plus <paramref name="safety"/>: the
    /// tool goes up to that height at the start, across, and then on as the move went (down to where it was going).
    /// <paramref name="from"/> is where the tool is before the first move, if known.
    /// </summary>
    public void RaiseRapids(Toolpath tp, double safety, Point3? from = null)
    {
        var pos = from ?? tp.StartPosition;
        var result = new List<Move>(tp.Moves.Count);
        foreach (var m in tp.Moves)
        {
            if (m.Kind == MoveKind.Rapid && pos is { } p && Over(p.XY, m.To.XY) is { } top && Math.Min(p.Z, m.To.Z) < top + safety - 1e-9)
            {
                var safe = top + safety;
                if (p.Z < safe - 1e-9) result.Add(Move.Rapid(p.XY.ToPoint3(safe)));
                result.Add(Move.Rapid(m.To.XY.ToPoint3(safe)));
                if (Math.Abs(m.To.Z - safe) > 1e-9) result.Add(m);
            }
            else result.Add(m);
            if (m.IsMotion) pos = m.To;
        }
        tp.Moves.Clear();
        tp.Moves.AddRange(result);
    }

    /// <summary>Warnings for cuts of a toolpath into a clamp (below its top), one per clamp layer.</summary>
    public IEnumerable<string> CheckCuts(Toolpath tp, string operation)
    {
        var pos = tp.StartPosition;
        var layers = new HashSet<string>();
        foreach (var m in tp.Moves)
        {
            if (m.Kind is MoveKind.Feed or MoveKind.ArcCW or MoveKind.ArcCCW && pos is { } p)
                foreach (var r in Hit(p.XY, m.To.XY, Math.Min(p.Z, m.To.Z)))
                    layers.Add(r.Layer);
            if (m.IsMotion) pos = m.To;
        }
        return layers.Select(l => Tr.F("{0}: the toolpath cuts into the clamps on layer {1}.", operation, l));
    }
}
