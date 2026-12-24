using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Core.Cad;

/// <summary>
/// Joins the lines, arcs, splines and open polylines of a drawing whose ends meet into outlines (Edit ▸ Join, and by
/// itself when a DXF file is read). Only what is certain: ends on the same layer and at the same height; where more than
/// two ends meet the way is not clear, so the outlines end there (but an outline going straight on is not cut by a third
/// piece that abuts). Everything else (circles, closed outlines, texts)
/// stays as it is.
/// </summary>
public sealed class OutlineJoin
{
    /// <summary>An outline and the objects it is made of, the first one first (it gives direction, place, id and note).</summary>
    private readonly record struct Outline(PolylineEntity Entity, List<Entity> Pieces);

    private readonly List<Outline> _outlines = [];

    /// <summary>Objects that become part of an outline.</summary>
    public int Pieces => _outlines.Sum(o => o.Pieces.Count);
    public int Outlines => _outlines.Count;
    public int Closed => _outlines.Count(o => o.Entity.Closed);
    public int Open => Outlines - Closed;

    /// <summary>Places where more than two ends meet: left apart.</summary>
    public int Junctions { get; private set; }

    /// <summary>Objects lying exactly on another one: left out and kept.</summary>
    public int Doubled { get; private set; }

    /// <summary>The new outlines.</summary>
    public IEnumerable<Entity> Created => _outlines.Select(o => o.Entity);

    /// <summary>Finds what can be joined; the drawing changes only with <see cref="Apply"/>.</summary>
    public static OutlineJoin Find(IEnumerable<Entity> entities, double tolerance)
    {
        var result = new OutlineJoin();
        tolerance = Math.Max(tolerance, 1e-6);
        foreach (var layer in entities.Where(e => e.Layer != null).GroupBy(e => e.Layer!)) result.FindOn(layer, tolerance);
        return result;
    }

    private void FindOn(IEnumerable<Entity> entities, double tolerance)
    {
        var pieces = new List<(Entity Entity, Path2 Path)>();
        foreach (var e in entities)
        {
            if (e is not (LineEntity or ArcEntity or PolylineEntity or SplineEntity)) continue;
            var paths = e.ToPaths().Take(2).ToList();
            if (paths.Count != 1 || paths[0].Closed || paths[0].Count < 2) continue;
            // Nothing to go on from: a speck, or an arc of a whole turn.
            if (paths[0].Length <= tolerance || paths[0].SegmentCount < 2 && Near(paths[0].StartPoint, paths[0].EndPoint, tolerance)) continue;
            pieces.Add((e, paths[0]));
        }

        // The ends in cells as large as the tolerance: 2i is the start of piece i, 2i + 1 its end.
        Point3 At(int end) => end % 2 == 0 ? pieces[end / 2].Path.StartPoint : pieces[end / 2].Path.EndPoint;
        (long, long, long) Cell(Point3 p) => ((long)Math.Floor(p.X / tolerance), (long)Math.Floor(p.Y / tolerance), (long)Math.Floor(p.Z / tolerance));
        var cells = new Dictionary<(long, long, long), List<int>>();
        IEnumerable<int> Meeting(int end)
        {
            var at = At(end);
            var (x, y, z) = Cell(at);
            for (var i = -1; i <= 1; i++)
            for (var j = -1; j <= 1; j++)
            for (var k = -1; k <= 1; k++)
                if (cells.TryGetValue((x + i, y + j, z + k), out var list))
                    foreach (var other in list)
                        if (other != end && Near(at, At(other), tolerance)) yield return other;
        }

        var used = new bool[pieces.Count];
        for (var i = 0; i < pieces.Count; i++)
        {
            // The same line drawn twice would make a junction of each of its ends.
            var path = pieces[i].Path;
            if (Twin(i, path))
            {
                used[i] = true;
                Doubled++;
                continue;
            }
            foreach (var end in Ends(i))
            {
                var cell = Cell(At(end));
                if (!cells.TryGetValue(cell, out var list)) cells[cell] = list = [];
                list.Add(end);
            }
        }

        bool Twin(int i, Path2 path) => Meeting(2 * i).Any(end =>
            pieces[end / 2].Path is var other && other.Count == path.Count &&
            Same(path, end % 2 == 0 ? other : other.Reversed(), tolerance));

        // An end goes on only where exactly one other end is.
        var next = new int[pieces.Count * 2];
        Array.Fill(next, -1);
        var junction = new bool[next.Length];
        for (var end = 0; end < next.Length; end++)
        {
            if (used[end / 2]) continue;
            if (junction[end]) continue;
            var others = Meeting(end).Take(3).ToList();
            if (others.Count == 1) next[end] = others[0];
            else if (others.Count > 1)
            {
                foreach (var other in Meeting(end)) junction[other] = true;
                if (others.Count == 2 && others.All(o => Meeting(o).Take(3).Count() == 2) && Through(end, others[0], others[1]) is var (a, b))
                    (next[a], next[b]) = (b, a);
                else Junctions++;
            }
        }

        // Three ends, two of them running straight into each other: the third only abuts there (a dividing line, the arc of
        // a counterbore at the edge of a slot), so the way is clear.
        (int A, int B)? Through(int a, int b, int c)
        {
            var straight = new[] { (a, b), (a, c), (b, c) }.Where(p => p.Item1 / 2 != p.Item2 / 2 &&
                Heading(p.Item1) is { } one && Heading(p.Item2) is { } two && Math.Cos(one - two) < -Math.Cos(0.5 * Math.PI / 180)).ToList();
            return straight.Count == 1 ? straight[0] : null;
        }

        // The direction in which a piece leaves its end.
        double? Heading(int end)
        {
            var v = pieces[end / 2].Path.Vertices;
            var (from, to) = end % 2 == 0 ? (v[0], v[1]) : (v[^2], v[^1]);
            var chord = to.Point.XY - from.Point.XY;
            if (chord.Length < 1e-9) return null;
            var angle = Math.Atan2(chord.Y, chord.X);
            var half = 2 * Math.Atan(from.Bulge);
            return end % 2 == 0 ? angle - half : angle + half + Math.PI;
        }

        for (var end = 0; end < next.Length; end++)
            if (next[end] >= 0 && next[next[end]] != end) next[end] = -1;

        for (var i = 0; i < pieces.Count; i++)
        {
            if (used[i]) continue;
            used[i] = true;
            var chain = new LinkedList<int>(); // the end each piece is entered at
            chain.AddLast(2 * i);
            var closed = false;
            for (var end = next[2 * i + 1]; end >= 0; end = next[end ^ 1])
            {
                if (end == 2 * i)
                {
                    closed = true;
                    break;
                }
                used[end / 2] = true;
                chain.AddLast(end);
            }
            if (!closed)
                for (var end = next[2 * i]; end >= 0; end = next[end ^ 1])
                {
                    used[end / 2] = true;
                    chain.AddFirst(end ^ 1);
                }
            if (chain.Count == 1 && !closed) continue;

            var vertices = new List<Vertex>();
            foreach (var start in chain)
            {
                var path = start % 2 == 0 ? pieces[start / 2].Path : pieces[start / 2].Path.Reversed();
                if (vertices.Count == 0) vertices.AddRange(path.Vertices);
                else
                {
                    // The last vertex carries no outgoing bulge: the first one of the next piece (with its bulge) takes its place.
                    vertices[^1] = path.Vertices[0] with { Point = vertices[^1].Point };
                    vertices.AddRange(path.Vertices.Skip(1));
                }
            }
            if (closed) vertices.RemoveAt(vertices.Count - 1);
            var first = pieces[i].Entity;
            _outlines.Add(new Outline(new PolylineEntity(new Path2(vertices, closed)) { Id = first.Id, Tag = first.Tag },
                [first, .. chain.Where(c => c / 2 != i).Select(c => pieces[c / 2].Entity)]));
        }

        static IEnumerable<int> Ends(int i) => [2 * i, 2 * i + 1];
    }

    private static bool Same(Path2 a, Path2 b, double tolerance)
    {
        for (var i = 0; i < a.Count; i++)
            if (!Near(a.Vertices[i].Point, b.Vertices[i].Point, tolerance) || i < a.Count - 1 && Math.Abs(a.Vertices[i].Bulge - b.Vertices[i].Bulge) > 1e-4) return false;
        return true;
    }

    private static bool Near(Point3 a, Point3 b, double tolerance)
    {
        var (x, y, z) = (a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        return x * x + y * y + z * z <= tolerance * tolerance * (1 + 1e-9);
    }

    /// <summary>
    /// Puts each outline in the place of its first piece, with its id, and takes the others away. Operations on any of the
    /// pieces get the outline.
    /// </summary>
    public void Apply(CadDocument doc)
    {
        if (_outlines.Count == 0) return;
        var instead = new Dictionary<Entity, PolylineEntity?>();
        var ids = new Dictionary<int, int>();
        foreach (var (outline, pieces) in _outlines)
            foreach (var piece in pieces)
            {
                instead[piece] = piece == pieces[0] ? outline : null;
                ids[piece.Id] = outline.Id;
            }
        foreach (var layer in instead.Keys.Select(e => e.Layer!).Distinct().ToList())
        {
            var all = layer.Entities.ToList();
            layer.MutableEntities.Clear();
            foreach (var e in all)
            {
                var kept = e;
                if (instead.TryGetValue(e, out var outline))
                {
                    e.Layer = null;
                    if (outline == null) continue;
                    kept = outline;
                }
                kept.Layer = layer;
                layer.MutableEntities.Add(kept);
            }
        }
        foreach (var op in doc.Parts.SelectMany(p => p.Operations))
        {
            if (!op.PrimitiveIds.Any(ids.ContainsKey)) continue;
            var now = op.PrimitiveIds.Select(id => ids.GetValueOrDefault(id, id)).Distinct().ToList();
            op.PrimitiveIds.Clear();
            op.PrimitiveIds.AddRange(now);
        }
    }
}
