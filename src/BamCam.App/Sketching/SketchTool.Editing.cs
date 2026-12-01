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
        Made(SketchEditing.Trim(_s, piece), selectNew: false);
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
