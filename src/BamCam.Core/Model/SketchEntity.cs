using System.ComponentModel;
using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Core.Model;

/// <summary>
/// A sketch: lines, arcs and circles held in place by constraints and driving dimensions (Draw ▸ Sketch, double-click
/// to edit). Its outlines are the non-construction geometry, joined where it meets; machining operations use them like
/// any other drawing object. Drawings also store the outlines as polylines, so CamBam sees them.
/// </summary>
public sealed class SketchEntity : ParametricEntity
{
    public const string Type = "bamcam.sketch";

    public override string ParametricType => Type;
    public override string TypeName => "Sketch";

    private Sketch? _sketch;
    private string _data = "";

    /// <summary>The sketch, saved as text (edited in the sketch mode, not in the properties).</summary>
    public string Data
    {
        get => _data;
        set
        {
            _data = value;
            _sketch = null;
            Invalidate();
        }
    }

    public override IReadOnlySet<string> HiddenParameters => HiddenData;

    private static readonly HashSet<string> HiddenData = [nameof(Data)];

    /// <summary>A copy of the sketch to edit; <see cref="SetSketch"/> stores it back.</summary>
    public Sketch GetSketch() => (_sketch ??= Sketch.Deserialize(_data)).Clone();

    public void SetSketch(Sketch sketch) => Data = sketch.Serialize();

    /// <summary>How far the sketch is determined: "Fully constrained", "3 degrees of freedom", "Over-constrained".</summary>
    [Category("Sketch"), DisplayName("Constraint Status")]
    public string Status
    {
        get
        {
            var s = GetSketch();
            var r = SketchSolver.Solve(s);
            return r.Status switch
            {
                SketchStatus.FullyConstrained => Localization.Tr.T("Fully constrained"),
                SketchStatus.OverConstrained => Localization.Tr.T("Over-constrained"),
                _ => Localization.Tr.F("{0} degrees of freedom", r.DegreesOfFreedom),
            };
        }
    }

    /// <summary>The variables of the sketch, as "name = formula" (edited in the sketch mode).</summary>
    [Category("Sketch")]
    public string Variables => string.Join("; ", (_sketch ??= Sketch.Deserialize(_data)).Variables.Select(v => $"{v.Name} = {v.Expression}"));

    protected override IEnumerable<Path2>? Generate() => (_sketch ??= Sketch.Deserialize(_data)).Outlines();

    /// <summary>
    /// The outlines in drawing coordinates, each with its key: the smallest id of the sketch geometry it is made of. A
    /// machining operation keeps the outlines it machines by these keys (<see cref="Cam.MachineOp.Contours"/>), which
    /// stay the same when the sketch is changed.
    /// </summary>
    public List<(Path2 Path, int Key, IReadOnlySet<int> Geometry)> Contours()
    {
        var result = new List<(Path2, int, IReadOnlySet<int>)>();
        foreach (var (path, geometry) in (_sketch ??= Sketch.Deserialize(_data)).OutlinesWithGeometry())
            result.Add((Transform.IsIdentity ? path : path.Transformed(Transform), geometry.Count > 0 ? geometry.Min() : -1, geometry));
        return result;
    }

    /// <summary>
    /// The key of a single edge (line, arc or circle) of the sketch, beside the keys of its outlines (0 and up): a
    /// negative number from the geometry's id.
    /// </summary>
    public static int EdgeKey(int geometryId) => -(geometryId + 2);

    /// <summary>The geometry id of an edge key (see <see cref="EdgeKey"/>), or null for the key of an outline.</summary>
    public static int? EdgeOf(int key) => key <= -2 ? -key - 2 : null;

    /// <summary>
    /// The paths of chosen outlines and edges (keys of <see cref="Contours"/> and <see cref="EdgeKey"/>), in drawing
    /// coordinates: the outlines made of a geometry of an outline key, then the edges, those that meet joined.
    /// </summary>
    public List<Path2> ChosenPaths(IEnumerable<int> keys)
    {
        var list = keys.ToList();
        var outlines = list.Where(k => k >= 0).ToHashSet();
        var result = outlines.Count == 0 ? [] : Contours().Where(c => c.Geometry.Overlaps(outlines)).Select(c => c.Path).ToList();
        var edges = list.Select(EdgeOf).OfType<int>().ToList();
        if (edges.Count > 0)
            result.AddRange((_sketch ??= Sketch.Deserialize(_data)).EdgePaths(edges)
                .Select(p => Transform.IsIdentity ? p : p.Transformed(Transform)));
        return result;
    }

    /// <summary>The edge key (see <see cref="EdgeKey"/>) of the line, arc or circle nearest to a point in drawing coordinates, or null.</summary>
    public int? EdgeAt(Point2 at, double within)
    {
        var sketch = _sketch ??= Sketch.Deserialize(_data);
        int? best = null;
        var bestDistance = within;
        foreach (var g in sketch.Geometry.Where(g => !g.Construction && g.Kind != SketchGeometryKind.Point))
        {
            var path = sketch.PathOf(g);
            if (path.Count == 0) continue;
            if (!Transform.IsIdentity) path = path.Transformed(Transform);
            var d = path.DistanceTo(at);
            if (d > bestDistance) continue;
            best = EdgeKey(g.Id);
            bestDistance = d;
        }
        return best;
    }

    /// <summary>The key (see <see cref="Contours"/>) of the outline nearest to a point in drawing coordinates, or null.</summary>
    public int? ContourAt(Point2 at, double within)
    {
        int? best = null;
        var bestDistance = within;
        foreach (var (path, key, _) in Contours())
        {
            var d = path.DistanceTo(at);
            if (key < 0 || d > bestDistance) continue;
            best = key;
            bestDistance = d;
        }
        return best;
    }
}
