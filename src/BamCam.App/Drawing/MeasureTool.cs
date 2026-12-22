using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using BamCam.Core.Cad;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Drawing;

/// <summary>
/// Tools ▸ Measure (M), as in SolidWorks: click points or objects, the results go to the message window.
/// <list type="bullet">
/// <item>A point of an object (with object snaps) or a free point: two points give distance, dX, dY and angle.</item>
/// <item>An object (clicked on its line): its line or arc segment (length, angle; radius, diameter, arc length),
/// a circle, and the whole polyline (length, area when closed).</item>
/// <item>A second object or point: the shortest distance (shown in the drawing), the distance of the centres, the angle
/// between two lines or the distance of two parallel ones.</item>
/// <item>Ctrl + click: an angle from three points, the vertex first, then a point on each leg.</item>
/// </list>
/// The tool stays on for the next measurement; Esc ends it.
/// </summary>
public sealed class MeasureTool(Action<string> log) : DrawTool
{
    /// <summary>A click: a point, or an object with the segment clicked on; <paramref name="Space"/>: a point of an object in space (with its Z).</summary>
    private sealed record Pick(Point2 At, Entity? Entity, Path2? Path, Segment? Segment, Point3? Space = null);

    private Pick? _first;

    /// <summary>The point of an object in space under the cursor (shown, and taken by a click), or null.</summary>
    private Point3? _hover;

    /// <summary>The last distance measured in space, drawn until the next click.</summary>
    private (Point3 A, Point3 B)? _shown3;

    // Measures in every view, also seeing the XY plane edge-on: it takes points of objects in space (issue 61).
    public override bool PicksInSpace => true;

    // An angle from three points (the first click with Ctrl): the vertex, then a point on each leg.
    private Point2? _vertex;
    private Point2? _leg;

    /// <summary>The last angle measured: vertex and the two leg points, drawn until the next click.</summary>
    private (Point2 Vertex, Point2 A, Point2 B)? _shownAngle;

    /// <summary>The shortest distance of the last two picks, drawn until the next click.</summary>
    private (Point2 A, Point2 B)? _shown;

    public override string Prompt => _vertex != null
        ? _leg == null ? T("Angle: click a point on the first leg") : T("Angle: click a point on the second leg")
        : _first == null
            ? T("Measure: click a point or an object (Ctrl + click: angle from three points, the vertex first)")
            : T("Click a second point or object (Esc: done)");

    protected override bool HasPendingInput => _first != null || _vertex != null;

    protected override void Reset()
    {
        _first = null;
        _shown = null;
        _shown3 = null;
        _vertex = null;
        _leg = null;
        _shownAngle = null;
    }

    private static string N(double v) => v.ToString("0.####", System.Globalization.CultureInfo.CurrentCulture);
    private static string A(double v) => v.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);

    public override void PointerPressed(Point screen, Point2 world, PointerPointProperties props, KeyModifiers mods)
    {
        if (!props.IsLeftButtonPressed) return;
        var pick = PickAt(screen, world);
        _shown = null;
        _shown3 = null;
        _shownAngle = null;
        if (_vertex is { } vertex)
        {
            if (_leg is not { } leg) _leg = pick.At;
            else
            {
                ReportAngle(vertex, leg, pick.At);
                _vertex = null;
                _leg = null;
            }
            Host.SetPrompt(Prompt);
            Host.Invalidate();
            return;
        }
        if (_first == null && mods.HasFlag(KeyModifiers.Control))
        {
            _vertex = pick.At;
            Host.SetPrompt(Prompt);
            Host.Invalidate();
            return;
        }
        if (_first is not { } first)
        {
            _first = pick;
            if (pick.Entity != null) Describe(pick);
            else if (pick.Space is { } p) log(F("Measure: point X {0}  Y {1}  Z {2}", N(p.X), N(p.Y), N(p.Z)));
            Host.SetPrompt(Prompt);
            Host.Invalidate();
            return;
        }
        Compare(first, pick);
        _first = null;
        Host.SetPrompt(Prompt);
        Host.Invalidate();
    }

    /// <summary>
    /// A point of an object in space under the cursor (outside the top view, or where the object snap caught a point in
    /// the top view: then with its Z); else a snapped point of an object; else the object under the cursor; else the
    /// (grid) point.
    /// </summary>
    private Pick PickAt(Point screen, Point2 world)
    {
        // Where the XY plane is seen edge-on (XZ, YZ) a point of it says nothing: a point of an object, else the point
        // under the cursor (issue 61: looking exactly along X or Y the cursor stuck to Z = 0).
        if (Host.View.SeesXYEdgeOn)
        {
            var at = SpacePoint(screen) ?? FreeSpacePoint(screen);
            return new Pick(at.XY, null, null, null, at);
        }
        if ((!Host.View.IsTopView || Host.SnappedToObject) && SpacePoint(screen) is { } p)
            return new Pick(p.XY, null, null, null, p);
        if (Host.SnappedToObject) return new Pick(world, null, null, null);
        var hit = Host.HitTest(screen).FirstOrDefault(e => e is not SurfaceEntity);
        if (hit != null && Measure.NearestSegment(hit, Host.View.ToWorld(screen)) is var (path, segment))
            return new Pick(Measure.Closest(segment, Host.View.ToWorld(screen)), hit, path, segment);
        return new Pick(world, null, null, null);
    }

    /// <summary>
    /// The point of an object nearest the cursor on the screen, within a few pixels, with its height: corners and ends of
    /// the outlines, centres of arcs and circles, corners of meshes. Of points alike near, the one nearest the viewer.
    /// While the pointer only moves (<paramref name="hover"/>) large meshes are left out, so that it stays quick; a click
    /// takes them.
    /// </summary>
    private Point3? SpacePoint(Point screen, bool hover = false)
    {
        const double catchPixels = 8;
        var view = Host.View;
        Point3? best = null;
        double bestDistance = catchPixels, bestDepth = double.NegativeInfinity;
        void Try(Point3 p)
        {
            var s = view.ToScreen(p);
            var d = Math.Sqrt((s.X - screen.X) * (s.X - screen.X) + (s.Y - screen.Y) * (s.Y - screen.Y));
            if (d > catchPixels) return;
            var depth = view.Rotate(p).Z;
            if (d < bestDistance - 0.5 || (Math.Abs(d - bestDistance) <= 0.5 && depth > bestDepth))
                (best, bestDistance, bestDepth) = (p, d, depth);
        }
        foreach (var e in Host.Session.Document.Layers.Where(l => l.Visible).SelectMany(l => l.Entities).Where(e => !e.Hidden))
        {
            if (e is SurfaceEntity surface)
            {
                if (hover && surface.Vertices.Count > 100_000) continue;
                foreach (var v in surface.WorldVertices()) Try(v);
                continue;
            }
            if (e is PointListEntity points)
            {
                foreach (var v in points.Points) Try(points.Transform.IsIdentity ? v : points.Transform.Transform(v));
                continue;
            }
            if (e is CircleEntity circle) Try(circle.Transform.Transform(circle.Center));
            foreach (var path in e.ToPaths())
            {
                foreach (var v in path.Vertices) Try(v.Point);
                foreach (var s in path.Segments().Where(s => s.IsArc)) Try(s.ToArc().Center.ToPoint3(s.Start.Z));
            }
        }
        return best;
    }

    /// <summary>
    /// A point under the cursor where no object point is near, on the plane facing the viewer: through the first point
    /// when there is one in space (so that the distance to it lies in the plane of the view), else through the origin.
    /// </summary>
    private Point3 FreeSpacePoint(Point screen) =>
        Host.View.OnViewPlane(screen, _first?.Space is { } first ? Host.View.Rotate(first).Z : 0);

    public override Point3? SpaceCursor(Point screen) => _hover ?? FreeSpacePoint(screen);

    public override void PointerMoved(Point screen, Point2 world, KeyModifiers mods)
    {
        base.PointerMoved(screen, world, mods);
        var hover = Host.View.IsTopView ? null : SpacePoint(screen, hover: true);
        var free = Host.View.SeesXYEdgeOn && hover == null ? FreeSpacePoint(screen) : (Point3?)null;
        if (hover != _hover || free != _free)
        {
            _hover = hover;
            _free = free;
            Host.Invalidate();
        }
    }

    /// <summary>Where the XY plane is seen edge-on and no object point is near: the point a click takes.</summary>
    private Point3? _free;

    private static string Name(Entity e) => T(e.TypeName);

    /// <summary>The radius of a circle with its transform, also turned in space; null when it is scaled to an ellipse.</summary>
    private static double? RadiusOf(CircleEntity circle)
    {
        var (m, c, r) = (circle.Transform, circle.Center, circle.Radius);
        double Along(double x, double y) => Point3.Distance(m.Transform(c), m.Transform(new Point3(c.X + x * r, c.Y + y * r, c.Z)));
        var (a, b, d) = (Along(1, 0), Along(0, 1), Along(Math.Sqrt(0.5), Math.Sqrt(0.5)));
        return Math.Abs(a - b) <= 1e-6 * a && Math.Abs(a - d) <= 1e-6 * a ? a : null;
    }

    /// <summary>The values of a clicked object.</summary>
    private void Describe(Pick pick)
    {
        var e = pick.Entity!;
        if (e is CircleEntity circle && RadiusOf(circle) is { } r)
        {
            var c = circle.Transform.Transform(circle.Center);
            log(F("Measure: circle, diameter {0}, radius {1}, circumference {2}, area {3}, centre {4}, {5}",
                N(2 * r), N(r), N(2 * Math.PI * r), N(Math.PI * r * r), N(c.X), N(c.Y)));
            return;
        }
        if (pick.Segment is { } s)
        {
            if (s.IsArc)
            {
                var arc = s.ToArc();
                log(F("Measure: {0}, arc: radius {1}, diameter {2}, length {3}, angle {4}°, centre {5}, {6}",
                    Name(e), N(arc.Radius), N(2 * arc.Radius), N(arc.Length), A(Math.Abs(Angles.ToDegrees(arc.Sweep))), N(arc.Center.X), N(arc.Center.Y)));
            }
            else
            {
                var d = s.End.XY - s.Start.XY;
                log(F("Measure: {0}, line: length {1}, dX {2}, dY {3}, angle {4}°",
                    Name(e), N(d.Length), N(d.X), N(d.Y), A(Angles.ToDegrees(Angles.Normalize(d.Angle)))));
            }
        }
        // More than one segment: the whole object too.
        var paths = e.ToPaths().ToList();
        if (paths.Sum(p => p.SegmentCount) > 1)
        {
            var length = paths.Sum(p => p.Length);
            if (paths.Count == 1 && paths[0].Closed && MassProperties.Area([paths[0]]) is { } area)
                log(F("  whole {0}: length {1}, area {2}", Name(e), N(length), N(area.Area)));
            else
                log(F("  whole {0}: length {1}", Name(e), N(length)));
        }
    }

    /// <summary>The centre of a clicked circle or arc.</summary>
    private static Point2? Centre(Pick p) => p.Entity switch
    {
        CircleEntity c => c.Transform.Transform(c.Center).XY,
        _ when p.Segment is { IsArc: true } s => s.ToArc().Center,
        _ => null,
    };

    /// <summary>Two picks: points, objects or one of each.</summary>
    private void Compare(Pick a, Pick b)
    {
        // Two points of objects in space: the distance between them in space.
        if (a.Space is { } pa && b.Space is { } pb)
        {
            var d3 = pb - pa;
            log(F("Measure: distance {0}  dX {1}  dY {2}  dZ {3}", N(Point3.Distance(pa, pb)), N(d3.X), N(d3.Y), N(d3.Z)));
            log(F("  from {0}, {1}, {2} to {3}, {4}, {5}", N(pa.X), N(pa.Y), N(pa.Z), N(pb.X), N(pb.Y), N(pb.Z)));
            if (Math.Abs(d3.Z) > 1e-9) log(F("  in the XY plane {0}", N(Math.Sqrt(d3.X * d3.X + d3.Y * d3.Y))));
            _shown3 = (pa, pb);
            return;
        }
        if (a.Entity == null && b.Entity == null)
        {
            var d = b.At - a.At;
            log(F("Measure: distance {0:0.####}  dX {1:0.####}  dY {2:0.####}  angle {3:0.##}°", d.Length, d.X, d.Y, Angles.ToDegrees(d.Angle)));
            _shown = (a.At, b.At);
            return;
        }
        if (b.Entity != null && a.Entity == null) (a, b) = (b, a);
        if (b.Entity == null)
        {
            // An object and a point.
            var path = a.Entity is CircleEntity ? a.Entity.ToPaths().First() : a.Path!;
            var q = Measure.Closest(path, b.At);
            var d = b.At - q;
            log(F("Measure: shortest distance {0} from {1}  dX {2}  dY {3}", N(d.Length), Name(a.Entity!), N(d.X), N(d.Y)));
            if (Centre(a) is { } c) log(F("  to the centre {0}  dX {1}  dY {2}", N(Point2.Distance(b.At, c)), N(b.At.X - c.X), N(b.At.Y - c.Y)));
            _shown = (q, b.At);
            return;
        }

        // Two objects: their whole outlines.
        var (distance, p, r) = a.Entity!.ToPaths().SelectMany(x => b.Entity!.ToPaths().Select(y => Measure.Between(x, y)))
            .MinBy(t => t.Distance);
        if (ReferenceEquals(a.Entity, b.Entity) && a.Segment is { } s1 && b.Segment is { } s2)
            (distance, p, r) = Measure.Between(new Path2([new Vertex(s1.Start, s1.Bulge), new Vertex(s1.End)], false),
                new Path2([new Vertex(s2.Start, s2.Bulge), new Vertex(s2.End)], false));
        log(F("Measure: shortest distance {0}  dX {1}  dY {2}", N(distance), N(r.X - p.X), N(r.Y - p.Y)));
        _shown = (p, r);
        if (Centre(a) is { } ca && Centre(b) is { } cb)
            log(F("  centre to centre {0}  dX {1}  dY {2}", N(Point2.Distance(ca, cb)), N(cb.X - ca.X), N(cb.Y - ca.Y)));
        if (a.Segment is { } sa && b.Segment is { } sb && Measure.Angle(sa, sb) is { } angle)
        {
            if (angle < 1e-6) log(F("  the lines are parallel, {0} apart", N(Measure.ParallelDistance(sa, sb))));
            else log(F("  angle between the lines {0}° (and {1}°)", A(angle), A(180 - angle)));
        }
    }

    /// <summary>The angle at <paramref name="vertex"/> between the legs to <paramref name="a"/> and <paramref name="b"/>.</summary>
    private void ReportAngle(Point2 vertex, Point2 a, Point2 b)
    {
        var (u, v) = (a - vertex, b - vertex);
        if (u.Length < Tolerance.Epsilon || v.Length < Tolerance.Epsilon)
        {
            log(T("Measure: a leg point lies on the vertex; no angle."));
            return;
        }
        var angle = Angles.ToDegrees(Math.Acos(Math.Clamp(Point2.Dot(u, v) / (u.Length * v.Length), -1, 1)));
        log(F("Measure: angle {0}° at {1}, {2} (the other way round {3}°)", A(angle), N(vertex.X), N(vertex.Y), A(360 - angle)));
        log(F("  legs {0} and {1} long", N(u.Length), N(v.Length)));
        _shownAngle = (vertex, a, b);
    }

    /// <summary>A leg from the vertex and the arc of the angle between two directions.</summary>
    private static void DrawAngle(DrawingContext dc, ViewTransform view, IPen pen, Point2 vertex, Point2 a, Point2 b)
    {
        var c = view.ToScreen(vertex);
        dc.DrawLine(pen, c, view.ToScreen(a));
        dc.DrawLine(pen, c, view.ToScreen(b));
        Vector Leg(Point2 p) => new(view.ToScreen(p).X - c.X, view.ToScreen(p).Y - c.Y);
        var (sa, sb) = (Leg(a), Leg(b));
        if (sa.Length < 1 || sb.Length < 1) return;
        var r = Math.Min(30, Math.Min(sa.Length, sb.Length) * 0.6);
        var from = Math.Atan2(sa.Y, sa.X);
        var sweep = Math.Atan2(sb.Y, sb.X) - from;
        while (sweep > Math.PI) sweep -= 2 * Math.PI;
        while (sweep < -Math.PI) sweep += 2 * Math.PI;
        var arc = new StreamGeometry();
        using (var ctx = arc.Open())
        {
            const int steps = 24;
            ctx.BeginFigure(c + new Vector(Math.Cos(from), Math.Sin(from)) * r, false);
            for (var i = 1; i <= steps; i++)
            {
                var t = from + sweep * i / steps;
                ctx.LineTo(c + new Vector(Math.Cos(t), Math.Sin(t)) * r);
            }
            ctx.EndFigure(false);
        }
        dc.DrawGeometry(null, pen, arc);
    }

    public override void RenderOverlay(DrawingContext dc, ViewTransform view)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(255, 200, 0)), 2);
        if (_shownAngle is var (sv, sa, sb)) DrawAngle(dc, view, pen, sv, sa, sb);
        if (_vertex is { } vertex)
        {
            dc.DrawEllipse(pen.Brush, null, view.ToScreen(vertex), 3.5, 3.5);
            if (_leg is { } leg) DrawAngle(dc, view, PreviewPen, vertex, leg, Cursor);
            else dc.DrawLine(PreviewPen, view.ToScreen(vertex), view.ToScreen(Cursor));
        }
        if (_shown is var (a, b))
        {
            dc.DrawLine(pen, view.ToScreen(a), view.ToScreen(b));
            foreach (var p in new[] { a, b }) dc.DrawEllipse(pen.Brush, null, view.ToScreen(p), 3, 3);
        }
        if (_shown3 is var (a3, b3))
        {
            dc.DrawLine(pen, view.ToScreen(a3), view.ToScreen(b3));
            foreach (var p in new[] { a3, b3 }) dc.DrawEllipse(pen.Brush, null, view.ToScreen(p), 3, 3);
        }
        // The point in space a click would take: a small square, as the object snap shows its points.
        if (_hover is { } hover)
        {
            var h = view.ToScreen(hover);
            dc.DrawRectangle(null, pen, new Rect(h.X - 5, h.Y - 5, 10, 10));
        }
        if (_first is { } first)
        {
            var at = first.Space is { } s ? view.ToScreen(s) : view.ToScreen(first.At);
            dc.DrawEllipse(pen.Brush, null, at, 3.5, 3.5);
            if (first.Entity == null)
                dc.DrawLine(PreviewPen, at, view.ToScreen(_hover ?? _free ?? Cursor.ToPoint3()));
        }
    }
}
