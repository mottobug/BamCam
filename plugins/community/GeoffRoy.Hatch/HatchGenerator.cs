// The hatch lines of a pattern inside closed boundaries.
//
// Every family of lines of the pattern is laid over the boundaries; each line is cut where it crosses a boundary and
// the pieces inside are kept by the even-odd rule: inside the outer outline, outside a hole, inside an island in the
// hole, and so on. Dashes and dots of the pattern are then cut out of the pieces. Every other line runs the opposite
// way, so that a machine engraving the hatch moves little between the lines.

using BamCam.Core.Geometry;

namespace Community.Hatch;

/// <summary>Placement of a pattern: scale and angle as the user sees them, plus the conversion to drawing units.</summary>
public readonly record struct HatchPlacement(double Scale, double AngleDegrees, Point2 Origin, double DrawingUnitMm)
{
    /// <summary>Factor from the values of <paramref name="pattern"/> to drawing units.</summary>
    public double Factor(HatchPattern pattern) => Scale * pattern.MmPerUnit / (DrawingUnitMm > 0 ? DrawingUnitMm : 1);
}

public static class HatchGenerator
{
    /// <summary>Most pieces (lines, dashes, dots) of one hatch; more are left out and reported.</summary>
    public const int MaxSegments = 200_000;

    /// <summary>
    /// The hatch lines (open two-point paths, drawing coordinates) of <paramref name="pattern"/> inside
    /// <paramref name="boundaries"/> (closed outlines as point lists; holes are simply further outlines).
    /// <paramref name="truncated"/> is true when the hatch would have more than <paramref name="maxSegments"/> pieces.
    /// </summary>
    public static List<Path2> Generate(HatchPattern pattern, IReadOnlyList<IReadOnlyList<Point2>> boundaries, HatchPlacement placement,
        out bool truncated, int maxSegments = MaxSegments)
    {
        truncated = false;
        var result = new List<Path2>();
        var s = placement.Factor(pattern);
        if (!(s > 0) || !double.IsFinite(s)) return result;

        // The edges of all outlines.
        var edges = new List<(Point2 A, Point2 B)>();
        foreach (var outline in boundaries)
        {
            if (outline.Count < 3) continue;
            for (var i = 0; i < outline.Count; i++) edges.Add((outline[i], outline[(i + 1) % outline.Count]));
        }
        if (edges.Count == 0) return result;
        // Distances this small count as 0, so that a line through a vertex or along an edge is treated the same at
        // every vertex (rounding would otherwise put one end of an edge on the line and the other just beside it).
        var epsilon = 1e-9 * Math.Max(1, edges.Max(e => Math.Max(Math.Abs(e.A.X), Math.Abs(e.A.Y))));

        var rotation = placement.AngleDegrees * Math.PI / 180;
        var crossings = new List<double>();
        foreach (var family in pattern.Lines)
        {
            var angle = family.Angle * Math.PI / 180 + rotation;
            var u = Point2.FromAngle(angle);               // along the lines
            var n = u.Perp;                                 // across the lines
            var origin = new Point2(family.OriginX * s, family.OriginY * s).Rotate(rotation, Point2.Zero) + placement.Origin;
            var spacing = family.DeltaY * s;                // distance between neighbouring lines
            var shift = family.DeltaX * s;                  // shift of the dashes from one line to the next
            if (Math.Abs(spacing) < 1e-12) continue;
            var step = u * shift + n * spacing;

            // Which lines cross the outlines at all.
            var originN = Point2.Dot(origin, n);
            double minN = double.MaxValue, maxN = double.MinValue;
            foreach (var (a, _) in edges)
            {
                var d = Point2.Dot(a, n);
                minN = Math.Min(minN, d);
                maxN = Math.Max(maxN, d);
            }
            var k1 = (minN - originN) / spacing;
            var k2 = (maxN - originN) / spacing;
            var kFirst = (long)Math.Ceiling(Math.Min(k1, k2));
            var kLast = (long)Math.Floor(Math.Max(k1, k2));
            if (kLast - kFirst > maxSegments)
            {
                truncated = true;
                kLast = kFirst + maxSegments;
            }

            // Dashes: lengths in drawing units, total length of one cycle; a dot becomes a very short dash.
            var dashes = family.Dashes.Select(d => d * s).ToArray();
            var cycle = dashes.Sum(x => Math.Abs(x));
            var dotLength = Math.Max(Math.Abs(spacing) * 0.02, 1e-4);

            for (var k = kFirst; k <= kLast; k++)
            {
                var p = origin + step * k;
                crossings.Clear();
                foreach (var (a, b) in edges)
                {
                    var da = Point2.Dot(a - p, n);
                    var db = Point2.Dot(b - p, n);
                    if (Math.Abs(da) < epsilon) da = 0;
                    if (Math.Abs(db) < epsilon) db = 0;
                    // Half-open test: a vertex exactly on the line counts on one side only, so that the pairs stay right.
                    if ((da > 0) == (db > 0)) continue;
                    var ta = Point2.Dot(a - p, u);
                    var tb = Point2.Dot(b - p, u);
                    crossings.Add(ta + (tb - ta) * (da / (da - db)));
                }
                if (crossings.Count < 2) continue;
                crossings.Sort();

                var pieces = new List<(double From, double To)>();
                for (var i = 0; i + 1 < crossings.Count; i += 2)
                {
                    var (t0, t1) = (crossings[i], crossings[i + 1]);
                    if (t1 - t0 < 1e-9) continue;
                    if (dashes.Length == 0 || cycle < 1e-12) pieces.Add((t0, t1));
                    else AddDashes(pieces, t0, t1, dashes, cycle, dotLength, maxSegments - result.Count);
                }

                // Every other line the other way round.
                var reverse = (k & 1) != 0;
                if (reverse) pieces.Reverse();
                foreach (var (from, to) in pieces)
                {
                    if (result.Count >= maxSegments)
                    {
                        truncated = true;
                        return result;
                    }
                    var start = p + u * (reverse ? to : from);
                    var end = p + u * (reverse ? from : to);
                    result.Add(Path2.FromPoints([start, end], closed: false));
                }
            }
        }
        return result;
    }

    /// <summary>The dashes (and dots) of one cycle repeated along t = 0 at the line's origin, cut to [t0, t1].</summary>
    private static void AddDashes(List<(double, double)> pieces, double t0, double t1, double[] dashes, double cycle, double dotLength, int room)
    {
        var first = Math.Floor(t0 / cycle);
        for (var m = first; m * cycle <= t1; m++)
        {
            var pos = m * cycle;
            foreach (var d in dashes)
            {
                var length = Math.Abs(d);
                if (d >= 0)
                {
                    var a = pos;
                    var b = d > 0 ? pos + length : pos + dotLength;
                    var from = Math.Max(a, t0);
                    var to = Math.Min(b, t1);
                    // A dot counts only when it starts inside; a dash when something of it is inside.
                    if (d == 0 ? a >= t0 && a < t1 - 1e-9 : to - from > 1e-9) pieces.Add((from, Math.Max(to, from + 1e-6)));
                    if (pieces.Count > room) return;
                }
                pos += length;
            }
        }
    }
}
