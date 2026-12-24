using System.Globalization;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Drawing;

/// <summary>Draws the dimensions placed in the drawing (<see cref="DrawingDimension"/>).</summary>
public static class DimensionDrawing
{
    private static readonly Color Normal = Color.FromRgb(240, 220, 120);
    private static readonly Color Lost = Color.FromRgb(255, 90, 90);
    private static readonly Color Hover = Color.FromRgb(255, 255, 255);

    public static string TextOf(DrawingDimension d)
    {
        var value = Math.Round(d.Value, 3).ToString("0.###", Culture);
        return (d.Lost ? "? " : "") + d.Kind switch
        {
            DrawingDimensionKind.Radius => "R " + value,
            DrawingDimensionKind.Diameter => "Ø " + value,
            DrawingDimensionKind.Angle => value + "°",
            _ => value,
        };
    }

    private static FormattedText Format(DrawingDimension d, Color color) =>
        new(TextOf(d), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, new SolidColorBrush(color));

    private static Rect Box(FormattedText text, Point center) =>
        new(center.X - text.Width / 2 - 3, center.Y - text.Height / 2 - 1, text.Width + 6, text.Height + 2);

    /// <summary>The label on the screen.</summary>
    public static Rect LabelBox(ViewTransform view, DrawingDimension d) =>
        Box(Format(d, Normal), view.ToScreen(d.Layout(view.ToWorldLength(20), view.ToWorldLength(1)).LabelAt));

    public static void Draw(DrawingContext dc, ViewTransform view, DrawingDimension d, bool hover = false)
    {
        var color = hover ? Hover : d.Lost ? Lost : Normal;
        var layout = d.Layout(view.ToWorldLength(20), view.ToWorldLength(1));
        var pen = new Pen(new SolidColorBrush(color), 1, layout.Dotted ? DashStyle.Dot : null);
        foreach (var (a, b) in layout.Lines) dc.DrawLine(pen, view.ToScreen(a), view.ToScreen(b));
        foreach (var (at, direction) in layout.Ends)
        {
            // An arrow of 9 x 5 pixels.
            var tip = view.ToScreen(at);
            var back = view.ToScreen(at - direction * view.ToWorldLength(9)) - tip;
            var side = new Vector(-back.Y, back.X) * 0.28;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(tip, true);
                ctx.LineTo(tip + back + side);
                ctx.LineTo(tip + back - side);
                ctx.EndFigure(true);
            }
            dc.DrawGeometry(new SolidColorBrush(color), null, geo);
        }
        var text = Format(d, color);
        var box = Box(text, view.ToScreen(layout.LabelAt));
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(200, 25, 25, 32)), null, box, 3, 3);
        dc.DrawText(text, new Point(box.X + 3, box.Y + 1));
    }
}

/// <summary>
/// Draw ▸ Dimension: click what is to be measured, then where the number goes. A circle gives its diameter, an arc its
/// radius, an edge its length, two points their distance (along X, Y or straight, by where the number goes); after an edge
/// another edge gives the angle or the distance, a point its distance from the edge. A number can be dragged, Del removes it.
/// </summary>
public sealed class DimensionTool : ViewTool
{
    /// <summary>What is under the cursor: a point, an edge (its two ends) or a circle or arc.</summary>
    private sealed record Pick(Entity Entity, AnchorPoint? Point, (AnchorPoint A, AnchorPoint B)? Edge, AnchorPoint? Round, bool Full = false);

    private Pick? _first;
    private DrawingDimension? _pending;
    private Pick? _hover;
    private DrawingDimension? _hoverLabel, _dragged;
    private bool _recorded;
    private Point2 _cursor;

    // The object snap would pull the number onto the drawing; this tool looks for its points itself.
    public override bool PicksPoints => false;
    public override bool WantsPlainKeys => true;

    public override string Prompt => _pending != null
        ? _first?.Edge != null ? T("Click where the number goes, or a second edge (angle or distance) or a point (distance from the edge)  [Esc = cancel]")
            : T("Click where the number goes  [Esc = cancel]")
        : _first != null ? T("Select the second point, or an edge  [Esc = cancel]")
        : T("Dimension: click a circle, an arc, an edge or a point. Drag a number to move it, Del removes it  [Esc = finish]");

    private List<DrawingDimension> All => Host.Session.Document.Dimensions;

    private void Refresh()
    {
        Host.SetPrompt(Prompt);
        Host.Invalidate();
    }

    private Pick? PickAt(Point screen)
    {
        var view = Host.View;
        double Pixels(Point2 p)
        {
            var d = view.ToScreen(p) - screen;
            return Math.Sqrt(d.X * d.X + d.Y * d.Y);
        }
        // Points first: corners and ends, then centres and middles. Their object need not be under the cursor (a centre).
        Pick? best = null;
        var nearest = 9.0;
        var box = view.ToWorld(screen);
        foreach (var e in Host.Session.Document.Layers.Where(l => l.Visible).SelectMany(l => l.Entities).Where(e => !e.Hidden && e is not SurfaceEntity))
        {
            var b = e.Bounds();
            var near = view.ToWorldLength(12);
            if (b.IsEmpty || view.IsTopView && (box.X < b.Min.X - near || box.X > b.Max.X + near || box.Y < b.Min.Y - near || box.Y > b.Max.Y + near)) continue;
            foreach (var p in DimensionAnchor.PointsOf(e))
            {
                // Just off a corner the corner counts, not the middle or the centre beside it.
                var d = Pixels(p.At) + (p.Kind == AnchorKind.End ? 0 : 2);
                // The outermost points of a circle only when hit closely: else the circle itself is meant.
                if (e is CircleEntity && p.Kind == AnchorKind.End) d += 5;
                if (d < nearest) (nearest, best) = (d, new Pick(e, p, null, null));
            }
        }
        if (best != null) return best;
        foreach (var e in Host.HitTest(screen, 6).Where(e => e is not SurfaceEntity))
        {
            var points = DimensionAnchor.PointsOf(e);
            if (points.Count == 0 || Core.Cad.Measure.NearestSegment(e, view.ToWorld(screen)) is not var (path, s)) continue;
            if (s.IsArc)
            {
                var arc = s.ToArc();
                if (points.FirstOrDefault(p => p.Kind == AnchorKind.Center && Point2.Distance(p.At, arc.Center) < 1e-3 * arc.Radius && Math.Abs(p.Radius - arc.Radius) < 1e-3 * arc.Radius) is { Key: not null } centre)
                    return new Pick(e, null, null, centre, path.Closed && path.Segments().All(o => o.IsArc && Point2.Distance(o.ToArc().Center, arc.Center) < 1e-3 * arc.Radius));
                continue;
            }
            AnchorPoint At(Point2 p) => points.FirstOrDefault(a => a.Kind == AnchorKind.End && Point2.Distance(a.At, p) < 1e-6);
            // A dash of a dashed line has no corners of its own: the edge it lies on.
            var (a, b) = (At(s.Start.XY), At(s.End.XY));
            if (e is DashedLineEntity && (a.Key == null || b.Key == null))
            {
                var world = view.ToWorld(screen);
                var edge = DashedLineEntity.LinesOf(e).SelectMany(p => p.Segments()).Where(o => !o.IsArc).OrderBy(o => Point2.Distance(Core.Cad.Measure.Closest(o, world), world)).FirstOrDefault();
                (a, b) = (At(edge.Start.XY), At(edge.End.XY));
            }
            if (a.Key != null && b.Key != null) return new Pick(e, null, (a, b), null);
        }
        return null;
    }

    private static DrawingDimension New(DrawingDimensionKind kind, params (Entity Entity, AnchorPoint Point)[] anchors)
    {
        var d = new DrawingDimension { Kind = kind };
        d.Anchors.AddRange(anchors.Select(a => DimensionAnchor.To(a.Entity, a.Point)));
        return d;
    }

    private DrawingDimension? LabelAt(Point screen) =>
        Host.View.IsTopView ? All.LastOrDefault(d => DimensionDrawing.LabelBox(Host.View, d).Contains(screen)) : null;

    /// <summary>The dimension two picks give; null when they have none (the same point twice).</summary>
    private static DrawingDimension? Between(Pick a, Pick b)
    {
        // A circle or arc counts by its centre here.
        var (p, q) = (a.Point ?? a.Round, b.Point ?? b.Round);
        if (p is { } p1 && q is { } p2)
            return Point2.Distance(p1.At, p2.At) < 1e-9 ? null : New(DrawingDimensionKind.Distance, (a.Entity, p1), (b.Entity, p2));
        if (a.Edge is { } e1 && b.Edge is { } e2)
        {
            var (u, v) = (e1.B.At - e1.A.At, e2.B.At - e2.A.At);
            if (u.Length < 1e-9 || v.Length < 1e-9) return null;
            if (Math.Abs(u.X * v.Y - u.Y * v.X) > 1e-6 * u.Length * v.Length)
                return New(DrawingDimensionKind.Angle, (a.Entity, e1.A), (a.Entity, e1.B), (b.Entity, e2.A), (b.Entity, e2.B));
            return ToEdge(a.Entity, e1.A, b.Entity, e2);
        }
        if (a.Edge is { } edge && q is { } point) return ToEdge(b.Entity, point, a.Entity, edge);
        if (b.Edge is { } other && p is { } from) return ToEdge(a.Entity, from, b.Entity, other);
        return null;

        static DrawingDimension? ToEdge(Entity of, AnchorPoint p, Entity on, (AnchorPoint A, AnchorPoint B) edge) =>
            Math.Abs(Core.Sketching.Sketch.SignedDistance(p.At, edge.A.At, edge.B.At)) < 1e-9 ? null
                : New(DrawingDimensionKind.ToLine, (of, p), (on, edge.A), (on, edge.B));
    }

    public override void PointerPressed(Point screen, Point2 world, PointerPointProperties props, KeyModifiers mods)
    {
        if (!props.IsLeftButtonPressed) return;
        _cursor = Host.View.ToWorld(screen);
        if (_first == null && _pending == null && LabelAt(screen) is { } label)
        {
            _dragged = label;
            _recorded = false;
            return;
        }
        var pick = PickAt(screen);
        if (_pending == null)
        {
            if (pick == null) return;
            if (_first != null)
            {
                _pending = Between(_first, pick);
                if (_pending != null) _first = null;
            }
            else
            {
                _first = pick;
                if (pick.Round is { } r) _pending = New(pick.Full ? DrawingDimensionKind.Diameter : DrawingDimensionKind.Radius, (pick.Entity, r));
                else if (pick.Edge is { } e) _pending = New(DrawingDimensionKind.Distance, (pick.Entity, e.A), (pick.Entity, e.B));
            }
            _pending?.Place(_cursor);
            Refresh();
            return;
        }
        // Another edge, point or centre after an edge or circle: what lies between them. Else the place of the number.
        if (_first is { } first && pick != null && Combines(first, pick) is { } both)
        {
            _pending = both;
            _first = null;
            _pending.Place(_cursor);
            Refresh();
            return;
        }
        var placed = _pending;
        placed.Place(_cursor);
        (_pending, _first) = (null, null);
        Host.Session.Execute(T("Dimension"), () => All.Add(placed));
        Refresh();
    }

    private static DrawingDimension? Combines(Pick first, Pick second)
    {
        // The ends and the middle of the edge itself are places for its number, as are points of the same circle.
        if (first.Edge is { } edge && ReferenceEquals(first.Entity, second.Entity) &&
            (second.Edge is { } same && same.A.Key == edge.A.Key && same.B.Key == edge.B.Key ||
             second.Point is { } p && Math.Abs(Core.Sketching.Sketch.SignedDistance(p.At, edge.A.At, edge.B.At)) < 1e-9)) return null;
        if (first.Round != null && ReferenceEquals(first.Entity, second.Entity)) return null;
        return Between(first, second);
    }

    public override void PointerMoved(Point screen, Point2 world, KeyModifiers mods)
    {
        _cursor = Host.View.ToWorld(screen);
        if (_dragged != null)
        {
            if (!_recorded)
            {
                Host.Session.BeginEdit();
                _recorded = true;
            }
            _dragged.MoveLabel(_cursor);
        }
        else
        {
            _hoverLabel = _first == null && _pending == null ? LabelAt(screen) : null;
            _hover = _hoverLabel == null ? PickAt(screen) : null;
            _pending?.Place(_cursor);
        }
        Host.Invalidate();
    }

    public override void PointerReleased(Point screen, Point2 world, MouseButton button, KeyModifiers mods)
    {
        if (_dragged != null && _recorded) Host.Session.NotifyChanged();
        _dragged = null;
    }

    public override bool KeyDown(Key key, KeyModifiers mods)
    {
        switch (key)
        {
            case Key.Escape or Key.Enter when _first != null || _pending != null:
                (_first, _pending) = (null, null);
                Refresh();
                return true;
            case Key.Escape or Key.Enter:
                Host.EndTool();
                return true;
            case Key.Delete:
                if (_hoverLabel is { } gone && All.Contains(gone))
                {
                    Host.Session.Execute(T("Delete dimension"), () => All.Remove(gone));
                    _hoverLabel = null;
                    Refresh();
                }
                return true;
        }
        return false;
    }

    public override void RenderOverlay(DrawingContext dc, ViewTransform view)
    {
        if (_hoverLabel is { } h && All.Contains(h)) DimensionDrawing.Draw(dc, view, h, hover: true);
        var pen = new Pen(Brushes.Orange, 2);
        foreach (var pick in new[] { _pending == null ? _first : null, _hover })
        {
            if (pick?.Point is { } p) dc.DrawEllipse(null, pen, view.ToScreen(p.At), 5, 5);
            else if (pick?.Edge is { } e) dc.DrawLine(pen, view.ToScreen(e.A.At), view.ToScreen(e.B.At));
            else if (pick?.Round is { } r) dc.DrawEllipse(null, pen, view.ToScreen(r.At), 3, 3);
        }
        if (_pending != null) DimensionDrawing.Draw(dc, view, _pending);
    }
}
