// ============================================================================
// Shape Surface - geometry (no user interface)
//
// A shape is one or more closed polygons in the X,Y plane (even-odd rule, so a
// polygon inside another one is a hole). On a square grid the plugin finds, for
// every node, whether it lies inside the shape and its distance to the nearest
// border; the depth profile turns that distance into Z.
// ============================================================================
using BamCam.Core.Geometry;   // Point3

namespace GeoffRoy.ShapeSurface
{
    public enum SurfaceProfile { Linear, Circular, Exponential }

    public enum SurfaceSide
    {
        [System.ComponentModel.Description("Negative (below Z=0)")] Negative,
        [System.ComponentModel.Description("Positive (above Z=0)")] Positive,
    }

    /// <summary>Depth (always >= 0) at distance x from the nearest border.</summary>
    internal sealed class DepthProfile
    {
        private readonly SurfaceProfile _profile;
        private readonly double _m;      // maximum depth (or height)
        private readonly double _tan;    // tan(initial slope)

        public DepthProfile(SurfaceProfile profile, double maxDepth, double slopeDeg)
        {
            _profile = profile;
            _m = maxDepth;
            _tan = Math.Tan(slopeDeg * Math.PI / 180.0);
        }

        public double Depth(double x)
        {
            if (x <= 0) return 0;
            switch (_profile)
            {
                case SurfaceProfile.Linear:
                    // Constant slope from the border down to the maximum depth, then flat.
                    return Math.Min(x * _tan, _m);
                case SurfaceProfile.Circular:
                    // Quarter circle of radius M: vertical at the border, flat at distance M.
                    if (x >= _m) return _m;
                    var u = _m - x;
                    return Math.Sqrt(_m * _m - u * u);
                default:
                    // Exponential: depth = M(1 - e^(-(tan S / M) x)); slope tan S at the border, tends to M.
                    return _m * (1.0 - Math.Exp(-_tan / _m * x));
            }
        }

        /// <summary>Distance from the border beyond which the profile is (practically) flat; used for the preview.</summary>
        public double FlatDistance => _profile switch
        {
            SurfaceProfile.Linear => _m / _tan,
            SurfaceProfile.Circular => _m,
            _ => 5.0 * _m / _tan,   // e^-5: within 0.7 % of M
        };
    }

    /// <summary>
    /// Grid nodes at X = (I0 + i) h, Y = (J0 + j) h covering a shape plus one cell all round, with the inside test
    /// and the nearest border segment of every node. The grid is aligned to multiples of h, so the grids of several
    /// shapes (and of a border shape) share their nodes.
    /// </summary>
    internal sealed class DistanceField
    {
        public readonly double H;
        public readonly int I0, J0, Nx, Ny;
        public readonly bool[] Inside;
        private readonly int[] _nearest;
        private readonly double[] _d2;

        private readonly double[] _ax, _ay, _bx, _by;
        private readonly int[] _prev, _next;

        public DistanceField(IReadOnlyList<IReadOnlyList<(double X, double Y)>> polygons, double h)
        {
            H = h;
            var ax = new List<double>(); var ay = new List<double>(); var bx = new List<double>(); var by = new List<double>();
            var prev = new List<int>(); var next = new List<int>();
            foreach (var poly in polygons)
            {
                int first = ax.Count;
                for (int k = 0; k < poly.Count; k++)
                {
                    var a = poly[k];
                    var b = poly[(k + 1) % poly.Count];
                    if (a.X == b.X && a.Y == b.Y) continue;
                    ax.Add(a.X); ay.Add(a.Y); bx.Add(b.X); by.Add(b.Y);
                }
                int last = ax.Count - 1;
                for (int s = first; s <= last; s++)
                {
                    prev.Add(s == first ? last : s - 1);
                    next.Add(s == last ? first : s + 1);
                }
            }
            if (ax.Count == 0) throw new ArgumentException("Shape without border segments.");
            _ax = ax.ToArray(); _ay = ay.ToArray(); _bx = bx.ToArray(); _by = by.ToArray();
            _prev = prev.ToArray(); _next = next.ToArray();

            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int s = 0; s < _ax.Length; s++)
            {
                minX = Math.Min(minX, Math.Min(_ax[s], _bx[s])); maxX = Math.Max(maxX, Math.Max(_ax[s], _bx[s]));
                minY = Math.Min(minY, Math.Min(_ay[s], _by[s])); maxY = Math.Max(maxY, Math.Max(_ay[s], _by[s]));
            }
            I0 = (int)Math.Floor(minX / h) - 1;
            J0 = (int)Math.Floor(minY / h) - 1;
            Nx = (int)Math.Ceiling(maxX / h) + 2 - I0;
            Ny = (int)Math.Ceiling(maxY / h) + 2 - J0;

            long n = (long)Nx * Ny;
            Inside = new bool[n];
            _nearest = new int[n];
            _d2 = new double[n];
            Array.Fill(_nearest, -1);
            Array.Fill(_d2, double.PositiveInfinity);

            FillInside();
            ComputeDistances();
        }

        /// <summary>Number of grid nodes a shape with these bounds needs (for the size check before computing).</summary>
        public static long EstimateNodes(double minX, double minY, double maxX, double maxY, double h) =>
            ((long)Math.Ceiling((maxX - minX) / h) + 4) * ((long)Math.Ceiling((maxY - minY) / h) + 4);

        public double X(int i) => (I0 + i) * H;
        public double Y(int j) => (J0 + j) * H;
        public int Index(int i, int j) => j * Nx + i;

        /// <summary>Distance of node (i, j) to the nearest border.</summary>
        public double Distance(int i, int j) => Math.Sqrt(_d2[Index(i, j)]);

        /// <summary>The point on the border nearest to node (i, j).</summary>
        public (double X, double Y) NearestBorderPoint(int i, int j)
        {
            int s = _nearest[Index(i, j)];
            return ClosestPoint(X(i), Y(j), s);
        }

        // ---- inside test: even-odd crossings per grid row --------------------------------------------------------

        private void FillInside()
        {
            var rows = new List<double>?[Ny];
            for (int s = 0; s < _ax.Length; s++)
            {
                double y0 = Math.Min(_ay[s], _by[s]), y1 = Math.Max(_ay[s], _by[s]);
                if (y0 == y1) continue;
                int jLo = Math.Max(0, (int)Math.Floor(y0 / H) - J0 - 1);
                int jHi = Math.Min(Ny - 1, (int)Math.Ceiling(y1 / H) - J0 + 1);
                for (int j = jLo; j <= jHi; j++)
                {
                    double y = Y(j);
                    if ((_ay[s] > y) == (_by[s] > y)) continue;
                    double x = _ax[s] + (y - _ay[s]) * (_bx[s] - _ax[s]) / (_by[s] - _ay[s]);
                    (rows[j] ??= new List<double>()).Add(x);
                }
            }
            for (int j = 0; j < Ny; j++)
            {
                var xs = rows[j];
                if (xs == null) continue;
                xs.Sort();
                for (int k = 0; k + 1 < xs.Count; k += 2)
                {
                    int lo = Math.Max(0, (int)Math.Ceiling(xs[k] / H) - I0);
                    int hi = Math.Min(Nx, (int)Math.Ceiling(xs[k + 1] / H) - I0);   // exclusive
                    for (int i = lo; i < hi; i++) Inside[Index(i, j)] = true;
                }
            }
        }

        // ---- distance: seed along the border, then pass the nearest segment on to neighbouring nodes -------------

        private void ComputeDistances()
        {
            for (int s = 0; s < _ax.Length; s++)
            {
                double dx = _bx[s] - _ax[s], dy = _by[s] - _ay[s];
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / (0.5 * H)));
                for (int k = 0; k <= steps; k++)
                {
                    double px = _ax[s] + dx * k / steps, py = _ay[s] + dy * k / steps;
                    int ci = (int)Math.Floor(px / H + 0.5) - I0, cj = (int)Math.Floor(py / H + 0.5) - J0;
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                            Try(ci + di, cj + dj, s);
                }
            }

            for (int round = 0; round < 2; round++)
            {
                for (int j = 0; j < Ny; j++)
                {
                    for (int i = 0; i < Nx; i++)
                    {
                        From(i, j, i - 1, j); From(i, j, i - 1, j - 1); From(i, j, i, j - 1); From(i, j, i + 1, j - 1);
                    }
                    for (int i = Nx - 1; i >= 0; i--) From(i, j, i + 1, j);
                }
                for (int j = Ny - 1; j >= 0; j--)
                {
                    for (int i = Nx - 1; i >= 0; i--)
                    {
                        From(i, j, i + 1, j); From(i, j, i + 1, j + 1); From(i, j, i, j + 1); From(i, j, i - 1, j + 1);
                    }
                    for (int i = 0; i < Nx; i++) From(i, j, i - 1, j);
                }
            }
        }

        private void From(int i, int j, int ni, int nj)
        {
            if (ni < 0 || nj < 0 || ni >= Nx || nj >= Ny) return;
            int s = _nearest[Index(ni, nj)];
            if (s < 0 || s == _nearest[Index(i, j)]) return;
            // The neighbours of the segment too: on finely faceted curves the nearest segment of a node is often
            // the next one along the outline.
            Try(i, j, s);
            Try(i, j, _prev[s]);
            Try(i, j, _next[s]);
        }

        private void Try(int i, int j, int s)
        {
            if (i < 0 || j < 0 || i >= Nx || j >= Ny) return;
            var (cx, cy) = ClosestPoint(X(i), Y(j), s);
            double ex = cx - X(i), ey = cy - Y(j);
            double d2 = ex * ex + ey * ey;
            int idx = Index(i, j);
            if (d2 < _d2[idx])
            {
                _d2[idx] = d2;
                _nearest[idx] = s;
            }
        }

        private (double X, double Y) ClosestPoint(double px, double py, int s)
        {
            double dx = _bx[s] - _ax[s], dy = _by[s] - _ay[s];
            double l2 = dx * dx + dy * dy;
            double t = l2 <= 0 ? 0 : Math.Clamp(((px - _ax[s]) * dx + (py - _ay[s]) * dy) / l2, 0, 1);
            return (_ax[s] + t * dx, _ay[s] + t * dy);
        }
    }

    /// <summary>
    /// Triangle mesh over the grid of a field: every grid cell with at least one node inside the shape. Nodes inside
    /// get Z from <c>z(i, j)</c>; nodes just outside are moved onto the nearest point of the border with Z = 0, so the
    /// edge of the surface follows the shape instead of the grid.
    /// </summary>
    internal static class GridMesher
    {
        public static (List<Point3> Vertices, List<int> Faces) Build(DistanceField f, Func<int, int, double> z)
        {
            var map = new int[(long)f.Nx * f.Ny];
            Array.Fill(map, -1);
            var verts = new List<Point3>();
            var faces = new List<int>();
            double minArea = 1e-9 * f.H * f.H;

            int VertexIndex(int i, int j)
            {
                int idx = f.Index(i, j);
                if (map[idx] >= 0) return map[idx];
                Point3 p;
                if (f.Inside[idx]) p = new Point3(f.X(i), f.Y(j), z(i, j));
                else
                {
                    var (bx, by) = f.NearestBorderPoint(i, j);
                    p = new Point3(bx, by, 0);
                }
                map[idx] = verts.Count;
                verts.Add(p);
                return map[idx];
            }

            var ci = new int[4];
            var cj = new int[4];
            var ins = new bool[4];
            for (int j = 0; j + 1 < f.Ny; j++)
            {
                for (int i = 0; i + 1 < f.Nx; i++)
                {
                    // Corners counter-clockwise seen from above.
                    ci[0] = i; cj[0] = j; ci[1] = i + 1; cj[1] = j; ci[2] = i + 1; cj[2] = j + 1; ci[3] = i; cj[3] = j + 1;
                    bool any = false;
                    for (int k = 0; k < 4; k++) { ins[k] = f.Inside[f.Index(ci[k], cj[k])]; any |= ins[k]; }
                    if (!any) continue;
                    AddTriangle(0, 1, 2);
                    AddTriangle(0, 2, 3);
                }
            }
            return (verts, faces);

            void AddTriangle(int a, int b, int c)
            {
                if (!ins[a] && !ins[b] && !ins[c]) return;   // lies on the border strip only
                int va = VertexIndex(ci[a], cj[a]), vb = VertexIndex(ci[b], cj[b]), vc = VertexIndex(ci[c], cj[c]);
                Point3 pa = verts[va], pb = verts[vb], pc = verts[vc];
                double area = (pb.X - pa.X) * (pc.Y - pa.Y) - (pb.Y - pa.Y) * (pc.X - pa.X);
                // Collapsed onto the border, or turned over (clockwise) where outside nodes moved onto the border past
                // the inside ones in a narrow or concave place: a folded triangle would hang over the others.
                if (area <= minArea) return;
                faces.Add(va); faces.Add(vb); faces.Add(vc);
            }
        }
    }

    /// <summary>Builds the meshes for one run: one per shape, or one over the border shape.</summary>
    internal static class SurfaceBuilder
    {
        /// <summary>
        /// One mesh per shape. Only grid cells with a node inside the shape are meshed, so the holes of a region stay
        /// open (their points are ignored).
        /// </summary>
        public static List<(List<Point3> Vertices, List<int> Faces)> Separate(
            IReadOnlyList<IReadOnlyList<IReadOnlyList<(double X, double Y)>>> shapes, DepthProfile profile, double sign, double h)
        {
            var result = new List<(List<Point3>, List<int>)>();
            foreach (var shape in shapes)
            {
                var f = new DistanceField(shape, h);
                result.Add(GridMesher.Build(f, (i, j) => sign * profile.Depth(f.Distance(i, j))));
            }
            return result;
        }

        /// <summary>
        /// One mesh over the border shape. A node inside one of the shapes gets its depth from that shape's own
        /// outlines; every other node inside the border, including the holes of a region, gets Z = 0.
        /// </summary>
        public static (List<Point3> Vertices, List<int> Faces) WithBorder(
            IReadOnlyList<(double X, double Y)>[] border,
            IReadOnlyList<IReadOnlyList<IReadOnlyList<(double X, double Y)>>> shapes, DepthProfile profile, double sign, double h)
        {
            var b = new DistanceField(border, h);
            var z = new double[(long)b.Nx * b.Ny];   // 0 where no shape is
            foreach (var shape in shapes)
            {
                var f = new DistanceField(shape, h);
                for (int j = 0; j < f.Ny; j++)
                {
                    int bj = f.J0 + j - b.J0;
                    if (bj < 0 || bj >= b.Ny) continue;
                    for (int i = 0; i < f.Nx; i++)
                    {
                        int bi = f.I0 + i - b.I0;
                        if (bi < 0 || bi >= b.Nx || !f.Inside[f.Index(i, j)]) continue;
                        // Each shape measures from its own border; where shapes overlap the deeper one wins.
                        double d = sign * profile.Depth(f.Distance(i, j));
                        int bidx = b.Index(bi, bj);
                        if (Math.Abs(d) > Math.Abs(z[bidx])) z[bidx] = d;
                    }
                }
            }
            return GridMesher.Build(b, (i, j) => z[b.Index(i, j)]);
        }
    }
}
