using System.ComponentModel;
using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Core.Model;

public enum DrawingDimensionKind
{
    /// <summary>Straight distance of two points.</summary>
    Distance,
    /// <summary>Distance of two points along X.</summary>
    Horizontal,
    /// <summary>Distance of two points along Y.</summary>
    Vertical,
    /// <summary>Distance of a point from a line (point, start and end of the line).</summary>
    ToLine,
    Radius,
    Diameter,
    /// <summary>Angle between two lines (start and end of each).</summary>
    Angle,
}

public enum AnchorKind { End, Middle, Center }

/// <summary>A point of a drawing object a dimension can hold on to; for the centre of a circle or arc with its radius.</summary>
/// <param name="Key">Which point of the object ("v3": its fourth corner).</param>
public readonly record struct AnchorPoint(string Key, Point2 At, AnchorKind Kind, double Radius = 0);

/// <summary>
/// Where a dimension holds on to a drawing object: a point of it. It remembers where the point was last, to find it again
/// when the object is replaced or gets more corners.
/// </summary>
public sealed class DimensionAnchor
{
    [Browsable(false)] public int Entity { get; set; }
    [Browsable(false)] public string Key { get; set; } = "";
    [Browsable(false)] public AnchorKind Kind { get; set; }

    /// <summary>What the object looked like: with other points a key may mean another one.</summary>
    [Browsable(false)] public string Shape { get; set; } = "";

    [Browsable(false)] public Point2 At { get; set; }
    [Browsable(false)] public double Radius { get; set; }

    /// <summary>The object or its point is gone; the anchor stays where it was last.</summary>
    [Browsable(false)] public bool Lost { get; set; }

    public static DimensionAnchor To(Entity entity, AnchorPoint p)
    {
        var a = new DimensionAnchor { Entity = entity.Id };
        a.Take(p, ShapeOf(entity, PointsOf(entity)));
        return a;
    }

    private void Take(AnchorPoint p, string shape) => (Key, Kind, At, Radius, Shape, Lost) = (p.Key, p.Kind, p.At, p.Radius, shape, false);

    /// <summary>More points than this are a free form (a traced outline): only its ends can be dimensioned.</summary>
    private const int MaxPoints = 2000;

    private static string ShapeOf(Entity e, List<AnchorPoint> points) =>
        $"{e.GetType().Name}:{points.Count(p => p.Kind == AnchorKind.End)}/{points.Count(p => p.Kind == AnchorKind.Center)}";

    /// <summary>
    /// The points of an object: corners and ends, middles of straight edges, centres of circles and arcs, the four outermost
    /// points of a circle. None of texts, meshes, pictures and objects turned out of the XY plane.
    /// </summary>
    public static List<AnchorPoint> PointsOf(Entity e)
    {
        var result = new List<AnchorPoint>();
        if (e is SurfaceEntity or TextEntity or ImageEntity || !e.Transform.KeepsArcs) return result;
        if (e is PointListEntity list)
        {
            result.AddRange(list.WorldPoints().Select((p, i) => new AnchorPoint("v" + i, p.XY, AnchorKind.End)));
            return result;
        }
        var paths = e is DashedLineEntity ? DashedLineEntity.LinesOf(e) : e.ToPaths().ToList();
        var form = e is SplineEntity || paths.Sum(p => p.Count) > MaxPoints;
        int v = 0, m = 0, c = 0;
        foreach (var path in paths.Where(p => p.Count > 0))
        {
            if (form)
            {
                result.Add(new AnchorPoint("v" + v++, path.StartPoint.XY, AnchorKind.End));
                if (!path.Closed) result.Add(new AnchorPoint("v" + v++, path.EndPoint.XY, AnchorKind.End));
                continue;
            }
            var arcs = path.Segments().Where(s => s.IsArc).Select(s => s.ToArc()).ToList();
            var circle = path.Closed && arcs.Count == path.SegmentCount && Math.Abs(Math.Abs(arcs.Sum(a => a.Sweep)) - Angles.TwoPi) < 1e-6 &&
                         arcs.All(a => Same(a, arcs[0]));
            if (circle)
                for (var q = 0; q < 4; q++)
                    result.Add(new AnchorPoint("v" + v++, arcs[0].Center + Point2.FromAngle(q * Math.PI / 2, arcs[0].Radius), AnchorKind.End));
            else
                result.AddRange(path.Vertices.Select(p => new AnchorPoint("v" + v++, p.XY, AnchorKind.End)));
            Arc2? last = null;
            foreach (var s in path.Segments())
            {
                if (!s.IsArc)
                {
                    result.Add(new AnchorPoint("m" + m++, (s.Start.XY + s.End.XY) / 2, AnchorKind.Middle));
                    last = null;
                    continue;
                }
                var arc = s.ToArc();
                // The pieces of a half circle or more are one arc.
                if (last is { } l && Same(l, arc)) continue;
                result.Add(new AnchorPoint("c" + c++, arc.Center, AnchorKind.Center, arc.Radius));
                last = arc;
            }
        }
        return result;

        static bool Same(Arc2 a, Arc2 b) => Point2.Distance(a.Center, b.Center) < 1e-4 * a.Radius && Math.Abs(a.Radius - b.Radius) < 1e-4 * a.Radius;
    }

    /// <summary>
    /// Follows the object. When it has other points than before, or is gone (converted, joined), the point is taken over
    /// that lies where this one was; without one the anchor is lost.
    /// </summary>
    internal void Follow(CadDocument doc, Dictionary<Entity, List<AnchorPoint>> cache)
    {
        List<AnchorPoint> Points(Entity e) => cache.TryGetValue(e, out var p) ? p : cache[e] = PointsOf(e);
        if (doc.FindEntity(Entity) is { } own)
        {
            var points = Points(own);
            var shape = ShapeOf(own, points);
            if (!Lost && shape == Shape && points.FirstOrDefault(p => p.Key == Key) is { Key: not null } same)
            {
                Take(same, shape);
                return;
            }
            if (points.FirstOrDefault(Here) is { Key: not null } there)
            {
                Take(there, shape);
                return;
            }
        }
        foreach (var e in doc.AllEntities())
            if (e.Id != Entity && Points(e).FirstOrDefault(Here) is { Key: not null } there)
            {
                Entity = e.Id;
                Take(there, ShapeOf(e, Points(e)));
                return;
            }
        Lost = true;

        bool Here(AnchorPoint p) => p.Kind == Kind && Point2.Distance(p.At, At) < 1e-6 && Math.Abs(p.Radius - Radius) < 1e-6;
    }
}

/// <summary>
/// A dimension placed in the drawing (Draw ▸ Dimension). It holds on to points of drawing objects and shows their
/// distance as it is now. It is no drawing object: operations do not see it, and CamBam ignores it in the file.
/// </summary>
public sealed class DrawingDimension
{
    [Browsable(false)] public DrawingDimensionKind Kind { get; set; }
    [Browsable(false)] public List<DimensionAnchor> Anchors { get; } = [];

    /// <summary>Middle of the label, relative to the middle of what is measured (the centre, the vertex of an angle).</summary>
    [Browsable(false)] public Point2 Label { get; set; }

    [Browsable(false)] public bool Lost => Anchors.Any(a => a.Lost);

    /// <summary>How many anchors a kind has.</summary>
    public static int AnchorCount(DrawingDimensionKind kind) => kind switch
    {
        DrawingDimensionKind.Radius or DrawingDimensionKind.Diameter => 1,
        DrawingDimensionKind.ToLine => 3,
        DrawingDimensionKind.Angle => 4,
        _ => 2,
    };

    /// <summary>The dimension as one of a sketch, which knows how to measure and draw it.</summary>
    public (Sketch Sketch, SketchConstraint Constraint) ToSketch()
    {
        var s = new Sketch();
        var at = Anchors.Select(a => a.At).ToList();
        int Point(int i) => s.AddPoint(at[i]).Id;
        int Line(int i) => s.AddLine(at[i], at[i + 1]).Id;
        var c = Kind switch
        {
            DrawingDimensionKind.Radius => s.AddConstraint(ConstraintKind.Radius, [s.AddCircle(at[0], Anchors[0].Radius).Id]),
            DrawingDimensionKind.Diameter => s.AddConstraint(ConstraintKind.Diameter, [s.AddCircle(at[0], Anchors[0].Radius).Id]),
            DrawingDimensionKind.Angle => s.AddConstraint(ConstraintKind.Angle, [Line(0), Line(2)]),
            DrawingDimensionKind.ToLine => s.AddConstraint(ConstraintKind.Distance, [Point(0), Line(1)]),
            DrawingDimensionKind.Horizontal => s.AddConstraint(ConstraintKind.HorizontalDistance, [Point(0), Point(1)]),
            DrawingDimensionKind.Vertical => s.AddConstraint(ConstraintKind.VerticalDistance, [Point(0), Point(1)]),
            _ => s.AddConstraint(ConstraintKind.Distance, [Point(0), Point(1)]),
        };
        (c.LabelX, c.LabelY) = (Label.X, Label.Y);
        return (s, c);
    }

    [Browsable(false)]
    public double Value
    {
        get
        {
            var (s, c) = ToSketch();
            return s.Measure(c);
        }
    }

    public SketchDimensionLayout Layout(double minRadius, double tiny)
    {
        var (s, c) = ToSketch();
        return SketchDimensionLayout.Of(s, c, minRadius, tiny);
    }

    /// <summary>Puts the middle of the label at a point of the drawing.</summary>
    public void MoveLabel(Point2 to)
    {
        var before = Label;
        Label = new Point2(0, 0);
        var (s, c) = ToSketch();
        Label = to - SketchDimensionLayout.Of(s, c, 0, 0).LabelAt;
        if (!double.IsFinite(Label.X) || !double.IsFinite(Label.Y)) Label = before;
    }

    /// <summary>
    /// Places a new dimension at a point: the distance of two points along X above or below them, along Y beside them, else
    /// straight; an angle on the side of its lines where the point is.
    /// </summary>
    public void Place(Point2 to)
    {
        if (Kind is DrawingDimensionKind.Distance or DrawingDimensionKind.Horizontal or DrawingDimensionKind.Vertical)
        {
            var (a, b) = (Anchors[0].At, Anchors[1].At);
            var (dx, dy) = (Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
            var overX = to.X >= Math.Min(a.X, b.X) && to.X <= Math.Max(a.X, b.X);
            var overY = to.Y >= Math.Min(a.Y, b.Y) && to.Y <= Math.Max(a.Y, b.Y);
            Kind = dx < 1e-9 || dy < 1e-9 || overX == overY ? DrawingDimensionKind.Distance
                : overX ? DrawingDimensionKind.Horizontal : DrawingDimensionKind.Vertical;
        }
        else if (Kind == DrawingDimensionKind.Angle)
        {
            var (a, b, c, d) = (Anchors[0].At, Anchors[1].At, Anchors[2].At, Anchors[3].At);
            if (SketchDimensionLayout.Intersection(a, b, c, d) is { } vertex)
            {
                var (u, v, w) = (b - a, d - c, to - vertex);
                var det = u.X * v.Y - u.Y * v.X;
                // The label as a sum of the two directions: a negative share turns that line round.
                if ((w.X * v.Y - w.Y * v.X) / det < 0) (Anchors[0], Anchors[1]) = (Anchors[1], Anchors[0]);
                if ((u.X * w.Y - u.Y * w.X) / det < 0) (Anchors[2], Anchors[3]) = (Anchors[3], Anchors[2]);
            }
        }
        MoveLabel(to);
    }
}
