using System.ComponentModel;

namespace GeoffRoy.Voronoi;

/// <summary>
/// Arrangement of the seed points. Every grid is named after the shape of the Voronoi cells it gives (before the
/// perturbation); the spacing is the distance between neighbouring seed points. The [Description] is the text shown in
/// the list (translated in lang/de.json).
/// </summary>
public enum GridType
{
    /// <summary>Square cells: points on a square lattice.</summary>
    [Description("Square Grid")] Square,

    /// <summary>Triangular cells: points on the corners of a honeycomb of regular hexagons.</summary>
    [Description("Triangular Grid")] Triangular,

    /// <summary>Hexagonal cells (honeycomb): points on the corners of equilateral triangles.</summary>
    [Description("Hexagonal Grid")] Hexagonal,

    /// <summary>Diamond cells (squares turned by 45°): points on a square lattice turned by 45°.</summary>
    [Description("Diamond Grid")] Diamond,

    /// <summary>The points of the selected point list(s).</summary>
    [Description("User Defined Points")] UserPoints,
}

/// <summary>
/// The values of the Voronoi window (one field per property, shown by ctx.AskValues). Labels, groups and help texts
/// are the English keys of lang/de.json.
/// </summary>
public sealed class VoronoiValues
{
    [Category("Grid"), DisplayName("Grid Type"),
     Description("Arrangement of the seed points. User Defined Points uses the selected point list.")]
    public GridType Grid { get; set; } = GridType.Square;

    [Category("Grid"), DisplayName("Spacing"),
     Description("Distance between neighbouring seed points. Also the unit of the perturbation.")]
    public double Spacing { get; set; } = 10;

    [Category("Grid"), DisplayName("Perturbation"),
     Description("Random shift of each point in X and Y as a fraction of the spacing, 0 to 1. 0 leaves the points unchanged; 1 shifts them by up to half the spacing each way.")]
    public double Perturbation { get; set; } = 0.3;

    [Category("Grid"), DisplayName("Random Seed"),
     Description("0: a new random pattern each time. Any other number always gives the same pattern for the same values.")]
    public int Seed { get; set; }

    [Category("Voronoi Cells"), DisplayName("Border Thickness"),
     Description("Width of the borders between the cells. 0: the cells themselves, on a new layer Voronoi1, Voronoi2, ... More than 0: each cell inset by half the thickness (but not at the outline of the shape), on a new layer VoronoiThick1, VoronoiThick2, ...")]
    public double Thickness { get; set; }

    [Category("Voronoi Cells"), DisplayName("Minimum Size"),
     Description("Only with a border thickness: cells whose smallest width is less than this are left out. 0 keeps all.")]
    public double MinimumSize { get; set; }

    public VoronoiValues Copy() => (VoronoiValues)MemberwiseClone();
}
