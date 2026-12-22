using System.ComponentModel;
using System.Xml.Linq;
using BamCam.Core.Geometry;

namespace BamCam.Core.Model;

/// <summary>Descriptions of the free text field Tag (CamBam's name), shown as "Notiz" in German.</summary>
internal static class TagText
{
    public const string Note = "Free text, e.g. a note. It is saved in the drawing and changes neither the drawing nor the toolpaths; scripts and plugins can keep their own values here.";
    public const string OperationNote = "Free text, e.g. a note. It is saved in the drawing and does not change the toolpaths; the post processor can write it into the G-code with {$mop.tag}, scripts and plugins can keep their own values here.";
}

/// <summary>RGB colour as stored in project files ("r,g,b").</summary>
public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public static readonly RgbColor White = new(255, 255, 255);
    public static readonly RgbColor Black = new(0, 0, 0);
    public static readonly RgbColor DefaultLayer = new(127, 255, 0);

    public override string ToString() => $"{R},{G},{B}";
}

/// <summary>Base class of all drawing objects.</summary>
public abstract class Entity
{
    [Category("General"), Description("Unique object identifier.")]
    public int Id { get; set; }

    [Category("General"), Description(TagText.Note)]
    public string? Tag { get; set; }

    /// <summary>Object transform applied on top of the stored geometry.</summary>
    [Browsable(false)]
    public Matrix4 Transform { get; set; } = Matrix4.Identity;

    /// <summary>
    /// How the object is turned out of the XY plane or scaled unevenly, when its matrix stays beside its values ("X 90°, Y 0°,
    /// Z 0°", then the scale when there is one); empty otherwise, and then not shown.
    /// </summary>
    [Category("General"), DisplayName("Turned in Space"), Description("The object is turned out of the XY plane (degrees about X, then Y, then Z) or scaled unevenly. Its other values are those before that, so a circle keeps its diameter. Edit > Transform > Numeric turns it on or back.")]
    public string TurnedInSpace
    {
        get
        {
            if (Transform.KeepsArcs) return "";
            var m = Transform;
            static double Length(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z);
            static string N(double v) => (Math.Round(v, 3) + 0.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            var (sx, sy, sz) = (Length(m.M11, m.M12, m.M13), Length(m.M21, m.M22, m.M23), Length(m.M31, m.M32, m.M33));
            if (sx < 1e-12 || sy < 1e-12 || sz < 1e-12) return "";
            var y = Math.Asin(Math.Clamp(-m.M13 / sx, -1, 1));
            // Looking along the axis (Y at 90°), X and Z turn about the same one: all of it given as X.
            var edge = Math.Abs(Math.Cos(y)) < 1e-6;
            var x = edge ? Math.Atan2(-m.M32 / sz, m.M22 / sy) : Math.Atan2(m.M23 / sy, m.M33 / sz);
            var z = edge ? 0 : Math.Atan2(m.M12, m.M11);
            var turned = $"X {N(Angles.ToDegrees(x))}°, Y {N(Angles.ToDegrees(y))}°, Z {N(Angles.ToDegrees(z))}°";
            return Math.Abs(sx - 1) < 1e-6 && Math.Abs(sy - 1) < 1e-6 && Math.Abs(sz - 1) < 1e-6 ? turned : $"{turned}; {N(sx)} × {N(sy)} × {N(sz)}";
        }
    }

    [Browsable(false)]
    public Layer? Layer { get; internal set; }

    /// <summary>Unknown XML children preserved for lossless round-tripping.</summary>
    [Browsable(false)]
    public List<XElement> Extensions { get; } = [];

    /// <summary>Element that marks a hidden object in a .cb file (CamBam ignores it and shows the object).</summary>
    public const string HiddenElement = "BamCamHidden";

    /// <summary>
    /// Not drawn and not picked, snapped or selected in the drawing (View > Show All Objects shows it again). Operations
    /// that use the object still cut it. Kept in the file as an extra element, so it survives saving and undo.
    /// </summary>
    [Category("General"), Description("Hidden in the drawing: not drawn, picked or selected there. Operations still use it.")]
    public bool Hidden
    {
        get => Extensions.Any(x => x.Name.LocalName == HiddenElement);
        set
        {
            if (value == Hidden) return;
            if (value) Extensions.Add(new XElement(HiddenElement));
            else Extensions.RemoveAll(x => x.Name.LocalName == HiddenElement);
        }
    }

    [Browsable(false)]
    public abstract string TypeName { get; }

    /// <summary>Geometry as paths in world coordinates (transform applied).</summary>
    public abstract IEnumerable<Path2> ToPaths();

    public virtual BoundingBox Bounds()
    {
        var b = BoundingBox.Empty;
        foreach (var p in ToPaths()) b = b.Union(p.Bounds());
        return b;
    }

    /// <summary>Moves the transform into the stored geometry where the entity type allows it.</summary>
    public abstract void ApplyTransform(Matrix4 m);

    public abstract Entity CloneEntity();

    protected T CopyBase<T>(T e) where T : Entity
    {
        e.Tag = Tag;
        e.Transform = Transform;
        e.Extensions.AddRange(Extensions.Select(x => new XElement(x)));
        return e;
    }

    public override string ToString() => $"{TypeName} ({Id})";
}

public sealed class PolylineEntity : Entity
{
    public override string TypeName => "Polyline";

    [Category("Polyline"), Description("Whether the last point connects back to the first.")]
    public bool Closed { get; set; }

    [Category("Polyline"), Description("Vertices: X, Y, Z and the bulge of the segment to the next point. Click [...] to edit.")]
    public List<Vertex> Points { get; } = [];

    [Category("Polyline"), Description("Length along the polyline, arcs included (read only).")]
    public double Length => ToPaths().Sum(p => p.Length);

    public PolylineEntity() { }

    public PolylineEntity(Path2 path)
    {
        Closed = path.Closed;
        Points.AddRange(path.Vertices);
    }

    public Path2 LocalPath => new(Points, Closed);

    public override IEnumerable<Path2> ToPaths()
    {
        yield return Transform.IsIdentity ? LocalPath : LocalPath.Transformed(Transform);
    }

    public override void ApplyTransform(Matrix4 m)
    {
        var t = Transform * m;
        // Arcs that would not stay arcs: the polyline keeps them, and the matrix beside them (as in CamBam).
        if (!t.KeepsArcs && LocalPath.HasArcs)
        {
            Transform = t;
            return;
        }
        var p = LocalPath.Transformed(t);
        Points.Clear();
        Points.AddRange(p.Vertices);
        Transform = Matrix4.Identity;
    }

    public override Entity CloneEntity()
    {
        var e = CopyBase(new PolylineEntity { Closed = Closed });
        e.Points.AddRange(Points);
        return e;
    }
}

public sealed class LineEntity : Entity
{
    public override string TypeName => "Line";

    [Category("Line"), Description("Points of the line. Click [...] to edit.")]
    public List<Point3> Points { get; } = [];

    public override IEnumerable<Path2> ToPaths()
    {
        var p = new Path2(Points.Select(pt => new Vertex(pt)), false);
        yield return Transform.IsIdentity ? p : p.Transformed(Transform);
    }

    public override void ApplyTransform(Matrix4 m)
    {
        var t = Transform * m;
        for (var i = 0; i < Points.Count; i++) Points[i] = t.Transform(Points[i]);
        Transform = Matrix4.Identity;
    }

    public override Entity CloneEntity()
    {
        var e = CopyBase(new LineEntity());
        e.Points.AddRange(Points);
        return e;
    }
}

/// <summary>
/// Spline (NURBS): degree, control points, optional weights and knots, e.g. from a DXF SPLINE.
/// For display and machining it is converted into lines and arcs within <see cref="Tolerance"/>.
/// </summary>
public sealed class SplineEntity : Entity
{
    public override string TypeName => "Spline";

    /// <summary>Maximum deviation of the lines/arcs used for display and toolpaths from the exact curve.</summary>
    public static double Tolerance { get; set; } = 0.001;

    [Category("Spline"), Description("Polynomial degree of the curve (3 = cubic).")]
    public int Degree { get; private set; } = 3;

    private bool _closed;

    /// <summary>
    /// Whether the curve ends where it starts. Ticked on a spline drawn as a Bezier chain, a smooth segment from the
    /// last point back to the first one closes it (as the spline tool does); unticked, that segment is removed again.
    /// Other splines (from DXF files) only get the flag, their outline closes with a straight line.
    /// </summary>
    [Category("Spline"), Description("Whether the curve ends where it starts. A spline drawn in BamCam or CamBam is closed with a smooth segment back to its first point.")]
    public bool Closed
    {
        get => _closed;
        set
        {
            if (value == _closed) return;
            SplineEditing.SetChainClosed(this, value);
            _closed = value;
        }
    }

    [Category("Spline"), DisplayName("Control Points"),
     Description("Control points of the spline (the curve is pulled towards them). Click [...] to edit.")]
    public List<Point3> ControlPoints { get; } = [];

    /// <summary>Weight per control point (rational spline); empty = all 1.</summary>
    [Browsable(false)]
    public List<double> Weights { get; } = [];

    [Browsable(false)]
    public List<double> Knots { get; } = [];

    /// <summary>Fit points (DXF code 11 / .cb &lt;fit&gt;); informational, the curve is defined by the control points.</summary>
    [Browsable(false)]
    public List<Point3> FitPoints { get; } = [];

    /// <summary>Knot, control point and fit tolerances as stored in files (.cb ktol/cptol/ftol, DXF 42/43/44).</summary>
    [Browsable(false)]
    public double KnotTolerance { get; set; }

    [Browsable(false)]
    public double ControlPointTolerance { get; set; }

    [Browsable(false)]
    public double FitTolerance { get; set; }

    private Path2? _cache;
    private int _cacheKey;

    public SplineEntity() { }

    public SplineEntity(int degree, IEnumerable<Point3> controlPoints, IEnumerable<double>? knots = null, IEnumerable<double>? weights = null, bool closed = false)
    {
        Degree = Math.Max(1, degree);
        ControlPoints.AddRange(controlPoints);
        if (knots != null) Knots.AddRange(knots);
        if (weights != null) Weights.AddRange(weights);
        _closed = closed; // as given: loading a file does not reshape the curve
        Normalize();
    }

    /// <summary>Replaces the control points; knots and weights are rebuilt when the count changes.</summary>
    public void SetControlPoints(IEnumerable<Point3> points)
    {
        var list = points.ToList();
        var countChanged = list.Count != ControlPoints.Count;
        ControlPoints.Clear();
        ControlPoints.AddRange(list);
        if (countChanged)
        {
            Knots.Clear();
            Weights.Clear();
        }
        Normalize();
    }

    /// <summary>Repairs inconsistent data: lowers the degree for few points, creates clamped knots, drops bad weights.</summary>
    private void Normalize()
    {
        if (ControlPoints.Count >= 2 && Degree >= ControlPoints.Count) Degree = ControlPoints.Count - 1;
        if (Weights.Count != 0 && (Weights.Count != ControlPoints.Count || Weights.All(w => Math.Abs(w - 1) < 1e-12))) Weights.Clear();
        if (ControlPoints.Count > Degree && Knots.Count != ControlPoints.Count + Degree + 1)
        {
            Knots.Clear();
            Knots.AddRange(Nurbs.ClampedKnots(ControlPoints.Count, Degree));
        }
    }

    /// <summary>The curve as lines and arcs in local coordinates.</summary>
    public Path2 LocalPath
    {
        get
        {
            var key = HashCode.Combine(Degree, Closed, Tolerance, ControlPoints.Count, Sum(ControlPoints.Select(p => p.X * 3 + p.Y * 7 + p.Z * 11)),
                Sum(Knots), Sum(Weights));
            if (_cache != null && key == _cacheKey) return _cache;
            var pts = Nurbs.Flatten(Degree, ControlPoints, Weights, Knots, Tolerance / 2);
            var closed = Closed || pts.Count > 2 && pts[0].XY.AlmostEquals(pts[^1].XY, 1e-9);
            if (closed && pts.Count > 2 && pts[0].XY.AlmostEquals(pts[^1].XY, 1e-9)) pts.RemoveAt(pts.Count - 1);
            var path = new Path2(pts.Select(p => new Vertex(p)), closed);
            _cache = pts.Count >= 4 ? ArcFitter.Fit(path, Tolerance / 2) : path;
            _cacheKey = key;
            return _cache;
        }
    }

    private static double Sum(IEnumerable<double> values)
    {
        var s = 0.0;
        var i = 1;
        foreach (var v in values) s += v * i++;
        return s;
    }

    public override IEnumerable<Path2> ToPaths()
    {
        yield return Transform.IsIdentity ? LocalPath : LocalPath.Transformed(Transform);
    }

    public override void ApplyTransform(Matrix4 m)
    {
        // Affine maps keep a NURBS curve a NURBS curve with transformed control points.
        var t = Transform * m;
        for (var i = 0; i < ControlPoints.Count; i++) ControlPoints[i] = t.Transform(ControlPoints[i]);
        Transform = Matrix4.Identity;
    }

    public override Entity CloneEntity()
    {
        var e = CopyBase(new SplineEntity(Degree, ControlPoints, Knots, Weights, Closed)
        {
            KnotTolerance = KnotTolerance, ControlPointTolerance = ControlPointTolerance, FitTolerance = FitTolerance,
        });
        e.FitPoints.AddRange(FitPoints);
        return e;
    }
}

public sealed class CircleEntity : Entity
{
    public override string TypeName => "Circle";

    [Category("Circle")]
    public Point3 Center { get; set; }

    [Category("Circle")]
    public double Diameter { get; set; }

    public double Radius => Diameter / 2;

    public override IEnumerable<Path2> ToPaths()
    {
        // Two half-circle arcs (bulge 1) starting at angle 0.
        var c = Center;
        var p = new Path2([
            new Vertex(new Point3(c.X + Radius, c.Y, c.Z), 1),
            new Vertex(new Point3(c.X - Radius, c.Y, c.Z), 1),
        ], true);
        yield return Transform.IsIdentity ? p : p.Transformed(Transform);
    }

    public override void ApplyTransform(Matrix4 m)
    {
        var t = Transform * m;
        // Turned out of the XY plane it stays a circle with its diameter, and the matrix beside it (as in CamBam).
        if (!t.KeepsArcs)
        {
            Transform = t;
            return;
        }
        Center = t.Transform(Center);
        Diameter *= t.ScaleXY;
        Transform = Matrix4.Identity;
    }

    public override Entity CloneEntity() => CopyBase(new CircleEntity { Center = Center, Diameter = Diameter });
}

public sealed class ArcEntity : Entity
{
    public override string TypeName => "Arc";

    [Category("Arc")]
    public Point3 Center { get; set; }

    [Category("Arc")]
    public double Radius { get; set; }

    [Category("Arc"), Description("Start angle in degrees (counter-clockwise from +X).")]
    public double StartAngle { get; set; }

    [Category("Arc"), Description("Sweep in degrees; positive = counter-clockwise.")]
    public double Sweep { get; set; }

    public Arc2 Arc => new(Center.XY, Radius, Angles.ToRadians(StartAngle), Angles.ToRadians(Sweep));

    public override IEnumerable<Path2> ToPaths()
    {
        var a = Arc;
        // Bulge is limited to < 180° per segment for robustness, so split large arcs.
        var parts = Math.Max(1, (int)Math.Ceiling(Math.Abs(a.Sweep) / Math.PI - 1e-9));
        var verts = new List<Vertex>();
        for (var i = 0; i < parts; i++)
        {
            var sub = new Arc2(a.Center, a.Radius, a.StartAngle + a.Sweep * i / parts, a.Sweep / parts);
            verts.Add(new Vertex(sub.Start.ToPoint3(Center.Z), sub.ToBulge()));
        }
        verts.Add(new Vertex(a.End.ToPoint3(Center.Z)));
        var p = new Path2(verts, false);
        yield return Transform.IsIdentity ? p : p.Transformed(Transform);
    }

    public override void ApplyTransform(Matrix4 m)
    {
        var t = Transform * m;
        if (!t.KeepsArcs)
        {
            Transform = t;
            return;
        }
        var a = Arc;
        var s = t.Transform(a.Start);
        var c = t.Transform(a.Center);
        var mirrored = t.DeterminantXY < 0;
        Center = t.Transform(Center);
        Radius *= t.ScaleXY;
        StartAngle = Angles.ToDegrees((s - c).Angle);
        if (mirrored) Sweep = -Sweep;
        Transform = Matrix4.Identity;
    }

    public override Entity CloneEntity() =>
        CopyBase(new ArcEntity { Center = Center, Radius = Radius, StartAngle = StartAngle, Sweep = Sweep });
}

public sealed class RectEntity : Entity
{
    public override string TypeName => "Rectangle";

    [Category("Rectangle"), DisplayName("Lower Left")]
    public Point3 LowerLeft { get; set; }

    [Category("Rectangle")]
    public double Width { get; set; }

    [Category("Rectangle")]
    public double Height { get; set; }

    [Category("Rectangle"), DisplayName("Corner Radius")]
    public double CornerRadius { get; set; }

    public static RectEntity FromCorners(Point2 a, Point2 b, double cornerRadius = 0) => new()
    {
        LowerLeft = new Point3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), 0),
        Width = Math.Abs(a.X - b.X),
        Height = Math.Abs(a.Y - b.Y),
        CornerRadius = cornerRadius,
    };

    public Path2 LocalPath
    {
        get
        {
            var (x, y, z) = (LowerLeft.X, LowerLeft.Y, LowerLeft.Z);
            var r = Math.Clamp(CornerRadius, 0, Math.Min(Width, Height) / 2);
            if (r <= Tolerance.Point)
            {
                return new Path2([
                    new Vertex(new Point3(x, y, z)), new Vertex(new Point3(x + Width, y, z)),
                    new Vertex(new Point3(x + Width, y + Height, z)), new Vertex(new Point3(x, y + Height, z)),
                ], true);
            }
            // Counter-clockwise with quarter-circle corners (bulge tan(22.5°)).
            var b = Math.Tan(Math.PI / 8);
            return new Path2([
                new Vertex(new Point3(x + r, y, z)),
                new Vertex(new Point3(x + Width - r, y, z), b),
                new Vertex(new Point3(x + Width, y + r, z)),
                new Vertex(new Point3(x + Width, y + Height - r, z), b),
                new Vertex(new Point3(x + Width - r, y + Height, z)),
                new Vertex(new Point3(x + r, y + Height, z), b),
                new Vertex(new Point3(x, y + Height - r, z)),
                new Vertex(new Point3(x, y + r, z), b),
            ], true);
        }
    }

    public override IEnumerable<Path2> ToPaths()
    {
        yield return Transform.IsIdentity ? LocalPath : LocalPath.Transformed(Transform);
    }

    public override void ApplyTransform(Matrix4 m)
    {
        var t = Transform * m;
        // Rectangles stay axis-aligned only under translation / scale in the XY plane; otherwise keep the matrix. Z must
        // not mix with X and Y: a turn about X or Y (reported in issue 60) only looked like a scale of the height
        // (cos of the angle) and lost the part that went into Z.
        if (Math.Abs(t.M12) < 1e-12 && Math.Abs(t.M21) < 1e-12 && t.M11 > 1e-9 && t.M22 > 1e-9 &&
            Math.Abs(t.M13) < 1e-12 && Math.Abs(t.M23) < 1e-12 && Math.Abs(t.M31) < 1e-12 && Math.Abs(t.M32) < 1e-12)
        {
            LowerLeft = t.Transform(LowerLeft);
            Width *= t.M11;
            Height *= t.M22;
            CornerRadius *= Math.Min(t.M11, t.M22);
            Transform = Matrix4.Identity;
        }
        else
        {
            Transform = t;
        }
    }

    public override Entity CloneEntity() => CopyBase(new RectEntity
    {
        LowerLeft = LowerLeft, Width = Width, Height = Height, CornerRadius = CornerRadius,
    });
}

public sealed class PointListEntity : Entity
{
    public override string TypeName => "Point List";

    [Category("Point List"), Description("Points of the list (e.g. drill positions). Click [...] to edit.")]
    public List<Point3> Points { get; } = [];

    public IEnumerable<Point3> WorldPoints() => Transform.IsIdentity ? Points : Points.Select(Transform.Transform);

    public override IEnumerable<Path2> ToPaths() =>
        WorldPoints().Select(p => new Path2([new Vertex(p)], false));

    public override BoundingBox Bounds() => BoundingBox.FromPoints(WorldPoints());

    public override void ApplyTransform(Matrix4 m)
    {
        var t = Transform * m;
        for (var i = 0; i < Points.Count; i++) Points[i] = t.Transform(Points[i]);
        Transform = Matrix4.Identity;
    }

    public override Entity CloneEntity()
    {
        var e = CopyBase(new PointListEntity());
        e.Points.AddRange(Points);
        return e;
    }
}

/// <summary>Closed area with optional holes.</summary>
public sealed class RegionEntity : Entity
{
    public override string TypeName => "Region";

    [Browsable(false)]
    public PolylineEntity Outer { get; set; } = new() { Closed = true };

    [Browsable(false)]
    public List<PolylineEntity> Holes { get; } = [];

    public override IEnumerable<Path2> ToPaths()
    {
        foreach (var p in Outer.ToPaths()) yield return Transform.IsIdentity ? p : p.Transformed(Transform);
        foreach (var h in Holes)
        foreach (var p in h.ToPaths()) yield return Transform.IsIdentity ? p : p.Transformed(Transform);
    }

    public override void ApplyTransform(Matrix4 m)
    {
        var t = Transform * m;
        if (!t.KeepsArcs && Holes.Append(Outer).Any(p => p.LocalPath.HasArcs))
        {
            Transform = t;
            return;
        }
        Outer.ApplyTransform(t);
        foreach (var h in Holes) h.ApplyTransform(t);
        Transform = Matrix4.Identity;
    }

    public override Entity CloneEntity()
    {
        var e = CopyBase(new RegionEntity { Outer = (PolylineEntity)Outer.CloneEntity() });
        e.Holes.AddRange(Holes.Select(h => (PolylineEntity)h.CloneEntity()));
        return e;
    }
}

public enum TextAlignment { Left, Center, Right }

public enum TextVerticalAlignment { Top, Center, Bottom }

public sealed class TextEntity : Entity
{
    public override string TypeName => "Text";

    [Category("Text")]
    public string Text { get; set; } = "Text";

    [Category("Text")]
    public Point3 Position { get; set; }

    [Category("Text")]
    public double Height { get; set; } = 10;

    [Category("Text"), FontName]
    public string Font { get; set; } = "Arial";

    /// <summary>Weight of the font face, 100 (thin) to 900 (black): 400 regular, 700 bold.</summary>
    [Browsable(false)]
    public int Weight { get; set; } = 400;

    /// <summary>Width of the font face, 1 (ultra condensed) to 9 (ultra expanded): 5 normal.</summary>
    [Browsable(false)]
    public int Stretch { get; set; } = 5;

    /// <summary>Bold as CamBam knows it (from a weight of 600 on); setting it gives the regular or the bold weight.</summary>
    [Browsable(false)]
    public bool Bold
    {
        get => Weight >= 600;
        set => Weight = value ? 700 : 400;
    }

    [Browsable(false)]
    public bool Italic { get; set; }

    /// <summary>
    /// The face of the font, chosen from those it has (Regular, Italic, Bold, Light, ...): "weight,stretch,italic" (1 or 0),
    /// see <see cref="Weight"/>, <see cref="Stretch"/> and <see cref="Italic"/>.
    /// </summary>
    [Category("Text"), DisplayName("Font Style"), Description("The face of the font: the styles the chosen font has (Regular, Italic, Bold, Light, ...).")]
    public string FontStyle
    {
        get => $"{Weight},{Stretch},{(Italic ? 1 : 0)}";
        set
        {
            var parts = (value ?? "").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out var w) || !int.TryParse(parts[1], out var s)) return;
            Weight = Math.Clamp(w, 1, 1000);
            Stretch = Math.Clamp(s, 1, 9);
            Italic = parts[2].Trim() == "1";
        }
    }

    [Category("Text"), DisplayName("Text Alignment Horizontal")]
    public TextAlignment HorizontalAlignment { get; set; }

    [Category("Text"), DisplayName("Text Alignment Vertical")]
    public TextVerticalAlignment VerticalAlignment { get; set; } = TextVerticalAlignment.Bottom;

    /// <summary>Extra space between the letters in % of the text height (negative: closer together).</summary>
    [Category("Text"), DisplayName("Letter Spacing"),
     Description("Extra space between the letters in % of the text height; negative values move them closer together.")]
    public double LetterSpacing { get; set; }

    /// <summary>Second text point from files (meaning unknown; preserved verbatim).</summary>
    [Browsable(false)]
    public string? P2 { get; set; }

    /// <summary>Outlines produced by a font renderer; filled in by the UI layer (fonts are platform services).</summary>
    [Browsable(false)]
    public List<Path2> Outlines { get; } = [];

    public static Func<TextEntity, IEnumerable<Path2>>? OutlineProvider { get; set; }

    public override IEnumerable<Path2> ToPaths()
    {
        if (Outlines.Count == 0 && OutlineProvider != null) Outlines.AddRange(OutlineProvider(this));
        return Transform.IsIdentity ? Outlines : Outlines.Select(o => o.Transformed(Transform));
    }

    public override BoundingBox Bounds()
    {
        var b = base.Bounds();
        if (!b.IsEmpty) return b;
        var p = Transform.Transform(Position);
        return BoundingBox.FromCorners(p.XY, p.XY + new Point2(Height * 0.6 * Text.Length, Height));
    }

    public void InvalidateOutlines() => Outlines.Clear();

    public override void ApplyTransform(Matrix4 m) => Transform *= m;

    public override Entity CloneEntity() => CopyBase(new TextEntity
    {
        Text = Text, Position = Position, Height = Height, Font = Font, Weight = Weight, Stretch = Stretch, Italic = Italic,
        HorizontalAlignment = HorizontalAlignment, VerticalAlignment = VerticalAlignment, LetterSpacing = LetterSpacing,
    });
}

/// <summary>Triangle mesh (from STL import or 3D operations).</summary>
public sealed class SurfaceEntity : Entity
{
    public override string TypeName => "Surface";

    /// <summary>From this number of triangles a mesh is too large to be handled as one line per edge in the view.</summary>
    public const int LargeTriangleCount = 20000;

    [Browsable(false)]
    public List<Point3> Vertices { get; private set; } = [];

    /// <summary>Triangle vertex indices, three per face.</summary>
    [Browsable(false)]
    public List<int> Faces { get; private set; } = [];

    [Browsable(false)]
    public bool IsLarge => Faces.Count / 3 >= LargeTriangleCount;

    /// <summary>
    /// Uses the lists of another mesh instead of copies: undo steps share one mesh. Replace a mesh with a new object
    /// rather than changing these lists afterwards, or the undo steps change with it.
    /// </summary>
    public void ShareMesh(List<Point3> vertices, List<int> faces)
    {
        Vertices = vertices;
        Faces = faces;
    }

    /// <summary>Element that marks a parting surface in a .cb file (CamBam ignores it).</summary>
    public const string PartingSurfaceElement = "BamCamPartingSurface";

    /// <summary>
    /// The parting surface of a mold (Edit > Surface > Parting Surface): a 3D profile with Mold Half cuts all of it,
    /// of the other surfaces only the side of that half.
    /// </summary>
    [Category("Surface"), DisplayName("Parting Surface"),
     Description("The parting surface of a mold: a 3D profile with Mold Half cuts all of it, of the bodies only the side of that half.")]
    public bool PartingSurface
    {
        get => Extensions.Any(x => x.Name.LocalName == PartingSurfaceElement);
        set
        {
            if (value == PartingSurface) return;
            if (value) Extensions.Add(new XElement(PartingSurfaceElement));
            else Extensions.RemoveAll(x => x.Name.LocalName == PartingSurfaceElement);
        }
    }

    public IEnumerable<Point3> WorldVertices() => Transform.IsIdentity ? Vertices : Vertices.Select(Transform.Transform);

    public override IEnumerable<Path2> ToPaths()
    {
        var v = WorldVertices().ToList();
        for (var i = 0; i + 2 < Faces.Count; i += 3)
            yield return new Path2([new Vertex(v[Faces[i]]), new Vertex(v[Faces[i + 1]]), new Vertex(v[Faces[i + 2]])], true);
    }

    public override BoundingBox Bounds() => BoundingBox.FromPoints(WorldVertices());

    public override void ApplyTransform(Matrix4 m) => Transform *= m;

    public override Entity CloneEntity()
    {
        var e = CopyBase(new SurfaceEntity());
        e.Vertices.AddRange(Vertices);
        e.Faces.AddRange(Faces);
        return e;
    }
}

/// <summary>An element type this version doesn't understand; kept verbatim for round-tripping.</summary>
public sealed class UnknownEntity(XElement xml) : Entity
{
    public XElement Xml { get; } = xml;
    public override string TypeName => Xml.Name.LocalName;
    public override IEnumerable<Path2> ToPaths() => [];
    public override void ApplyTransform(Matrix4 m) { }
    public override Entity CloneEntity() => CopyBase(new UnknownEntity(new XElement(Xml)));
}
