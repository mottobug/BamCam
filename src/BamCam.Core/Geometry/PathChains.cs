namespace BamCam.Core.Geometry;

/// <summary>Open pieces whose ends meet, joined into chains (lines, arcs and splines in a row as one path).</summary>
public static class PathChains
{
    /// <summary>
    /// Joins the open <paramref name="pieces"/> whose ends lie within <paramref name="tolerance"/> (in XY). Each chain
    /// starts from the first piece not yet used and keeps its direction (pieces are turned round to fit); it closes when
    /// its ends meet, and a closed chain takes nothing more, so that outlines touching at a point stay apart. Where more
    /// than two ends meet, the chain goes on with the first piece in the list. Returns each chain with the indices of
    /// its pieces, the first one first; a piece that meets no other comes back as it is.
    /// </summary>
    public static List<(Path2 Path, List<int> Pieces)> Join(IReadOnlyList<Path2> pieces, double tolerance)
    {
        var open = Enumerable.Range(0, pieces.Count).ToList();
        var chains = new List<(Path2, List<int>)>();
        while (open.Count > 0)
        {
            var first = open[0];
            open.RemoveAt(0);
            var chain = pieces[first];
            var used = new List<int> { first };
            var grew = true;
            while (grew)
            {
                grew = false;
                if (used.Count > 1 && Near(chain.StartPoint, chain.EndPoint, tolerance)) break;
                for (var i = 0; i < open.Count; i++)
                {
                    var o = pieces[open[i]];
                    Path2? merged = null;
                    if (Near(chain.EndPoint, o.StartPoint, tolerance)) merged = Concat(chain, o);
                    else if (Near(chain.EndPoint, o.EndPoint, tolerance)) merged = Concat(chain, o.Reversed());
                    else if (Near(chain.StartPoint, o.EndPoint, tolerance)) merged = Concat(o, chain);
                    else if (Near(chain.StartPoint, o.StartPoint, tolerance)) merged = Concat(o.Reversed(), chain);
                    if (merged == null) continue;
                    chain = merged;
                    used.Add(open[i]);
                    open.RemoveAt(i);
                    grew = true;
                    break;
                }
            }
            if (used.Count > 1 && chain.SegmentCount > 1 && Near(chain.StartPoint, chain.EndPoint, tolerance))
            {
                chain.Vertices.RemoveAt(chain.Count - 1);
                chain.Closed = true;
            }
            chains.Add((chain, used));
        }
        return chains;
    }

    private static bool Near(Point3 a, Point3 b, double tolerance) => Point2.Distance(a.XY, b.XY) <= tolerance;

    private static Path2 Concat(Path2 a, Path2 b)
    {
        var v = new List<Vertex>(a.Vertices);
        // The end vertex of a carries no outgoing bulge: b's first vertex (with b's first bulge) takes its place.
        v[^1] = b.Vertices[0] with { Point = v[^1].Point };
        v.AddRange(b.Vertices.Skip(1));
        return new Path2(v, false);
    }
}
