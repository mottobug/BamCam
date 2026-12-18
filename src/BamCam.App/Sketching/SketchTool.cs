using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using BamCam.App.Drawing;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Sketching;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Sketching;

/// <summary>
/// What the sketch mode is doing: selecting and dragging, or drawing a kind of geometry. Arc: start, end, a point on
/// the arc (as Draw ▸ Arc); ArcCenter: centre, start, end.
/// </summary>
public enum SketchMode { Select, Line, Rectangle, CenterRectangle, Rectangle3, CenterRectangle3, Circle, Circle3, Arc, ArcCenter, Point, TangentArc, Slot, Polygon, Trim, Extend, Convert, Split }

/// <summary>
/// The sketch mode in the drawing view: draws lines, rectangles, circles, arcs and points into a
/// <see cref="SketchEntity"/>, adds constraints and dimensions to the selection, drags geometry with the solver and
/// shows how far the sketch is determined (green = fully, blue = can still move, red = contradicting). Finish keeps
/// the changes as one undo step, Cancel drops them.
/// </summary>
public sealed partial class SketchTool : ViewTool
{
    private readonly SketchEntity _entity;
    private readonly string _originalData;
    private readonly Func<string, string, string, Task<string?>> _ask;
    private readonly Func<string, Task<string?>> _editText;
    private readonly Action<string> _log;
    private readonly Matrix4 _m;
    private readonly bool _isNew;

    private Sketch _s;
    private SketchSolveResult _result;
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private readonly HashSet<int> _selection = [];

    public SketchMode Mode { get; private set; } = SketchMode.Select;

    /// <summary>New geometry is construction geometry (helps with constraints, not part of the outlines).</summary>
    public bool ConstructionMode { get; private set; }

    /// <summary>Raised when the mode, the construction switch or the status changed (the sketch bar follows).</summary>
    public event EventHandler? StateChanged;

    /// <summary>Raised when the sketch mode ends.</summary>
    public event EventHandler? Ended;

    public SketchTool(SketchEntity entity, bool isNew, Func<string, string, string, Task<string?>> ask, Func<string, Task<string?>> editText, Action<string> log)
    {
        _entity = entity;
        _isNew = isNew;
        _originalData = entity.Data;
        _ask = ask;
        _editText = editText;
        _log = log;
        _m = entity.Transform;
        _s = entity.GetSketch();
        _result = SketchSolver.Solve(_s);
    }

    public SketchEntity Entity => _entity;

    /// <summary>Opens the quick menu of the sketch tools at the pointer (the space bar, as the S key of SolidWorks).</summary>
    public Action? QuickMenu { get; set; }

    // While dragging a point, the snapped point is shown as when drawing.
    public override bool PicksPoints => Mode is not (SketchMode.Select or SketchMode.Trim or SketchMode.Extend or SketchMode.Convert or SketchMode.Split) || _drag is DragKind.Points or DragKind.Radius || _circular != null || _transform != null || _scalingPicture;

    public override bool WantsPlainKeys => true;

    public SketchSolveResult Result => _result;

    /// <summary>The sketch and the labels of its dimensions, so that zooming to fit shows them all.</summary>
    public override BoundingBox? ExtraBounds
    {
        get
        {
            var b = _entity.Bounds();
            if (_s.Picture is { } picture)
                foreach (var corner in picture.Corners()) b = b.Include(_m.Transform(corner.ToPoint3()));
            foreach (var c in _s.Constraints.Where(c => c.IsDimension))
            {
                var at = LabelAnchor(_s, c) + new Point2(c.LabelX, c.LabelY);
                b = b.Include(_m.Transform(at.ToPoint3()));
            }
            return b;
        }
    }

    // ------------------------------------------------------------------ coordinates

    private Point2 ToLocal(Point2 world)
    {
        double a = _m.M11, b = _m.M12, c = _m.M21, d = _m.M22, e = _m.M41, f = _m.M42;
        var det = a * d - b * c;
        if (Math.Abs(det) < 1e-15) return world;
        var x = world.X - e;
        var y = world.Y - f;
        return new Point2((d * x - c * y) / det, (-b * x + a * y) / det);
    }

    private Point2 ToWorld(Point2 local) => _m.Transform(local);

    private Point ToScreen(Point2 local) => Host.View.ToScreen(ToWorld(local));

    /// <summary>A distance in screen pixels as sketch units.</summary>
    private double Pixels(double px) => Host.View.ToWorldLength(px) / Math.Max(_m.ScaleXY, 1e-12);

    // ------------------------------------------------------------------ state

    private void Remember()
    {
        _undo.Add(_s.Serialize());
        _redo.Clear();
        if (_undo.Count > 200) _undo.RemoveAt(0);
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        _redo.Add(_s.Serialize());
        _s = Sketch.Deserialize(_undo[^1]);
        _undo.RemoveAt(_undo.Count - 1);
        AfterChange(solve: true);
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Add(_s.Serialize());
        _s = Sketch.Deserialize(_redo[^1]);
        _redo.RemoveAt(_redo.Count - 1);
        AfterChange(solve: true);
    }

    /// <summary>Shows the current sketch in the drawing (outlines of the object) and the status.</summary>
    private void AfterChange(bool solve, bool notify = true)
    {
        if (solve) _result = SketchSolver.Solve(_s);
        // A check of the sketch shows what it found until the sketch changes.
        _issues = [];
        _selection.RemoveWhere(id => _s.Point(id) == null && _s.Geo(id) == null && _s.Constraint(id) == null);
        _entity.SetSketch(_s);
        if (notify) Host.Session.NotifyChanged();
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The status of the sketch for the prompt and the sketch bar.</summary>
    public string StatusText
    {
        get
        {
            if (_result.ExpressionErrors.Count > 0) return F("Formula error: {0}", _result.ExpressionErrors.Values.First());
            if (_result.VariableErrors.Count > 0) return F("Variable error: {0}", _result.VariableErrors.Values.First());
            return _result.Status switch
            {
                SketchStatus.FullyConstrained => T("Fully constrained"),
                SketchStatus.OverConstrained => _result.Conflicting.Count > 0 ? T("Over-constrained: constraints contradict each other (red)")
                    : T("Over-constrained: some constraints repeat others (red)"),
                _ => F("{0} degrees of freedom", _result.DegreesOfFreedom),
            };
        }
    }

    public override string Prompt => (_scalingPicture ? PictureScalePrompt
        : _ordinate != null ? OrdinatePrompt
        : _transform != null ? TransformPrompt
        : _mirror != null ? T("Mirror: click the line to mirror about  [Esc = cancel]")
        : _offset != null ? T("Offset: click the side to offset to  [Esc = cancel]")
        : _circular != null ? T("Circular pattern: click the centre  [Esc = cancel]")
        : _pick is { } pick ? PickPrompt(pick.Kind, pick.Dimension) : Mode switch
    {
        SketchMode.Line => _lineStart == null ? T("Sketch line: click the start point") : T("Sketch line: click the next point  [Enter / Esc = end the chain]"),
        SketchMode.Rectangle => _first == null ? T("Sketch rectangle: click the first corner") : T("Sketch rectangle: click the opposite corner"),
        SketchMode.CenterRectangle => _first == null ? T("Centre rectangle: click the centre") : T("Centre rectangle: click a corner"),
        SketchMode.Rectangle3 => _first == null ? T("3-point rectangle: click the first corner") : _second == null ? T("3-point rectangle: click the second corner (the first side)") : T("3-point rectangle: click to set the width"),
        SketchMode.CenterRectangle3 => _first == null ? T("3-point centre rectangle: click the centre") : _second == null ? T("3-point centre rectangle: click the middle of a side") : T("3-point centre rectangle: click to set the width"),
        SketchMode.Circle3 => _first == null ? T("Circle through 3 points: click the first point") : _second == null ? T("Circle through 3 points: click the second point") : T("Circle through 3 points: click the third point"),
        SketchMode.Circle => _first == null ? T("Sketch circle: click the centre") : T("Sketch circle: click a point on the circle"),
        SketchMode.Arc => _first == null ? T("Sketch arc: click the start point") : _second == null ? T("Sketch arc: click the end point") : T("Sketch arc: click a point on the arc"),
        SketchMode.ArcCenter => _first == null ? T("Sketch arc: click the centre") : _second == null ? T("Sketch arc: click the start point") : T("Sketch arc: click the end point (counter-clockwise)"),
        SketchMode.Point => T("Sketch point: click a point"),
        SketchMode.TangentArc => _first == null ? T("Tangent arc: click the end of a line or arc") : T("Tangent arc: click the end point  [Esc = end]"),
        SketchMode.Slot => _first == null ? T("Slot: click the centre of one end") : _second == null ? T("Slot: click the centre of the other end") : T("Slot: click to set the width"),
        SketchMode.Polygon => _first == null ? F("Polygon ({0} sides): click the centre", _polygonSides) : T("Polygon: click a corner"),
        SketchMode.Trim => T("Trim: click the piece to remove (up to the crossings); without crossings it goes  [Esc = end]"),
        SketchMode.Extend => T("Extend: click a line or arc near the end to extend  [Esc = end]"),
        SketchMode.Convert => T("Convert Entities: click objects of the drawing to take into the sketch; they follow the objects when the sketch is opened  [Esc = end]"),
        SketchMode.Split => T("Split: click a line, arc or circle where to split it  [Esc = end]"),
        _ => T("Sketch: select and drag geometry; double-click a dimension to change it  [Enter = finish, Del = delete]"),
    }) + "    — " + StatusText;

    /// <summary>What to click while a constraint or dimension is chosen.</summary>
    private string PickPrompt(ConstraintKind? kind, bool dimension) => Placing
        ? T("Dimension: click to place it (above or below: along X, left or right: along Y, between: direct; in a circle: radius), or click a further line or point  [Enter = place beside it, Esc = end]")
        : F("{0}  [Esc = end]", SketchCommands.WhatToPick(kind, dimension));

    // A finished or cancelled sketch writes no prompt: Esc finishes and then updated the prompt, which put the sketch's
    // text back into the prompt bar after the next tool had cleared it.
    private void UpdatePrompt()
    {
        if (!_closed) Host.SetPrompt(Prompt);
    }

    private bool _wasHidden;

    /// <summary>
    /// While the drawing is saved during the sketch mode: the object shown as it was before (the mode hides it only to
    /// draw the sketch itself). Otherwise the file stores it hidden, and opened again the drawing looks empty.
    /// </summary>
    public IDisposable ShownForSaving()
    {
        var hidden = _entity.Hidden;
        _entity.Hidden = _wasHidden;
        return new Restore(() => _entity.Hidden = hidden);
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    protected override void OnAttached()
    {
        // The sketch mode draws the sketch itself (coloured by how far it is determined): the object is hidden meanwhile.
        _wasHidden = _entity.Hidden;
        _entity.Hidden = true;
        Host.Session.ClearSelection();
        if (UpdateTakenOver()) AfterChange(solve: false);
        UpdatePrompt();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public override void OnDetached()
    {
        // Another tool was started: the sketch is kept as if finished.
        if (!_closed)
        {
            _closed = true;
            Commit();
        }
        Ended?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ commands (sketch bar)

    public void SetMode(SketchMode mode)
    {
        Mode = mode;
        _pick = null;
        _mirror = null;
        _offset = null;
        _circular = null;
        _transform = null;
        _ordinate = null;
        _scalingPicture = false;
        _scaleFrom = null;
        _tangentFromLine = false;
        ResetDrawing();
        if (mode != SketchMode.Select) _selection.Clear();
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleConstruction()
    {
        var geometry = _selection.Select(_s.Geo).Where(g => g is { Kind: not SketchGeometryKind.Point }).Cast<SketchGeometry>().ToList();
        if (geometry.Count > 0)
        {
            Remember();
            var to = !geometry.All(g => g.Construction);
            foreach (var g in geometry) g.Construction = to;
            AfterChange(solve: false);
            return;
        }
        ConstructionMode = !ConstructionMode;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ constraints and dimensions

    /// <summary>
    /// A constraint or dimension chosen before what it applies to (as in SolidWorks): the clicks then pick the points
    /// and geometry, and it is added as soon as they fit. It stays chosen for the next ones until Esc.
    /// </summary>
    private (ConstraintKind? Kind, bool Dimension)? _pick;

    /// <summary>Whether a constraint or dimension is chosen and waits for its points and geometry.</summary>
    public bool Picking => _pick != null;

    /// <summary>Whether this constraint or dimension is chosen and waits for its points and geometry.</summary>
    public bool IsPicking(ConstraintKind? kind, bool dimension) => _pick is { } p && p.Kind == kind && p.Dimension == dimension;

    /// <summary>How the selection fits a constraint or dimension (the sketch bar offers only those that fit).</summary>
    public SketchCommands.Fit FitOf(ConstraintKind? kind, bool dimension) => SketchCommands.FitOf(_s, kind, dimension, _selection.ToList());

    /// <summary>
    /// A constraint of <paramref name="kind"/>: added to the selection at once when it fits; otherwise (nothing or not
    /// enough selected) chosen, and the next clicks pick what it applies to.
    /// </summary>
    public void Constrain(ConstraintKind kind)
    {
        if (_pick == null && FitOf(kind, false) == SketchCommands.Fit.Complete) ApplyConstraint(kind);
        else StartPick(kind, dimension: false);
    }

    /// <summary>
    /// The dimension tool (as Smart Dimension in SolidWorks): what is selected, or what is clicked next, is measured;
    /// the dimension then follows the mouse, and where it is placed decides along X, along Y or direct, and radius or
    /// diameter of a circle (see <see cref="DimensionKindAt"/>).
    /// </summary>
    public void Dimension() => StartPick(null, dimension: true);

    private void StartPick(ConstraintKind? kind, bool dimension)
    {
        _mirror = null;
        _offset = null;
        _circular = null;
        _transform = null;
        _ordinate = null;
        if (Mode != SketchMode.Select) SetMode(SketchMode.Select);
        // What is selected already counts as picked when it can be part of it.
        _selection.RemoveWhere(id => _s.Constraint(id) != null);
        if (SketchCommands.FitOf(_s, kind, dimension, _selection.ToList()) == SketchCommands.Fit.No) _selection.Clear();
        _pick = (kind, dimension);
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EndPick()
    {
        _pick = null;
        _selection.Clear();
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The dimension tool has what it measures: the dimension follows the mouse until a click places it.</summary>
    private bool Placing => _pick is { Dimension: true } && FitOf(null, true) == SketchCommands.Fit.Complete;

    /// <summary>A click while a constraint or dimension is chosen: picks the point or geometry there.</summary>
    private void PickAt(Point screen)
    {
        if (_pick is not { } pick) return;
        var hit = HitAt(screen, click: true);
        var id = hit.Point ?? hit.Geo;
        if (pick.Dimension)
        {
            // Another line or point that still fits is added (a second line for an angle or a distance); a click
            // anywhere else places the dimension.
            // (A click on what is measured already places it too: the label often goes right beside it.)
            // An end of the arc being measured is added, not a place for the label: the arc and both ends give its length.
            var arcEnd = id is { } clicked && !_selection.Contains(clicked)
                && _selection.Select(_s.Geo).Where(g => g is { Kind: SketchGeometryKind.Arc }).ToList() is [{ } measured]
                && (measured.Points[1] == clicked || measured.Points[2] == clicked);
            if (id != null && !arcEnd && Placing && (_selection.Contains(id.Value) || _selection.Any(g => _s.Geo(g)?.Points.Contains(id.Value) == true)
                    || SketchCommands.FitOf(_s, null, true, [.. _selection, id.Value]) == SketchCommands.Fit.No))
                id = null;
            if (id == null)
            {
                if (Placing) _ = ApplyDimension(DimensionKindAt(_cursor), _cursor);
                UpdatePrompt();
                Host.Invalidate();
                StateChanged?.Invoke(this, EventArgs.Empty);
                return;
            }
        }
        if (id == null) return;
        if (!_selection.Add(id.Value)) _selection.Remove(id.Value);
        var fit = FitOf(pick.Kind, pick.Dimension);
        if (fit == SketchCommands.Fit.No)
        {
            // Does not fit with what was picked before: start again with this one, if it can begin it.
            _log(SketchCommands.WhatToPick(pick.Kind, pick.Dimension));
            _selection.Clear();
            _selection.Add(id.Value);
            fit = FitOf(pick.Kind, pick.Dimension);
            if (fit == SketchCommands.Fit.No) _selection.Clear();
        }
        // A constraint is added as soon as it fits; a dimension waits to be placed.
        if (fit == SketchCommands.Fit.Complete && !pick.Dimension) ApplyConstraint(pick.Kind!.Value);
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Adds a constraint of <paramref name="kind"/> to the selection.</summary>
    private void ApplyConstraint(ConstraintKind kind)
    {
        Remember();
        var made = SketchCommands.AddConstraint(_s, kind, _selection.ToList(), out var error);
        if (made.Count == 0)
        {
            _undo.RemoveAt(_undo.Count - 1);
            _log(error ?? T("The selection does not fit this constraint."));
            if (_pick != null) _selection.Clear();
            return;
        }
        if (_pick != null) _selection.Clear();
        _result = SketchCommands.Settle(_s, made, out var settleError);
        if (settleError != null) _log(settleError);
        AfterChange(solve: false);
    }

    /// <summary>
    /// What the dimension of the selection measures when its label is at <paramref name="at"/> (sketch coordinates):
    /// for two points or a line, above or below them along X, left or right of them along Y, otherwise the direct
    /// distance; for a circle, inside it the radius, outside the diameter. Null: the usual kind (see
    /// <see cref="SketchCommands.AddDimension"/>).
    /// </summary>
    private ConstraintKind? DimensionKindAt(Point2 at)
    {
        var sel = _selection.ToList();
        var points = sel.Where(id => _s.IsPoint(id) || _s.Geo(id) is { Kind: SketchGeometryKind.Point }).Select(_s.PointOf).Distinct().ToList();
        var geometry = sel.Select(_s.Geo).Where(g => g is { Kind: not SketchGeometryKind.Point }).Cast<SketchGeometry>().ToList();
        if (points.Count == 0 && geometry is [{ Kind: SketchGeometryKind.Circle } circle])
        {
            var (centre, r) = _s.CircleOf(circle);
            return Point2.Distance(centre, at) < r ? ConstraintKind.Radius : ConstraintKind.Diameter;
        }
        (Point2 A, Point2 B)? ends = points.Count == 2 && geometry.Count == 0 ? (_s.P(points[0]), _s.P(points[1]))
            : points.Count == 0 && geometry is [{ Kind: SketchGeometryKind.Line } line] ? (_s.P(line.Points[0]), _s.P(line.Points[1]))
            : null;
        if (ends is not var (a, b)) return null;
        var insideX = at.X >= Math.Min(a.X, b.X) && at.X <= Math.Max(a.X, b.X);
        var insideY = at.Y >= Math.Min(a.Y, b.Y) && at.Y <= Math.Max(a.Y, b.Y);
        if (insideX && !insideY) return ConstraintKind.HorizontalDistance;
        if (insideY && !insideX) return ConstraintKind.VerticalDistance;
        return null;
    }

    /// <summary>
    /// Adds a dimension to the selection and asks for its value; its label at <paramref name="at"/>, or placed beside
    /// what it measures.
    /// </summary>
    private async Task ApplyDimension(ConstraintKind? kind, Point2? at = null)
    {
        var copy = _s.Clone();
        var c = SketchCommands.AddDimension(copy, _selection.ToList(), kind, out var error);
        // Chosen first: the picks are used up whatever the answer is.
        if (_pick != null) _selection.Clear();
        if (c == null)
        {
            _log(error ?? "");
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (at is { } labelAt) SetLabel(copy, c, labelAt);
        else PlaceLabel(copy, c);
        var value = await _ask(F("Dimension {0}", c.Name ?? ""), T("Value or formula (variables of the sketch and other dimensions by name: d1 takes its value, d1 / 3 a third):"), c.Expression ?? "");
        if (value == null)
        {
            Host.Invalidate();
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        Remember();
        c.Expression = value.Trim();
        _s = copy;
        _result = SketchCommands.Settle(_s, [c.Id], out var settleError);
        if (settleError != null) _log(settleError);
        AfterChange(solve: false);
    }

    private static string _lastFillet = "2";
    private static string _lastChamfer = "1";

    /// <summary>Rounds or chamfers the selected corners; asks for the radius or the chamfer length.</summary>
    public async void RoundCorners(bool chamfer)
    {
        var selection = _selection.ToList();
        var size = await _ask(chamfer ? T("Chamfer") : T("Fillet"),
            chamfer ? T("Chamfer length along each line (value or formula):") : T("Radius (value or formula):"),
            chamfer ? _lastChamfer : _lastFillet);
        if (size == null || size.Trim().Length == 0) return;
        size = size.Trim();
        Remember();
        var made = SketchCommands.RoundCorners(_s, selection, size, chamfer, out var error);
        if (made.Count == 0)
        {
            _undo.RemoveAt(_undo.Count - 1);
            _log(error ?? "");
            return;
        }
        if (error != null) _log(error);
        if (chamfer) _lastChamfer = size;
        else _lastFillet = size;
        _selection.Clear();
        _result = SketchCommands.Settle(_s, made, out var settleError);
        if (settleError != null) _log(settleError);
        AfterChange(solve: false);
    }


    // ------------------------------------------------------------------ mirror

    /// <summary>Mirror: the geometry to mirror, while the line to mirror about is still to be clicked.</summary>
    private List<int>? _mirror;

    /// <summary>
    /// Mirrors the selected geometry (as Mirror Entities in SolidWorks): about a selected construction line at once,
    /// otherwise about the line clicked next. The copies follow the originals through Symmetric constraints.
    /// </summary>
    public void Mirror()
    {
        if (Mode != SketchMode.Select) SetMode(SketchMode.Select);
        _pick = null;
        var selection = _selection.Where(id => _s.Constraint(id) == null).ToList();
        if (selection.Count == 0)
        {
            _log(T("Mirror: first select the geometry to mirror, then choose Mirror and click the line to mirror about."));
            return;
        }
        var axes = selection.Where(id => _s.Geo(id) is { Kind: SketchGeometryKind.Line, Construction: true }).ToList();
        if (axes.Count == 1 && selection.Count > 1)
        {
            ApplyMirror(selection.Where(id => id != axes[0]).ToList(), axes[0]);
            return;
        }
        _mirror = selection;
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A click while Mirror waits for the line to mirror about.</summary>
    private void MirrorAt(Point screen)
    {
        if (_mirror == null) return;
        if (HitAt(screen).Geo is { } id && _s.Geo(id) is { Kind: SketchGeometryKind.Line }) ApplyMirror(_mirror, id);
        else _log(T("Mirror: click the line to mirror about."));
    }

    private void ApplyMirror(List<int> elements, int axis)
    {
        _mirror = null;
        Remember();
        var made = SketchCommands.Mirror(_s, elements, axis, out var error);
        if (made.Count == 0)
        {
            _undo.RemoveAt(_undo.Count - 1);
            _log(error ?? "");
            UpdatePrompt();
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        // The copies are selected afterwards.
        _selection.Clear();
        foreach (var id in made.Where(id => _s.Geo(id) != null)) _selection.Add(id);
        _result = SketchCommands.Settle(_s, made.Where(id => _s.Constraint(id) != null).ToList(), out var settleError);
        if (settleError != null) _log(settleError);
        AfterChange(solve: false);
    }
    /// <summary>Deletes the selected geometry and constraints.</summary>
    public void DeleteSelection()
    {
        if (_selection.Count == 0 && _pictureSelected && _s.Picture != null)
        {
            Remember();
            _s.Picture = null;
            _pictureSelected = false;
            AfterChange(solve: false);
            return;
        }
        if (_selection.Count == 0) return;
        Remember();
        // Selected points delete the geometry they belong to.
        var ids = _selection.SelectMany(id => _s.IsPoint(id) ? _s.GeometryOf(id).Select(g => g.Id) : [id]).ToList();
        _s.Remove(ids);
        _selection.Clear();
        AfterChange(solve: true);
    }

    /// <summary>Edits the variables of the sketch as lines "name = formula".</summary>
    public async void EditVariables()
    {
        var text = string.Join("\n", _s.Variables.Select(v => $"{v.Name} = {v.Expression}"));
        var edited = await _editText(text);
        if (edited == null) return;
        var list = new List<SketchVariable>();
        foreach (var raw in edited.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//")) continue;
            var eq = line.IndexOf('=');
            var name = (eq < 0 ? line : line[..eq]).Trim();
            var expr = eq < 0 ? "0" : line[(eq + 1)..].Trim();
            if (!SketchExpression.IsValidName(name))
            {
                _log(F("'{0}' is not a valid variable name (letters, digits and _, starting with a letter).", name));
                continue;
            }
            list.Add(new SketchVariable { Name = name, Expression = expr.Length == 0 ? "0" : expr });
        }
        Remember();
        _s.Variables = list;
        AfterChange(solve: true);
        foreach (var (name, err) in _result.VariableErrors) _log(F("Variable {0}: {1}", name, err));
    }

    private bool _closed;

    /// <summary>Keeps the sketch (one undo step) and leaves the sketch mode.</summary>
    public void Finish()
    {
        _closed = true;
        Commit();
        Host.EndTool();
    }

    /// <summary>
    /// Stores the sketch as one undo step (the live updates while editing are not recorded); an empty new sketch is
    /// removed.
    /// </summary>
    private void Commit()
    {
        ResetDrawing();
        // Empty: no geometry of its own and no picture (a sketch with only a picture to draw over stays).
        var empty = !_s.Geometry.Any(g => !g.Points.Contains(Sketch.OriginId)) && _s.Picture == null;
        var data = _s.Serialize();
        _entity.Data = _originalData;
        _entity.Hidden = _wasHidden;
        var doc = Host.Session.Document;
        if (empty && _isNew)
            Host.Session.Execute(T("Delete empty sketch"), () => doc.RemoveEntity(_entity));
        else if (data != _originalData)
            Host.Session.Execute(T("Edit sketch"), () => _entity.Data = data);
        else
            Host.Session.NotifyChanged();
    }

    /// <summary>Drops the changes and leaves the sketch mode.</summary>
    public void Cancel()
    {
        _closed = true;
        ResetDrawing();
        _entity.Data = _originalData;
        _entity.Hidden = _wasHidden;
        if (_isNew && !_s.Geometry.Any(g => !g.Points.Contains(Sketch.OriginId)) && _s.Picture == null)
        {
            var doc = Host.Session.Document;
            Host.Session.Execute(T("Delete empty sketch"), () => doc.RemoveEntity(_entity));
        }
        else
        {
            Host.Session.NotifyChanged();
        }
        Host.EndTool();
    }

    // ------------------------------------------------------------------ keys

    public override bool KeyDown(Key key, KeyModifiers mods)
    {
        if (mods == KeyModifiers.Control && key == Key.Z) { Undo(); return true; }
        if (mods == KeyModifiers.Control && key == Key.Y) { Redo(); return true; }
        if (mods != KeyModifiers.None && mods != KeyModifiers.Shift) return false;
        switch (key)
        {
            case Key.Escape:
                if (EndOrdinate() || EndPictureScale()) return true;
                if (_mirror != null || _offset != null || _circular != null || _transform != null)
                {
                    _mirror = null;
                    _offset = null;
                    _circular = null;
                    _transform = null;
                    UpdatePrompt();
                    Host.Invalidate();
                    StateChanged?.Invoke(this, EventArgs.Empty);
                    return true;
                }
                if (Mode == SketchMode.Line && _lineStart != null || _first != null) ResetDrawing();
                else if (Mode != SketchMode.Select) SetMode(SketchMode.Select);
                // A chosen constraint or dimension: first the picks go, then it ends.
                else if (_pick != null && _selection.Count == 0) EndPick();
                else if (_selection.Count > 0) _selection.Clear();
                else
                {
                    Finish();
                    return true;
                }
                UpdatePrompt();
                Host.Invalidate();
                StateChanged?.Invoke(this, EventArgs.Empty);
                return true;
            case Key.Enter or Key.Return:
                if (EndOrdinate()) return true;
                if (Mode == SketchMode.Line && _lineStart != null) { ResetDrawing(); UpdatePrompt(); Host.Invalidate(); }
                else if (Placing) _ = ApplyDimension(null);
                else if (_pick != null) EndPick();
                else Finish();
                return true;
            case Key.Delete or Key.Back: DeleteSelection(); return true;
            case Key.Space when mods == KeyModifiers.None && QuickMenu != null: QuickMenu(); return true;
            case Key.S when mods == KeyModifiers.None && Mode != SketchMode.Select: SetMode(SketchMode.Select); return true;
            case Key.L: SetMode(SketchMode.Line); return true;
            case Key.R: SetMode(SketchMode.Rectangle); return true;
            case Key.C: SetMode(SketchMode.Circle); return true;
            case Key.A when mods == KeyModifiers.None && Mode == SketchMode.Line && _lineStart != null: StartTangentArc(); return true;
            case Key.A: SetMode(mods == KeyModifiers.Shift ? SketchMode.ArcCenter : SketchMode.Arc); return true;
            case Key.P: SetMode(SketchMode.Point); return true;
            case Key.X: ToggleConstruction(); return true;
            case Key.K: Constrain(ConstraintKind.Coincident); return true;
            case Key.H: Constrain(ConstraintKind.Horizontal); return true;
            case Key.V: Constrain(ConstraintKind.Vertical); return true;
            case Key.T: Constrain(ConstraintKind.Tangent); return true;
            case Key.E: Constrain(ConstraintKind.Equal); return true;
            case Key.F: Constrain(ConstraintKind.Fix); return true;
            case Key.M: Constrain(ConstraintKind.Midpoint); return true;
            case Key.D: Dimension(); return true;
            case Key.G: RoundCorners(chamfer: false); return true;
            case Key.N: RoundCorners(chamfer: true); return true;
        }
        return false;
    }
}
