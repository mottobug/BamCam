using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cad;

/// <summary>
/// Edit ▸ Polyline ▸ Repair: mends what imports leave broken. In a polyline it takes out repeated points and pieces drawn
/// twice (also along curves), and closes a small gap between its ends; of the objects it finds the leftovers: open pieces
/// that are tiny or lie on another object. What is not clear without guessing is only reported.
/// </summary>
public static class PolylineRepair
{
    /// <summary>Points nearer to each other than this are one point.</summary>
    private const double SamePoint = 1e-4;

    /// <summary>An open piece shorter than this many tolerances is a leftover.</summary>
    public const double LeftoverLength = 5;

    /// <param name="Path">The mended path (the one given when nothing was changed).</param>
    /// <param name="Repeats">Repeated points taken out.</param>
    /// <param name="Doubled">Pieces drawn twice taken out.</param>
    /// <param name="ClosedGap">The path was open and is closed now.</param>
    /// <param name="Gap">Distance between the ends of a path that is still open, else 0.</param>
    /// <param name="Crossings">Places where the mended path crosses itself.</param>
    public sealed record Result(Path2 Path, int Repeats, int Doubled, bool ClosedGap, double Gap, int Crossings)
    {
        public bool Changed => Repeats > 0 || Doubled > 0 || ClosedGap;
    }

    /// <summary>Whether the path lies in one plane of constant Z: only such ones are mended (a helix runs over itself on purpose).</summary>
    public static bool IsFlat(Path2 path) => path.Count == 0 || path.Vertices.Max(v => v.Point.Z) - path.Vertices.Min(v => v.Point.Z) < SamePoint;

    public static Result Repair(Path2 path, double tolerance)
    {
        var v = path.Vertices.ToList();
        var closed = path.Closed;
        var repeats = RemoveRepeats(v, closed);
        var doubled = 0;
        while (v.Count > 2 && RemoveTurn(v, closed, tolerance))
        {
            doubled++;
            RemoveRepeats(v, closed); // the seam, no fault of the drawing
        }
        if (!closed && RemoveOverrun(v, tolerance)) doubled++;

        var length = new Path2(v, false).Length;
        var gap = closed || v.Count < 2 ? 0 : Point2.Distance(v[0].XY, v[^1].XY);
        var close = !closed && v.Count > 2 && gap <= tolerance && length > 10 * tolerance;
        if (close)
        {
            closed = true;
            gap = 0;
            RemoveRepeats(v, closed);
        }
        var changed = repeats > 0 || doubled > 0 || close;
        var result = changed ? new Path2(v, closed) : path;
        var crossings = Crossings(result, tolerance);
        return new Result(result, repeats, doubled, close, gap, crossings);
    }

    private static int RemoveRepeats(List<Vertex> v, bool closed)
    {
        var removed = 0;
        for (var i = v.Count - 1; i > 0; i--)
            if (Point2.Distance(v[i].XY, v[i - 1].XY) <= SamePoint)
            {
                // The later one knows the segment that goes on from here.
                v.RemoveAt(i - 1);
                removed++;
            }
        if (closed && v.Count > 2 && Point2.Distance(v[0].XY, v[^1].XY) <= SamePoint)
        {
            v.RemoveAt(v.Count - 1);
            removed++;
        }
        return removed;
    }

    /// <summary>
    /// Finds a point where the path turns back and runs over itself, and takes one of the two layers out: the whole
    /// beginning or end of an open path when it lies on the rest, else the spike out and back.
    /// </summary>
    private static bool RemoveTurn(List<Vertex> v, bool closed, double tolerance)
    {
        var n = v.Count;
        for (var i = closed ? 0 : 1; i < (closed ? n : n - 1); i++)
        {
            var (before, here, next) = (v[(i - 1 + n) % n], v[i], v[(i + 1) % n]);
            // The path turns in a point, or by a tiny step to the side: then the step is left out.
            var step = false;
            if (!TurnsBack(before, here, here, next))
            {
                if (n < 4 || !closed && i + 2 >= n || Point2.Distance(here.XY, next.XY) > tolerance) continue;
                step = TurnsBack(before, here, next, v[(i + 2) % n]);
                if (!step) continue;
            }
            // A closed path is turned so that the point lies in the middle of the list.
            var shift = closed ? (i - n / 2 + n) % n : 0;
            var w = closed ? [.. v.Skip(shift), .. v.Take(shift)] : v;
            var at = closed ? n / 2 : i;
            if (step) w = [.. w.Take(at), .. w.Skip(at + 1)];
            if (Unfold(w, at, closed, tolerance) is not { } mended) continue;
            v.Clear();
            v.AddRange(mended);
            return true;
        }
        return false;
    }

    /// <summary>The direction changes by more than 120° from the segment a-b to the segment c-d.</summary>
    private static bool TurnsBack(Vertex a, Vertex b, Vertex c, Vertex d)
    {
        // A bulge b turns the direction at each end of its chord by 2 atan(b).
        var into = (b.XY - a.XY).Angle + 2 * Math.Atan(a.Bulge);
        var outOf = (d.XY - c.XY).Angle - 2 * Math.Atan(c.Bulge);
        return Math.Cos(outOf - into) < -0.5;
    }

    private static List<Vertex>? Unfold(List<Vertex> v, int at, bool closed, double tolerance)
    {
        var before = Side(v.Take(at + 1).Reverse(), reversed: true);
        var after = Side(v.Skip(at), reversed: false);
        if (!closed)
        {
            // The whole beginning (or end) on the rest: it goes. Its thickness must be small against its length, so that a
            // short leg of a sharp corner is not taken for one drawn twice.
            var startLies = LiesOn(before, after, tolerance);
            var endLies = LiesOn(after, before, tolerance);
            if (startLies && (!endLies || before.Length <= after.Length)) return v.Skip(at).ToList();
            if (endLies) return Ended(v.Take(at + 1).ToList());
        }
        // A spike: out and back as far as both run together. Both sides are walked from the turn; the one that is behind goes
        // on to its next point, which must lie on the other side.
        int a = at, b = at;
        double lengthA = 0, lengthB = 0, widest = 0;
        while (a > 0 && b < v.Count - 1)
        {
            var nextA = lengthA + SegmentAt(v, a - 1).Length;
            var nextB = lengthB + SegmentAt(v, b).Length;
            var off = nextA <= nextB
                ? Away(SegmentAt(v, a - 1), v, at, b + 1)
                : Away(SegmentAt(v, b), v, a - 1, at);
            if (off > tolerance) break;
            var reached = Math.Max(Math.Max(lengthA, lengthB), Math.Min(nextA, nextB));
            // Two sides that part steadily are a sharp corner, not a line drawn twice.
            if (reached < 30 * Math.Max(widest, off)) break;
            widest = Math.Max(widest, off);
            if (nextA <= nextB) (a, lengthA) = (a - 1, nextA);
            else (b, lengthB) = (b + 1, nextB);
        }
        var length = Math.Max(lengthA, lengthB);
        if (length <= SamePoint) return null;
        List<Vertex> result;
        if (lengthA >= lengthB)
        {
            // Up to the point reached, and on from there on what is left of the other side.
            var rest = after.Between(length, after.Length).Vertices;
            if (rest.Count == 0) return null;
            result = [.. v.Take(a), rest[0] with { Point = v[a].Point }, .. rest.Skip(1)];
        }
        else
        {
            var rest = new Path2(v.Take(at + 1), false).Between(0, before.Length - length).Vertices;
            if (rest.Count == 0) return null;
            result = [.. rest.Take(rest.Count - 1), .. v.Skip(b)];
        }
        // The last point carries the bulge of the closing segment.
        result[^1] = result[^1] with { Bulge = v[^1].Bulge };
        return result.Count >= (closed ? 3 : 2) ? result : null;
    }

    /// <summary>How far the segment is at most from the points <paramref name="from"/> to <paramref name="to"/> of the path.</summary>
    private static double Away(Segment s, List<Vertex> v, int from, int to)
    {
        var other = new Path2(v.Skip(from).Take(to - from + 1), false);
        return Samples(s).Max(other.DistanceTo);
    }

    private static Path2 Side(IEnumerable<Vertex> vertices, bool reversed)
    {
        var list = vertices.ToList();
        if (!reversed) return new Path2(list, false);
        // Walked the other way: the bulge of a segment stands at its other end, with the other sign.
        var result = new List<Vertex>();
        for (var i = 0; i < list.Count; i++) result.Add(new Vertex(list[i].Point, i + 1 < list.Count ? -list[i + 1].Bulge : 0));
        return new Path2(result, false);
    }

    private static List<Vertex> Ended(List<Vertex> v)
    {
        v[^1] = v[^1] with { Bulge = 0 };
        return v;
    }

    private static Segment SegmentAt(List<Vertex> v, int i) => new(v[i].Point, v[i + 1].Point, v[i].Bulge);

    /// <summary>Both start at the same point: whether all of <paramref name="piece"/> lies on the beginning of the other.</summary>
    private static bool LiesOn(Path2 piece, Path2 other, double tolerance)
    {
        var length = piece.Length;
        if (length <= SamePoint) return true;
        var along = other.Between(0, length * 1.5 + tolerance);
        if (along.Count < 2) return false;
        var off = piece.Segments().SelectMany(Samples).Max(along.DistanceTo);
        return off <= tolerance && length >= 5 * off;
    }

    /// <summary>
    /// An open path that runs on past its start, over its own beginning in the same direction: the end is taken off as far
    /// as it lies on the beginning, so that its ends meet.
    /// </summary>
    private static bool RemoveOverrun(List<Vertex> v, double tolerance)
    {
        var path = new Path2(v, false);
        var total = path.Length;
        if (v.Count < 4 || total <= 10 * tolerance) return false;
        // Where the path comes past its start again, last.
        var start = v[0].XY;
        double at = 0;
        double? again = null;
        foreach (var s in path.Segments())
        {
            var one = new Path2([new Vertex(s.Start, s.Bulge), new Vertex(s.End)], false);
            if (at > total / 2 && one.DistanceTo(start) <= tolerance)
            {
                // The nearest place on the segment, by halves (an arc or a line comes near only once).
                double from = 0, to = s.Length;
                for (var k = 0; k < 40; k++)
                {
                    double p = from + (to - from) / 3, q = to - (to - from) / 3;
                    if (Point2.Distance(PointOn(one, p), start) < Point2.Distance(PointOn(one, q), start)) to = q;
                    else from = p;
                }
                again = at + (from + to) / 2;
                break;
            }
            at += s.Length;
        }
        if (again is not { } back || total - back <= tolerance) return false;
        var tail = path.Between(back, total);
        var head = path.Between(0, (total - back) * 1.5 + tolerance);
        if (tail.Count < 2 || head.Count < 2 || tail.Segments().SelectMany(Samples).Max(head.DistanceTo) > tolerance) return false;
        var kept = path.Between(0, back).Vertices;
        if (kept.Count < 3) return false;
        v.Clear();
        v.AddRange(Ended(kept));
        return true;
    }

    private static Point2 PointOn(Path2 one, double length)
    {
        var part = one.Between(0, length);
        return part.Count < 2 ? one.StartPoint.XY : part.EndPoint.XY;
    }

    /// <summary>Points along a segment, its ends included.</summary>
    private static IEnumerable<Point2> Samples(Segment s)
    {
        const int steps = 8;
        if (!s.IsArc)
        {
            for (var i = 0; i <= steps; i++) yield return s.Start.XY + (s.End.XY - s.Start.XY) * ((double)i / steps);
            yield break;
        }
        foreach (var p in new Path2([new Vertex(s.Start, s.Bulge), new Vertex(s.End)], false).Flatten(1e-3)) yield return p;
    }

    /// <summary>
    /// The leftovers among the objects: open lines, arcs and polylines that are tiny, or that lie wholly on a longer object
    /// of the same layer (of two alike the later one). The objects as they are after the repair.
    /// </summary>
    public static List<Entity> Leftovers(IReadOnlyList<Entity> entities, double tolerance)
    {
        var paths = entities.Select(e => (Entity: e, Paths: e.ToPaths().Where(p => p.SegmentCount > 0 && IsFlat(p)).ToList())).ToList();
        var result = new List<Entity>();
        for (var i = 0; i < paths.Count; i++)
        {
            var (entity, own) = paths[i];
            if (entity is not (PolylineEntity or LineEntity or ArcEntity or SplineEntity) || own.Count != 1 || own[0].Closed) continue;
            var piece = own[0];
            var length = piece.Length;
            if (length < LeftoverLength * tolerance)
            {
                result.Add(entity);
                continue;
            }
            var box = piece.Bounds();
            for (var j = 0; j < paths.Count; j++)
            {
                if (j == i || paths[j].Entity.Layer != entity.Layer || result.Contains(paths[j].Entity)) continue;
                var on = paths[j].Paths.Any(o =>
                {
                    var l = o.Length;
                    if (l < length - tolerance || Math.Abs(l - length) <= tolerance && !o.Closed && j > i) return false;
                    var b = o.Bounds();
                    if (box.Min.X < b.Min.X - tolerance || box.Max.X > b.Max.X + tolerance || box.Min.Y < b.Min.Y - tolerance ||
                        box.Max.Y > b.Max.Y + tolerance || Math.Abs(box.Min.Z - b.Min.Z) > tolerance) return false;
                    return piece.Segments().SelectMany(Samples).All(p => o.DistanceTo(p) <= tolerance);
                });
                if (!on) continue;
                result.Add(entity);
                break;
            }
        }
        return result;
    }

    /// <summary>Places where the path crosses itself (segments next to each other do not count).</summary>
    private static int Crossings(Path2 path, double tolerance)
    {
        var n = path.SegmentCount;
        var all = path.Segments().Select((s, i) => (S: s, I: i, B: new Path2([new Vertex(s.Start, s.Bulge), new Vertex(s.End)], false).Bounds()))
            .OrderBy(x => x.B.Min.X).ToList();
        var found = new List<Point2>();
        for (var i = 0; i < all.Count; i++)
        for (var j = i + 1; j < all.Count && all[j].B.Min.X <= all[i].B.Max.X; j++)
        {
            var apart = Math.Abs(all[i].I - all[j].I);
            if (apart <= 1 || path.Closed && apart == n - 1) continue;
            if (all[j].B.Min.Y > all[i].B.Max.Y || all[j].B.Max.Y < all[i].B.Min.Y) continue;
            foreach (var p in ObjectSnap.Intersections(all[i].S, all[j].S))
                if (!found.Any(f => Point2.Distance(f, p) <= tolerance)) found.Add(p);
        }
        return found.Count;
    }

    /// <param name="Mended">The polylines changed, with what was done.</param>
    /// <param name="Leftovers">The objects taken out of the drawing.</param>
    /// <param name="Kept">Leftovers that stay, as an operation would have no object left without them.</param>
    /// <param name="Open">Polylines still open, with the distance between their ends.</param>
    /// <param name="Crossing">Polylines that cross themselves, with the number of places.</param>
    /// <param name="Skipped">Polylines that change their height; they stay as they are.</param>
    public sealed record Report(List<(PolylineEntity Polyline, Result Result)> Mended, List<Entity> Leftovers, List<Entity> Kept,
        List<(Entity Entity, double Gap)> Open, List<(Entity Entity, int Places)> Crossing, List<Entity> Skipped)
    {
        public bool Changes => Mended.Count > 0 || Leftovers.Count > 0;

        /// <summary>Changes the drawing; the ids of the leftovers go from the operations as well.</summary>
        public void Apply(CadDocument doc)
        {
            foreach (var (polyline, result) in Mended) Write(polyline, result.Path);
            foreach (var e in Leftovers) doc.RemoveEntity(e);
            var gone = Leftovers.Select(e => e.Id).ToHashSet();
            foreach (var op in doc.Parts.SelectMany(p => p.Operations)) {
                op.PrimitiveIds.RemoveAll(gone.Contains);
                op.Contours.RemoveAll(c => gone.Contains(c.Entity));
            }
        }
    }

    private static void Write(PolylineEntity polyline, Path2 path)
    {
        polyline.Points.Clear();
        polyline.Points.AddRange(path.Vertices);
        polyline.Closed = path.Closed;
        polyline.Transform = Matrix4.Identity; // the path is where the polyline was drawn
    }

    /// <summary>Looks through the objects; nothing is changed before <see cref="Report.Apply"/>.</summary>
    public static Report Find(CadDocument doc, IReadOnlyList<Entity> entities, double tolerance)
    {
        var report = new Report([], [], [], [], [], []);
        var after = new List<(Entity Entity, Entity Now)>();
        var results = new Dictionary<Entity, Result>();
        foreach (var e in entities)
        {
            var now = e;
            if (e is PolylineEntity p && p.Points.Count > 1)
            {
                var path = p.ToPaths().First();
                if (IsFlat(path))
                {
                    var result = Repair(path, tolerance);
                    results[e] = result;
                    if (result.Changed)
                    {
                        now = p.CloneEntity();
                        now.Layer = p.Layer;
                        Write((PolylineEntity)now, result.Path);
                    }
                }
                else report.Skipped.Add(e);
            }
            after.Add((e, now));
        }
        var leftovers = Leftovers([.. after.Select(x => x.Now)], tolerance).ToHashSet();
        // Two lines on each other may be meant so: one an operation has nothing but stays.
        var gone = after.Where(x => leftovers.Contains(x.Now)).Select(x => x.Entity.Id).ToHashSet();
        var needed = doc.Parts.SelectMany(p => p.Operations).Where(op => op.PrimitiveIds.Count > 0 && op.PrimitiveIds.All(gone.Contains))
            .SelectMany(op => op.PrimitiveIds).ToHashSet();
        foreach (var (e, now) in after)
        {
            if (leftovers.Contains(now))
            {
                (needed.Contains(e.Id) ? report.Kept : report.Leftovers).Add(e);
                continue;
            }
            if (!results.TryGetValue(e, out var r)) continue;
            if (r.Changed) report.Mended.Add(((PolylineEntity)e, r));
            if (!r.Path.Closed) report.Open.Add((e, r.Gap));
            if (r.Crossings > 0) report.Crossing.Add((e, r.Crossings));
        }
        return report;
    }
}
