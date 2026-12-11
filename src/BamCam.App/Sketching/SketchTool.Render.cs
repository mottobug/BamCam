using System.Globalization;
using Avalonia;
using Avalonia.Media;
using BamCam.App.Drawing;
using BamCam.Core.Geometry;
using BamCam.Core.Sketching;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Sketching;

public sealed partial class SketchTool
{
    private static readonly Color FreeColor = Color.FromRgb(142, 201, 255);
    private static readonly Color DeterminedColor = Color.FromRgb(110, 224, 122);
    private static readonly Color ErrorColor = Color.FromRgb(255, 90, 90);
    private static readonly Color SelectedColor = Color.FromRgb(255, 176, 32);
    private static readonly Color HoverColor = Color.FromRgb(255, 255, 255);
    private static readonly Color ConstructionColor = Color.FromRgb(150, 165, 185);

    /// <summary>Screen boxes of the constraint symbols and dimension labels drawn last, for clicking them.</summary>
    private readonly List<(Rect Rect, int Id)> _labels = [];

    public override void RenderOverlay(DrawingContext dc, ViewTransform view)
    {
        _labels.Clear();
        DrawPicture(dc);
        var bad = _result.Conflicting.Concat(_result.Redundant).Concat(_result.ExpressionErrors.Keys).ToHashSet();
        var badRefs = _s.Constraints.Where(c => bad.Contains(c.Id)).SelectMany(c => c.Refs).ToHashSet();
        // What selected constraints and dimensions (e.g. in the list of relations) apply to.
        var relationRefs = _s.Constraints.Where(c => _selection.Contains(c.Id)).SelectMany(c => c.Refs.Concat(c.Refs.Select(_s.PointOf))).ToHashSet();

        Color ColorOf(int id, bool construction, bool determined)
        {
            if (_selection.Contains(id) || relationRefs.Contains(id)) return SelectedColor;
            if (_hover.Id == id && _drag == DragKind.None) return HoverColor;
            if (badRefs.Contains(id)) return ErrorColor;
            if (construction) return ConstructionColor;
            return determined ? DeterminedColor : FreeColor;
        }

        // Geometry.
        foreach (var g in _s.Geometry.Where(g => g.Kind != SketchGeometryKind.Point))
        {
            var color = ColorOf(g.Id, g.Construction, _result.DeterminedGeometry.Contains(g.Id));
            var pen = new Pen(new SolidColorBrush(color), _selection.Contains(g.Id) ? 2.5 : 1.6,
                g.Construction ? new DashStyle([6, 4], 0) : null);
            var path = _s.PathOf(g);
            DrawPath(dc, view, _m.IsIdentity ? path : path.Transformed(_m), pen);
        }

        // Points: squares, the origin as a cross.
        var coincident = _s.Constraints.Where(c => c.Kind == ConstraintKind.Coincident).SelectMany(c => c.Refs).Select(_s.PointOf).ToHashSet();
        foreach (var p in _s.Points)
        {
            var s = ToScreen(p.Position);
            var color = ColorOf(p.Id, false, _result.DeterminedPoints.Contains(p.Id));
            if (_s.Geometry.Any(g => g.Kind == SketchGeometryKind.Point && g.Points[0] == p.Id) && !_selection.Contains(p.Id))
            {
                var pg = _s.Geometry.First(g => g.Kind == SketchGeometryKind.Point && g.Points[0] == p.Id);
                if (_selection.Contains(pg.Id)) color = SelectedColor;
            }
            var brush = new SolidColorBrush(color);
            if (p.Id == Sketch.OriginId)
            {
                var pen = new Pen(brush, 1.5);
                dc.DrawLine(pen, s + new Point(-7, 0), s + new Point(7, 0));
                dc.DrawLine(pen, s + new Point(0, -7), s + new Point(0, 7));
                continue;
            }
            var size = coincident.Contains(p.Id) ? 3.5 : 2.5;
            dc.FillRectangle(brush, new Rect(s.X - size, s.Y - size, 2 * size, 2 * size));
        }

        // Constraint symbols beside what they belong to, moved along until they do not cover each other.
        var placed = new List<Rect>();
        Point Free(Point pos)
        {
            for (var i = 0; i < 12 && placed.Any(r => r.Intersects(new Rect(pos.X - 8, pos.Y - 7, 16, 14))); i++)
                pos += new Point(18, 0);
            return pos;
        }
        // The old corners of fillets and chamfers (construction points) are held on their lines without a symbol.
        var cornerPoints = _s.Geometry.Where(g => g is { Kind: SketchGeometryKind.Point, Construction: true }).Select(g => g.Points[0]).ToHashSet();
        var takenOver = _s.Geometry.Where(g => g.Source != null).SelectMany(g => g.Points.Append(g.Id)).ToHashSet();
        // Pattern copies are held without a symbol per point (they would cover the drawing).
        var symbols = _s.Constraints.Where(c => !c.IsDimension && c.Kind is not (ConstraintKind.Coincident or ConstraintKind.LinearCopy or ConstraintKind.CircularCopy or ConstraintKind.Fraction))
            .Where(c => !(c.Kind == ConstraintKind.PointOnObject && c.Refs.Length > 0 && cornerPoints.Contains(_s.PointOf(c.Refs[0]))))
            // Geometry taken over from the drawing: one mark for it (below), not a Fix per point.
            .Where(c => !(c.Kind == ConstraintKind.Fix && c.Refs.Length == 1 && takenOver.Contains(c.Refs[0])))
            .ToList();

        // Zoomed out, symbols and dimensions would cover the sketch and each other: when they would take more than a
        // fifth of the room the sketch has on the screen, only those that are selected, hovered or in error are drawn.
        var room = ScreenRoom();
        var dimensions = _s.Constraints.Where(c => c.IsDimension).ToList();
        var fewSymbols = symbols.Count * 16 * 14 <= 0.2 * room;
        var fewDimensions = dimensions.Count * 56 * 16 <= 0.2 * room;
        bool Shown(SketchConstraint c, bool few) => few || bad.Contains(c.Id) || _selection.Contains(c.Id) || _hover.Id == c.Id;

        foreach (var c in symbols.Where(c => Shown(c, fewSymbols)))
        {
            var color = bad.Contains(c.Id) ? ErrorColor : _selection.Contains(c.Id) ? SelectedColor : _hover.Id == c.Id ? HoverColor : Color.FromRgb(230, 230, 230);
            var anchors = new List<int> { c.Refs.Length > 0 ? (c.Kind is ConstraintKind.PointOnObject or ConstraintKind.Midpoint ? _s.PointOf(c.Refs[0]) : c.Refs[0]) : 0 };
            // Touching at an end of an arc (a fillet): one symbol at that point.
            if (c.Kind == ConstraintKind.Tangent && c.Refs.Length == 2 && _s.Geo(c.Refs[1]) is { Kind: SketchGeometryKind.Arc } arc
                && (c.Data.Length == 2 && _s.Geo(c.Refs[0]) is { Kind: SketchGeometryKind.Line } || c.Data.Length == 4) && c.Data[^1] is 1 or 2)
                anchors = [arc.Points[(int)c.Data[^1]]];
            // Parallel, perpendicular, equal and tangent: at both.
            else if (c.Kind is ConstraintKind.Parallel or ConstraintKind.Perpendicular or ConstraintKind.Equal or ConstraintKind.Tangent or ConstraintKind.Concentric or ConstraintKind.Collinear && c.Refs.Length > 1)
                anchors.Add(c.Refs[1]);
            foreach (var anchorId in anchors)
            {
                var (at, normal) = Anchor(anchorId);
                var pos = Free(ToScreen(at) + new Point(normal.X, -normal.Y) * 14);
                var rect = Label(dc, Symbol(c.Kind), pos, color, small: true);
                placed.Add(rect);
                _labels.Add((rect, c.Id));
            }
        }

        // Geometry taken over from the drawing: an arrow onto it (as On Edge in SolidWorks).
        foreach (var g in _s.Geometry.Where(g => g.Source != null && fewSymbols))
        {
            var (at, normal) = Anchor(g.Id);
            placed.Add(Label(dc, "⇩", Free(ToScreen(at) + new Point(normal.X, -normal.Y) * 14), Color.FromRgb(230, 230, 230), small: true));
        }

        // Dimensions.
        foreach (var c in dimensions.Where(c => Shown(c, fewDimensions))) DrawDimension(dc, c, bad.Contains(c.Id));

        // What Check Sketch found: red rings.
        var issuePen = new Pen(new SolidColorBrush(ErrorColor), 2.5);
        foreach (var issue in _issues)
        {
            var at = ToScreen(issue.At);
            dc.DrawEllipse(null, issuePen, at, 10, 10);
            Label(dc, "!", at + new Point(14, -14), ErrorColor, small: true);
        }

        // Selection box and the preview of what is being drawn.
        if (_drag == DragKind.Box && _moved)
        {
            var a = ToScreen(_pressLocal);
            var b = ToScreen(_cursor);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 255, 176, 32)), new Pen(new SolidColorBrush(SelectedColor), 1, DashStyle.Dash), new Rect(a, b));
        }
        DrawPreview(dc, view);
        DrawPictureScale(dc);
        DrawPictureSelection(dc);

        DrawSnapMarker(dc);
        DrawDimensionPreview(dc);
    }

    /// <summary>
    /// While the dimension tool places a dimension: it as it would be with its label at the cursor (along X, along Y or
    /// direct; radius or diameter), drawn into a copy of the sketch.
    /// </summary>
    private void DrawDimensionPreview(DrawingContext dc)
    {
        if (!Placing) return;
        var copy = _s.Clone();
        if (SketchCommands.AddDimension(copy, _selection.ToList(), DimensionKindAt(_cursor), out _) is not { } c) return;
        SetLabel(copy, c, _cursor);
        c.Name = null;
        var labels = _labels.Count;
        var real = _s;
        _s = copy;
        try
        {
            DrawDimension(dc, c, bad: false);
        }
        finally
        {
            _s = real;
            // The preview label is not a dimension of the sketch: clicks must not hit it.
            _labels.RemoveRange(labels, _labels.Count - labels);
        }
    }

    /// <summary>
    /// While drawing, what a click would join to, in the shapes of the object snap of the drawing: a square on a point
    /// of the sketch, a triangle on the middle of a line, an hourglass on a line, circle or arc (the point stays on it).
    /// </summary>
    private void DrawSnapMarker(DrawingContext dc)
    {
        if (Mode is SketchMode.Select or SketchMode.Trim or SketchMode.Extend or SketchMode.Convert or SketchMode.Split && _circular == null && _transform == null) return;
        var snap = _cursorSnap;
        // Lined up with points of the sketch: dotted lines from them (inference lines).
        var guide = new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 255, 0)), 1, DashStyle.Dot);
        if (snap.AlignV is { } v) dc.DrawLine(guide, ToScreen(_s.P(v)), ToScreen(snap.Pos));
        if (snap.AlignH is { } h) dc.DrawLine(guide, ToScreen(_s.P(h)), ToScreen(snap.Pos));
        if (snap.Point == null && snap.Geo == null) return;
        var s = ToScreen(snap.Pos);
        var pen = new Pen(Brushes.Yellow, 1.5);
        Point P(double dx, double dy) => new(s.X + dx, s.Y + dy);
        var shape = new StreamGeometry();
        using (var ctx = shape.Open())
        {
            if (snap.Point != null)
            {
                ctx.BeginFigure(P(-6, -6), false);
                ctx.LineTo(P(6, -6));
                ctx.LineTo(P(6, 6));
                ctx.LineTo(P(-6, 6));
            }
            else if (snap.Mid)
            {
                ctx.BeginFigure(P(0, -6), false);
                ctx.LineTo(P(6, 5));
                ctx.LineTo(P(-6, 5));
            }
            else if (snap.Quadrant != null)
            {
                // A diamond on a quadrant point of a circle, as the drawing's object snap shows it.
                ctx.BeginFigure(P(0, -7), false);
                ctx.LineTo(P(7, 0));
                ctx.LineTo(P(0, 7));
                ctx.LineTo(P(-7, 0));
            }
            else
            {
                ctx.BeginFigure(P(-5, -6), false);
                ctx.LineTo(P(5, -6));
                ctx.LineTo(P(-5, 6));
                ctx.LineTo(P(5, 6));
            }
            ctx.EndFigure(true);
        }
        dc.DrawGeometry(null, pen, shape);
    }

    private static string Symbol(ConstraintKind k) => k switch
    {
        ConstraintKind.Horizontal => "H",
        ConstraintKind.Vertical => "V",
        ConstraintKind.Parallel => "∥",
        ConstraintKind.Perpendicular => "⊥",
        ConstraintKind.Tangent => "T",
        ConstraintKind.Equal => "=",
        ConstraintKind.Fix => "Fix",
        ConstraintKind.PointOnObject => "On",
        ConstraintKind.Midpoint => "Mid",
        ConstraintKind.Symmetric => "Sym",
        ConstraintKind.Concentric => "◎",
        ConstraintKind.Collinear => "Col",
        _ => "?",
    };

    /// <summary>Where the symbols of a point or geometry go (sketch coordinates) and the side to put them (unit normal).</summary>
    private (Point2 At, Point2 Normal) Anchor(int id)
    {
        if (_s.Point(id) is { } p) return (p.Position, new Point2(0.7, 0.7));
        if (_s.Geo(id) is not { } g) return (default, new Point2(0, 1));
        switch (g.Kind)
        {
            case SketchGeometryKind.Line:
            {
                var a = _s.P(g.Points[0]);
                var b = _s.P(g.Points[1]);
                var d = (b - a).Length < 1e-12 ? new Point2(1, 0) : (b - a).Normalized();
                var n = new Point2(-d.Y, d.X);
                if (n.Y < 0 || Math.Abs(n.Y) < 1e-9 && n.X < 0) n = new Point2(-n.X, -n.Y);
                return ((a + b) * 0.5, n);
            }
            case SketchGeometryKind.Circle:
                return (_s.P(g.Points[0]) + new Point2(0, g.Radius), new Point2(0, 1));
            case SketchGeometryKind.Arc:
            {
                var c = _s.P(g.Points[0]);
                var s = _s.P(g.Points[1]);
                var sweep = Sketch.ArcSweep(c, s, _s.P(g.Points[2]));
                var dir = Point2.FromAngle((s - c).Angle + sweep / 2, 1);
                return (c + dir * Point2.Distance(c, s), dir);
            }
            default:
                return (_s.P(g.Points[0]), new Point2(0.7, 0.7));
        }
    }

    /// <summary>A text with a dark box behind it at a screen position (its centre); returns the box.</summary>
    private static Rect Label(DrawingContext dc, string text, Point center, Color color, bool small = false)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, small ? 10 : 12,
            new SolidColorBrush(color));
        var rect = new Rect(center.X - ft.Width / 2 - 3, center.Y - ft.Height / 2 - 1, ft.Width + 6, ft.Height + 2);
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(200, 25, 25, 32)), new Pen(new SolidColorBrush(Color.FromArgb(120, color.R, color.G, color.B)), 1), rect, 3, 3);
        dc.DrawText(ft, new Point(rect.X + 3, rect.Y + 1));
        return rect;
    }

    private void DrawDimension(DrawingContext dc, SketchConstraint c, bool bad)
    {
        var color = bad ? ErrorColor : _selection.Contains(c.Id) ? SelectedColor : _hover.Id == c.Id ? HoverColor
            : c.Reference ? ConstructionColor : Color.FromRgb(240, 220, 120);
        var pen = new Pen(new SolidColorBrush(color), 1);
        var measured = _s.Measure(c);
        var valueText = SketchCommands.Format(measured) + (c.Kind == ConstraintKind.Angle ? "°" : "");
        var expr = c.Expression?.Trim() ?? "";
        var plainNumber = double.TryParse(expr, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        // Along X or Y, as opposed to the direct distance (which has no mark).
        var prefix = c.Ordinate ? "" : c.Kind switch
        {
            ConstraintKind.Radius => "R",
            ConstraintKind.Diameter => "Ø",
            ConstraintKind.ArcLength => "⌒ ",
            ConstraintKind.HorizontalDistance => "X ",
            ConstraintKind.VerticalDistance => "Y ",
            _ => "",
        };
        // The name first (d1: ...): other dimensions and the variables refer to the value by it.
        var name = string.IsNullOrEmpty(c.Name) ? "" : c.Name + ": ";
        var text = c.Reference ? $"({name}{prefix}{valueText})"
            : plainNumber || expr.Length == 0 ? name + prefix + valueText
            : name + $"{prefix.TrimEnd()} {expr} = {valueText}".TrimStart();

        Point2 labelAt;
        switch (c.Kind)
        {
            case ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance when c.Ordinate && c.Refs.Length == 2:
            {
                // Ordinate: a leader from the point across to the row of values, the zero point marked 0 in the row.
                var (zero, p) = _s.Ends(c.Refs);
                labelAt = p + new Point2(c.LabelX, c.LabelY);
                var horizontal = c.Kind == ConstraintKind.HorizontalDistance;
                var bend = horizontal ? new Point2(p.X, labelAt.Y) : new Point2(labelAt.X, p.Y);
                dc.DrawLine(pen, ToScreen(p), ToScreen(bend));
                dc.DrawLine(pen, ToScreen(bend), ToScreen(labelAt));
                var zeroAt = horizontal ? new Point2(zero.X, labelAt.Y) : new Point2(labelAt.X, zero.Y);
                dc.DrawLine(pen, ToScreen(zero), ToScreen(zeroAt));
                Label(dc, "0", ToScreen(zeroAt), color);
                break;
            }
            case ConstraintKind.Radius or ConstraintKind.Diameter when _s.Geo(c.Refs[0]) is { } g:
            {
                var (center, r) = _s.CircleOf(g);
                labelAt = center + new Point2(c.LabelX, c.LabelY);
                var dir = (labelAt - center).Length < 1e-12 ? new Point2(1, 0) : (labelAt - center).Normalized();
                var from = c.Kind == ConstraintKind.Diameter ? center - dir * r : center;
                var to = center + dir * r;
                dc.DrawLine(pen, ToScreen(from), ToScreen(to));
                dc.DrawLine(pen, ToScreen(to), ToScreen(labelAt));
                break;
            }
            case ConstraintKind.ArcLength when _s.Geo(c.Refs[0]) is { Kind: SketchGeometryKind.Arc } arc:
            {
                // A dimension arc round the same centre through the label, with lines out to it from the ends.
                var centre = _s.P(arc.Points[0]);
                labelAt = ArcMiddle(_s, arc).At + new Point2(c.LabelX, c.LabelY);
                var r = Math.Max(Point2.Distance(centre, labelAt), 1e-9);
                Point2 Out(int k) => centre + (_s.P(arc.Points[k]) - centre).Normalized() * r;
                var preview = new Sketch();
                var dimensionArc = preview.AddArc(centre, Out(1), Out(2));
                DrawPath(dc, Host.View, preview.PathOf(dimensionArc).Transformed(_m), pen);
                dc.DrawLine(pen, ToScreen(_s.P(arc.Points[1])), ToScreen(Out(1)));
                dc.DrawLine(pen, ToScreen(_s.P(arc.Points[2])), ToScreen(Out(2)));
                break;
            }
            case ConstraintKind.Angle when _s.Geo(c.Refs[0]) is { } l1 && _s.Geo(c.Refs[1]) is { } l2:
            {
                var vertex = Intersection(_s.P(l1.Points[0]), _s.P(l1.Points[1]), _s.P(l2.Points[0]), _s.P(l2.Points[1]));
                var a = vertex ?? (_s.P(l1.Points[0]) + _s.P(l2.Points[0])) * 0.5;
                labelAt = a + new Point2(c.LabelX, c.LabelY);
                if (vertex == null || !DrawAngleArc(dc, pen, color, a, labelAt, l1, l2))
                    dc.DrawLine(new Pen(new SolidColorBrush(color), 1, DashStyle.Dot), ToScreen(a), ToScreen(labelAt));
                break;
            }
            default:
            {
                Point2 a, b;
                // A distance to a line is measured to the line itself, beyond its ends too: the extension line on that
                // side then starts at the nearer end of the line, not at the foot out on its prolongation.
                (Point2 A, Point2 B)? measuredLine = null;
                if (c.Kind == ConstraintKind.Offset)
                    (a, b) = _s.OffsetEnds(c);
                else if (c.Refs.Length == 2 && _s.Geo(c.Refs[1]) is { Kind: SketchGeometryKind.Line } line)
                {
                    a = _s.P(_s.PointOf(c.Refs[0]));
                    b = Project(_s, line, a);
                    measuredLine = (_s.P(line.Points[0]), _s.P(line.Points[1]));
                }
                else
                {
                    (a, b) = _s.Ends(c.Refs);
                }
                var mid = (a + b) * 0.5;
                labelAt = mid + new Point2(c.LabelX, c.LabelY);
                // Dimension line through the label, parallel to what is measured; extension lines to it.
                var d = c.Kind == ConstraintKind.HorizontalDistance ? new Point2(1, 0)
                    : c.Kind == ConstraintKind.VerticalDistance ? new Point2(0, 1)
                    : (b - a).Length < 1e-12 ? new Point2(1, 0) : (b - a).Normalized();
                var n = new Point2(-d.Y, d.X);
                var offset = Point2.Dot(labelAt - mid, n);
                var a2 = mid + d * Point2.Dot(a - mid, d) + n * offset;
                var b2 = mid + d * Point2.Dot(b - mid, d) + n * offset;
                dc.DrawLine(pen, ToScreen(a), ToScreen(a2));
                dc.DrawLine(pen, ToScreen(measuredLine is { } m ? Nearest(m.A, m.B, b2) : b), ToScreen(b2));
                dc.DrawLine(pen, ToScreen(a2), ToScreen(b2));
                // A label beyond the ends (a short distance such as an offset): the dimension line goes on to it, so that
                // it is clear what it belongs to.
                var along = Point2.Dot(labelAt - mid, d);
                var half = Math.Abs(Point2.Dot(b - a, d)) / 2;
                if (Math.Abs(along) > half)
                {
                    var nearer = Point2.Dot(a2 - mid, d) * along > 0 ? a2 : b2;
                    dc.DrawLine(pen, ToScreen(nearer), ToScreen(mid + d * along + n * offset));
                }
                foreach (var end in new[] { a2, b2 })
                {
                    var s = ToScreen(end);
                    dc.DrawEllipse(new SolidColorBrush(color), null, s, 2, 2);
                }
                break;
            }
        }
        _labels.Add((Label(dc, text, ToScreen(labelAt), color), c.Id));
    }

    /// <summary>
    /// The dimension arc of an angle: round the vertex through the label, between the two lines (on the side of the
    /// vertex where the label is, as the angle of the line directions or its opposite, which is the same angle), with
    /// extension lines from the lines out to the arc where they do not reach it. Returns false when the lines have no
    /// length.
    /// </summary>
    private bool DrawAngleArc(DrawingContext dc, IPen pen, Color color, Point2 vertex, Point2 labelAt, SketchGeometry l1, SketchGeometry l2)
    {
        var d1 = _s.P(l1.Points[1]) - _s.P(l1.Points[0]);
        var d2 = _s.P(l2.Points[1]) - _s.P(l2.Points[0]);
        if (d1.Length < 1e-12 || d2.Length < 1e-12) return false;
        var u1 = d1.Normalized();
        var u2 = d2.Normalized();
        // At least 20 pixels from the vertex, also while the label sits on it.
        var pixel = 1 / Math.Max(Math.Abs(ToScreen(vertex + new Point2(1, 0)).X - ToScreen(vertex).X), 1e-12);
        var r = Math.Max(Point2.Distance(vertex, labelAt), 20 * pixel);
        var toLabel = Point2.Distance(vertex, labelAt) < 1e-12 ? u1 + u2 : (labelAt - vertex) * (1 / Point2.Distance(vertex, labelAt));
        var bisector = u1 + u2;
        if (bisector.Length < 1e-9) bisector = new Point2(-u1.Y, u1.X);
        if (Point2.Dot(bisector, toLabel) < 0)
        {
            u1 = u1 * -1;
            u2 = u2 * -1;
        }
        static double Turn(Point2 from, Point2 to) => Math.Atan2(from.X * to.Y - from.Y * to.X, Point2.Dot(from, to));
        var start = Math.Atan2(u1.Y, u1.X);
        var sweep = Turn(u1, u2);
        // A label beside the angle: the arc goes on to it.
        var t = toLabel.Length < 1e-12 ? sweep / 2 : Turn(u1, toLabel);
        var lo = Math.Min(Math.Min(0, sweep), t);
        var hi = Math.Max(Math.Max(0, sweep), t);
        Point2 At(double angle) => vertex + new Point2(Math.Cos(start + angle), Math.Sin(start + angle)) * r;
        var steps = Math.Max(2, (int)Math.Ceiling((hi - lo) / (Math.PI / 60)));
        for (var k = 0; k < steps; k++)
            dc.DrawLine(pen, ToScreen(At(lo + (hi - lo) * k / steps)), ToScreen(At(lo + (hi - lo) * (k + 1) / steps)));
        foreach (var (line, end) in new[] { (l1, At(0)), (l2, At(sweep)) })
        {
            var nearest = Nearest(_s.P(line.Points[0]), _s.P(line.Points[1]), end);
            if (Point2.Distance(nearest, end) > pixel) dc.DrawLine(pen, ToScreen(nearest), ToScreen(end));
            dc.DrawEllipse(new SolidColorBrush(color), null, ToScreen(end), 2, 2);
        }
        return true;
    }

    /// <summary>The area (square pixels) of the box round the sketch on the screen, at least 40 pixels each way.</summary>
    private double ScreenRoom()
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        void Add(Point2 p)
        {
            var s = ToScreen(p);
            minX = Math.Min(minX, s.X); maxX = Math.Max(maxX, s.X);
            minY = Math.Min(minY, s.Y); maxY = Math.Max(maxY, s.Y);
        }
        foreach (var g in _s.Geometry.Where(g => g.Kind != SketchGeometryKind.Point))
        {
            foreach (var id in g.Points) Add(_s.P(id));
            if (g.Kind is SketchGeometryKind.Circle or SketchGeometryKind.Arc)
            {
                var (c, r) = _s.CircleOf(g);
                Add(c + new Point2(r, r));
                Add(c - new Point2(r, r));
            }
        }
        if (minX > maxX) return double.MaxValue;
        return Math.Max(maxX - minX, 40) * Math.Max(maxY - minY, 40);
    }

    /// <summary>The point of the segment from <paramref name="p0"/> to <paramref name="p1"/> nearest to <paramref name="p"/>.</summary>
    private static Point2 Nearest(Point2 p0, Point2 p1, Point2 p)
    {
        var d = p1 - p0;
        var len2 = Point2.Dot(d, d);
        return len2 < 1e-24 ? p0 : p0 + d * Math.Clamp(Point2.Dot(p - p0, d) / len2, 0, 1);
    }

    private static Point2? Intersection(Point2 a, Point2 b, Point2 c, Point2 d)
    {
        var r = b - a;
        var s = d - c;
        var den = r.X * s.Y - r.Y * s.X;
        if (Math.Abs(den) < 1e-12) return null;
        var t = ((c.X - a.X) * s.Y - (c.Y - a.Y) * s.X) / den;
        return a + r * t;
    }

    /// <summary>
    /// The first side of a slot or a 3-point rectangle while its second point is placed: straightened as the click
    /// will make it (within 2° of horizontal or vertical), marked H or V, with its length.
    /// </summary>
    private void DrawFirstSide(DrawingContext dc, IPen pen, Snapped a)
    {
        var end = SlotEnd(a, _cursorSnap with { Pos = _cursor }, out var hv);
        dc.DrawLine(pen, ToScreen(a.Pos), ToScreen(end));
        var mark = hv == ConstraintKind.Horizontal ? "H" : hv == ConstraintKind.Vertical ? "V" : null;
        if (mark != null) Label(dc, mark, ToScreen((a.Pos + end) * 0.5) + new Point(0, -14), HoverColor, small: true);
        Label(dc, SketchCommands.Format(Point2.Distance(a.Pos, end)), _cursorScreen + new Point(30, 18), HoverColor, small: true);
    }

    private void DrawPreview(DrawingContext dc, ViewTransform view)
    {
        var pen = PreviewPen;
        if (OffsetPreview() is { } offset)
            foreach (var path in offset) DrawPath(dc, view, _m.IsIdentity ? path : path.Transformed(_m), pen);
        if (TransformPreview() is { } moved)
            foreach (var path in moved) DrawPath(dc, view, _m.IsIdentity ? path : path.Transformed(_m), pen);
        switch (Mode)
        {
            case SketchMode.Split when GeoAt(_cursorScreen) is { } id && _s.Geo(id) is { } g:
            {
                // Where a click splits: a short mark across the geometry.
                var at = ToScreen(Project(g, _cursor));
                var mark = new Pen(new SolidColorBrush(ErrorColor), 2.5);
                dc.DrawLine(mark, at + new Point(-6, -6), at + new Point(6, 6));
                dc.DrawLine(mark, at + new Point(-6, 6), at + new Point(6, -6));
                break;
            }
            case SketchMode.Convert when DrawingObjectAt(_cursorScreen) is { } entity:
                // The object a click takes over.
                foreach (var path in entity.ToPaths()) DrawPath(dc, view, path, new Pen(new SolidColorBrush(SelectedColor), 2.5));
                break;
            case SketchMode.Trim when GeoAt(_cursorScreen) is { } id && SketchEditing.PieceAt(_s, id, _cursor) is { } piece:
            {
                // The piece that a click removes, in red.
                var path = SketchEditing.PiecePath(_s, piece);
                DrawPath(dc, view, _m.IsIdentity ? path : path.Transformed(_m), new Pen(new SolidColorBrush(ErrorColor), 3));
                break;
            }
            case SketchMode.Extend when GeoAt(_cursorScreen) is { } id && SketchEditing.ExtendTarget(_s, id, _cursor) is { } target:
                DrawPath(dc, view, _m.IsIdentity ? target.Path : target.Path.Transformed(_m), pen);
                break;
            case SketchMode.TangentArc when _first is { Point: { } from } && SketchEditing.TangentAt(_s, from) is var (direction, _):
            {
                var p = _s.P(from);
                if (SketchEditing.TangentArc(p, direction, _cursor) is var (centre, left))
                {
                    var preview = new Sketch();
                    var g = left ? preview.AddArc(centre, p, _cursor) : preview.AddArc(centre, _cursor, p);
                    DrawPath(dc, view, preview.PathOf(g).Transformed(_m), pen);
                    Label(dc, "R" + SketchCommands.Format(Point2.Distance(centre, p)), _cursorScreen + new Point(30, 18), HoverColor, small: true);
                }
                else dc.DrawLine(pen, ToScreen(p), ToScreen(_cursor));
                break;
            }
            case SketchMode.Slot when _first is { } a:
            {
                if (_second is not { } second)
                {
                    DrawFirstSide(dc, pen, a);
                    break;
                }
                var b = SlotEnd(a, second, out _);
                var radius = SlotRadius(a.Pos, b, _cursor);
                if (radius > 1e-9)
                {
                    var preview = new Sketch();
                    SketchEditing.AddSlot(preview, a.Pos, b, radius, false, []);
                    foreach (var outline in preview.Outlines()) DrawPath(dc, view, outline.Transformed(_m), pen);
                    Label(dc, F("{0} x {1}", SketchCommands.Format(Point2.Distance(a.Pos, b) + 2 * radius), SketchCommands.Format(2 * radius)),
                        _cursorScreen + new Point(40, 18), HoverColor, small: true);
                }
                break;
            }
            case SketchMode.Polygon when _first is { } centre && Point2.Distance(centre.Pos, _cursor) > 1e-9:
            {
                var preview = new Sketch();
                SketchEditing.AddPolygon(preview, centre.Pos, _cursor, _polygonSides, false, []);
                foreach (var outline in preview.Outlines()) DrawPath(dc, view, outline.Transformed(_m), pen);
                Label(dc, "Ø" + SketchCommands.Format(2 * Point2.Distance(centre.Pos, _cursor)), _cursorScreen + new Point(30, 18), HoverColor, small: true);
                break;
            }
            case SketchMode.Line when _lineStart is { } start:
            {
                var end = Straighten(start.Pos, _cursor, out var hv);
                (ConstraintKind Kind, SketchGeometry Other)? inferred = null;
                if (hv == null && !_cursorSnap.Exact) end = Infer(start, end, out inferred);
                dc.DrawLine(pen, ToScreen(start.Pos), ToScreen(end));
                var mark = hv == ConstraintKind.Horizontal ? "H" : hv == ConstraintKind.Vertical ? "V"
                    : inferred?.Kind == ConstraintKind.Perpendicular ? "⊥" : inferred?.Kind == ConstraintKind.Tangent ? "T" : null;
                if (mark != null) Label(dc, mark, ToScreen((start.Pos + end) * 0.5) + new Point(0, -14), HoverColor, small: true);
                Label(dc, SketchCommands.Format(Point2.Distance(start.Pos, end)), _cursorScreen + new Point(30, 18), HoverColor, small: true);
                break;
            }
            case SketchMode.Rectangle when _first is { } a:
            {
                var c = _cursor;
                var p = Path2.FromPoints([a.Pos, new(c.X, a.Pos.Y), c, new(a.Pos.X, c.Y)], true);
                DrawPath(dc, view, p.Transformed(_m), pen);
                Label(dc, $"{SketchCommands.Format(Math.Abs(c.X - a.Pos.X))} x {SketchCommands.Format(Math.Abs(c.Y - a.Pos.Y))}", _cursorScreen + new Point(40, 18), HoverColor, small: true);
                break;
            }
            case SketchMode.CenterRectangle or SketchMode.Rectangle3 or SketchMode.CenterRectangle3 when _first is { } a:
            {
                if (Mode != SketchMode.CenterRectangle && _second == null)
                {
                    DrawFirstSide(dc, pen, a);
                    break;
                }
                if (RectangleCorners(Mode, a, _second, _cursor) is not var (corners, _)) break;
                DrawPath(dc, view, Path2.FromPoints(corners, true).Transformed(_m), pen);
                if (Mode != SketchMode.Rectangle3) dc.DrawLine(pen, ToScreen(corners[0]), ToScreen(corners[2]));
                Label(dc, $"{SketchCommands.Format(Point2.Distance(corners[0], corners[1]))} x {SketchCommands.Format(Point2.Distance(corners[1], corners[2]))}",
                    _cursorScreen + new Point(40, 18), HoverColor, small: true);
                break;
            }
            case SketchMode.Circle3 when _first is { } p1:
            {
                if (_second is not { } p2)
                {
                    dc.DrawLine(pen, ToScreen(p1.Pos), ToScreen(_cursor));
                    break;
                }
                if (Arc2.FromThreePoints(p1.Pos, p2.Pos, _cursor) is { } through)
                {
                    var preview = new Sketch();
                    var g = preview.AddCircle(through.Center, through.Radius);
                    DrawPath(dc, view, preview.PathOf(g).Transformed(_m), pen);
                    Label(dc, "Ø" + SketchCommands.Format(2 * through.Radius), _cursorScreen + new Point(30, 18), HoverColor, small: true);
                }
                else dc.DrawLine(pen, ToScreen(p1.Pos), ToScreen(p2.Pos));
                break;
            }
            case SketchMode.Circle when _first is { } center:
            {
                var r = Point2.Distance(center.Pos, _cursor);
                if (r > 1e-9)
                {
                    var preview = new Sketch();
                    var g = preview.AddCircle(center.Pos, r);
                    DrawPath(dc, view, preview.PathOf(g).Transformed(_m), pen);
                    Label(dc, "Ø" + SketchCommands.Format(2 * r), _cursorScreen + new Point(30, 18), HoverColor, small: true);
                }
                break;
            }
            case SketchMode.Arc when _first is { } start:
            {
                if (_second is not { } end)
                {
                    dc.DrawLine(pen, ToScreen(start.Pos), ToScreen(_cursor));
                    break;
                }
                if (Arc2.FromThreePoints(start.Pos, _cursor, end.Pos) is { } through)
                {
                    var preview = new Sketch();
                    var g = through.Sweep > 0 ? preview.AddArc(through.Center, start.Pos, end.Pos) : preview.AddArc(through.Center, end.Pos, start.Pos);
                    DrawPath(dc, view, preview.PathOf(g).Transformed(_m), pen);
                    Label(dc, "R" + SketchCommands.Format(through.Radius), _cursorScreen + new Point(30, 18), HoverColor, small: true);
                }
                else dc.DrawLine(pen, ToScreen(start.Pos), ToScreen(end.Pos));
                break;
            }
            case SketchMode.ArcCenter when _first is { } center:
            {
                if (_second is not { } start)
                {
                    dc.DrawLine(pen, ToScreen(center.Pos), ToScreen(_cursor));
                    break;
                }
                var preview = new Sketch();
                if (Point2.Distance(center.Pos, start.Pos) > 1e-9 && Point2.Distance(center.Pos, _cursor) > 1e-9)
                {
                    var g = preview.AddArc(center.Pos, start.Pos, _cursor);
                    DrawPath(dc, view, preview.PathOf(g).Transformed(_m), pen);
                }
                break;
            }
        }
    }
}
