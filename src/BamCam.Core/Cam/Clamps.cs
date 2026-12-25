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

    /// <summary>
    /// The outlines of the clamps that stand higher than <paramref name="depth"/>, grown by <paramref name="margin"/>: where
    /// the centre of a tool going round them must not be.
    /// </summary>
    internal static List<Path2> KeepOut(CadDocument doc, double depth, double margin)
    {
        var closed = doc.Layers.Where(l => l.IsClamp && l.ClampHeight > depth + 1e-9)
            .SelectMany(l => l.Entities).SelectMany(e => e.ToPaths()).Where(p => p.Closed && p.Count >= 2).ToList();
        // One by one: an outline inside another is a clamp as well, not an opening in it.
        return closed.Count == 0 ? []
            : Polygons.Union(closed.SelectMany(p => Polygons.Offset([Polygons.EnsureOrientation(p, ccw: true)], margin, JoinStyle.Round, ToolpathGenerator.ChordTolerance)));
    }

    /// <summary>
    /// A closed path of the tool centre led round the clamps: an outside one goes out round them, an inside one stays inside
    /// and leaves them out (which can part it). Clamps it does not run through do not change it. Empty: all of it lies on
    /// clamps.
    /// </summary>
    internal static List<Loop> Around(Loop loop, IReadOnlyList<Path2> keepOut)
    {
        if (!loop.Closed || keepOut.Count == 0) return [loop];
        List<Point2> ring = [.. loop.Points, loop.Points[0]];
        if (Polygons.ClipOpen([ring], keepOut).Count == 0) return [loop];
        var own = Path2.FromPoints(loop.Points, true);
        // The part lies inside an outside path, so the clamps are added to it; an inside one loses them.
        var paths = loop.IsOutside ? Polygons.Union([Polygons.EnsureOrientation(own, ccw: true)], keepOut) : Polygons.Difference([own], keepOut);
        var ccw = loop.SignedArea() > 0;
        var result = new List<Loop>();
        foreach (var path in paths)
        {
            // Clamps that stand apart come out as paths of their own: only what runs along the path as it was is cut.
            var points = LoopTools.Clean(path.Flatten());
            if (points.Count < 3 || !points.Where((p, i) => own.DistanceTo((p + points[(i + 1) % points.Count]) / 2) < 1e-3).Any()) continue;
            // An opening between the part and a clamp is cut from its inside.
            var hole = path.IsClockwise;
            result.Add(new Loop
            {
                Points = points, SourceId = loop.SourceId, SourceOutline = loop.SourceOutline, Source = loop.Source, IsOutside = loop.IsOutside ^ hole,
                SnapSources = loop.SnapSources, SnapOffset = loop.SnapOffset,
            }.Oriented(ccw ^ hole).StartNearest(loop.Start));
        }
        return result;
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
        var layers = new HashSet<string>();
        // Arcs in short steps: the chord of an arc round the corner of a clamp would run through it.
        foreach (var (from, to, kind) in tp.DisplaySegments(0.05))
            if (kind != MoveKind.Rapid)
                foreach (var r in Hit(from.XY, to.XY, Math.Min(from.Z, to.Z)))
                    layers.Add(r.Layer);
        return layers.Select(l => Tr.F("{0}: the toolpath cuts into the clamps on layer {1}.", operation, l));
    }
}
