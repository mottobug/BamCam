using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Drawing;

/// <summary>
/// Interactive control-point editing (double-click an object): drag square handles to move points.
/// Polylines, lines and point lists expose their vertices; circles expose centre and rim.
/// Splines show anchors (red circles) and tangent handles (yellow squares); a handle drags the opposite handle
/// of its anchor along unless Ctrl is held.
/// Polylines and lines: Shift + click on a segment adds a point there (an arc is split into two arcs of the same
/// circle) and drags it at once; Del deletes the point under the cursor, or else the one clicked last (point lists too).
/// Enter, middle click or Esc leaves the edit mode.
/// </summary>
public sealed class EditPointsTool(Entity entity) : ViewTool
{
    public override bool PicksPoints => true;

    // Del must reach this tool before the Delete shortcut of the main window (which deletes the whole object).
    public override bool WantsPlainKeys => true;

    private int _dragIndex = -1;
    private bool _recorded;

    public override string Prompt => entity is SplineEntity
        ? T("Edit spline: drag points and tangent handles, Ctrl = move a handle alone  [Enter / Esc = finish]")
        : entity is PolylineEntity or LineEntity
            ? T("Edit: drag the handles, Shift + click on a segment adds a point, Del deletes one  [Enter / Esc = finish]")
            : T("Edit: drag the handles  [Enter / Esc = finish]");

    /// <summary>The handle clicked last (drawn filled) and the one under the cursor: what Del deletes.</summary>
    private int _selectedIndex = -1;
    private int _hoverIndex = -1;

    /// <summary>The handle within 6 pixels of a screen point, or −1.</summary>
    private int HandleAt(Point screen)
    {
        var handles = Handles();
        for (var i = 0; i < handles.Count; i++)
        {
            var s = Host.View.ToScreen(handles[i]);
            if (Math.Abs(s.X - screen.X) <= 6 && Math.Abs(s.Y - screen.Y) <= 6) return i;
        }
        return -1;
    }

    /// <summary>Deletes a point of a polyline, line or point list (as one undo step); false when it cannot go.</summary>
    private bool DeletePoint(int index)
    {
        switch (entity)
        {
            case PolylineEntity p:
            {
                var vertices = p.Points.ToList();
                if (!PathEditing.RemoveVertex(vertices, p.Closed, index)) return false;
                Host.Session.Execute(T("Delete point"), () =>
                {
                    p.Points.Clear();
                    p.Points.AddRange(vertices);
                });
                return true;
            }
            case LineEntity l when index < l.Points.Count && l.Points.Count > 2:
                Host.Session.Execute(T("Delete point"), () => l.Points.RemoveAt(index));
                return true;
            case PointListEntity pl when index < pl.Points.Count && pl.Points.Count > 1:
                Host.Session.Execute(T("Delete point"), () => pl.Points.RemoveAt(index));
                return true;
        }
        return false;
    }

    /// <summary>Where Shift + click would add a point (shown while Shift is held over a segment).</summary>
    private Point2? _insertAt;

    /// <summary>The vertices of a polyline or line, for adding a point.</summary>
    private (List<Vertex> Vertices, bool Closed)? Vertices() => entity switch
    {
        PolylineEntity p => (p.Points.ToList(), p.Closed),
        LineEntity l => (l.Points.Select(v => new Vertex(v)).ToList(), false),
        _ => null,
    };

    /// <summary>Adds a point on the segment under <paramref name="world"/>; its index, or −1.</summary>
    private int InsertPoint(Point2 world)
    {
        if (Vertices() is not var (vertices, closed)) return -1;
        var index = PathEditing.InsertVertex(vertices, closed, world, Host.View.ToWorldLength(6));
        if (index < 0) return -1;
        Host.Session.BeginEdit();
        switch (entity)
        {
            case PolylineEntity p:
                p.Points.Clear();
                p.Points.AddRange(vertices);
                break;
            case LineEntity l:
                l.Points.Insert(index, vertices[index].Point);
                break;
        }
        return index;
    }

    private List<Point2> Handles()
    {
        var m = entity.Transform;
        return entity switch
        {
            PolylineEntity p => p.Points.Select(v => m.Transform(v.Point).XY).ToList(),
            LineEntity l => l.Points.Select(v => m.Transform(v).XY).ToList(),
            SplineEntity s => s.ControlPoints.Select(v => m.Transform(v).XY).ToList(),
            PointListEntity pl => pl.WorldPoints().Select(v => v.XY).ToList(),
            CircleEntity c => [m.Transform(c.Center).XY, m.Transform(c.Center).XY + new Point2(c.Radius * m.ScaleXY, 0)],
            RectEntity r => r.LocalPath.Vertices.Where((_, i) => r.CornerRadius <= 0 || i % 2 == 0).Select(v => m.Transform(v.Point).XY).Take(4).ToList(),
            _ => [],
        };
    }

    protected override void OnAttached()
    {
        // Edit in drawing coordinates.
        if (!entity.Transform.IsIdentity && entity is PolylineEntity or LineEntity or PointListEntity or CircleEntity or SplineEntity)
            entity.ApplyTransform(Matrix4.Identity);
        Host.Session.Select([entity]);
    }

    public override void PointerPressed(Point screen, Point2 world, PointerPointProperties props, KeyModifiers mods)
    {
        if (!props.IsLeftButtonPressed) return;
        if (HandleAt(screen) is var hit and >= 0)
        {
            _dragIndex = hit;
            _selectedIndex = hit;
            _recorded = false;
            Host.Invalidate();
            return;
        }
        // Polylines and lines: Shift + click on a segment adds a point and drags it.
        if (mods.HasFlag(KeyModifiers.Shift) && InsertPoint(Host.View.ToWorld(screen)) is var added and >= 0)
        {
            _dragIndex = added;
            _selectedIndex = added;
            _recorded = true;
            _insertAt = null;
            Host.Invalidate();
            return;
        }
        // Point lists: clicking empty space adds a point.
        if (entity is PointListEntity pl)
        {
            Host.Session.Execute(T("Add point"), () => pl.Points.Add(world.ToPoint3()));
            Host.Invalidate();
            return;
        }
        // Clicking elsewhere ends editing.
        Host.EndTool();
    }

    public override void PointerMoved(Point screen, Point2 world, KeyModifiers mods)
    {
        if (_dragIndex < 0)
        {
            var hover = HandleAt(screen);
            if (hover != _hoverIndex)
            {
                _hoverIndex = hover;
                Host.Invalidate();
            }
            var at = mods.HasFlag(KeyModifiers.Shift) && Vertices() is var (vertices, closed)
                ? PathEditing.NearestOnSegment(vertices, closed, Host.View.ToWorld(screen), Host.View.ToWorldLength(6))?.Point.XY
                : null;
            if (at != _insertAt)
            {
                _insertAt = at;
                Host.Invalidate();
            }
            return;
        }
        if (!_recorded)
        {
            Host.Session.BeginEdit();
            _recorded = true;
        }
        var i = _dragIndex;
        switch (entity)
        {
            case PolylineEntity p when i < p.Points.Count:
                p.Points[i] = p.Points[i] with { Point = new Point3(world.X, world.Y, p.Points[i].Point.Z) };
                break;
            case LineEntity l when i < l.Points.Count:
                l.Points[i] = new Point3(world.X, world.Y, l.Points[i].Z);
                break;
            case SplineEntity s when i < s.ControlPoints.Count:
                SplineEditing.MoveControlPoint(s, i, new Point3(world.X, world.Y, s.ControlPoints[i].Z), linked: !mods.HasFlag(KeyModifiers.Control));
                break;
            case PointListEntity pl when i < pl.Points.Count:
                pl.Points[i] = new Point3(world.X, world.Y, pl.Points[i].Z);
                break;
            case CircleEntity c when i == 0:
                c.Center = new Point3(world.X, world.Y, c.Center.Z);
                break;
            case CircleEntity c:
                c.Diameter = 2 * Point2.Distance(c.Center.XY, world);
                break;
            case RectEntity r:
            {
                // Opposite corner stays fixed.
                var corners = new[]
                {
                    r.LowerLeft.XY, r.LowerLeft.XY + new Point2(r.Width, 0),
                    r.LowerLeft.XY + new Point2(r.Width, r.Height), r.LowerLeft.XY + new Point2(0, r.Height),
                };
                var fixedCorner = corners[(i + 2) % 4];
                var nr = RectEntity.FromCorners(fixedCorner, world, r.CornerRadius);
                r.LowerLeft = nr.LowerLeft with { Z = r.LowerLeft.Z };
                r.Width = nr.Width;
                r.Height = nr.Height;
                break;
            }
        }
        Host.Invalidate();
    }

    public override void PointerReleased(Point screen, Point2 world, MouseButton button, KeyModifiers mods)
    {
        if (button == MouseButton.Middle)
        {
            Host.EndTool();
            return;
        }
        if (_dragIndex >= 0 && _recorded) Host.Session.NotifyChanged();
        _dragIndex = -1;
    }

    public override bool KeyDown(Key key, KeyModifiers mods)
    {
        if (key is Key.Enter or Key.Return or Key.Escape)
        {
            Host.EndTool();
            return true;
        }
        // Del deletes the point under the cursor, or else the one clicked last; in the edit mode it never deletes the
        // whole object.
        if (key == Key.Delete && entity is PointListEntity or PolylineEntity or LineEntity)
        {
            var index = _hoverIndex >= 0 ? _hoverIndex : _selectedIndex;
            if (_dragIndex < 0 && index >= 0 && DeletePoint(index))
            {
                _selectedIndex = -1;
                _hoverIndex = -1;
                Host.Invalidate();
            }
            return true;
        }
        return false;
    }

    public override void RenderOverlay(DrawingContext dc, ViewTransform view)
    {
        var pen = new Pen(Brushes.Yellow, 1);
        if (entity is SplineEntity spline)
        {
            RenderSpline(dc, view, spline, pen);
            return;
        }
        var handles = Handles();
        for (var i = 0; i < handles.Count; i++)
        {
            var s = view.ToScreen(handles[i]);
            // The point Del would delete: filled.
            var marked = i == (_hoverIndex >= 0 ? _hoverIndex : _selectedIndex) && entity is PolylineEntity or LineEntity or PointListEntity;
            dc.DrawRectangle(marked ? Brushes.Yellow : Brushes.Black, pen, new Rect(s.X - 4, s.Y - 4, 8, 8));
        }
        if (_insertAt is { } insert)
        {
            // Where Shift + click adds a point: a hollow circle with a plus.
            var s = view.ToScreen(insert);
            dc.DrawEllipse(null, new Pen(Brushes.Yellow, 1.5), s, 5, 5);
            dc.DrawLine(pen, s + new Point(-3, 0), s + new Point(3, 0));
            dc.DrawLine(pen, s + new Point(0, -3), s + new Point(0, 3));
        }
    }

    /// <summary>Anchors as red circles, tangent handles as yellow squares connected to their anchor.</summary>
    private void RenderSpline(DrawingContext dc, ViewTransform view, SplineEntity s, IPen handlePen)
    {
        var pts = Handles();
        var chain = SplineEditing.IsBezierChain(s);
        var linePen = new Pen(new SolidColorBrush(Color.FromArgb(160, 200, 200, 200)), 1, DashStyle.Dash);
        if (chain)
        {
            for (var i = 0; i < pts.Count; i++)
            {
                if (SplineEditing.IsAnchor(i)) continue;
                var anchor = i % 3 == 1 ? i - 1 : i + 1;
                dc.DrawLine(linePen, view.ToScreen(pts[anchor]), view.ToScreen(pts[i]));
            }
        }
        else
        {
            // General NURBS: the control polygon.
            for (var i = 1; i < pts.Count; i++) dc.DrawLine(linePen, view.ToScreen(pts[i - 1]), view.ToScreen(pts[i]));
        }
        var anchorPen = new Pen(Brushes.Red, 1.5);
        for (var i = 0; i < pts.Count; i++)
        {
            var p = view.ToScreen(pts[i]);
            if (chain && SplineEditing.IsAnchor(i)) dc.DrawEllipse(Brushes.Black, anchorPen, p, 4.5, 4.5);
            else dc.DrawRectangle(Brushes.Black, handlePen, new Rect(p.X - 3.5, p.Y - 3.5, 7, 7));
        }
    }
}