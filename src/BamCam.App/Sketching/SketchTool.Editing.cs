using Avalonia;
using BamCam.Core.Geometry;
using BamCam.Core.Sketching;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Sketching;

/// <summary>Trim, extend, offset, patterns, polygon and tangent arc of the sketch mode.</summary>
public sealed partial class SketchTool
{
    private static int _polygonSides = 6;
    private static string _lastOffset = "2";
    private static string _lastCount = "3";
    private static string _lastSpacing = "10";
    private static string _lastCircularCount = "6";
    private static string _lastTotalAngle = "360";

    /// <summary>Offset: the geometry and the distance, while the side is still to be clicked.</summary>
    private (List<int> Elements, string Distance)? _offset;

    /// <summary>Circular pattern: the geometry, the number and the angle, while the centre is still to be clicked.</summary>
    private (List<int> Elements, int Count, string Total)? _circular;

    /// <summary>The tangent arc was started from a line chain: the chain goes on with lines after it.</summary>
    private bool _tangentFromLine;

    /// <summary>The selected geometry (no constraints); logs <paramref name="hint"/> when there is none.</summary>
    private List<int>? SelectedGeometry(string hint)
    {
        var elements = _selection.Where(id => _s.Constraint(id) == null).ToList();
        if (elements.Count > 0) return elements;
        _log(hint);
        return null;
    }

    /// <summary>The line, circle or arc under the cursor (points do not count), within 6 pixels.</summary>
    private int? GeoAt(Point screen)
    {
        int? geo = null;
        var best = Pixels(6);
        var local = ToLocal(Host.View.ToWorld(screen));
        foreach (var g in _s.Geometry.Where(g => g.Kind != SketchGeometryKind.Point))
        {
            var d = _s.DistanceTo(g, local);
            if (d >= best) continue;
            best = d;
            geo = g.Id;
        }
        return geo;
    }

    /// <summary>Applies what a command made: settles its constraints, selects the new geometry.</summary>
    private void Made(List<int> made, bool selectNew)
    {
        _selection.Clear();
        if (selectNew)
            foreach (var id in made.Where(id => _s.Geo(id) is { Construction: false }))
                _selection.Add(id);
        _result = SketchCommands.Settle(_s, made.Where(id => _s.Constraint(id) != null).ToList(), out var error);
        if (error != null) _log(error);
        AfterChange(solve: false);
    }

    private void Refused(string? error)
    {
        _undo.RemoveAt(_undo.Count - 1);
        _log(error ?? "");
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ polygon, tangent arc

    /// <summary>The polygon tool: asks for the number of sides, then the centre and a corner are clicked.</summary>
    public async void StartPolygon()
    {
        var answer = await _ask(T("Polygon"), T("Number of sides (3 or more):"), _polygonSides.ToString());
        if (answer == null) return;
        if (!int.TryParse(answer.Trim(), out var sides) || sides < 3)
        {
            _log(T("A polygon needs 3 or more sides."));
            return;
        }
        _polygonSides = sides;
        SetMode(SketchMode.Polygon);
    }

    /// <summary>The tangent arc; from a line chain it starts at the end of the chain.</summary>
    public void StartTangentArc()
    {
        var chain = Mode == SketchMode.Line ? _lineStart : null;
        SetMode(SketchMode.TangentArc);
        if (chain is { Point: { } p } && SketchEditing.TangentAt(_s, p) != null)
        {
            _first = chain;
            _tangentFromLine = true;
            UpdatePrompt();
        }
    }

    // ------------------------------------------------------------------ trim and extend

    private void TrimAt(Point screen)
    {
        if (GeoAt(screen) is not { } id) return;
        if (SketchEditing.PieceAt(_s, id, ToLocal(Host.View.ToWorld(screen))) is not { } piece)
        {
            _log(T("Trim: a circle crossed only once cannot be trimmed."));
            return;
        }
        Remember();
        var made = SketchEditing.Trim(_s, piece, out var note);
        if (note != null) _log(note);
        Made(made, selectNew: false);
    }

    private void ExtendAt(Point screen)
    {
        if (GeoAt(screen) is not { } id) return;
        Remember();
        var made = SketchEditing.Extend(_s, id, ToLocal(Host.View.ToWorld(screen)), out var error);
        if (made.Count == 0) Refused(error);
        else Made(made, selectNew: false);
    }

    // ------------------------------------------------------------------ offset

    /// <summary>Offset: asks for the distance; the side is clicked next (the copy follows the mouse until then).</summary>
    public async void Offset()
    {
        if (Mode != SketchMode.Select) SetMode(SketchMode.Select);
        if (SelectedGeometry(T("Offset: first select the lines, arcs or circles to offset.")) is not { } elements) return;
        var distance = await _ask(T("Offset"), T("Distance (value or formula):"), _lastOffset);
        if (distance == null || distance.Trim().Length == 0) return;
        _lastOffset = distance.Trim();
        _pick = null;
        _mirror = null;
        _circular = null;
        _offset = (elements, _lastOffset);
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OffsetAt(Point2 side)
    {
        if (_offset is not var (elements, distance)) return;
        _offset = null;
        Remember();
        var made = SketchEditing.Offset(_s, elements, distance, side, out var error);
        if (made.Count == 0)
        {
            Refused(error);
            return;
        }
        // The dimension where the side was clicked.
        if (_s.Constraint(made[^1]) is { Kind: ConstraintKind.Offset } dim) SetLabel(_s, dim, side);
        Made(made, selectNew: true);
    }

    /// <summary>The offset as it would be with the side at the cursor (for the preview), or null.</summary>
    private List<Path2>? OffsetPreview()
    {
        if (_offset is not var (elements, distance)) return null;
        var copy = _s.Clone();
        var made = SketchEditing.Offset(copy, elements, distance, _cursor, out _);
        return made.Select(copy.Geo).Where(g => g != null).Select(g => copy.PathOf(g!)).ToList();
    }

    // ------------------------------------------------------------------ patterns

    private async Task<int?> AskCount(string title, string last)
    {
        var answer = await _ask(title, T("Number of instances, the original included (2 or more):"), last);
        if (answer == null) return null;
        if (int.TryParse(answer.Trim(), out var count) && count >= 2) return count;
        _log(T("Pattern: the number must be at least 2."));
        return null;
    }

    /// <summary>Linear pattern of the selection: asks for the number and the spacing; the copies go along X.</summary>
    public async void LinearPattern()
    {
        if (Mode != SketchMode.Select) SetMode(SketchMode.Select);
        if (SelectedGeometry(T("Pattern: first select the geometry to copy.")) is not { } elements) return;
        if (await AskCount(T("Linear Pattern"), _lastCount) is not { } count) return;
        var spacing = await _ask(T("Linear Pattern"), T("Spacing (value or formula); the copies go along X, delete the Horizontal constraint of the construction line to turn them:"), _lastSpacing);
        if (spacing == null || spacing.Trim().Length == 0) return;
        _lastCount = count.ToString();
        _lastSpacing = spacing.Trim();
        Remember();
        var made = SketchEditing.LinearPattern(_s, elements, count, _lastSpacing, 0, out var error);
        if (made.Count == 0) Refused(error);
        else
        {
            if (made.Select(_s.Constraint).FirstOrDefault(c => c is { Kind: ConstraintKind.Distance }) is { } dim) PlaceLabel(_s, dim);
            Made(made, selectNew: false);
        }
    }

    /// <summary>Circular pattern of the selection: asks for the number and the angle; the centre is clicked next.</summary>
    public async void CircularPattern()
    {
        if (Mode != SketchMode.Select) SetMode(SketchMode.Select);
        if (SelectedGeometry(T("Pattern: first select the geometry to copy.")) is not { } elements) return;
        if (await AskCount(T("Circular Pattern"), _lastCircularCount) is not { } count) return;
        var total = await _ask(T("Circular Pattern"), T("Angle in degrees over which the copies are spread (360: evenly all round):"), _lastTotalAngle);
        if (total == null || total.Trim().Length == 0) return;
        _lastCircularCount = count.ToString();
        _lastTotalAngle = total.Trim();
        _pick = null;
        _mirror = null;
        _offset = null;
        _circular = (elements, count, _lastTotalAngle);
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ split, segment, check

    private static string _lastSegments = "4";

    /// <summary>Split: the line, arc or circle under the cursor at the point of it nearest to the cursor.</summary>
    private void SplitAt(Point screen)
    {
        if (GeoAt(screen) is not { } id) return;
        Remember();
        var made = SketchEditing.Split(_s, id, ToLocal(Host.View.ToWorld(screen)), out var error);
        if (made.Count == 0) Refused(error);
        else Made(made, selectNew: false);
    }

    /// <summary>Segment: points dividing the selected line or arc into equal parts (asks for the number of parts).</summary>
    public async void Segment()
    {
        if (Mode != SketchMode.Select) SetMode(SketchMode.Select);
        var lines = _selection.Select(_s.Geo).Where(g => g is { Kind: SketchGeometryKind.Line or SketchGeometryKind.Arc }).ToList();
        if (lines.Count != 1)
        {
            _log(T("Segment: select a line or an arc."));
            return;
        }
        var answer = await _ask(T("Segment"), T("Number of equal parts (2 or more):"), _lastSegments);
        if (answer == null) return;
        if (!int.TryParse(answer.Trim(), out var count) || count < 2)
        {
            _log(T("Segment: the number of parts must be at least 2."));
            return;
        }
        _lastSegments = count.ToString();
        Remember();
        var made = SketchEditing.Segment(_s, lines[0]!.Id, count, out var error);
        if (made.Count == 0) Refused(error);
        else Made(made, selectNew: false);
    }

    /// <summary>What the last check of the sketch found (shown until the sketch changes).</summary>
    private List<SketchIssue> _issues = [];

    /// <summary>Check Sketch: looks at the outlines for open ends, branches, crossings, duplicates and overlaps.</summary>
    public void CheckSketch()
    {
        _issues = SketchCheck.Run(_s);
        if (_issues.Count == 0)
            _log(T("Check sketch: all outlines are closed, without crossings, duplicates or overlaps."));
        else
        {
            _log(F("Check sketch: {0} problem(s), marked in red:", _issues.Count));
            foreach (var issue in _issues)
                _log(F("  {0}, {1}: {2}", SketchCommands.Format(issue.At.X), SketchCommands.Format(issue.At.Y), issue.Message));
        }
        Host.Invalidate();
    }

    // ------------------------------------------------------------------ ordinate dimensions

    /// <summary>Ordinate dimensions along X (horizontal) or Y: the zero point once clicked, and the row of the values.</summary>
    private (bool Horizontal, int? Zero, double Row)? _ordinate;

    /// <summary>
    /// Ordinate dimensions (as in SolidWorks): click the zero point, then the points to dimension; each gets its distance
    /// along X (or Y) from it, the values in a row.
    /// </summary>
    public void StartOrdinate(bool horizontal)
    {
        if (Mode != SketchMode.Select) SetMode(SketchMode.Select);
        _pick = null;
        _mirror = null;
        _offset = null;
        _circular = null;
        _transform = null;
        _selection.Clear();
        _ordinate = (horizontal, null, 0);
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private string OrdinatePrompt => _ordinate is { Zero: null }
        ? T("Ordinate dimensions: click the zero point  [Esc = end]")
        : T("Ordinate dimensions: click the points to dimension  [Enter / Esc = end]");

    private void OrdinateAt(Point screen)
    {
        if (_ordinate is not var (horizontal, zero, row)) return;
        var hit = HitAt(screen);
        var point = hit.Point ?? (hit.Geo is { } gid && _s.Geo(gid) is { Kind: SketchGeometryKind.Point } pg ? pg.Points[0] : null);
        if (point is not { } p)
        {
            _log(T("Ordinate dimensions: click a point of the sketch."));
            return;
        }
        if (zero is not { } z)
        {
            // The values in a row a little beside the zero point.
            var at = _s.P(p);
            _ordinate = (horizontal, p, horizontal ? at.Y - Pixels(30) : at.X - Pixels(30));
            UpdatePrompt();
            Host.Invalidate();
            return;
        }
        if (p == z) return;
        var kind = horizontal ? ConstraintKind.HorizontalDistance : ConstraintKind.VerticalDistance;
        if (_s.Constraints.Any(c => c.Ordinate && c.Kind == kind && c.Refs.Length == 2 && c.Refs[0] == z && c.Refs[1] == p)) return;
        Remember();
        var (a, b) = (_s.P(z), _s.P(p));
        var d = horizontal ? b.X - a.X : b.Y - a.Y;
        var dim = _s.AddConstraint(kind, [z, p], [d < 0 ? -1 : 1], SketchCommands.Format(Math.Abs(d)));
        dim.Ordinate = true;
        // The label on the row: its offset from the point dimensioned.
        (dim.LabelX, dim.LabelY) = horizontal ? (0.0, row - b.Y) : (row - b.X, 0.0);
        _result = SketchCommands.Settle(_s, [dim.Id], out var error);
        if (error != null) _log(error);
        AfterChange(solve: false);
    }

    /// <summary>Ends the ordinate dimensions; true when they were on.</summary>
    private bool EndOrdinate()
    {
        if (_ordinate == null) return false;
        _ordinate = null;
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    // ------------------------------------------------------------------ convert entities

    /// <summary>The object of the drawing (not this sketch) under the cursor, for Convert Entities.</summary>
    private Core.Model.Entity? DrawingObjectAt(Point screen) => Host.HitTest(screen).FirstOrDefault(e => !ReferenceEquals(e, _entity));

    /// <summary>Convert Entities: the clicked object's lines, arcs and circles into the sketch, fixed and following it.</summary>
    private void ConvertAt(Point screen)
    {
        if (DrawingObjectAt(screen) is not { } entity) return;
        Remember();
        var made = SketchExternal.TakeOver(_s, entity, ToLocal, out var error);
        if (made.Count == 0)
        {
            Refused(error);
            return;
        }
        Made(made, selectNew: false);
    }

    /// <summary>
    /// Opening the sketch: the geometry taken over from objects of the drawing goes to where they are now. True when
    /// something moved.
    /// </summary>
    private bool UpdateTakenOver()
    {
        if (!_s.Geometry.Any(g => g.Source != null)) return false;
        var doc = Host.Session.Document;
        var moved = SketchExternal.Update(_s, id => doc.AllEntities().FirstOrDefault(e => e.Id == id), ToLocal, out var missing);
        if (moved > 0) _log(F("Sketch: {0} element(s) taken over followed their objects.", moved));
        if (missing > 0) _log(F("Sketch: the objects of {0} element(s) taken over are gone; they stay where they were.", missing));
        if (moved == 0) return false;
        _result = SketchSolver.Solve(_s);
        return true;
    }

    // ------------------------------------------------------------------ move, copy, rotate

    public enum TransformKind { Move, Copy, Rotate, Scale }

    /// <summary>Move, copy or rotate: the geometry and, once clicked, the base point (move, copy).</summary>
    private (TransformKind Kind, List<int> Elements, Point2? Base)? _transform;

    private static string _lastRotate = "90";
    private static string _lastScale = "2";

    /// <summary>
    /// Move, copy or rotate the selected geometry (as Move / Copy / Rotate Entities in SolidWorks): move and copy take a
    /// base point and a destination, rotate a centre and an angle.
    /// </summary>
    public void StartTransform(TransformKind kind)
    {
        if (Mode != SketchMode.Select) SetMode(SketchMode.Select);
        if (SelectedGeometry(T("Move, copy, rotate: first select the geometry.")) is not { } elements) return;
        _pick = null;
        _mirror = null;
        _offset = null;
        _circular = null;
        _transform = (kind, elements, null);
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private string TransformPrompt => _transform switch
    {
        { Kind: TransformKind.Rotate } => T("Rotate: click the centre of rotation  [Esc = cancel]"),
        { Kind: TransformKind.Scale } => T("Scale: click the centre of scaling  [Esc = cancel]"),
        { Base: null } => T("Move / copy: click the base point  [Esc = cancel]"),
        _ => T("Move / copy: click the destination  [Esc = cancel]"),
    };

    private async void TransformAt(Snapped at)
    {
        if (_transform is not var (kind, elements, from)) return;
        if (kind is TransformKind.Rotate or TransformKind.Scale)
        {
            _transform = null;
            UpdatePrompt();
            var rotate = kind == TransformKind.Rotate;
            var answer = rotate
                ? await _ask(T("Rotate"), T("Angle in degrees, counter-clockwise (value or formula):"), _lastRotate)
                : await _ask(T("Scale"), T("Factor (value or formula; 2 doubles, 0.5 halves):"), _lastScale);
            if (answer == null || answer.Trim().Length == 0) return;
            double value;
            try
            {
                var values = _s.NamedValues(out _);
                value = SketchExpression.Evaluate(answer.Trim(), n => values.TryGetValue(n, out var v) ? v : null);
            }
            catch (FormatException ex)
            {
                _log(ex.Message);
                return;
            }
            if (rotate)
            {
                _lastRotate = answer.Trim();
                ApplyTransform(elements, at.Pos, value * Math.PI / 180, default, copy: false);
            }
            else
            {
                _lastScale = answer.Trim();
                ApplyTransform(elements, at.Pos, 0, default, copy: false, value);
            }
            return;
        }
        if (from is not { } basePoint)
        {
            _transform = (kind, elements, at.Pos);
            UpdatePrompt();
            Host.Invalidate();
            return;
        }
        _transform = null;
        ApplyTransform(elements, default, 0, at.Pos - basePoint, kind == TransformKind.Copy);
    }

    private void ApplyTransform(List<int> elements, Point2 centre, double angle, Point2 shift, bool copy, double scale = 1)
    {
        Remember();
        var made = SketchTransform.Apply(_s, elements, centre, angle, shift, copy, out var dropped, out var error, scale);
        if (made.Count == 0)
        {
            Refused(error);
            return;
        }
        if (dropped > 0) _log(F("{0} constraint(s) and dimension(s) to the rest of the sketch removed: the geometry is where it was put.", dropped));
        _selection.Clear();
        foreach (var id in made.Where(id => _s.Geo(id) != null)) _selection.Add(id);
        AfterChange(solve: true);
    }

    /// <summary>The geometry being moved or copied, as it would be at the cursor (for the preview).</summary>
    private List<Path2>? TransformPreview()
    {
        if (_transform is not { Base: { } basePoint } t || t.Kind is TransformKind.Rotate or TransformKind.Scale) return null;
        var elements = t.Elements;
        var shift = _cursor - basePoint;
        return SketchTransform.Elements(_s, elements).Select(g => _s.PathOf(g).Transformed(Matrix4.Translation(shift.X, shift.Y))).ToList();
    }

    private void CircularAt(Snapped centre)
    {
        if (_circular is not var (elements, count, total)) return;
        _circular = null;
        Remember();
        var made = SketchEditing.CircularPattern(_s, elements, count, total, centre.Pos, centre.Point, out var error);
        if (made.Count == 0)
        {
            Refused(error);
            return;
        }
        if (made.Select(_s.Constraint).FirstOrDefault(c => c is { Kind: ConstraintKind.Angle }) is { } dim) PlaceLabel(_s, dim);
        Made(made, selectNew: false);
    }
}
