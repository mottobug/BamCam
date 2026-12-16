using System.Text.Json;
using System.Text.Json.Serialization;
using BamCam.Core.Geometry;

namespace BamCam.Core.Sketching;

/// <summary>Kinds of sketch geometry.</summary>
public enum SketchGeometryKind
{
    /// <summary>A single point (Points = [p]).</summary>
    Point,
    /// <summary>A straight line (Points = [start, end]).</summary>
    Line,
    /// <summary>A full circle (Points = [centre]; its radius is <see cref="SketchGeometry.Radius"/>).</summary>
    Circle,
    /// <summary>An arc counter-clockwise from start to end (Points = [centre, start, end]).</summary>
    Arc,
}

/// <summary>Kinds of sketch constraints and dimensions; see <see cref="SketchConstraint"/> for what each refers to.</summary>
public enum ConstraintKind
{
    Coincident,
    Horizontal,
    Vertical,
    Parallel,
    Perpendicular,
    Tangent,
    Equal,
    Fix,
    PointOnObject,
    Midpoint,
    Symmetric,
    Concentric,
    Collinear,
    /// <summary>Copies of a pattern: a point shifted k times along a construction line (Data [k] or [k, half]).</summary>
    LinearCopy,
    /// <summary>Copies of a pattern: a point turned k times by the angle between two construction lines.</summary>
    CircularCopy,
    Distance,
    HorizontalDistance,
    VerticalDistance,
    Radius,
    Diameter,
    Angle,
    /// <summary>An offset contour: one distance for pairs [copy, original, copy, original, ...].</summary>
    Offset,
    /// <summary>The length of an arc along it (Refs [arc]).</summary>
    ArcLength,
    /// <summary>A point at a share of a line or arc (Refs [point, line or arc], Data [t], 0 the start, 1 the end): Segment.</summary>
    Fraction,
}

/// <summary>A point of a sketch; lines, arcs and circles refer to their points by id.</summary>
public sealed class SketchPoint
{
    public int Id { get; set; }
    public double X { get; set; }
    public double Y { get; set; }

    /// <summary>Never moved by the solver (the sketch origin).</summary>
    public bool Locked { get; set; }

    [JsonIgnore] public Point2 Position
    {
        get => new(X, Y);
        set { X = value.X; Y = value.Y; }
    }
}

/// <summary>A point, line, circle or arc of a sketch.</summary>
public sealed class SketchGeometry
{
    public int Id { get; set; }
    public SketchGeometryKind Kind { get; set; }

    /// <summary>Ids of its points: point [p], line [start, end], circle [centre], arc [centre, start, end].</summary>
    public int[] Points { get; set; } = [];

    /// <summary>Radius of a circle (arcs take it from their points).</summary>
    public double Radius { get; set; }

    /// <summary>Construction geometry helps with constraints but is not part of the outlines.</summary>
    public bool Construction { get; set; }

    /// <summary>
    /// Taken over from an object of the drawing (Convert Entities): "entity id:path:segment", or "entity id:path:circle"
    /// for a whole circle. Its points are fixed where the object is and follow it when the sketch is opened.
    /// </summary>
    public string? Source { get; set; }
}

/// <summary>
/// A geometric constraint or a dimension. <see cref="Refs"/> holds ids of points and geometry:
/// <list type="bullet">
/// <item>Coincident [point, point]; Fix [point] with Data = [x, y]</item>
/// <item>Horizontal, Vertical [line] or [point, point]</item>
/// <item>Parallel, Perpendicular, Angle [line, line]</item>
/// <item>Tangent [line or circle or arc, circle or arc]; Data = sign of the side (line) or [external +1 / internal −1, sign of r1 − r2]</item>
/// <item>Equal [line, line] (lengths) or [circle/arc, circle/arc] (radii)</item>
/// <item>PointOnObject [point, line/circle/arc]; Midpoint [point, line]; Symmetric [point, point, line] (Data [1]: only the
/// middle on the line, [2]: only at right angles to it)</item>
/// <item>Distance [point, point], [point, line] (Data = side) or [line]; HorizontalDistance, VerticalDistance
/// [point, point] or [line] (Data = direction)</item>
/// <item>Radius, Diameter [circle or arc]</item>
/// <item>Concentric [circle/arc or point, circle/arc]; Collinear [line, line]</item>
/// <item>LinearCopy [point, copy, line] Data [k, half]: copy = point + k (line end − line start); CircularCopy [point, copy,
/// line 1, line 2] Data [k, half]: copy = point turned about the start of line 1 by k times the angle from line 1 to line
/// 2; half 1 or 2 keeps only X or Y (a copied arc's point that its radius already ties)</item>
/// <item>Offset [copy, original, copy, original, ...] Data [side, ends, side, ends, ...]: lines parallel at the distance
/// (side +1: left of the original), circles and arcs concentric with the radius larger (+1) or smaller (−1) by it; ends
/// (bit 0, 1: the first, second end) holds that end of the copy opposite the same end of the original</item>
/// </list>
/// Dimensions take their value from <see cref="Expression"/> (a number or a formula of the sketch's variables);
/// a reference dimension only shows the measured value.
/// </summary>
public sealed class SketchConstraint
{
    public int Id { get; set; }
    public ConstraintKind Kind { get; set; }
    public int[] Refs { get; set; } = [];
    public double[] Data { get; set; } = [];

    /// <summary>Value of a dimension: a number or a formula ("Width / 2"). Angles in degrees.</summary>
    public string? Expression { get; set; }

    /// <summary>A reference dimension shows the measured value and does not drive the geometry.</summary>
    public bool Reference { get; set; }

    /// <summary>
    /// Drawn as an ordinate dimension: a distance along X or Y [zero point, point] shown as a value at the end of a
    /// leader from the point, the zero point marked 0 (several share one zero point).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Ordinate { get; set; }

    /// <summary>
    /// Name of a dimension (d1, d2, ...), by which the formulas of other dimensions and the variables refer to its
    /// value (a reference dimension: the measured value).
    /// </summary>
    public string? Name { get; set; }

    /// <summary>Where the label of a dimension sits, relative to the middle of what it measures.</summary>
    public double LabelX { get; set; }
    public double LabelY { get; set; }

    [JsonIgnore] public bool IsDimension => Kind is ConstraintKind.Distance or ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance
        or ConstraintKind.Radius or ConstraintKind.Diameter or ConstraintKind.Angle or ConstraintKind.Offset or ConstraintKind.ArcLength;
}

/// <summary>
/// A picture in the background of a sketch to draw over (Sketch Picture in SolidWorks): the image as PNG and where it
/// lies, in the sketch's coordinates.
/// </summary>
public sealed class SketchPicture
{
    /// <summary>The image, PNG in Base64.</summary>
    public string Data { get; set; } = "";
    /// <summary>The lower left corner.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 100;
    public double Height { get; set; } = 100;
    /// <summary>Turned counter-clockwise about the lower left corner, in degrees.</summary>
    public double Angle { get; set; }
    /// <summary>0 (invisible) to 1.</summary>
    public double Opacity { get; set; } = 0.5;

    /// <summary>The corners: lower left, lower right, upper right, upper left.</summary>
    public Point2[] Corners()
    {
        var o = new Point2(X, Y);
        var u = Point2.FromAngle(Angle * Math.PI / 180, Width);
        var v = Point2.FromAngle(Angle * Math.PI / 180 + Math.PI / 2, Height);
        return [o, o + u, o + u + v, o + v];
    }
}

/// <summary>A named value of a sketch that dimensions can use in their formulas.</summary>
public sealed class SketchVariable
{
    public string Name { get; set; } = "";
    public string Expression { get; set; } = "0";
}

/// <summary>
/// A 2D sketch: points, lines, circles and arcs held in place by geometric constraints and driving dimensions, solved
/// by <see cref="SketchSolver"/>. Coordinates are in drawing units in the sketch's own coordinates.
/// </summary>
public sealed class Sketch
{
    public const int OriginId = 1;

    public List<SketchPoint> Points { get; set; } = [];
    public List<SketchGeometry> Geometry { get; set; } = [];
    public List<SketchConstraint> Constraints { get; set; } = [];
    public List<SketchVariable> Variables { get; set; } = [];

    /// <summary>A picture in the background to draw over; null without.</summary>
    public SketchPicture? Picture { get; set; }
    public int NextId { get; set; } = OriginId + 1;

    /// <summary>A new sketch with its origin point (locked at 0, 0).</summary>
    public static Sketch CreateNew()
    {
        var s = new Sketch();
        s.Points.Add(new SketchPoint { Id = OriginId, Locked = true });
        s.Geometry.Add(new SketchGeometry { Id = s.NextId++, Kind = SketchGeometryKind.Point, Points = [OriginId], Construction = true });
        return s;
    }

    // ---------------------------------------------------------------- lookup

    public SketchPoint? Point(int id) => Points.FirstOrDefault(p => p.Id == id);
    public SketchGeometry? Geo(int id) => Geometry.FirstOrDefault(g => g.Id == id);
    public SketchConstraint? Constraint(int id) => Constraints.FirstOrDefault(c => c.Id == id);
    public bool IsPoint(int id) => Points.Any(p => p.Id == id);

    public Point2 P(int id) => Point(id)?.Position ?? default;

    /// <summary>The point id of a sketch geometry of kind Point, else the id itself (for constraints taking points).</summary>
    public int PointOf(int id) => Geo(id) is { Kind: SketchGeometryKind.Point } g ? g.Points[0] : id;

    /// <summary>Centre and radius of a circle or arc.</summary>
    public (Point2 Center, double Radius) CircleOf(SketchGeometry g) =>
        g.Kind == SketchGeometryKind.Circle ? (P(g.Points[0]), g.Radius) : (P(g.Points[0]), Point2.Distance(P(g.Points[0]), P(g.Points[1])));

    // ---------------------------------------------------------------- building

    public SketchPoint AddPoint(Point2 p)
    {
        var point = new SketchPoint { Id = NextId++, X = p.X, Y = p.Y };
        Points.Add(point);
        return point;
    }

    public SketchGeometry AddLine(Point2 a, Point2 b, bool construction = false)
    {
        var g = new SketchGeometry { Id = NextId++, Kind = SketchGeometryKind.Line, Points = [AddPoint(a).Id, AddPoint(b).Id], Construction = construction };
        Geometry.Add(g);
        return g;
    }

    public SketchGeometry AddCircle(Point2 center, double radius, bool construction = false)
    {
        var g = new SketchGeometry { Id = NextId++, Kind = SketchGeometryKind.Circle, Points = [AddPoint(center).Id], Radius = radius, Construction = construction };
        Geometry.Add(g);
        return g;
    }

    /// <summary>Arc counter-clockwise from <paramref name="start"/> to <paramref name="end"/> (the end is moved onto the circle).</summary>
    public SketchGeometry AddArc(Point2 center, Point2 start, Point2 end, bool construction = false)
    {
        var r = Point2.Distance(center, start);
        var e = center + (end - center).Normalized() * r;
        var g = new SketchGeometry
        {
            Id = NextId++, Kind = SketchGeometryKind.Arc,
            Points = [AddPoint(center).Id, AddPoint(start).Id, AddPoint(e).Id], Construction = construction,
        };
        Geometry.Add(g);
        return g;
    }

    public SketchGeometry AddPointGeometry(Point2 p, bool construction = false)
    {
        var g = new SketchGeometry { Id = NextId++, Kind = SketchGeometryKind.Point, Points = [AddPoint(p).Id], Construction = construction };
        Geometry.Add(g);
        return g;
    }

    public SketchConstraint AddConstraint(ConstraintKind kind, int[] refs, double[]? data = null, string? expression = null)
    {
        var c = new SketchConstraint { Id = NextId++, Kind = kind, Refs = refs, Data = data ?? [], Expression = expression };
        if (c.IsDimension) c.Name = NextDimensionName();
        Constraints.Add(c);
        return c;
    }

    /// <summary>The next free dimension name: d and a number above those used (not the name of a variable).</summary>
    public string NextDimensionName()
    {
        var used = Constraints.Select(c => c.Name).Where(n => n != null).Concat(Variables.Select(v => v.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var k = 1 + Constraints.Select(c => c.Name is { Length: > 1 } n && (n[0] == 'd' || n[0] == 'D') && int.TryParse(n[1..], out var i) ? i : 0)
            .DefaultIfEmpty(0).Max();
        while (used.Contains("d" + k)) k++;
        return "d" + k;
    }

    /// <summary>
    /// The values of the variables and of the named dimensions, for formulas: a driving dimension gives the value of
    /// its formula, a reference dimension the measured one. A variable of the same name comes before a dimension.
    /// <paramref name="errors"/> lists the variables (not the dimensions) that cannot be evaluated.
    /// </summary>
    public Dictionary<string, double> NamedValues(out Dictionary<string, string> errors)
    {
        var dimensions = Constraints.Where(c => c.IsDimension && !string.IsNullOrEmpty(c.Name)).Select(c => new SketchVariable
        {
            Name = c.Name!,
            Expression = c.Reference ? Measure(c).ToString("R", System.Globalization.CultureInfo.InvariantCulture) : c.Expression ?? "0",
        });
        var values = SketchExpression.EvaluateVariables(Variables.Concat(dimensions), out var all);
        var variableNames = Variables.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        errors = all.Where(e => variableNames.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.OrdinalIgnoreCase);
        return values;
    }

    /// <summary>
    /// Removes geometry or constraints by id, with the constraints that refer to removed things and the points no
    /// longer used by any geometry. The origin stays.
    /// </summary>
    public void Remove(IEnumerable<int> ids)
    {
        var set = ids.ToHashSet();
        set.Remove(OriginId);
        Geometry.RemoveAll(g => set.Contains(g.Id) && !g.Points.Contains(OriginId));
        var usedPoints = Geometry.SelectMany(g => g.Points).Append(OriginId).ToHashSet();
        Points.RemoveAll(p => !usedPoints.Contains(p.Id));
        var alive = Points.Select(p => p.Id).Concat(Geometry.Select(g => g.Id)).ToHashSet();
        Constraints.RemoveAll(c => set.Contains(c.Id) || c.Refs.Any(r => !alive.Contains(r)));
    }

    /// <summary>The geometry that uses a point.</summary>
    public IEnumerable<SketchGeometry> GeometryOf(int pointId) => Geometry.Where(g => g.Points.Contains(pointId));

    // ---------------------------------------------------------------- measuring

    /// <summary>The current value of a dimension (angles in degrees), from the positions as they are.</summary>
    public double Measure(SketchConstraint c)
    {
        var r = c.Refs;
        switch (c.Kind)
        {
            case ConstraintKind.Distance when r.Length == 1 && Geo(r[0]) is { Kind: SketchGeometryKind.Line } l:
                return Point2.Distance(P(l.Points[0]), P(l.Points[1]));
            case ConstraintKind.Distance when r.Length == 2 && Geo(r[1]) is { Kind: SketchGeometryKind.Line } line:
                return Math.Abs(SignedDistance(P(PointOf(r[0])), P(line.Points[0]), P(line.Points[1])));
            case ConstraintKind.Distance:
                return Point2.Distance(P(PointOf(r[0])), P(PointOf(r[1])));
            case ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance:
            {
                var (a, b) = Ends(r);
                var d = c.Kind == ConstraintKind.HorizontalDistance ? b.X - a.X : b.Y - a.Y;
                return Math.Abs(d);
            }
            case ConstraintKind.Radius when Geo(r[0]) is { } g:
                return CircleOf(g).Radius;
            case ConstraintKind.Diameter when Geo(r[0]) is { } g:
                return 2 * CircleOf(g).Radius;
            case ConstraintKind.Angle when Geo(r[0]) is { } l1 && Geo(r[1]) is { } l2:
            {
                var d1 = P(l1.Points[1]) - P(l1.Points[0]);
                var d2 = P(l2.Points[1]) - P(l2.Points[0]);
                var a = Math.Atan2(d1.X * d2.Y - d1.Y * d2.X, Point2.Dot(d1, d2)) * 180 / Math.PI;
                return Math.Abs(a);
            }
            case ConstraintKind.ArcLength when Geo(r[0]) is { Kind: SketchGeometryKind.Arc } arc:
            {
                var c0 = P(arc.Points[0]);
                var s0 = P(arc.Points[1]);
                return Point2.Distance(c0, s0) * ArcSweep(c0, s0, P(arc.Points[2]));
            }
            case ConstraintKind.Offset when r.Length >= 2:
            {
                var (from, to) = OffsetEnds(c);
                return Point2.Distance(from, to);
            }
        }
        return 0;
    }

    /// <summary>
    /// Where the dimension of an offset is drawn: from the original to the middle of the first copy (on a circle or
    /// arc along its radius).
    /// </summary>
    public (Point2 From, Point2 To) OffsetEnds(SketchConstraint c)
    {
        if (c.Refs.Length < 2 || Geo(c.Refs[0]) is not { } copy || Geo(c.Refs[1]) is not { } original) return default;
        if (copy.Kind == SketchGeometryKind.Line && original.Kind == SketchGeometryKind.Line)
        {
            var mid = (P(copy.Points[0]) + P(copy.Points[1])) * 0.5;
            var a = P(original.Points[0]);
            var d = P(original.Points[1]) - a;
            var len2 = Point2.Dot(d, d);
            return (len2 < 1e-24 ? a : a + d * (Point2.Dot(mid - a, d) / len2), mid);
        }
        if (copy.Kind is SketchGeometryKind.Circle or SketchGeometryKind.Arc && original.Kind is SketchGeometryKind.Circle or SketchGeometryKind.Arc)
        {
            var (centre, r) = CircleOf(copy);
            var dir = new Point2(0, 1);
            if (copy.Kind == SketchGeometryKind.Arc)
            {
                var s = P(copy.Points[1]);
                dir = Point2.FromAngle((s - centre).Angle + ArcSweep(centre, s, P(copy.Points[2])) / 2, 1);
            }
            var (oc, orad) = CircleOf(original);
            return (oc + dir * orad, centre + dir * r);
        }
        return default;
    }

    /// <summary>The two points a horizontal / vertical distance or a distance between points refers to.</summary>
    public (Point2 A, Point2 B) Ends(int[] refs) =>
        refs.Length == 1 && Geo(refs[0]) is { Kind: SketchGeometryKind.Line } l ? (P(l.Points[0]), P(l.Points[1])) : (P(PointOf(refs[0])), P(PointOf(refs[1])));

    /// <summary>Distance of <paramref name="p"/> from the line through a and b, positive on its left.</summary>
    public static double SignedDistance(Point2 p, Point2 a, Point2 b)
    {
        var d = b - a;
        var len = d.Length;
        return len < 1e-12 ? Point2.Distance(p, a) : (d.X * (p.Y - a.Y) - d.Y * (p.X - a.X)) / len;
    }

    // ---------------------------------------------------------------- outlines

    /// <summary>
    /// The outlines of the sketch (without construction geometry and points): lines and arcs that meet at their ends
    /// joined into polylines, circles as closed paths.
    /// </summary>
    public List<Path2> Outlines()
    {
        var pieces = new List<Path2>();
        var result = new List<Path2>();
        foreach (var g in Geometry.Where(g => !g.Construction))
        {
            switch (g.Kind)
            {
                case SketchGeometryKind.Line:
                    if (Point2.Distance(P(g.Points[0]), P(g.Points[1])) > 1e-9)
                        pieces.Add(Path2.FromPoints([P(g.Points[0]), P(g.Points[1])], false));
                    break;
                case SketchGeometryKind.Arc:
                {
                    var c = P(g.Points[0]);
                    var s = P(g.Points[1]);
                    var e = P(g.Points[2]);
                    var sweep = ArcSweep(c, s, e);
                    if (sweep < 1e-9) break;
                    // At most a half circle per segment, so the bulge stays well conditioned.
                    var parts = sweep > Math.PI + 1e-9 ? 2 : 1;
                    var r = Point2.Distance(c, s);
                    var a0 = (s - c).Angle;
                    var v = new List<Vertex>();
                    for (var k = 0; k < parts; k++)
                        v.Add(new Vertex((c + Point2.FromAngle(a0 + sweep * k / parts, r)).ToPoint3(), Math.Tan(sweep / parts / 4)));
                    v.Add(new Vertex(e.ToPoint3()));
                    pieces.Add(new Path2(v, false));
                    break;
                }
                case SketchGeometryKind.Circle when g.Radius > 1e-9:
                {
                    var c = P(g.Points[0]);
                    result.Add(new Path2([new Vertex((c + new Point2(g.Radius, 0)).ToPoint3(), 1), new Vertex((c - new Point2(g.Radius, 0)).ToPoint3(), 1)], true));
                    break;
                }
            }
        }
        // Ends up to 1e-4 apart meet: a line held on an arc where it touches it (tangent) ends a little along the tangent
        // from the arc's end (e.g. 2e-5), because there the distance from the arc hardly changes.
        result.InsertRange(0, JoinPieces(pieces, 1e-4));
        return result;
    }

    /// <summary>
    /// The outlines (as <see cref="Outlines"/>, in the same order) with the ids of the geometry each one is made of: a
    /// line, arc or circle belongs to the outline that passes through the middle of it.
    /// </summary>
    public List<(Path2 Path, HashSet<int> Geometry)> OutlinesWithGeometry()
    {
        var result = Outlines().Select(p => (Path: p, Geometry: new HashSet<int>())).ToList();
        foreach (var g in Geometry.Where(g => !g.Construction && g.Kind != SketchGeometryKind.Point))
        {
            var path = PathOf(g);
            if (path.Count == 0 || path.Length < 1e-9) continue;
            var middle = MiddleOf(path);
            var best = -1;
            // As far as the outlines join ends (1e-4): a piece joined to a neighbour that ends a little beside it is moved
            // by that much. The nearest outline wins.
            var bestDistance = 1e-3 * Math.Max(1, path.Length);
            for (var i = 0; i < result.Count; i++)
            {
                var d = result[i].Path.DistanceTo(middle);
                if (d > bestDistance) continue;
                best = i;
                bestDistance = d;
            }
            if (best >= 0) result[best].Geometry.Add(g.Id);
        }
        return result;
    }

    /// <summary>The point halfway along a path.</summary>
    private static Point2 MiddleOf(Path2 path)
    {
        var half = path.Length / 2;
        foreach (var s in path.Segments())
        {
            if (half <= s.Length || s.Length <= 0)
                return s.IsArc ? s.ToArc().PointAt(s.Length <= 0 ? 0 : half / s.Length) : Point2.Lerp(s.Start.XY, s.End.XY, s.Length <= 0 ? 0 : half / s.Length);
            half -= s.Length;
        }
        return path.EndPoint.XY;
    }

    /// <summary>
    /// The paths of single lines, arcs and circles of the sketch (by id), in sketch coordinates: those that meet end to
    /// end joined into one path, as the outlines are. Construction geometry, points and unknown ids are left out.
    /// </summary>
    public List<Path2> EdgePaths(IEnumerable<int> ids)
    {
        var pieces = new List<Path2>();
        var result = new List<Path2>();
        foreach (var id in ids.Distinct())
        {
            if (Geo(id) is not { Construction: false } g || g.Kind == SketchGeometryKind.Point) continue;
            var path = PathOf(g);
            if (path.Count < 2 && !path.Closed || path.Length < 1e-9) continue;
            (path.Closed ? result : pieces).Add(path);
        }
        result.InsertRange(0, JoinPieces(pieces, 1e-4));
        return result;
    }

    /// <summary>The path of one geometry (a point gives an empty path), in sketch coordinates.</summary>
    public Path2 PathOf(SketchGeometry g)
    {
        switch (g.Kind)
        {
            case SketchGeometryKind.Line:
                return Path2.FromPoints([P(g.Points[0]), P(g.Points[1])], false);
            case SketchGeometryKind.Circle:
            {
                var c = P(g.Points[0]);
                var r = Math.Max(g.Radius, 1e-9);
                return new Path2([new Vertex((c + new Point2(r, 0)).ToPoint3(), 1), new Vertex((c - new Point2(r, 0)).ToPoint3(), 1)], true);
            }
            case SketchGeometryKind.Arc:
            {
                var c = P(g.Points[0]);
                var s = P(g.Points[1]);
                var sweep = ArcSweep(c, s, P(g.Points[2]));
                var r = Point2.Distance(c, s);
                var a0 = (s - c).Angle;
                var parts = sweep > Math.PI + 1e-9 ? 2 : 1;
                var v = new List<Vertex>();
                for (var k = 0; k < parts; k++)
                    v.Add(new Vertex((c + Point2.FromAngle(a0 + sweep * k / parts, r)).ToPoint3(), Math.Tan(sweep / parts / 4)));
                v.Add(new Vertex((c + Point2.FromAngle(a0 + sweep, r)).ToPoint3()));
                return new Path2(v, false);
            }
            default:
                return new Path2([], false);
        }
    }

    /// <summary>Distance of a point from a geometry (its line segment, circle, arc or point).</summary>
    public double DistanceTo(SketchGeometry g, Point2 p)
    {
        switch (g.Kind)
        {
            case SketchGeometryKind.Point:
                return Point2.Distance(p, P(g.Points[0]));
            case SketchGeometryKind.Line:
            {
                var a = P(g.Points[0]);
                var d = P(g.Points[1]) - a;
                var len2 = Point2.Dot(d, d);
                var t = len2 < 1e-24 ? 0 : Math.Clamp(Point2.Dot(p - a, d) / len2, 0, 1);
                return Point2.Distance(p, a + d * t);
            }
            case SketchGeometryKind.Circle:
                return Math.Abs(Point2.Distance(p, P(g.Points[0])) - g.Radius);
            case SketchGeometryKind.Arc:
            {
                var c = P(g.Points[0]);
                var s = P(g.Points[1]);
                var e = P(g.Points[2]);
                var turned = Angles.Normalize((p - c).Angle - (s - c).Angle);
                if (turned <= ArcSweep(c, s, e)) return Math.Abs(Point2.Distance(p, c) - Point2.Distance(s, c));
                return Math.Min(Point2.Distance(p, s), Point2.Distance(p, e));
            }
        }
        return double.MaxValue;
    }

    /// <summary>Counter-clockwise sweep from start to end around the centre, in (0, 2π].</summary>
    public static double ArcSweep(Point2 c, Point2 s, Point2 e)
    {
        var sweep = Angles.Normalize((e - c).Angle - (s - c).Angle);
        return sweep < 1e-12 ? 2 * Math.PI : sweep;
    }

    private static List<Path2> JoinPieces(List<Path2> pieces, double tol)
    {
        var open = pieces.ToList();
        var chains = new List<Path2>();
        static bool Near(Point3 a, Point3 b, double t) => Point2.Distance(a.XY, b.XY) <= t;
        static Path2 Concat(Path2 a, Path2 b)
        {
            var v = new List<Vertex>(a.Vertices);
            v[^1] = b.Vertices[0] with { Point = v[^1].Point };
            v.AddRange(b.Vertices.Skip(1));
            return new Path2(v, false);
        }
        while (open.Count > 0)
        {
            var chain = open[0];
            open.RemoveAt(0);
            var grew = true;
            while (grew)
            {
                grew = false;
                // A chain that has closed takes nothing more: outlines touching at a point (two shapes sharing a corner
                // or an edge) stay separate instead of running into each other.
                if (chain.SegmentCount > 1 && Near(chain.StartPoint, chain.EndPoint, tol)) break;
                for (var i = 0; i < open.Count; i++)
                {
                    var o = open[i];
                    Path2? merged = null;
                    if (Near(chain.EndPoint, o.StartPoint, tol)) merged = Concat(chain, o);
                    else if (Near(chain.EndPoint, o.EndPoint, tol)) merged = Concat(chain, o.Reversed());
                    else if (Near(chain.StartPoint, o.EndPoint, tol)) merged = Concat(o, chain);
                    else if (Near(chain.StartPoint, o.StartPoint, tol)) merged = Concat(o.Reversed(), chain);
                    if (merged == null) continue;
                    chain = merged;
                    open.RemoveAt(i);
                    grew = true;
                    break;
                }
            }
            if (chain.SegmentCount > 1 && Near(chain.StartPoint, chain.EndPoint, tol))
            {
                chain.Vertices.RemoveAt(chain.Count - 1);
                chain.Closed = true;
            }
            chains.Add(chain);
        }
        return chains;
    }

    // ---------------------------------------------------------------- saving

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = { new JsonStringEnumConverter() } };

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    /// <summary>The sketch from its saved text; an empty new sketch when the text cannot be read.</summary>
    public static Sketch Deserialize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return CreateNew();
        try
        {
            var s = JsonSerializer.Deserialize<Sketch>(text, Json) ?? CreateNew();
            if (s.Point(OriginId) == null) s.Points.Insert(0, new SketchPoint { Id = OriginId, Locked = true });
            // Sketches from before dimension names: their dimensions get names in the order they were made.
            foreach (var c in s.Constraints.Where(c => c.IsDimension && string.IsNullOrEmpty(c.Name)).OrderBy(c => c.Id).ToList())
                c.Name = s.NextDimensionName();
            return s;
        }
        catch (JsonException)
        {
            return CreateNew();
        }
    }

    public Sketch Clone() => Deserialize(Serialize());
}
