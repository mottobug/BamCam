using BamCam.Core.Geometry;

namespace BamCam.ShapeProperties;

/// <summary>
/// Area integrals of a plane shape, all taken about one reference point O (x, y measured from O):
/// A = ∫dA, Sx = ∫x dA, Sy = ∫y dA, Ixx = ∫y² dA, Iyy = ∫x² dA, Ixy = ∫xy dA.
/// </summary>
internal readonly record struct AreaIntegrals(double A, double Sx, double Sy, double Ixx, double Iyy, double Ixy)
{
    public static AreaIntegrals operator +(AreaIntegrals a, AreaIntegrals b) =>
        new(a.A + b.A, a.Sx + b.Sx, a.Sy + b.Sy, a.Ixx + b.Ixx, a.Iyy + b.Iyy, a.Ixy + b.Ixy);

    public static AreaIntegrals operator -(AreaIntegrals a, AreaIntegrals b) =>
        new(a.A - b.A, a.Sx - b.Sx, a.Sy - b.Sy, a.Ixx - b.Ixx, a.Iyy - b.Iyy, a.Ixy - b.Ixy);

    public static AreaIntegrals operator -(AreaIntegrals a) => new(-a.A, -a.Sx, -a.Sy, -a.Ixx, -a.Iyy, -a.Ixy);
}

/// <summary>Area, centroid and second moments of area of a plane shape (in the X,Y plane).</summary>
internal sealed class SectionProperties
{
    /// <summary>Area (holes taken off).</summary>
    public double Area { get; private init; }

    /// <summary>Centroid in drawing coordinates.</summary>
    public Point2 Centroid { get; private init; }

    /// <summary>Second moment of area about the axis parallel to X through the centroid, ∫(y − yc)² dA.</summary>
    public double Ixc { get; private init; }

    /// <summary>Second moment of area about the axis parallel to Y through the centroid, ∫(x − xc)² dA.</summary>
    public double Iyc { get; private init; }

    /// <summary>Product moment of area about the centroidal X and Y axes, ∫(x − xc)(y − yc) dA.</summary>
    public double Ixyc { get; private init; }

    /// <summary>
    /// The properties of the area inside <paramref name="outer"/> without the areas inside <paramref name="holes"/>.
    /// Each outline must be closed; its direction does not matter. The holes must lie inside the outer outline and
    /// not overlap each other (as in a region). Null when the area is zero.
    /// </summary>
    public static SectionProperties? Of(Path2 outer, IEnumerable<Path2> holes)
    {
        // Integrals about a point near the shape keep the numbers small and accurate far from the origin.
        var b = outer.Bounds();
        var o = new Point2((b.Min.X + b.Max.X) / 2, (b.Min.Y + b.Max.Y) / 2);

        var total = Positive(Loop(outer, o));
        foreach (var hole in holes) total -= Positive(Loop(hole, o));
        if (!(Math.Abs(total.A) > 1e-12 * Math.Max(1, b.Width * b.Height))) return null;

        var a = total.A;
        var cx = total.Sx / a;    // centroid relative to O
        var cy = total.Sy / a;
        return new SectionProperties
        {
            Area = a,
            Centroid = new Point2(o.X + cx, o.Y + cy),
            // Parallel axis theorem: from O to the centroid.
            Ixc = total.Ixx - a * cy * cy,
            Iyc = total.Iyy - a * cx * cx,
            Ixyc = total.Ixy - a * cx * cy,
        };
    }

    /// <summary>
    /// Second moment of area about the line through <paramref name="p"/> and <paramref name="q"/> (any direction,
    /// anywhere): ∫d² dA with d the distance from the line. Also gives the distance of the centroid from the line.
    /// </summary>
    public (double I, double Distance) AboutLine(Point2 p, Point2 q)
    {
        var dir = q - p;
        var length = dir.Length;
        var n = new Point2(-dir.Y / length, dir.X / length);   // unit normal of the line
        var d = Point2.Dot(n, Centroid - p);                  // signed distance of the centroid
        // ∫(n·r')² dA about the centroid, plus the parallel axis term A·d².
        var i = n.X * n.X * Iyc + 2 * n.X * n.Y * Ixyc + n.Y * n.Y * Ixc + Area * d * d;
        return (i, Math.Abs(d));
    }

    /// <summary>
    /// Length of a closed outline, closing segment included. Straight segments and arcs (bulges) are measured exactly
    /// (an arc as radius × sweep), not flattened.
    /// </summary>
    public static double Perimeter(Path2 path)
    {
        var closed = path.Closed ? path : new Path2(path.Vertices, closed: true);
        var length = 0.0;
        foreach (var s in closed.Segments())
        {
            if (s.IsArc)
            {
                var arc = s.ToArc();
                length += arc.Radius * Math.Abs(arc.Sweep);
            }
            else
            {
                length += (s.End - s.Start).Length;
            }
        }
        return length;
    }

    private static AreaIntegrals Positive(AreaIntegrals i) => i.A < 0 ? -i : i;

    // Gauss-Legendre, 5 points on [0, 1]: exact for polynomials up to degree 9, so exact for straight segments.
    private static readonly double[] GaussT =
    [
        0.5 - 0.4530899229693320, 0.5 - 0.2692346550528416, 0.5, 0.5 + 0.2692346550528416, 0.5 + 0.4530899229693320,
    ];

    private static readonly double[] GaussW =
    [
        0.1184634425280945, 0.2393143352496832, 0.2844444444444444, 0.2393143352496832, 0.1184634425280945,
    ];

    /// <summary>Largest sweep of one arc piece; the Gauss rule is accurate to rounding error on pieces this small.</summary>
    private const double ArcPiece = Math.PI / 8;

    /// <summary>
    /// The integrals of the area enclosed by a closed outline, by Green's theorem as integrals along the outline
    /// (positive when counter-clockwise):
    /// A = ∮x dy, Sx = ½∮x² dy, Sy = −½∮y² dx, Ixx = −⅓∮y³ dx, Iyy = ⅓∮x³ dy, Ixy = ½∮x²y dy.
    /// Straight segments and arcs (bulges) are integrated exactly, not flattened.
    /// </summary>
    public static AreaIntegrals Loop(Path2 path, Point2 o)
    {
        double a = 0, sx = 0, sy = 0, ixx = 0, iyy = 0, ixy = 0;

        void Add(double x, double y, double dx, double dy, double w)
        {
            a += w * x * dy;
            sx += w * 0.5 * x * x * dy;
            sy -= w * 0.5 * y * y * dx;
            ixx -= w * y * y * y * dx / 3;
            iyy += w * x * x * x * dy / 3;
            ixy += w * 0.5 * x * x * y * dy;
        }

        var closed = path.Closed ? path : new Path2(path.Vertices, closed: true);
        foreach (var s in closed.Segments())
        {
            if (s.IsArc)
            {
                var arc = s.ToArc();
                var cx = arc.Center.X - o.X;
                var cy = arc.Center.Y - o.Y;
                var r = arc.Radius;
                var pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(arc.Sweep) / ArcPiece));
                var step = arc.Sweep / pieces;
                for (var k = 0; k < pieces; k++)
                {
                    var start = arc.StartAngle + k * step;
                    for (var g = 0; g < GaussT.Length; g++)
                    {
                        var t = start + GaussT[g] * step;
                        var (sin, cos) = Math.SinCos(t);
                        // x = cx + r cos t, y = cy + r sin t; dx = −r sin t dt, dy = r cos t dt (dt = step per unit)
                        Add(cx + r * cos, cy + r * sin, -r * sin * step, r * cos * step, GaussW[g]);
                    }
                }
            }
            else
            {
                var ax = s.Start.X - o.X;
                var ay = s.Start.Y - o.Y;
                var dx = s.End.X - s.Start.X;
                var dy = s.End.Y - s.Start.Y;
                if (dx == 0 && dy == 0) continue;
                for (var g = 0; g < GaussT.Length; g++)
                    Add(ax + GaussT[g] * dx, ay + GaussT[g] * dy, dx, dy, GaussW[g]);
            }
        }
        return new AreaIntegrals(a, sx, sy, ixx, iyy, ixy);
    }
}
