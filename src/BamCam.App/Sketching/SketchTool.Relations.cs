using BamCam.Core.Sketching;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Sketching;

/// <summary>A constraint or dimension as the list of relations shows it.</summary>
/// <param name="Problem">It contradicts or repeats others, or its formula has an error.</param>
public sealed record SketchRelation(int Id, string Kind, string Elements, string State, bool Problem, IReadOnlyList<int> Refs);

/// <summary>Display / Delete Relations (as in SolidWorks): the constraints and dimensions of the sketch as a list.</summary>
public sealed partial class SketchTool
{
    /// <summary>The ids of the points and geometry selected in the sketch (no constraints).</summary>
    public IReadOnlyList<int> SelectedElements => _selection.Where(id => _s.Constraint(id) == null).ToList();

    /// <summary>All constraints and dimensions of the sketch, in the order they were made.</summary>
    public IReadOnlyList<SketchRelation> Relations()
    {
        var conflicting = _result.Conflicting.ToHashSet();
        var redundant = _result.Redundant.ToHashSet();
        return _s.Constraints.Select(c =>
        {
            var problem = conflicting.Contains(c.Id) || redundant.Contains(c.Id) || _result.ExpressionErrors.ContainsKey(c.Id);
            var state = conflicting.Contains(c.Id) ? T("contradicts others")
                : redundant.Contains(c.Id) ? T("repeats others")
                : _result.ExpressionErrors.TryGetValue(c.Id, out var err) ? F("formula error: {0}", err)
                : c.Reference ? T("reference (measures only)")
                : T("OK");
            var refs = c.Refs.Select(_s.PointOf).Concat(c.Refs).Distinct().ToList();
            return new SketchRelation(c.Id, KindName(c), string.Join(", ", c.Refs.Select(ElementName)), state, problem, refs);
        }).ToList();
    }

    private string KindName(SketchConstraint c)
    {
        if (c.IsDimension)
        {
            var what = c.Kind switch
            {
                ConstraintKind.HorizontalDistance => c.Ordinate ? T("Ordinate X") : T("Distance X"),
                ConstraintKind.VerticalDistance => c.Ordinate ? T("Ordinate Y") : T("Distance Y"),
                ConstraintKind.Radius => T("Radius"),
                ConstraintKind.Diameter => T("Diameter"),
                ConstraintKind.Angle => T("Angle"),
                ConstraintKind.Offset => T("Offset"),
                ConstraintKind.ArcLength => T("Arc Length"),
                _ => T("Distance"),
            };
            var value = SketchCommands.Format(_s.Measure(c)) + (c.Kind == ConstraintKind.Angle ? "°" : "");
            return $"{c.Name}: {what} = {value}";
        }
        return c.Kind switch
        {
            ConstraintKind.Coincident => T("Coincident"),
            ConstraintKind.Horizontal => T("Horizontal"),
            ConstraintKind.Vertical => T("Vertical"),
            ConstraintKind.Parallel => T("Parallel"),
            ConstraintKind.Perpendicular => T("Perpendicular"),
            ConstraintKind.Tangent => T("Tangent"),
            ConstraintKind.Equal => T("Equal"),
            ConstraintKind.Fix => _s.Geo(c.Refs[0])?.Source != null || _s.Geometry.Any(g => g.Source != null && g.Points.Contains(c.Refs[0]))
                ? T("Fixed to the drawing") : T("Fix"),
            ConstraintKind.PointOnObject => T("Point on object"),
            ConstraintKind.Midpoint => T("Midpoint"),
            ConstraintKind.Symmetric => T("Symmetric"),
            ConstraintKind.Concentric => T("Concentric"),
            ConstraintKind.Collinear => T("Collinear"),
            ConstraintKind.LinearCopy => T("Linear Pattern"),
            ConstraintKind.CircularCopy => T("Circular Pattern"),
            ConstraintKind.Fraction => T("Segment point"),
            _ => c.Kind.ToString(),
        };
    }

    /// <summary>A point or geometry as the list names it: "Line 5", "Point 12", "Origin".</summary>
    private string ElementName(int id)
    {
        var p = _s.PointOf(id);
        if (p == Sketch.OriginId) return T("Origin");
        if (_s.Geo(id) is { } g && g.Kind != SketchGeometryKind.Point)
            return g.Kind switch
            {
                SketchGeometryKind.Line => F("Line {0}", id),
                SketchGeometryKind.Circle => F("Circle {0}", id),
                _ => F("Arc {0}", id),
            };
        // A point: of which geometry (the end of a line, the centre of an arc).
        var owner = _s.GeometryOf(p).FirstOrDefault(g => g.Kind != SketchGeometryKind.Point);
        if (owner == null) return F("Point {0}", p);
        var index = Array.IndexOf(owner.Points, p);
        return owner.Kind switch
        {
            SketchGeometryKind.Line => index == 0 ? F("Start of line {0}", owner.Id) : F("End of line {0}", owner.Id),
            SketchGeometryKind.Circle => F("Centre of circle {0}", owner.Id),
            _ => index == 0 ? F("Centre of arc {0}", owner.Id) : index == 1 ? F("Start of arc {0}", owner.Id) : F("End of arc {0}", owner.Id),
        };
    }

    /// <summary>Selects constraints and dimensions (the list's selection); their elements are shown too.</summary>
    public void SelectRelations(IEnumerable<int> ids)
    {
        _selection.Clear();
        foreach (var id in ids.Where(id => _s.Constraint(id) != null)) _selection.Add(id);
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Deletes constraints and dimensions (one undo step).</summary>
    public void DeleteRelations(IEnumerable<int> ids)
    {
        var set = ids.Where(id => _s.Constraint(id) != null).ToHashSet();
        if (set.Count == 0) return;
        Remember();
        _s.Constraints.RemoveAll(c => set.Contains(c.Id));
        _selection.ExceptWith(set);
        AfterChange(solve: true);
    }
}
