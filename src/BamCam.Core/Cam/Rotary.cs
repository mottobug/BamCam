using System.ComponentModel;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>The linear axis whose moves go round the rotary axis when wrapping.</summary>
public enum WrappedAxis
{
    /// <summary>X becomes the rotary axis: the axis of rotation lies along Y.</summary>
    X,
    /// <summary>Y becomes the rotary axis: the axis of rotation lies along X.</summary>
    Y,
}

/// <summary>The letter of the rotary axis in the G-code.</summary>
public enum RotaryLetter { A, B, C }

/// <summary>How a length along the wrapped axis becomes an angle.</summary>
public enum WrapMapping
{
    /// <summary>True to size on a cylinder of the wrap diameter: one turn is π × diameter long.</summary>
    Diameter,
    /// <summary>A range of the wrapped axis is stretched onto a range of angles.</summary>
    Range,
}

/// <summary>
/// A rotary (4th) axis for a part (reported in issue 54): <see cref="Wrap"/> wraps the toolpaths round a cylinder,
/// so that moves along the wrapped axis (X or Y) become turns of the rotary axis; the operations' index angles turn
/// the part between operations. The drawing is made flat (unrolled), with Z the height above the axis plus
/// <see cref="AxisZ"/>.
/// </summary>
public sealed class RotaryAxis
{
    [Description("Wraps the toolpaths of this part round the rotary axis: moves along the wrapped axis become turns of the rotary axis, Z is measured from the axis. Arcs are written as lines.")]
    public bool Wrap { get; set; }

    [DisplayName("Wrapped Axis"), Description("X: the rotary axis lies along Y and turns instead of moving in X. Y: it lies along X and turns instead of moving in Y.")]
    public WrappedAxis WrappedAxis { get; set; } = WrappedAxis.X;

    [DisplayName("Rotary Axis"), Description("Letter of the rotary axis in the G-code, for wrapping and for the index angles of the operations.")]
    public RotaryLetter Letter { get; set; } = RotaryLetter.A;

    [DisplayName("Axis Height"), Description("Z of the axis of rotation in the drawing: 0 when the surfaces are drawn at their radius, minus the radius when the outside of the stock is drawn at Z 0.")]
    public double AxisZ { get; set; }

    [Description("Diameter: true to size on a cylinder of the wrap diameter. Range: From..To stretched onto Start Angle..End Angle.")]
    public WrapMapping Mapping { get; set; } = WrapMapping.Diameter;

    [DisplayName("Wrap Diameter"), Description("Diameter on which lengths along the wrapped axis are true to size; 0: twice the height of the stock surface above the axis.")]
    public double Diameter { get; set; }

    [Description("Position on the wrapped axis that turns to the start angle (Diameter), or where the range begins (Range). From and To both 0 with Range: the extent of the toolpaths.")]
    public double From { get; set; }

    [Description("Range: position on the wrapped axis that turns to the end angle.")]
    public double To { get; set; }

    [DisplayName("Start Angle"), Description("Angle in degrees at From.")]
    public double StartAngle { get; set; }

    [DisplayName("End Angle"), Description("Range: angle in degrees at To.")]
    public double EndAngle { get; set; } = 360;

    [Description("Turns the other way round (for the direction the rotary axis is mounted).")]
    public bool Reverse { get; set; }

    /// <summary>Unknown children kept for round-tripping.</summary>
    [Browsable(false)]
    public List<System.Xml.Linq.XElement> Extensions { get; } = [];

    public override string ToString() => Wrap ? Tr.F("Wrap {0} to {1}", WrappedAxis, Letter) : Tr.T("Off");
}

/// <summary>
/// The wrapping of a part worked out: lengths along the wrapped axis (drawing coordinates) to angles, Z to the radius.
/// </summary>
public sealed class RotaryMap
{
    public RotaryAxis Settings { get; }

    /// <summary>The register letter of the rotary axis ('A', 'B' or 'C').</summary>
    public char Letter => Settings.Letter.ToString()[0];

    /// <summary>The wrapped register ('X' or 'Y').</summary>
    public char Wrapped => Settings.WrappedAxis == WrappedAxis.X ? 'X' : 'Y';

    /// <summary>Diameter of the stock (twice the height of its surface above the axis).</summary>
    public double StockDiameter { get; }

    /// <summary>The range of the wrapped axis that one turn (Diameter) or the angle range (Range) covers.</summary>
    public double From { get; }
    public double To { get; }

    private readonly double _degreesPerUnit;

    private RotaryMap(RotaryAxis settings, double stockDiameter, double from, double to, double degreesPerUnit)
    {
        Settings = settings;
        StockDiameter = stockDiameter;
        From = from;
        To = to;
        _degreesPerUnit = degreesPerUnit;
    }

    /// <summary>Degrees of the rotary axis at <paramref name="v"/> on the wrapped axis (drawing coordinates).</summary>
    public double Angle(double v)
    {
        var a = Settings.StartAngle + (v - From) * _degreesPerUnit;
        return Settings.Reverse ? -a : a;
    }

    /// <summary>Distance from the axis of rotation of a drawing Z.</summary>
    public double Radius(double z) => z - Settings.AxisZ;

    /// <summary>
    /// A hint when the cuts cover most of a turn but not all (between 270° and 350°) with the mapping Diameter: the
    /// drawing is likely the whole surface, but not as long as one turn of the wrap diameter (Range stretches it onto
    /// 360°). Null otherwise, e.g. for text engraved on a part of the cylinder.
    /// </summary>
    public string? CoverageHint(Part part, IEnumerable<Toolpath> toolpaths)
    {
        if (Settings.Mapping != WrapMapping.Diameter) return null;
        var along = toolpaths.SelectMany(t => t.Moves).Where(m => m.IsMotion && m.Kind != MoveKind.Rapid)
            .Select(m => Wrapped == 'X' ? m.To.X : m.To.Y).ToList();
        if (along.Count == 0) return null;
        var degrees = (along.Max() - along.Min()) * Math.Abs(_degreesPerUnit);
        if (degrees < 270 || degrees > 350) return null;
        return Tr.F("Part '{0}': the wrapped toolpaths cover {1}° of a turn of {2} (wrap diameter {3}). If the drawing is the whole surface all round, set Mapping to Range with From..To onto 0..360.",
            part.Name, Math.Round(degrees), Math.Round(360 / Math.Abs(_degreesPerUnit), 2), Math.Round(360 / Math.Abs(_degreesPerUnit) / Math.PI, 2));
    }

    /// <summary>The wrapping of <paramref name="part"/>, or null when it does not wrap.</summary>
    /// <param name="toolpaths">Toolpaths of the part, for the extent of a Range from 0 to 0.</param>
    /// <param name="problem">Why a part set to wrap cannot (no diameter, an empty range).</param>
    public static RotaryMap? Of(CadDocument doc, Part part, IEnumerable<Toolpath> toolpaths, out string? problem)
    {
        problem = null;
        var s = part.Rotary;
        if (!s.Wrap) return null;
        var surface = !part.Stock.IsEmpty ? part.Stock.SurfaceZ
            : !doc.Machining.Stock.IsEmpty ? doc.Machining.Stock.SurfaceZ
            : part.Operations.Select(o => o.StockSurface.Value).DefaultIfEmpty(s.AxisZ).Max();
        var stockDiameter = 2 * (surface - s.AxisZ);
        if (s.Mapping == WrapMapping.Diameter)
        {
            var d = s.Diameter > 0 ? s.Diameter : stockDiameter;
            if (d <= 1e-9)
            {
                problem = Tr.F("Part '{0}': the wrap diameter is 0; set it, or a stock surface above the axis.", part.Name);
                return null;
            }
            return new RotaryMap(s, stockDiameter, s.From, s.From + Math.PI * d, 360 / (Math.PI * d));
        }
        var (from, to) = (s.From, s.To);
        if (Math.Abs(to - from) < 1e-9)
        {
            var along = toolpaths.SelectMany(t => t.Moves).Where(m => m.IsMotion && m.Kind != MoveKind.Rapid)
                .Select(m => s.WrappedAxis == WrappedAxis.X ? m.To.X : m.To.Y).ToList();
            if (along.Count > 0) (from, to) = (along.Min(), along.Max());
        }
        if (Math.Abs(to - from) < 1e-9)
        {
            problem = Tr.F("Part '{0}': the wrap range is empty; set From and To.", part.Name);
            return null;
        }
        return new RotaryMap(s, stockDiameter, from, to, (s.EndAngle - s.StartAngle) / (to - from));
    }
}
