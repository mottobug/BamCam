using System.Globalization;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.Core.Sketching;

/// <summary>
/// Convert Entities (as in SolidWorks): the lines, arcs and circles of an object of the drawing taken into a sketch.
/// They are fixed where the object is (the sketch can dimension to them) and remember where they came from
/// (<see cref="SketchGeometry.Source"/>), so that they follow the object when it changes: <see cref="Update"/>.
/// </summary>
public static class SketchExternal
{
    /// <summary>
    /// Takes the outlines of <paramref name="entity"/> into the sketch; <paramref name="toLocal"/> turns drawing
    /// coordinates into the sketch's. Returns the ids of the new geometry and constraints; empty and the reason in
    /// <paramref name="error"/> when the object has no lines, arcs or circles.
    /// </summary>
    public static List<int> TakeOver(Sketch s, Entity entity, Func<Point2, Point2> toLocal, out string? error)
    {
        error = null;
        var made = new List<int>();
        var paths = entity.ToPaths().ToList();
        for (var pi = 0; pi < paths.Count; pi++)
        {
            var path = paths[pi];
            if (FullCircle(path) is var (centre, radius))
            {
                var (c, r) = LocalCircle(centre, radius, toLocal);
                var circle = s.AddCircle(c, r);
                circle.Source = Key(entity.Id, pi, "circle");
                made.Add(circle.Id);
                made.AddRange(Pin(s, circle, [c], r, null));
                continue;
            }
            var segments = path.Segments().ToList();
            for (var si = 0; si < segments.Count; si++)
            {
                if (Local(segments[si], toLocal) is not { } local) continue;
                var g = local.IsArc ? s.AddArc(local.Centre, local.Start, local.End) : s.AddLine(local.Start, local.End);
                g.Source = Key(entity.Id, pi, si.ToString(CultureInfo.InvariantCulture));
                made.Add(g.Id);
                made.AddRange(Pin(s, g, local.IsArc ? [local.Centre, local.Start, local.End] : [local.Start, local.End], 0, local.Centre));
            }
        }
        if (made.Count == 0) error = T("Convert Entities: the object has no lines, arcs or circles.");
        return made;
    }

    /// <summary>
    /// Moves the geometry taken over to where its objects are now (they may have changed since); <paramref name="find"/>
    /// finds an object of the drawing by its id. Returns how many were moved; <paramref name="missing"/> counts those
    /// whose object (or its line, arc or circle) is gone: they stay where they were.
    /// </summary>
    public static int Update(Sketch s, Func<int, Entity?> find, Func<Point2, Point2> toLocal, out int missing)
    {
        missing = 0;
        var moved = 0;
        foreach (var g in s.Geometry.Where(g => g.Source != null).ToList())
        {
            if (Parse(g.Source!) is not var (entityId, pi, part) || find(entityId) is not { } entity
                || entity.ToPaths().ElementAtOrDefault(pi) is not { } path)
            {
                missing++;
                continue;
            }
            Point2[] points;
            double radius = 0;
            Point2? centre = null;
            if (part == "circle")
            {
                if (FullCircle(path) is not var (c, r) || g.Kind != SketchGeometryKind.Circle)
                {
                    missing++;
                    continue;
                }
                var (lc, lr) = LocalCircle(c, r, toLocal);
                points = [lc];
                radius = lr;
            }
            else
            {
                var segments = path.Segments().ToList();
                if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var si) || si >= segments.Count
                    || Local(segments[si], toLocal) is not { } local || local.IsArc != (g.Kind == SketchGeometryKind.Arc))
                {
                    missing++;
                    continue;
                }
                points = local.IsArc ? [local.Centre, local.Start, local.End] : [local.Start, local.End];
                centre = local.Centre;
            }
            var before = g.Points.Select(s.P).ToList();
            var changed = points.Where((p, i) => Point2.Distance(p, before[i]) > 1e-9).Any()
                          || g.Kind == SketchGeometryKind.Circle && Math.Abs(g.Radius - radius) > 1e-9;
            if (!changed) continue;
            s.Constraints.RemoveAll(c => c.Kind == ConstraintKind.Fix && c.Refs.Length == 1 && (c.Refs[0] == g.Id || g.Points.Contains(c.Refs[0])));
            Pin(s, g, points, radius, centre);
            moved++;
        }
        return moved;
    }

    /// <summary>Puts the points of taken-over geometry where they belong and fixes them there.</summary>
    private static List<int> Pin(Sketch s, SketchGeometry g, Point2[] points, double radius, Point2? centre)
    {
        var made = new List<int>();
        for (var i = 0; i < points.Length; i++) s.Point(g.Points[i])!.Position = points[i];
        switch (g.Kind)
        {
            case SketchGeometryKind.Circle:
                g.Radius = radius;
                made.Add(s.AddConstraint(ConstraintKind.Fix, [g.Points[0]], [points[0].X, points[0].Y]).Id);
                made.Add(s.AddConstraint(ConstraintKind.Fix, [g.Id], [radius]).Id);
                break;
            case SketchGeometryKind.Arc:
            {
                made.Add(s.AddConstraint(ConstraintKind.Fix, [g.Points[0]], [points[0].X, points[0].Y]).Id);
                made.Add(s.AddConstraint(ConstraintKind.Fix, [g.Points[1]], [points[1].X, points[1].Y]).Id);
                // The end: its radius holds it on the circle, the fix along the circle there.
                var tangent = (points[2] - points[0]).Normalized();
                tangent = new Point2(-tangent.Y, tangent.X);
                made.Add(s.AddConstraint(ConstraintKind.Fix, [g.Points[2]], [points[2].X, points[2].Y, 3, tangent.X, tangent.Y]).Id);
                break;
            }
            default:
                foreach (var (p, i) in points.Select((p, i) => (p, i)))
                    made.Add(s.AddConstraint(ConstraintKind.Fix, [g.Points[i]], [p.X, p.Y]).Id);
                break;
        }
        return made;
    }

    private static string Key(int entityId, int path, string part) => string.Create(CultureInfo.InvariantCulture, $"{entityId}:{path}:{part}");

    private static (int Entity, int Path, string Part)? Parse(string source)
    {
        var parts = source.Split(':');
        return parts.Length == 3 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var e)
               && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)
            ? (e, p, parts[2])
            : null;
    }

    /// <summary>A closed path of arcs round one centre (as a circle is drawn): its centre and radius.</summary>
    private static (Point2 Centre, double Radius)? FullCircle(Path2 path)
    {
        if (!path.Closed) return null;
        var segments = path.Segments().ToList();
        if (segments.Count == 0 || !segments.All(s => s.IsArc)) return null;
        var arcs = segments.Select(s => s.ToArc()).ToList();
        var first = arcs[0];
        if (!arcs.All(a => Point2.Distance(a.Center, first.Center) < 1e-9 && Math.Abs(a.Radius - first.Radius) < 1e-9)) return null;
        return Math.Abs(Math.Abs(arcs.Sum(a => a.Sweep)) - 2 * Math.PI) < 1e-6 ? (first.Center, first.Radius) : null;
    }

    private static (Point2 Centre, double Radius) LocalCircle(Point2 centre, double radius, Func<Point2, Point2> toLocal)
    {
        var c = toLocal(centre);
        return (c, Point2.Distance(c, toLocal(centre + new Point2(radius, 0))));
    }

    /// <summary>A segment in sketch coordinates; an arc counter-clockwise from start to end, as sketch arcs run.</summary>
    private static (bool IsArc, Point2 Start, Point2 End, Point2 Centre)? Local(Segment seg, Func<Point2, Point2> toLocal)
    {
        var a = toLocal(seg.Start.XY);
        var b = toLocal(seg.End.XY);
        if (!seg.IsArc) return Point2.Distance(a, b) < 1e-9 ? null : (false, a, b, default);
        var arc = seg.ToArc();
        if (Arc2.FromThreePoints(a, toLocal(arc.PointAt(0.5)), b) is not { } local) return null;
        return local.Sweep > 0 ? (true, a, b, local.Center) : (true, b, a, local.Center);
    }
}
