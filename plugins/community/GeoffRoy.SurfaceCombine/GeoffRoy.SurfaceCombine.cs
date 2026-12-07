// ============================================================================
// Surface Combine - BamCam plugin (C#, .NET 10)
//
// 1. The user selects two existing surfaces (SurfaceEntity).
// 2. One of them is chosen as the PRIMARY surface, the other is the SECONDARY.
// 3. A square grid of points (spacing chosen by the user) is laid out in X,Y at
//    Z = 0, covering the full X,Y extents of the primary surface's projection.
// 4. For every grid point inside the projection of the primary surface, a new
//    point (X, Y, Z) is made with   Z = Zprimary  op  Zsecondary,
//    where op is +, - or *.
// 5. The new points are meshed into a new SurfaceEntity (one undo step).
// ============================================================================
using System.ComponentModel;
using BamCam.Core.Geometry;   // Point2, Point3, Path2
using BamCam.Core.Model;      // Entity, SurfaceEntity
using BamCam.Plugins;         // IBamCamPlugin, IPluginHost, PluginCommand, ICommandContext

namespace GeoffRoy.SurfaceCombine;

// ----------------------------------------------------------------------------
// Values shown in the dialog (ctx.AskValues builds the window from these).
// ----------------------------------------------------------------------------

/// <summary>Which of the two selected surfaces is the primary one.</summary>
public enum PrimaryChoice
{
    FirstSelected,
    SecondSelected,
}

/// <summary>The operator applied to the primary and secondary Z values.</summary>
public enum CombineOperator
{
    Add,        // Z = Zp + Zs
    Subtract,   // Z = Zp - Zs
    Multiply,   // Z = Zp * Zs
}

/// <summary>What to do where the primary surface has a point but the secondary does not.</summary>
public enum MissingSecondary
{
    SkipPoint,      // leave the point out of the new surface
    UseZero,        // treat the secondary Z as 0
}

/// <summary>Which Z to use where a surface overlaps itself (several Z values above one X,Y point).</summary>
public enum ZPick
{
    Highest,
    Lowest,
}

public sealed class CombineValues
{
    [Category("Surfaces"), DisplayName("Primary Surface"),
     Description("Which of the two selected surfaces is the primary one. The grid covers the primary surface, and only " +
                 "grid points inside its X,Y projection get a point. The message window lists both surfaces.")]
    public PrimaryChoice Primary { get; set; } = PrimaryChoice.FirstSelected;

    [Category("Grid"), DisplayName("Grid Size"),
     Description("Spacing of the square X,Y grid, in drawing units (more than 0).")]
    public double GridSize { get; set; } = 0.1;

    [Category("Combine"), DisplayName("Operator"),
     Description("Z of each new point: Add = Zprimary + Zsecondary, Subtract = Zprimary - Zsecondary, " +
                 "Multiply = Zprimary * Zsecondary.")]
    public CombineOperator Operator { get; set; } = CombineOperator.Add;

    [Category("Combine"), DisplayName("Outside Secondary"),
     Description("For grid points inside the primary surface but outside the secondary: SkipPoint leaves them out, " +
                 "UseZero treats the secondary Z as 0.")]
    public MissingSecondary Outside { get; set; } = MissingSecondary.SkipPoint;

    [Category("Combine"), DisplayName("Overlapping Z"),
     Description("Where a surface has several Z values above one X,Y point (an overhang or a closed body), use the " +
                 "highest or the lowest.")]
    public ZPick ZPick { get; set; } = ZPick.Highest;
}

// ----------------------------------------------------------------------------
// Plugin entry point.
// ----------------------------------------------------------------------------
public sealed class SurfaceCombinePlugin : IBamCamPlugin
{
    public void Initialize(IPluginHost host)
    {
        var german = host.Language == "de";

        host.AddCommand(new PluginCommand
        {
            Header = german ? "_Flächen kombinieren" : "_Combine Surfaces...",
            Menu = "Plugins",
            Description = german ? "Erzeugt eine neue Fläche aus zwei ausgewählten Flächen: Z = primäre Fläche (+, -, oder *) sekundäre Fläche auf einem quadratischen Raster." 
                 : "Makes a new surface from two selected surfaces: Z = primary (+, - or *) secondary on a square grid.",
            RequiresSelection = true,
            Execute = ctx => CombineCommand.Run(ctx, german),
        });
    }
}

// ----------------------------------------------------------------------------
// The command.
// ----------------------------------------------------------------------------
internal static class CombineCommand
{
    private const string Title = "Combine Surfaces";

    /// <summary>Above this number of grid points the command refuses (memory and time: about 200 bytes a point).</summary>
    private const long MaxGridPoints = 4_000_000;

    /// <summary>Keeps the values between uses in this session.</summary>
    private static readonly CombineValues Last = new();
    private static bool _gridSizeSet;

    public static async Task Run(ICommandContext ctx, bool german)
    {
        // (1) Exactly two surfaces must be selected.
        var surfaces = ctx.Selection.OfType<SurfaceEntity>().ToList();
        if (surfaces.Count != 2)
        {
            ctx.Log(german ? $"{Title}: Wählen Sie genau zwei Flächen aus (ausgewählte Flächen: {surfaces.Count})." : $"{Title}: Select exactly two surfaces (selected surfaces: {surfaces.Count}).");
            return;
        }

        var meshA = TriMesh.FromSurface(surfaces[0]);
        var meshB = TriMesh.FromSurface(surfaces[1]);
        if (meshA.TriangleCount == 0 || meshB.TriangleCount == 0)
        {
            ctx.Log(german ? $"{Title}: Eine der ausgewählten Oberflächen enthält keine Dreiecke." : $"{Title}: One of the selected surfaces has no triangles.");
            return;
        }

        ctx.Log(german ? $"{Title}: zuerst ausgewählt = {Describe(surfaces[0], meshA)}" : $"{Title}: first selected = {Describe(surfaces[0], meshA)}");
        ctx.Log(german ? $"{Title}: zweite Auswahl = {Describe(surfaces[1], meshB)}" : $"{Title}: second selected = {Describe(surfaces[1], meshB)}");

        // First use in this session: a grid size of about 1/1000 of the larger surface, rounded to 1, 2 or 5 x 10^n.
        if (!_gridSizeSet)
        {
            double extent = Math.Max(Math.Max(meshA.MaxX - meshA.MinX, meshA.MaxY - meshA.MinY),
                                     Math.Max(meshB.MaxX - meshB.MinX, meshB.MaxY - meshB.MinY));
            if (extent > 0) Last.GridSize = NiceStep(extent / 1000);
            _gridSizeSet = true;
        }

        // (2) + grid size + operator, with a preview of the primary outline and the grid extents.
        var outlineA = new Lazy<List<Path2>>(() => meshA.Outline());
        var outlineB = new Lazy<List<Path2>>(() => meshB.Outline());
        if (!await ctx.AskValues(Title, Last, preview: () =>
            {
                var primary = Last.Primary == PrimaryChoice.FirstSelected ? meshA : meshB;
                var outline = Last.Primary == PrimaryChoice.FirstSelected ? outlineA.Value : outlineB.Value;
                return Preview(primary, outline, Last.GridSize);
            }))
            return;   // Cancel

        if (!(Last.GridSize > 0))
        {
            ctx.Log(german ? $"{Title}: Die Rastergröße muss größer als 0 sein. " : $"{Title}: The grid size must be more than 0.");
            return;
        }

        var (pMesh, sMesh) = Last.Primary == PrimaryChoice.FirstSelected ? (meshA, meshB) : (meshB, meshA);
        var pId = Last.Primary == PrimaryChoice.FirstSelected ? surfaces[0].Id : surfaces[1].Id;
        var sId = Last.Primary == PrimaryChoice.FirstSelected ? surfaces[1].Id : surfaces[0].Id;

        // (3) The square grid over the full X,Y extents of the primary surface.
        var grid = Grid.Over(pMesh.MinX, pMesh.MinY, pMesh.MaxX, pMesh.MaxY, Last.GridSize);
        if (grid.Count > MaxGridPoints)
        {
            ctx.Log(german ? $"{Title}: {grid.Nx} x {grid.Ny} = {grid.Count:N0} Es sind zu viele Gitterpunkte; verwenden Sie eine größere Gitterweite." : 
                $"{Title}: {grid.Nx} x {grid.Ny} = {grid.Count:N0} grid points is too many; use a larger grid size.");
            return;
        }

        // (4) Z of both surfaces at every grid point (NaN = the surface has no point there), and (5) the mesh: in the
        // background, so that BamCam stays responsive with a fine grid.
        bool highest = Last.ZPick == ZPick.Highest;
        var op = Last.Operator;
        var outsideMode = Last.Outside;
        var (z, made, outsideSecondary, verts, faces) = await Task.Run(() => Combine(grid, pMesh, sMesh, highest, op, outsideMode));
        if (faces.Count == 0)
        {
            ctx.Log(german ? $"{Title}: Es wurde keine Fläche erstellt: Weniger als drei benachbarte Gitterpunkte haben einen Wert " +
                "(eine kleinere Rasterweite versuchen oder prüfen, ob sich die Flächen in X und Y überschneiden)." : $"{Title}: no surface was made: fewer than three neighbouring grid points have a value " +
                    "(try a smaller grid size, or check that the surfaces overlap in X,Y).");
            return;
        }

        var surface = new SurfaceEntity
        {
            Tag = $"Combine: surface {pId} {Symbol(op)} surface {sId}, grid {Last.GridSize}",
        };
        surface.ShareMesh(verts, faces);
        ctx.AddEntities(Title, [surface]);

        ctx.Log(german ? $"{Title}: Raster {grid.Nx} x {grid.Ny} im Abstand {Last.GridSize}; {made:N0} Punkte, " +
                $"{faces.Count / 3:N0} Dreiecke. Z = Fläche {pId} {Symbol(op)} Fläche {sId}." :
                $"{Title}: grid {grid.Nx} x {grid.Ny} at spacing {Last.GridSize}; {made:N0} points, " +
                $"{faces.Count / 3:N0} triangles. Z = surface {pId} {Symbol(op)} surface {sId}.");
        if (outsideSecondary > 0)
            ctx.Log(german ? $"{Title}: {outsideSecondary:N0} Rasterpunkte innerhalb der Primärfläche liegen außerhalb der Sekundärfläche " +
                (outsideMode == MissingSecondary.SkipPoint ? "und wurden ausgelassen." : "und haben dort Z = 0 verwendet.") :
                $"{Title}: {outsideSecondary:N0} grid points inside the primary surface are outside the secondary " +
                    (outsideMode == MissingSecondary.SkipPoint ? "and were left out." : "and used Z = 0 for it."));
    }

    /// <summary>Z of the new surface at every grid point (NaN: none) and its mesh.</summary>
    private static (double[] Z, int Made, int OutsideSecondary, List<Point3> Verts, List<int> Faces) Combine(
        Grid grid, TriMesh pMesh, TriMesh sMesh, bool highest, CombineOperator op, MissingSecondary outsideMode)
    {
        var zp = pMesh.SampleOnGrid(grid, highest);
        var zs = sMesh.SampleOnGrid(grid, highest);

        var z = new double[grid.Count];
        int made = 0, outsideSecondary = 0;
        for (int k = 0; k < z.Length; k++)
        {
            z[k] = double.NaN;
            if (double.IsNaN(zp[k])) continue;                 // outside the primary projection
            double b = zs[k];
            if (double.IsNaN(b))
            {
                outsideSecondary++;
                if (outsideMode == MissingSecondary.SkipPoint) continue;
                b = 0;
            }
            z[k] = op switch
            {
                CombineOperator.Add => zp[k] + b,
                CombineOperator.Subtract => zp[k] - b,
                CombineOperator.Multiply => zp[k] * b,
                _ => throw new InvalidOperationException(),
            };
            made++;
        }

        // (5) Mesh the new points; the caller adds the surface (one undo step, on the active layer).
        var (verts, faces) = GridMesher.Build(grid, z);
        return (z, made, outsideSecondary, verts, faces);
    }

    private static double NiceStep(double raw)
    {
        double p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double m = raw / p;
        return (m < 1.5 ? 1 : m < 3.5 ? 2 : m < 7.5 ? 5 : 10) * p;
    }

    private static string Symbol(CombineOperator op) => op switch
    {
        CombineOperator.Add => "+",
        CombineOperator.Subtract => "-",
        _ => "*",
    };

    private static string Describe(SurfaceEntity s, TriMesh m) =>
        $"surface {s.Id}: X {m.MinX:0.###} .. {m.MaxX:0.###}, Y {m.MinY:0.###} .. {m.MaxY:0.###}, " +
        $"{m.TriangleCount:N0} triangles";

    /// <summary>Preview: the outline of the primary surface, the grid extents, and grid lines while they are few.</summary>
    private static IEnumerable<Path2>? Preview(TriMesh primary, List<Path2> outline, double gridSize)
    {
        var paths = new List<Path2>(outline);
        if (!(gridSize > 0)) return paths;

        var g = Grid.Over(primary.MinX, primary.MinY, primary.MaxX, primary.MaxY, gridSize);
        double x1 = g.X(g.Nx - 1), y1 = g.Y(g.Ny - 1);
        paths.Add(Path2.FromPoints([new(g.X0, g.Y0), new(x1, g.Y0), new(x1, y1), new(g.X0, y1)], closed: true));

        if (g.Nx <= 80 && g.Ny <= 80)
        {
            for (int i = 1; i < g.Nx - 1; i++)
                paths.Add(Path2.FromPoints([new(g.X(i), g.Y0), new(g.X(i), y1)], closed: false));
            for (int j = 1; j < g.Ny - 1; j++)
                paths.Add(Path2.FromPoints([new(g.X0, g.Y(j)), new(x1, g.Y(j))], closed: false));
        }
        return paths;
    }
}

// ----------------------------------------------------------------------------
// A square grid: point (i, j) is at (X0 + i*Step, Y0 + j*Step), index k = j*Nx + i.
// ----------------------------------------------------------------------------
internal readonly record struct Grid(double X0, double Y0, double Step, int Nx, int Ny)
{
    public long Count => (long)Nx * Ny;
    public double X(int i) => X0 + i * Step;
    public double Y(int j) => Y0 + j * Step;

    /// <summary>
    /// A grid starting at the minimum corner that reaches at least to the maximum corner, so it includes the full
    /// extents (the last row or column may lie just beyond them).
    /// </summary>
    public static Grid Over(double minX, double minY, double maxX, double maxY, double step)
    {
        static int Steps(double length, double step)
        {
            double n = Math.Ceiling(length / step - 1e-9);   // tolerance: an exact multiple adds no extra row
            return (int)Math.Min(Math.Max(n, 0), int.MaxValue - 1) + 1;
        }
        return new Grid(minX, minY, step, Steps(maxX - minX, step), Steps(maxY - minY, step));
    }
}

// ----------------------------------------------------------------------------
// A surface's triangles in drawing (world) coordinates, with sampling of Z on a grid.
// ----------------------------------------------------------------------------
internal sealed class TriMesh
{
    private readonly Point3[] _v;
    private readonly int[] _f;

    public double MinX { get; }
    public double MinY { get; }
    public double MaxX { get; }
    public double MaxY { get; }
    public int TriangleCount => _f.Length / 3;

    private TriMesh(Point3[] v, int[] f)
    {
        _v = v;
        _f = f;
        MinX = MinY = double.PositiveInfinity;
        MaxX = MaxY = double.NegativeInfinity;
        // Extents of the vertices that triangles use.
        foreach (var idx in f)
        {
            var p = v[idx];
            MinX = Math.Min(MinX, p.X); MaxX = Math.Max(MaxX, p.X);
            MinY = Math.Min(MinY, p.Y); MaxY = Math.Max(MaxY, p.Y);
        }
    }

    public static TriMesh FromSurface(SurfaceEntity s)
    {
        var v = s.WorldVertices().ToArray();   // object transform applied
        var f = new List<int>(s.Faces.Count);
        for (int i = 0; i + 2 < s.Faces.Count; i += 3)
        {
            int a = s.Faces[i], b = s.Faces[i + 1], c = s.Faces[i + 2];
            if ((uint)a < v.Length && (uint)b < v.Length && (uint)c < v.Length) { f.Add(a); f.Add(b); f.Add(c); }
        }
        return new TriMesh(v, f.ToArray());
    }

    /// <summary>
    /// Z of the surface above each grid point, or NaN where no triangle covers the point in X,Y. A point is inside
    /// the projection of the surface exactly when a triangle covers it. Each triangle visits only the grid points
    /// within its own X,Y box, so the work grows with triangles + grid points.
    /// </summary>
    public double[] SampleOnGrid(Grid g, bool highest)
    {
        var z = new double[g.Count];
        Array.Fill(z, double.NaN);
        double h = g.Step;

        for (int t = 0; t < _f.Length; t += 3)
        {
            Point3 a = _v[_f[t]], b = _v[_f[t + 1]], c = _v[_f[t + 2]];

            // Signed double area in X,Y; vertical or degenerate triangles have no projection.
            double d = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
            double size = Math.Max(Math.Max(Math.Abs(b.X - a.X), Math.Abs(c.X - a.X)),
                                   Math.Max(Math.Abs(b.Y - a.Y), Math.Abs(c.Y - a.Y)));
            if (Math.Abs(d) <= 1e-12 * size * size || size == 0) continue;

            double minX = Math.Min(a.X, Math.Min(b.X, c.X)), maxX = Math.Max(a.X, Math.Max(b.X, c.X));
            double minY = Math.Min(a.Y, Math.Min(b.Y, c.Y)), maxY = Math.Max(a.Y, Math.Max(b.Y, c.Y));
            int i0 = Math.Max(0, (int)Math.Ceiling((minX - g.X0) / h - 1e-9));
            int i1 = Math.Min(g.Nx - 1, (int)Math.Floor((maxX - g.X0) / h + 1e-9));
            int j0 = Math.Max(0, (int)Math.Ceiling((minY - g.Y0) / h - 1e-9));
            int j1 = Math.Min(g.Ny - 1, (int)Math.Floor((maxY - g.Y0) / h + 1e-9));

            const double eps = 1e-9;   // in barycentric units: points on shared edges count as inside
            for (int j = j0; j <= j1; j++)
            {
                double y = g.Y(j);
                for (int i = i0; i <= i1; i++)
                {
                    double x = g.X(i);
                    // Barycentric coordinates of (x, y).
                    double wb = ((x - a.X) * (c.Y - a.Y) - (c.X - a.X) * (y - a.Y)) / d;
                    double wc = ((b.X - a.X) * (y - a.Y) - (x - a.X) * (b.Y - a.Y)) / d;
                    double wa = 1 - wb - wc;
                    if (wa < -eps || wb < -eps || wc < -eps) continue;

                    double zz = wa * a.Z + wb * b.Z + wc * c.Z;
                    long k = (long)j * g.Nx + i;
                    if (double.IsNaN(z[k]) || (highest ? zz > z[k] : zz < z[k])) z[k] = zz;
                }
            }
        }
        return z;
    }

    /// <summary>The boundary of the X,Y projection: triangle edges used by only one triangle, at Z = 0.</summary>
    public List<Path2> Outline()
    {
        var count = new Dictionary<(int, int), int>();
        for (int t = 0; t < _f.Length; t += 3)
            for (int e = 0; e < 3; e++)
            {
                int p = _f[t + e], q = _f[t + (e + 1) % 3];
                var key = p < q ? (p, q) : (q, p);
                count[key] = count.GetValueOrDefault(key) + 1;
            }

        var paths = new List<Path2>();
        foreach (var ((p, q), n) in count)
            if (n == 1)
                paths.Add(Path2.FromPoints([new(_v[p].X, _v[p].Y), new(_v[q].X, _v[q].Y)], closed: false));
        return paths;
    }
}

// ----------------------------------------------------------------------------
// Meshes the grid points that have a Z value: two triangles per complete grid
// cell, one triangle where a cell has exactly three corners (along the edge of
// the primary surface's projection).
// ----------------------------------------------------------------------------
internal static class GridMesher
{
    public static (List<Point3> Verts, List<int> Faces) Build(Grid g, double[] z)
    {
        var index = new int[g.Count];
        var verts = new List<Point3>();
        for (int j = 0; j < g.Ny; j++)
            for (int i = 0; i < g.Nx; i++)
            {
                long k = (long)j * g.Nx + i;
                if (double.IsNaN(z[k])) { index[k] = -1; continue; }
                index[k] = verts.Count;
                verts.Add(new Point3(g.X(i), g.Y(j), z[k]));
            }

        var faces = new List<int>();
        void Tri(int p, int q, int r) { faces.Add(p); faces.Add(q); faces.Add(r); }

        for (int j = 0; j + 1 < g.Ny; j++)
            for (int i = 0; i + 1 < g.Nx; i++)
            {
                long k = (long)j * g.Nx + i;
                int a = index[k], b = index[k + 1], c = index[k + 1 + g.Nx], d = index[k + g.Nx];
                // a = (i, j), b = (i+1, j), c = (i+1, j+1), d = (i, j+1); counter-clockwise seen from +Z.
                int n = (a >= 0 ? 1 : 0) + (b >= 0 ? 1 : 0) + (c >= 0 ? 1 : 0) + (d >= 0 ? 1 : 0);
                if (n == 4) { Tri(a, b, c); Tri(a, c, d); }
                else if (n == 3)
                {
                    if (a < 0) Tri(b, c, d);
                    else if (b < 0) Tri(a, c, d);
                    else if (c < 0) Tri(a, b, d);
                    else Tri(a, b, c);
                }
            }
        return (verts, faces);
    }
}