using BamCam.Core.Geometry;
using static BamCam.Core.Localization.Tr;

namespace BamCam.Core.Sketching;

/// <summary>
/// Move, copy and rotate geometry inside a sketch (as Move / Copy / Rotate Entities in SolidWorks). The constraints and
/// dimensions among the geometry go with it; those that tie it to the rest of the sketch (and Fix) are dropped when it
/// moves and not copied, so that it can go where it is put.
/// </summary>
public static class SketchTransform
{
    /// <summary>The geometry a command works on: the selected lines, circles, arcs and points (never the origin).</summary>
    public static List<SketchGeometry> Elements(Sketch s, IEnumerable<int> selection) => selection
        .Select(id => s.Geo(id) ?? (s.IsPoint(id) ? s.Geometry.FirstOrDefault(g => g.Kind == SketchGeometryKind.Point && g.Points[0] == id) : null))
        .Where(g => g != null && !g!.Points.Contains(Sketch.OriginId)).Cast<SketchGeometry>().Distinct().ToList();

    /// <summary>
    /// Moves (or, with <paramref name="copy"/>, copies) the selected geometry: turned by <paramref name="angle"/>
    /// (radians, counter-clockwise) and scaled by <paramref name="scale"/> about <paramref name="centre"/>, then shifted by
    /// <paramref name="shift"/>; the lengths of the dimensions among it are scaled too.
    /// Returns the ids of the moved geometry or of the copies; <paramref name="dropped"/> counts the constraints and
    /// dimensions to the rest of the sketch that were removed (moving). Empty and the reason in
    /// <paramref name="error"/> when nothing fits.
    /// </summary>
    public static List<int> Apply(Sketch s, IReadOnlyList<int> selection, Point2 centre, double angle, Point2 shift, bool copy,
        out int dropped, out string? error, double scale = 1)
    {
        dropped = 0;
        error = null;
        var elements = Elements(s, selection);
        if (elements.Count == 0)
        {
            error = T("Select the lines, circles, arcs or points first.");
            return [];
        }
        var (sin, cos) = Math.SinCos(angle);
        Point2 Map(Point2 p)
        {
            var v = p - centre;
            return centre + new Point2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos) * scale + shift;
        }

        var points = elements.SelectMany(g => g.Points).Distinct().ToList();
        var inside = points.Concat(elements.Select(g => g.Id)).ToHashSet();
        bool IsInside(int id) => inside.Contains(id) || s.Geo(id) is { Kind: SketchGeometryKind.Point } pg && inside.Contains(pg.Points[0]);
        var internalConstraints = s.Constraints.Where(c => c.Kind != ConstraintKind.Fix && c.Refs.Length > 0 && c.Refs.All(IsInside)).ToList();

        // A turn by a quarter: horizontal and vertical swap; by another angle they no longer hold (distances along X
        // or Y become direct distances).
        if (scale <= 0)
        {
            error = T("Scale: the factor must be greater than 0.");
            return [];
        }
        var quarters = angle / (Math.PI / 2);
        var exact = Math.Abs(quarters - Math.Round(quarters)) < 1e-9;
        var swap = exact && ((long)Math.Round(quarters) & 1) == 1;

        if (!copy)
        {
            foreach (var id in points) if (s.Point(id) is { } p) p.Position = Map(p.Position);
            // Taken over from the drawing: moved away from its object, it no longer follows it.
            foreach (var g in elements)
            {
                g.Source = null;
                g.Radius *= scale;
            }
            var touching = s.Constraints.Where(c => c.Refs.Any(IsInside) && !internalConstraints.Contains(c)).Select(c => c.Id).ToList();
            dropped = touching.Count;
            s.Constraints.RemoveAll(c => touching.Contains(c.Id));
            foreach (var c in internalConstraints)
            {
                (c.LabelX, c.LabelY) = ((c.LabelX * cos - c.LabelY * sin) * scale, (c.LabelX * sin + c.LabelY * cos) * scale);
                Turn(s, c, exact, swap);
                Resize(c, scale);
            }
            return elements.Select(g => g.Id).ToList();
        }

        // Copies: new points and geometry, the constraints among them copied with the new ids.
        var map = new Dictionary<int, int>();
        foreach (var id in points)
        {
            var p = s.AddPoint(Map(s.P(id)));
            map[id] = p.Id;
        }
        var made = new List<int>();
        foreach (var g in elements)
        {
            var c = new SketchGeometry
            {
                Id = s.NextId++, Kind = g.Kind, Points = g.Points.Select(p => map[p]).ToArray(), Radius = g.Radius * scale, Construction = g.Construction,
            };
            s.Geometry.Add(c);
            map[g.Id] = c.Id;
            made.Add(c.Id);
        }
        int Mapped(int id) => map.TryGetValue(id, out var m) ? m : map[s.PointOf(id)];
        foreach (var c in internalConstraints)
        {
            var n = s.AddConstraint(c.Kind, c.Refs.Select(Mapped).ToArray(), c.Data.ToArray(), c.Expression);
            n.Reference = c.Reference;
            // The label turns with what it measures.
            (n.LabelX, n.LabelY) = ((c.LabelX * cos - c.LabelY * sin) * scale, (c.LabelX * sin + c.LabelY * cos) * scale);
            Turn(s, n, exact, swap);
            Resize(n, scale);
            made.Add(n.Id);
        }
        return made;
    }

    /// <summary>A length dimension of scaled geometry: a number scaled, a formula times the factor.</summary>
    private static void Resize(SketchConstraint c, double scale)
    {
        if (Math.Abs(scale - 1) < 1e-12 || c.Reference || c.Expression is not { Length: > 0 } expression) return;
        if (c.Kind is not (ConstraintKind.Distance or ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance or ConstraintKind.Radius
            or ConstraintKind.Diameter or ConstraintKind.Offset or ConstraintKind.ArcLength)) return;
        c.Expression = double.TryParse(expression, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? SketchCommands.Format(v * scale)
            : $"({expression}) * {SketchCommands.Format(scale)}";
    }

    /// <summary>A constraint of turned geometry: horizontal / vertical swapped or made direct as the turn needs.</summary>
    private static void Turn(Sketch s, SketchConstraint c, bool exact, bool swap)
    {
        if (c.Kind is not (ConstraintKind.Horizontal or ConstraintKind.Vertical or ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance))
            return;
        if (!exact)
        {
            if (c.Kind is ConstraintKind.Horizontal or ConstraintKind.Vertical)
            {
                s.Constraints.Remove(c);
                return;
            }
            c.Kind = ConstraintKind.Distance;
            c.Data = [];
            return;
        }
        if (swap)
            c.Kind = c.Kind switch
            {
                ConstraintKind.Horizontal => ConstraintKind.Vertical,
                ConstraintKind.Vertical => ConstraintKind.Horizontal,
                ConstraintKind.HorizontalDistance => ConstraintKind.VerticalDistance,
                _ => ConstraintKind.HorizontalDistance,
            };
        // The direction of a distance along X or Y from the geometry as it now is.
        if (c.Kind is ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance)
        {
            var (a, b) = s.Ends(c.Refs);
            var d = c.Kind == ConstraintKind.HorizontalDistance ? b.X - a.X : b.Y - a.Y;
            c.Data = [d < 0 ? -1 : 1];
        }
    }
}
