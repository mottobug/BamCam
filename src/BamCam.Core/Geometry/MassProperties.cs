namespace BamCam.Core.Geometry;

/// <summary>
/// The properties of an area (closed outlines, holes taken away by even-odd nesting): area, perimeter, centroid and
/// the second moments of area about the centroid, with axes parallel to X and Y (Sxx = ∫x² dA, Syy = ∫y² dA,
/// Sxy = ∫xy dA).
/// </summary>
public sealed record AreaProperties(double Area, double Perimeter, Point2 Centroid, double Z, double Sxx, double Syy, double Sxy, int Shapes, int Holes)
{
    /// <summary>Second moment of area about the axis through the centroid parallel to X (bending about X): ∫y² dA.</summary>
    public double Ix => Syy;

    /// <summary>About the axis parallel to Y: ∫x² dA.</summary>
    public double Iy => Sxx;

    /// <summary>Polar moment about the centroid: ∫r² dA.</summary>
    public double Polar => Sxx + Syy;

    /// <summary>
    /// The principal axes through the centroid: the angle of the first one to X (degrees) and the second moments about
    /// both (the first the largest).
    /// </summary>
    public (double Angle, double Max, double Min) Principal()
    {
        // About an axis of direction (cos φ, sin φ): ∫(−sinφ·x + cosφ·y)² dA.
        double About(double phi) => Math.Sin(phi) * Math.Sin(phi) * Sxx - 2 * Math.Sin(phi) * Math.Cos(phi) * Sxy + Math.Cos(phi) * Math.Cos(phi) * Syy;
        var phi = 0.5 * Math.Atan2(2 * Sxy, Sxx - Syy);
        var (a, b) = (About(phi), About(phi + Math.PI / 2));
        if (b > a) (phi, a, b) = (phi + Math.PI / 2, b, a);
        var deg = phi * 180 / Math.PI;
        deg = ((deg % 180) + 180) % 180;
        if (deg > 90 + 1e-9) deg -= 180;
        return (deg, a, b);
    }
}

/// <summary>
/// The properties of a solid enclosed by a closed mesh, per unit density: volume, centroid and the second moments of
/// volume about the centroid (the inertia tensor divided by the density).
/// </summary>
public sealed record SolidProperties(double Volume, double SurfaceArea, Point3 Centroid, double Ixx, double Iyy, double Izz, double Ixy, double Ixz, double Iyz)
{
    /// <summary>The principal moments (largest first), from the symmetric inertia tensor.</summary>
    public double[] Principal() => MassProperties.Eigenvalues(
    [
        [Ixx, -Ixy, -Ixz],
        [-Ixy, Iyy, -Iyz],
        [-Ixz, -Iyz, Izz],
    ]).OrderByDescending(v => v).ToArray();
}

/// <summary>Mass properties of outlines, plates (outlines with a thickness) and closed meshes.</summary>
public static class MassProperties
{
    /// <summary>
    /// The area of closed outlines: nested ones are holes (even-odd, as pockets see them). Null without an area.
    /// Arcs are flattened finely for the area and the moments; the perimeter is exact.
    /// </summary>
    public static AreaProperties? Area(IReadOnlyCollection<Path2> closed)
    {
        if (closed.Count == 0) return null;
        var bounds = closed.Aggregate(BoundingBox.Empty, (b, p) => b.Union(p.Bounds()));
        var tolerance = Math.Max(1e-6, Math.Max(bounds.Width, bounds.Height) * 1e-6);
        var shapes = Polygons.BuildShapes(closed, tolerance);
        double a = 0, cx = 0, cy = 0, sxx = 0, syy = 0, sxy = 0;
        var holes = 0;
        void Add(Path2 path, bool hole)
        {
            var pts = path.Flatten(tolerance);
            if (pts.Count < 3) return;
            // Outer boundaries count counter-clockwise (positive), holes clockwise (negative).
            var signed = Shoelace(pts);
            var flip = hole ? signed > 0 : signed < 0;
            for (var i = 0; i < pts.Count; i++)
            {
                var (p, q) = flip ? (pts[(i + 1) % pts.Count], pts[i]) : (pts[i], pts[(i + 1) % pts.Count]);
                var cross = p.X * q.Y - q.X * p.Y;
                a += cross / 2;
                cx += (p.X + q.X) * cross / 6;
                cy += (p.Y + q.Y) * cross / 6;
                sxx += (p.X * p.X + p.X * q.X + q.X * q.X) * cross / 12;
                syy += (p.Y * p.Y + p.Y * q.Y + q.Y * q.Y) * cross / 12;
                sxy += (p.X * q.Y + 2 * p.X * p.Y + 2 * q.X * q.Y + q.X * p.Y) * cross / 24;
            }
        }
        foreach (var shape in shapes)
        {
            Add(shape.Outer, hole: false);
            foreach (var h in shape.Holes)
            {
                Add(h, hole: true);
                holes++;
            }
        }
        if (Math.Abs(a) < 1e-12) return null;
        var c = new Point2(cx / a, cy / a);
        var z = closed.Average(p => p.Count > 0 ? p.Vertices[0].Point.Z : 0);
        return new AreaProperties(a, closed.Sum(p => p.Length), c, z,
            sxx - a * c.X * c.X, syy - a * c.Y * c.Y, sxy - a * c.X * c.Y, shapes.Count, holes);
    }

    private static double Shoelace(List<Point2> pts)
    {
        double s = 0;
        for (var i = 0; i < pts.Count; i++)
        {
            var (p, q) = (pts[i], pts[(i + 1) % pts.Count]);
            s += p.X * q.Y - q.X * p.Y;
        }
        return s / 2;
    }

    /// <summary>
    /// A plate of the area and <paramref name="thickness"/>, from the Z of the outlines downwards (as a part cut out
    /// of a sheet whose top is at that Z), per unit density.
    /// </summary>
    public static SolidProperties Plate(AreaProperties area, double thickness)
    {
        var v = area.Area * thickness;
        var t2 = thickness * thickness / 12;
        // ∫x² dV = t·Sxx, ∫z² dV about the middle of the plate = V·t²/12.
        var xx = thickness * area.Sxx;
        var yy = thickness * area.Syy;
        var zz = v * t2;
        return new SolidProperties(v, 2 * area.Area + area.Perimeter * thickness,
            new Point3(area.Centroid.X, area.Centroid.Y, area.Z - thickness / 2),
            yy + zz, xx + zz, xx + yy, thickness * area.Sxy, 0, 0);
    }

    /// <summary>
    /// The solid enclosed by a mesh, per unit density; null when the mesh is not closed (its surface area is then all
    /// there is: <see cref="SurfaceArea"/>). The orientation of the triangles does not matter as long as it is the same
    /// for all.
    /// </summary>
    public static SolidProperties? Solid(IReadOnlyList<(Point3 A, Point3 B, Point3 C)> triangles)
    {
        if (triangles.Count < 4 || !IsClosed(triangles)) return null;
        double v6 = 0;
        Point3 m = Point3.Zero;
        double xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;
        foreach (var (a, b, c) in triangles)
        {
            // The tetrahedron of the triangle and the origin: 6 × its signed volume.
            var d = a.X * (b.Y * c.Z - b.Z * c.Y) - a.Y * (b.X * c.Z - b.Z * c.X) + a.Z * (b.X * c.Y - b.Y * c.X);
            v6 += d;
            var s = new Point3(a.X + b.X + c.X, a.Y + b.Y + c.Y, a.Z + b.Z + c.Z);
            m += s * (d / 24);
            // ∫ p pᵀ dV over the tetrahedron = d / 120 · (a aᵀ + b bᵀ + c cᵀ + s sᵀ).
            double P(Func<Point3, double> i, Func<Point3, double> j) => (i(a) * j(a) + i(b) * j(b) + i(c) * j(c) + i(s) * j(s)) * d / 120;
            xx += P(p => p.X, p => p.X);
            yy += P(p => p.Y, p => p.Y);
            zz += P(p => p.Z, p => p.Z);
            xy += P(p => p.X, p => p.Y);
            xz += P(p => p.X, p => p.Z);
            yz += P(p => p.Y, p => p.Z);
        }
        if (Math.Abs(v6) < 1e-15) return null;
        // Triangles facing inwards: every integral changes its sign.
        var sign = Math.Sign(v6);
        var volume = Math.Abs(v6) / 6;
        var g = m * (sign / volume);
        (xx, yy, zz, xy, xz, yz) = (sign * xx - volume * g.X * g.X, sign * yy - volume * g.Y * g.Y, sign * zz - volume * g.Z * g.Z,
            sign * xy - volume * g.X * g.Y, sign * xz - volume * g.X * g.Z, sign * yz - volume * g.Y * g.Z);
        return new SolidProperties(volume, SurfaceArea(triangles), g, yy + zz, xx + zz, xx + yy, xy, xz, yz);
    }

    public static double SurfaceArea(IEnumerable<(Point3 A, Point3 B, Point3 C)> triangles) =>
        triangles.Sum(t => Point3.Cross(t.B - t.A, t.C - t.A).Length / 2);

    /// <summary>Every edge belongs to exactly two triangles (corners closer than a millionth of the size are one).</summary>
    public static bool IsClosed(IReadOnlyList<(Point3 A, Point3 B, Point3 C)> triangles)
    {
        var bounds = BoundingBox.FromPoints(triangles.SelectMany(t => new[] { t.A, t.B, t.C }));
        var grid = Math.Max(1e-9, Math.Max(bounds.Width, Math.Max(bounds.Height, bounds.Depth)) * 1e-6);
        (long, long, long) Key(Point3 p) => ((long)Math.Round(p.X / grid), (long)Math.Round(p.Y / grid), (long)Math.Round(p.Z / grid));
        var edges = new Dictionary<((long, long, long), (long, long, long)), int>();
        void Edge(Point3 p, Point3 q)
        {
            var (a, b) = (Key(p), Key(q));
            if (a == b) return;
            var key = a.CompareTo(b) < 0 ? (a, b) : (b, a);
            edges[key] = edges.GetValueOrDefault(key) + 1;
        }
        foreach (var (a, b, c) in triangles)
        {
            Edge(a, b);
            Edge(b, c);
            Edge(c, a);
        }
        return edges.Count > 0 && edges.Values.All(n => n == 2);
    }

    /// <summary>The eigenvalues of a symmetric 3 × 3 matrix (Jacobi rotations).</summary>
    public static double[] Eigenvalues(double[][] matrix)
    {
        var a = matrix.Select(r => r.ToArray()).ToArray();
        for (var sweep = 0; sweep < 50; sweep++)
        {
            var off = Math.Abs(a[0][1]) + Math.Abs(a[0][2]) + Math.Abs(a[1][2]);
            if (off < 1e-14 * (Math.Abs(a[0][0]) + Math.Abs(a[1][1]) + Math.Abs(a[2][2]) + 1e-300)) break;
            for (var p = 0; p < 2; p++)
            for (var q = p + 1; q < 3; q++)
            {
                if (Math.Abs(a[p][q]) < 1e-300) continue;
                var theta = (a[q][q] - a[p][p]) / (2 * a[p][q]);
                var t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                var c = 1 / Math.Sqrt(t * t + 1);
                var s = t * c;
                for (var k = 0; k < 3; k++)
                {
                    var (akp, akq) = (a[k][p], a[k][q]);
                    a[k][p] = c * akp - s * akq;
                    a[k][q] = s * akp + c * akq;
                }
                for (var k = 0; k < 3; k++)
                {
                    var (apk, aqk) = (a[p][k], a[q][k]);
                    a[p][k] = c * apk - s * aqk;
                    a[q][k] = s * apk + c * aqk;
                }
            }
        }
        return [a[0][0], a[1][1], a[2][2]];
    }
}
