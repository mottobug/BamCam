using BamCam.Core.Geometry;

namespace BamCam.Core.Cam;

/// <summary>
/// Contours at which a ball or bull nose touches a model at a height: the border of the places where its tip cannot go
/// down to that height. From above, a ball nose reaches closer to a slope than its radius; keeping the whole radius from
/// the outline of the model at the level, as for an end mill, leaves steps on every slope.
/// The lowest height of the tip is sampled on a grid; the contour crosses the grid lines at points found exactly, and all
/// levels share the grid.
/// </summary>
internal sealed class ToolContours
{
    private const long MaxNodes = 4_000_000;

    private readonly Mesh _mesh;
    private readonly double _radius, _corner, _clearance, _x0, _y0, _step;
    private readonly CutterShape _shape;
    private readonly int _nx, _ny;
    private readonly double[] _heights;
    private readonly CancellationToken _cancel;

    public ToolContours(Mesh mesh, double radius, CutterShape shape, double cornerRadius, double clearance, CancellationToken cancel)
    {
        // As for the scanlines: the clearance grows the whole cutter, the corner radius included.
        var grown = Math.Max(clearance, 0);
        (_mesh, _shape, _clearance, _cancel) = (mesh, shape, clearance, cancel);
        _radius = radius + grown;
        _corner = shape == CutterShape.Bull ? cornerRadius + grown : 0;
        var b = mesh.Bounds;
        var (w, h) = (b.Width + 2 * _radius, b.Height + 2 * _radius);
        // A fortieth of the diameter: what the grid could miss between its points is less high than a thousandth of it.
        _step = Math.Max(radius / 20, Math.Sqrt(w * h / MaxNodes));
        _x0 = b.Min.X - _radius - 1.5 * _step;
        _y0 = b.Min.Y - _radius - 1.5 * _step;
        _nx = (int)Math.Ceiling(w / _step) + 4;
        _ny = (int)Math.Ceiling(h / _step) + 4;
        _heights = new double[_nx * _ny];
        Parallel.For(0, _ny, new ParallelOptions { CancellationToken = cancel }, j =>
        {
            for (var i = 0; i < _nx; i++) _heights[j * _nx + i] = Height(Node(i, j));
        });
    }

    private Point2 Node(int i, int j) => new(_x0 + i * _step, _y0 + j * _step);

    /// <summary>Lowest height of the tip at a point (minus infinity where the tool does not touch the model).</summary>
    private double Height(Point2 p) =>
        _mesh.DropCutter(p.X, p.Y, _radius, _shape, _corner) is { } z ? z + _clearance : double.NegativeInfinity;

    /// <summary>
    /// Closed contours of the places the tip cannot reach at <paramref name="z"/>: counter-clockwise around them, clockwise
    /// around free places inside. The points lie on the free side.
    /// </summary>
    public List<List<Point2>> At(double z)
    {
        // The edges of the grid that the contour crosses, each with the one that follows: edge 2n runs from node n to the
        // right, edge 2n + 1 up.
        var next = new Dictionary<int, int>();
        Span<int> corner = stackalloc int[4];
        Span<int> edge = stackalloc int[4];
        for (var j = 0; j + 1 < _ny; j++)
        {
            _cancel.ThrowIfCancellationRequested();
            for (var i = 0; i + 1 < _nx; i++)
            {
                var n = j * _nx + i;
                (corner[0], corner[1], corner[2], corner[3]) = (n, n + 1, n + _nx + 1, n + _nx);
                var count = 0;
                foreach (var c in corner) if (_heights[c] > z) count++;
                if (count is 0 or 4) continue;
                (edge[0], edge[1], edge[2], edge[3]) = (2 * n, 2 * (n + 1) + 1, 2 * (n + _nx), 2 * n + 1);
                // Around the cell counter-clockwise: from where it leaves the blocked side to where it enters it again.
                // Two blocked corners across count as joined, so that the tool does not pass between them.
                for (var k = 0; k < 4; k++)
                {
                    if (!(_heights[corner[k]] > z) || _heights[corner[(k + 1) % 4]] > z) continue;
                    var m = (k + 1) % 4;
                    while (!(_heights[corner[(m + 1) % 4]] > z)) m = (m + 1) % 4;
                    next[edge[k]] = edge[m];
                }
            }
        }
        // The points of all crossed edges, in parallel: each takes several drops of the tool.
        var edges = next.Keys.ToArray();
        var crossings = new Point2[edges.Length];
        Parallel.For(0, edges.Length, new ParallelOptions { CancellationToken = _cancel }, k => crossings[k] = Crossing(edges[k], z));
        var at = new Dictionary<int, Point2>(edges.Length);
        for (var k = 0; k < edges.Length; k++) at[edges[k]] = crossings[k];
        var result = new List<List<Point2>>();
        foreach (var first in edges)
        {
            if (!next.ContainsKey(first)) continue;
            var points = new List<Point2>();
            var e = first;
            while (next.Remove(e, out var following))
            {
                points.Add(at[e]);
                e = following;
            }
            if (points.Count >= 3) result.Add(points);
        }
        return result;
    }

    /// <summary>The point of a grid edge where the tip gets free, by halving to a tenth of a thousandth of the tool.</summary>
    private Point2 Crossing(int edge, double z)
    {
        var n = edge / 2;
        var a = Node(n % _nx, n / _nx);
        var b = edge % 2 == 0 ? Node(n % _nx + 1, n / _nx) : Node(n % _nx, n / _nx + 1);
        var (blocked, free) = _heights[n] > z ? (a, b) : (b, a);
        for (var width = _step; width > 2e-4 * _radius; width /= 2)
        {
            var middle = (blocked + free) * 0.5;
            if (Height(middle) > z) blocked = middle;
            else free = middle;
        }
        return free;
    }
}
