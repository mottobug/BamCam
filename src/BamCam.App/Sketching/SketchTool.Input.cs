using Avalonia;
using Avalonia.Input;
using BamCam.Core.Geometry;
using BamCam.Core.Sketching;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Sketching;

public sealed partial class SketchTool
{
    /// <summary>What lies under the cursor: a point, a geometry or a constraint / dimension (by id).</summary>
    private readonly record struct Hit(int? Point, int? Geo, int? Constraint)
    {
        public int? Id => Constraint ?? Point ?? Geo;
    }

    /// <summary>
    /// Where a click lands while drawing: the position and the sketch point or geometry it snapped to; with
    /// <paramref name="Mid"/> the middle of the line <paramref name="Geo"/>.
    /// </summary>
    private readonly record struct Snapped(Point2 Pos, int? Point, int? Geo, bool Mid = false);

    /// <summary>What the cursor snaps to while drawing (shown with a marker).</summary>
    private Snapped _cursorSnap;

    private enum DragKind { None, Points, Radius, Label, Box }

    // Drawing state.
    private Snapped? _first;
    private Snapped? _second;
    private Snapped? _lineStart;
    private Point2 _cursor;
    private Point _cursorScreen;
    private Hit _hover;

    // Dragging state.
    private DragKind _drag;
    private Point _pressScreen;
    private Point2 _pressLocal;
    /// <summary>Where the press was, caught by the grid and object snap (geometry is dragged by snapped steps).</summary>
    private Point2 _pressSnapped;
    private bool _moved;
    private Hit _pressHit;
    private Dictionary<int, Point2> _dragStart = [];
    private int _dragGeo;
    private (double X, double Y) _labelStart;

    private void ResetDrawing()
    {
        _first = null;
        _second = null;
        _lineStart = null;
    }

    // ------------------------------------------------------------------ hit testing

    private Hit HitAt(Point screen)
    {
        foreach (var (rect, id) in _labels)
            if (rect.Inflate(2).Contains(screen)) return new Hit(null, null, id);
        int? point = null;
        var best = 7.0;
        foreach (var p in _s.Points)
        {
            var d = Distance(ToScreen(p.Position), screen);
            if (d < best)
            {
                best = d;
                point = p.Id;
            }
        }
        if (point != null) return new Hit(point, null, null);
        int? geo = null;
        var bestGeo = Pixels(6);
        foreach (var g in _s.Geometry.Where(g => g.Kind != SketchGeometryKind.Point))
        {
            var d = _s.DistanceTo(g, ToLocal(Host.View.ToWorld(screen)));
            if (d < bestGeo)
            {
                bestGeo = d;
                geo = g.Id;
            }
        }
        return new Hit(null, geo, null);
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>
    /// A click while drawing: onto a sketch point if one is near, else onto the middle of a line, else onto geometry,
    /// else the (grid) point.
    /// </summary>
    private Snapped SnapAt(Point screen, Point2 world)
    {
        var hit = HitAt(screen);
        if (hit.Point is { } p) return new Snapped(_s.P(p), p, null);
        if (hit.Constraint == null && MidpointAt(screen) is { } mid) return mid;
        if (hit.Geo is { } g && _s.Geo(g) is { } geo)
        {
            // On the geometry: the nearest point of it, so the constraint holds at once.
            var local = ToLocal(Host.View.ToWorld(screen));
            return new Snapped(Project(geo, local), null, g);
        }
        return new Snapped(ToLocal(world), null, null);
    }

    /// <summary>The middle of the sketch line nearest to the cursor, within 7 pixels.</summary>
    private Snapped? MidpointAt(Point screen)
    {
        Snapped? best = null;
        var bestDistance = 7.0;
        foreach (var g in _s.Geometry.Where(g => g.Kind == SketchGeometryKind.Line))
        {
            var m = (_s.P(g.Points[0]) + _s.P(g.Points[1])) / 2;
            var d = Distance(ToScreen(m), screen);
            if (d >= bestDistance) continue;
            bestDistance = d;
            best = new Snapped(m, null, g.Id, Mid: true);
        }
        return best;
    }

    private Point2 Project(SketchGeometry g, Point2 p)
    {
        switch (g.Kind)
        {
            case SketchGeometryKind.Line:
            {
                var a = _s.P(g.Points[0]);
                var d = _s.P(g.Points[1]) - a;
                var len2 = Point2.Dot(d, d);
                return len2 < 1e-24 ? a : a + d * Math.Clamp(Point2.Dot(p - a, d) / len2, 0, 1);
            }
            case SketchGeometryKind.Circle or SketchGeometryKind.Arc:
            {
                var (c, r) = _s.CircleOf(g);
                var dir = p - c;
                return dir.Length < 1e-12 ? c + new Point2(r, 0) : c + dir.Normalized() * r;
            }
        }
        return p;
    }

    // ------------------------------------------------------------------ building geometry

    /// <summary>Ties a new point to the point or geometry it was clicked on.</summary>
    private void Attach(List<int> added, int newPoint, Snapped at)
    {
        if (at.Point is { } p) added.Add(_s.AddConstraint(ConstraintKind.Coincident, [newPoint, p]).Id);
        else if (at.Geo is { } line && at.Mid) added.Add(_s.AddConstraint(ConstraintKind.Midpoint, [newPoint, line]).Id);
        else if (at.Geo is { } g) added.Add(_s.AddConstraint(ConstraintKind.PointOnObject, [newPoint, g]).Id);
    }

    /// <summary>Settles the automatic constraints quietly (those that repeat others are dropped) and shows the result.</summary>
    private void Built(List<int> added)
    {
        _result = SketchCommands.Settle(_s, added, out _);
        AfterChange(solve: false);
    }

    /// <summary>Nearly horizontal or vertical (within 2°): made exact and constrained.</summary>
    private Point2 Straighten(Point2 a, Point2 b, out ConstraintKind? kind)
    {
        kind = null;
        var d = b - a;
        if (d.Length < 1e-9) return b;
        var limit = Math.Tan(2 * Math.PI / 180);
        if (Math.Abs(d.Y) <= limit * Math.Abs(d.X))
        {
            kind = ConstraintKind.Horizontal;
            return new Point2(b.X, a.Y);
        }
        if (Math.Abs(d.X) <= limit * Math.Abs(d.Y))
        {
            kind = ConstraintKind.Vertical;
            return new Point2(a.X, b.Y);
        }
        return b;
    }

    private SketchGeometry AddLine(Snapped a, Snapped b, List<int> added, bool straighten = true)
    {
        ConstraintKind? hv = null;
        var end = straighten ? Straighten(a.Pos, b.Pos, out hv) : b.Pos;
        // On an existing point or the middle of a line the end stays there; the solver makes it exact.
        if (b.Point != null || b.Mid) end = b.Pos;
        var line = _s.AddLine(a.Pos, end, ConstructionMode);
        Attach(added, line.Points[0], a);
        Attach(added, line.Points[1], b with { Pos = end });
        if (hv is { } k) added.Add(_s.AddConstraint(k, [line.Id]).Id);
        return line;
    }

    private void Click(Snapped at)
    {
        switch (Mode)
        {
            case SketchMode.Point:
            {
                Remember();
                var added = new List<int>();
                var g = _s.AddPointGeometry(at.Pos, ConstructionMode);
                Attach(added, g.Points[0], at);
                Built(added);
                break;
            }
            case SketchMode.Line:
                if (_lineStart is not { } start)
                {
                    _lineStart = at;
                    break;
                }
                if (Point2.Distance(start.Pos, at.Pos) < Pixels(2)) break;
                {
                    Remember();
                    var added = new List<int>();
                    var line = AddLine(start, at, added);
                    Built(added);
                    // The chain goes on from the end of this line, unless it ended on an existing point (closed).
                    _lineStart = at.Point != null ? null : new Snapped(_s.P(line.Points[1]), line.Points[1], null);
                }
                break;
            case SketchMode.Rectangle:
                if (_first is not { } corner)
                {
                    _first = at;
                    break;
                }
                if (Math.Abs(corner.Pos.X - at.Pos.X) < Pixels(2) || Math.Abs(corner.Pos.Y - at.Pos.Y) < Pixels(2)) break;
                {
                    Remember();
                    var added = new List<int>();
                    var a = corner.Pos;
                    var c = at.Pos;
                    Point2[] p = [a, new(c.X, a.Y), c, new(a.X, c.Y)];
                    var lines = new SketchGeometry[4];
                    for (var i = 0; i < 4; i++) lines[i] = _s.AddLine(p[i], p[(i + 1) % 4], ConstructionMode);
                    for (var i = 0; i < 4; i++)
                        added.Add(_s.AddConstraint(ConstraintKind.Coincident, [lines[i].Points[1], lines[(i + 1) % 4].Points[0]]).Id);
                    added.Add(_s.AddConstraint(ConstraintKind.Horizontal, [lines[0].Id]).Id);
                    added.Add(_s.AddConstraint(ConstraintKind.Horizontal, [lines[2].Id]).Id);
                    added.Add(_s.AddConstraint(ConstraintKind.Vertical, [lines[1].Id]).Id);
                    added.Add(_s.AddConstraint(ConstraintKind.Vertical, [lines[3].Id]).Id);
                    Attach(added, lines[0].Points[0], corner);
                    Attach(added, lines[1].Points[1], at);
                    Built(added);
                    _first = null;
                }
                break;
            case SketchMode.Circle:
                if (_first is not { } center)
                {
                    _first = at;
                    break;
                }
                {
                    var r = Point2.Distance(center.Pos, at.Pos);
                    if (r < Pixels(2)) break;
                    Remember();
                    var added = new List<int>();
                    var circle = _s.AddCircle(center.Pos, r, ConstructionMode);
                    Attach(added, circle.Points[0], center);
                    Built(added);
                    _first = null;
                }
                break;
            case SketchMode.Arc:
                if (_first is not { } arcFrom)
                {
                    _first = at;
                    break;
                }
                if (_second is not { } arcTo)
                {
                    if (Point2.Distance(arcFrom.Pos, at.Pos) < Pixels(2)) break;
                    _second = at;
                    break;
                }
                {
                    // Through the third point; sketch arcs run counter-clockwise, so a clockwise one swaps its ends.
                    if (Arc2.FromThreePoints(arcFrom.Pos, at.Pos, arcTo.Pos) is not { } through) break;
                    var (startAt, endAt) = through.Sweep > 0 ? (arcFrom, arcTo) : (arcTo, arcFrom);
                    Remember();
                    var added = new List<int>();
                    var arc = _s.AddArc(through.Center, startAt.Pos, endAt.Pos, ConstructionMode);
                    Attach(added, arc.Points[1], startAt);
                    Attach(added, arc.Points[2], endAt with { Pos = _s.P(arc.Points[2]) });
                    Built(added);
                    _first = null;
                    _second = null;
                }
                break;
            case SketchMode.ArcCenter:
                if (_first is not { } arcCenter)
                {
                    _first = at;
                    break;
                }
                if (_second is not { } arcStart)
                {
                    if (Point2.Distance(arcCenter.Pos, at.Pos) < Pixels(2)) break;
                    _second = at;
                    break;
                }
                {
                    if (Point2.Distance(arcCenter.Pos, at.Pos) < Pixels(2)) break;
                    Remember();
                    var added = new List<int>();
                    var arc = _s.AddArc(arcCenter.Pos, arcStart.Pos, at.Pos, ConstructionMode);
                    Attach(added, arc.Points[0], arcCenter);
                    Attach(added, arc.Points[1], arcStart);
                    Attach(added, arc.Points[2], at with { Pos = _s.P(arc.Points[2]) });
                    Built(added);
                    _first = null;
                    _second = null;
                }
                break;
            case SketchMode.TangentArc:
                if (_first is not { } from)
                {
                    if (at.Point is { } p && SketchEditing.TangentAt(_s, p) != null) _first = at;
                    else _log(T("Tangent arc: click the end of a line or arc."));
                    break;
                }
                {
                    if (from.Point is not { } fromPoint || Point2.Distance(from.Pos, at.Pos) < Pixels(2)) break;
                    Remember();
                    var added = new List<int>();
                    if (SketchEditing.AddTangentArc(_s, fromPoint, at.Pos, ConstructionMode, added) is not var (_, far))
                    {
                        _undo.RemoveAt(_undo.Count - 1);
                        break;
                    }
                    Attach(added, far, at with { Pos = _s.P(far) });
                    Built(added);
                    var next = new Snapped(_s.P(far), far, null);
                    // From a line chain: back to lines from the end of the arc; otherwise the next arc goes on from there.
                    if (_tangentFromLine && at.Point == null)
                    {
                        SetMode(SketchMode.Line);
                        _lineStart = next;
                    }
                    else _first = at.Point == null ? next : null;
                }
                break;
            case SketchMode.Slot:
                if (_first is not { } slotA)
                {
                    _first = at;
                    break;
                }
                if (_second is not { } slotB)
                {
                    if (Point2.Distance(slotA.Pos, at.Pos) < Pixels(2)) break;
                    _second = at;
                    break;
                }
                {
                    var b = SlotEnd(slotA, slotB, out var hv);
                    var radius = SlotRadius(slotA.Pos, b, at.Pos);
                    if (radius < Pixels(2)) break;
                    Remember();
                    var added = new List<int>();
                    var slot = SketchEditing.AddSlot(_s, slotA.Pos, b, radius, ConstructionMode, added);
                    var axis = slot[4];
                    Attach(added, axis.Points[0], slotA);
                    Attach(added, axis.Points[1], slotB with { Pos = b });
                    if (hv is { } k) added.Add(_s.AddConstraint(k, [axis.Id]).Id);
                    Built(added);
                    _first = null;
                    _second = null;
                }
                break;
            case SketchMode.Polygon:
                if (_first is not { } polygonCentre)
                {
                    _first = at;
                    break;
                }
                {
                    if (Point2.Distance(polygonCentre.Pos, at.Pos) < Pixels(2)) break;
                    Remember();
                    var added = new List<int>();
                    var circle = SketchEditing.AddPolygon(_s, polygonCentre.Pos, at.Pos, _polygonSides, ConstructionMode, added);
                    Attach(added, circle.Points[0], polygonCentre);
                    Built(added);
                    _first = null;
                }
                break;
        }
        UpdatePrompt();
        Host.Invalidate();
    }

    /// <summary>The second centre of a slot: on an existing point as it is, else straightened (horizontal / vertical).</summary>
    private Point2 SlotEnd(Snapped a, Snapped b, out ConstraintKind? hv)
    {
        hv = null;
        return b.Point != null || b.Mid ? b.Pos : Straighten(a.Pos, b.Pos, out hv);
    }

    /// <summary>Half the width of a slot: the distance of the cursor from the line between the centres.</summary>
    private static double SlotRadius(Point2 a, Point2 b, Point2 at) => Math.Abs(Sketch.SignedDistance(at, a, b));

    // ------------------------------------------------------------------ pointer

    public override void PointerPressed(Point screen, Point2 world, PointerPointProperties props, KeyModifiers mods)
    {
        if (!props.IsLeftButtonPressed) return;
        if (Mode == SketchMode.Trim)
        {
            TrimAt(screen);
            return;
        }
        if (Mode == SketchMode.Extend)
        {
            ExtendAt(screen);
            return;
        }
        if (_offset != null)
        {
            _drag = DragKind.None;
            OffsetAt(ToLocal(Host.View.ToWorld(screen)));
            return;
        }
        if (_circular != null)
        {
            _drag = DragKind.None;
            CircularAt(SnapAt(screen, world));
            return;
        }
        if (Mode != SketchMode.Select)
        {
            Click(SnapAt(screen, world));
            return;
        }
        // Mirror waits for its line.
        if (_mirror != null)
        {
            _drag = DragKind.None;
            MirrorAt(screen);
            return;
        }
        // A constraint or dimension chosen first: the click picks what it applies to (no dragging).
        if (_pick != null)
        {
            _drag = DragKind.None;
            PickAt(screen);
            return;
        }
        _pressScreen = screen;
        _pressLocal = ToLocal(Host.View.ToWorld(screen));
        _pressSnapped = ToLocal(world);
        _moved = false;
        _pressHit = HitAt(screen);
        _drag = DragKind.None;
        if (_pressHit.Constraint is { } cid && _s.Constraint(cid) is { IsDimension: true } dim)
        {
            _drag = DragKind.Label;
            _labelStart = (dim.LabelX, dim.LabelY);
        }
        else if (_pressHit.Point is { } pid && _s.Point(pid) is { Locked: false })
        {
            _drag = DragKind.Points;
            _dragStart = new() { [pid] = _s.P(pid) };
        }
        else if (_pressHit.Geo is { } gid && _s.Geo(gid) is { } g)
        {
            if (g.Kind == SketchGeometryKind.Circle)
            {
                _drag = DragKind.Radius;
                _dragGeo = gid;
            }
            else
            {
                var pts = g.Kind == SketchGeometryKind.Arc ? [g.Points[0]] : g.Points;
                _dragStart = pts.Where(p => _s.Point(p) is { Locked: false }).ToDictionary(p => p, _s.P);
                _drag = _dragStart.Count > 0 ? DragKind.Points : DragKind.None;
            }
        }
        else if (_pressHit.Id == null)
        {
            _drag = DragKind.Box;
        }
    }

    public override void PointerMoved(Point screen, Point2 world, KeyModifiers mods)
    {
        _cursorScreen = screen;
        // Drawing (and the centre of a circular pattern) snaps; selecting, trimming, extending and the side of an
        // offset take the cursor as it is.
        var snaps = Mode is not (SketchMode.Select or SketchMode.Trim or SketchMode.Extend) || _circular != null;
        _cursorSnap = snaps ? SnapAt(screen, world) : default;
        _cursor = snaps ? _cursorSnap.Pos : ToLocal(Host.View.ToWorld(screen));
        if (Mode == SketchMode.Select && _drag == DragKind.None) _hover = HitAt(screen);
        if (Mode == SketchMode.Select && _drag != DragKind.None)
        {
            if (!_moved && Distance(screen, _pressScreen) < 3)
            {
                Host.Invalidate();
                return;
            }
            if (!_moved && _drag != DragKind.Box) Remember();
            _moved = true;
            var delta = _cursor - _pressLocal;
            switch (_drag)
            {
                case DragKind.Points:
                {
                    // Grid and object snap as when drawing: a single point goes to the snapped position, geometry
                    // moves by snapped steps.
                    var snapped = ToLocal(world);
                    var held = _dragStart.Count == 1
                        ? _dragStart.ToDictionary(kv => kv.Key, _ => snapped)
                        : _dragStart.ToDictionary(kv => kv.Key, kv => kv.Value + (snapped - _pressSnapped));
                    _result = SketchSolver.Solve(_s, held);
                    AfterChange(solve: false, notify: false);
                    break;
                }
                case DragKind.Radius when _s.Geo(_dragGeo) is { } circle:
                    circle.Radius = Math.Max(Point2.Distance(_s.P(circle.Points[0]), ToLocal(world)), Pixels(1));
                    _result = SketchSolver.Solve(_s);
                    AfterChange(solve: false, notify: false);
                    break;
                case DragKind.Label when _pressHit.Constraint is { } cid && _s.Constraint(cid) is { } dim:
                    dim.LabelX = _labelStart.X + delta.X;
                    dim.LabelY = _labelStart.Y + delta.Y;
                    AfterChange(solve: false, notify: false);
                    break;
            }
        }
        Host.Invalidate();
    }

    public override void PointerReleased(Point screen, Point2 world, MouseButton button, KeyModifiers mods)
    {
        if (button != MouseButton.Left || Mode != SketchMode.Select || _pick != null) return;
        var add = mods.HasFlag(KeyModifiers.Control) || mods.HasFlag(KeyModifiers.Shift);
        if (_drag == DragKind.Box && _moved)
        {
            var a = _pressLocal;
            var b = _cursor;
            bool Inside(Point2 p) => p.X >= Math.Min(a.X, b.X) && p.X <= Math.Max(a.X, b.X) && p.Y >= Math.Min(a.Y, b.Y) && p.Y <= Math.Max(a.Y, b.Y);
            if (!add) _selection.Clear();
            foreach (var g in _s.Geometry.Where(g => g.Kind != SketchGeometryKind.Point && g.Points.All(p => Inside(_s.P(p)))
                         && (g.Kind != SketchGeometryKind.Circle || Inside(_s.P(g.Points[0]) + new Point2(g.Radius, g.Radius)) && Inside(_s.P(g.Points[0]) - new Point2(g.Radius, g.Radius)))))
                _selection.Add(g.Id);
            foreach (var g in _s.Geometry.Where(g => g.Kind == SketchGeometryKind.Point && Inside(_s.P(g.Points[0]))))
                _selection.Add(g.Id);
        }
        else if (_moved)
        {
            AfterChange(solve: false);
        }
        else
        {
            // A click selects (Ctrl / Shift adds or removes).
            if (_pressHit.Id is { } id)
            {
                if (!add) _selection.Clear();
                if (!_selection.Add(id)) _selection.Remove(id);
            }
            else if (!add)
            {
                _selection.Clear();
            }
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        _drag = DragKind.None;
        _moved = false;
        Host.Invalidate();
    }

    public override bool DoubleClick(Point screen, Point2 world)
    {
        if (Mode != SketchMode.Select || HitAt(screen).Constraint is not { } id || _s.Constraint(id) is not { IsDimension: true } dim) return false;
        _ = EditDimension(dim.Id);
        return true;
    }

    private async Task EditDimension(int id)
    {
        if (_s.Constraint(id) is not { } dim) return;
        var current = dim.Reference ? SketchCommands.Format(_s.Measure(dim)) : dim.Expression ?? "";
        var value = await _ask(F("Dimension {0}", dim.Name ?? ""), T("Value or formula (variables of the sketch and other dimensions by name: d1 takes its value, d1 / 3 a third); empty = reference dimension:"), current);
        if (value == null || _s.Constraint(id) is not { } c) return;
        Remember();
        if (value.Trim().Length == 0)
        {
            c.Reference = true;
            AfterChange(solve: true);
            return;
        }
        var wasReference = c.Reference;
        c.Expression = value.Trim();
        c.Reference = false;
        if (wasReference)
        {
            // A reference dimension made driving: kept as reference when it would over-constrain.
            _result = SketchCommands.Settle(_s, [c.Id], out var error);
            if (error != null) _log(error);
        }
        else
        {
            // A changed value; one the other constraints do not allow is not taken.
            _result = SketchSolver.Solve(_s);
            if (!_result.Solved)
            {
                _s = Sketch.Deserialize(_undo[^1]);
                _undo.RemoveAt(_undo.Count - 1);
                _result = SketchSolver.Solve(_s);
                _log(F("The value '{0}' cannot be reached with the other constraints, or the formula has an error: not changed.", value.Trim()));
            }
        }
        AfterChange(solve: false);
    }

    /// <summary>Default place of a new dimension's label: a little to the side of what it measures.</summary>
    /// <summary>The point a dimension's label is placed relative to (as the drawing of the dimension uses it).</summary>
    private Point2 LabelAnchor(Sketch s, SketchConstraint c)
    {
        switch (c.Kind)
        {
            case ConstraintKind.Offset:
            {
                var (from, to) = s.OffsetEnds(c);
                return (from + to) * 0.5;
            }
            case ConstraintKind.Radius or ConstraintKind.Diameter when s.Geo(c.Refs[0]) is { } g:
                return s.CircleOf(g).Center;
            case ConstraintKind.Angle when s.Geo(c.Refs[0]) is { } l1 && s.Geo(c.Refs[1]) is { } l2:
                return Intersection(s.P(l1.Points[0]), s.P(l1.Points[1]), s.P(l2.Points[0]), s.P(l2.Points[1]))
                       ?? (s.P(l1.Points[0]) + s.P(l2.Points[0])) * 0.5;
            default:
            {
                var (a, b) = c.Refs.Length == 2 && s.Geo(c.Refs[1]) is { Kind: SketchGeometryKind.Line } line
                    ? (s.P(s.PointOf(c.Refs[0])), Project(s, line, s.P(s.PointOf(c.Refs[0]))))
                    : s.Ends(c.Refs);
                return (a + b) * 0.5;
            }
        }
    }

    /// <summary>Puts the label of a dimension at <paramref name="at"/> (sketch coordinates).</summary>
    private void SetLabel(Sketch s, SketchConstraint c, Point2 at)
    {
        var offset = at - LabelAnchor(s, c);
        c.LabelX = offset.X;
        c.LabelY = offset.Y;
    }

    private void PlaceLabel(Sketch s, SketchConstraint c)
    {
        var offset = Pixels(30);
        // Outside: away from the middle of the sketch.
        var others = s.Points.Where(p => p.Id != Sketch.OriginId).ToList();
        var centre = others.Count == 0 ? default : new Point2(others.Average(p => p.X), others.Average(p => p.Y));
        switch (c.Kind)
        {
            case ConstraintKind.Distance or ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance:
            {
                var (a, b) = c.Refs.Length == 2 && s.Geo(c.Refs[1]) is { Kind: SketchGeometryKind.Line } line
                    ? (s.P(s.PointOf(c.Refs[0])), Project(s, line, s.P(s.PointOf(c.Refs[0]))))
                    : s.Ends(c.Refs);
                var d = c.Kind == ConstraintKind.HorizontalDistance ? new Point2(1, 0)
                    : c.Kind == ConstraintKind.VerticalDistance ? new Point2(0, 1)
                    : (b - a).Length < 1e-12 ? new Point2(1, 0) : (b - a).Normalized();
                var n = new Point2(-d.Y, d.X);
                if (Point2.Dot(n, (a + b) * 0.5 - centre) < 0) n = new Point2(-n.X, -n.Y);
                c.LabelX = n.X * offset;
                c.LabelY = n.Y * offset;
                break;
            }
            case ConstraintKind.Offset:
            {
                // Beyond the copy, away from the original.
                var (from, to) = s.OffsetEnds(c);
                var d = (to - from).Length < 1e-12 ? new Point2(0, 1) : (to - from).Normalized();
                c.LabelX = d.X * offset;
                c.LabelY = d.Y * offset;
                break;
            }
            case ConstraintKind.Radius or ConstraintKind.Diameter when s.Geo(c.Refs[0]) is { } g:
            {
                // Beyond the rim, at 45°.
                var r = s.CircleOf(g).Radius;
                var dir = new Point2(Math.Sqrt(0.5), Math.Sqrt(0.5));
                c.LabelX = dir.X * (r + offset);
                c.LabelY = dir.Y * (r + offset);
                break;
            }
            default:
                c.LabelX = offset;
                c.LabelY = offset;
                break;
        }
    }

    private static Point2 Project(Sketch s, SketchGeometry line, Point2 p)
    {
        var a = s.P(line.Points[0]);
        var d = s.P(line.Points[1]) - a;
        var len2 = Point2.Dot(d, d);
        return len2 < 1e-24 ? a : a + d * (Point2.Dot(p - a, d) / len2);
    }
}
