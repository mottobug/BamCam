using BamCam.Core.Geometry;
using static BamCam.Core.Localization.Tr;

namespace BamCam.Core.Sketching;

/// <summary>What <see cref="SketchCheck"/> finds.</summary>
public enum SketchIssueKind { OpenEnd, Branch, Crossing, Duplicate, Overlap, ZeroLength }

/// <summary>A problem of the outlines of a sketch: where it is and which geometry it concerns.</summary>
public sealed record SketchIssue(SketchIssueKind Kind, Point2 At, IReadOnlyList<int> Geometry)
{
    public string Message => Kind switch
    {
        SketchIssueKind.OpenEnd => T("open end: the outline is not closed here"),
        SketchIssueKind.Branch => T("more than two lines or arcs meet here"),
        SketchIssueKind.Crossing => T("outlines cross here"),
        SketchIssueKind.Duplicate => T("the same line, arc or circle twice"),
        SketchIssueKind.Overlap => T("lines or arcs lie on top of each other"),
        _ => T("a line or arc without length"),
    };
}

/// <summary>
/// Check Sketch for Feature (as in SolidWorks): looks at the outlines (construction geometry and points do not count)
/// for what makes them unusable for pockets and profiles: open ends, branches, crossings, duplicates, overlaps and
/// pieces without length.
/// </summary>
public static class SketchCheck
{
    public static List<SketchIssue> Run(Sketch s)
    {
        var issues = new List<SketchIssue>();
        var geometry = s.Geometry.Where(g => !g.Construction && g.Kind != SketchGeometryKind.Point).ToList();
        if (geometry.Count == 0) return issues;
        var scale = Math.Max(1, s.Points.Max(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y))));
        var tol = 1e-6 * scale;

        // Without length.
        foreach (var g in geometry)
        {
            var zero = g.Kind switch
            {
                SketchGeometryKind.Line => Point2.Distance(s.P(g.Points[0]), s.P(g.Points[1])) < tol,
                SketchGeometryKind.Circle => g.Radius < tol,
                _ => s.CircleOf(g).Radius < tol,
            };
            if (zero) issues.Add(new SketchIssue(SketchIssueKind.ZeroLength, s.P(g.Points[0]), [g.Id]));
        }
        var usable = geometry.Where(g => !issues.Any(i => i.Geometry.Contains(g.Id))).ToList();

        // Ends: each must meet exactly one other end.
        var ends = usable.Where(g => g.Kind != SketchGeometryKind.Circle)
            .SelectMany(g => g.Kind == SketchGeometryKind.Line ? new[] { (g, s.P(g.Points[0])), (g, s.P(g.Points[1])) } : [(g, s.P(g.Points[1])), (g, s.P(g.Points[2]))])
            .ToList();
        var done = new bool[ends.Count];
        for (var i = 0; i < ends.Count; i++)
        {
            if (done[i]) continue;
            var group = Enumerable.Range(0, ends.Count).Where(j => Point2.Distance(ends[i].Item2, ends[j].Item2) <= tol).ToList();
            foreach (var j in group) done[j] = true;
            var at = ends[i].Item2;
            var ids = group.Select(j => ends[j].g.Id).Distinct().ToList();
            // An arc closed on itself (start on end) is a closed outline.
            if (group.Count == 2 && ids.Count == 1 && ends[i].g.Kind == SketchGeometryKind.Arc) continue;
            if (group.Count == 1) issues.Add(new SketchIssue(SketchIssueKind.OpenEnd, at, ids));
            else if (group.Count > 2) issues.Add(new SketchIssue(SketchIssueKind.Branch, at, ids));
        }

        // Duplicates and overlaps, then crossings in the middle of the geometry.
        for (var i = 0; i < usable.Count; i++)
        for (var j = i + 1; j < usable.Count; j++)
        {
            var (a, b) = (usable[i], usable[j]);
            if (Same(s, a, b, tol))
            {
                issues.Add(new SketchIssue(SketchIssueKind.Duplicate, Middle(s, a), [a.Id, b.Id]));
                continue;
            }
            if (Overlap(s, a, b, tol) is { } overlapAt)
            {
                issues.Add(new SketchIssue(SketchIssueKind.Overlap, overlapAt, [a.Id, b.Id]));
                continue;
            }
            foreach (var cut in SketchEditing.Cuts(s, a).Where(c => c.Cutter == b.Id))
            {
                // Meeting at an end of both is how outlines join; anywhere else they cross or touch.
                var atEndOfA = EndsOf(s, a).Any(e => Point2.Distance(e, cut.At) <= tol * 10);
                var atEndOfB = EndsOf(s, b).Any(e => Point2.Distance(e, cut.At) <= tol * 10);
                if (atEndOfA && atEndOfB) continue;
                if (issues.Any(x => x.Kind == SketchIssueKind.Crossing && Point2.Distance(x.At, cut.At) <= tol * 10)) continue;
                issues.Add(new SketchIssue(SketchIssueKind.Crossing, cut.At, [a.Id, b.Id]));
            }
        }
        return issues;
    }

    private static IEnumerable<Point2> EndsOf(Sketch s, SketchGeometry g) => g.Kind switch
    {
        SketchGeometryKind.Line => [s.P(g.Points[0]), s.P(g.Points[1])],
        SketchGeometryKind.Arc => [s.P(g.Points[1]), s.P(g.Points[2])],
        _ => [],
    };

    private static Point2 Middle(Sketch s, SketchGeometry g) => g.Kind switch
    {
        SketchGeometryKind.Line => (s.P(g.Points[0]) + s.P(g.Points[1])) * 0.5,
        SketchGeometryKind.Circle => s.P(g.Points[0]) + new Point2(g.Radius, 0),
        _ => SketchEditing.PointAt(s, g, Sketch.ArcSweep(s.P(g.Points[0]), s.P(g.Points[1]), s.P(g.Points[2])) / 2),
    };

    private static bool Same(Sketch s, SketchGeometry a, SketchGeometry b, double tol)
    {
        if (a.Kind != b.Kind) return false;
        bool Near(Point2 p, Point2 q) => Point2.Distance(p, q) <= tol;
        return a.Kind switch
        {
            SketchGeometryKind.Line => Near(s.P(a.Points[0]), s.P(b.Points[0])) && Near(s.P(a.Points[1]), s.P(b.Points[1]))
                                       || Near(s.P(a.Points[0]), s.P(b.Points[1])) && Near(s.P(a.Points[1]), s.P(b.Points[0])),
            SketchGeometryKind.Circle => Near(s.P(a.Points[0]), s.P(b.Points[0])) && Math.Abs(a.Radius - b.Radius) <= tol,
            _ => Near(s.P(a.Points[0]), s.P(b.Points[0])) && Near(s.P(a.Points[1]), s.P(b.Points[1])) && Near(s.P(a.Points[2]), s.P(b.Points[2])),
        };
    }

    /// <summary>Two lines on one straight line, or two arcs or circles on one circle, sharing more than a point.</summary>
    private static Point2? Overlap(Sketch s, SketchGeometry a, SketchGeometry b, double tol)
    {
        if (a.Kind == SketchGeometryKind.Line && b.Kind == SketchGeometryKind.Line)
        {
            var p0 = s.P(a.Points[0]);
            var p1 = s.P(a.Points[1]);
            var q0 = s.P(b.Points[0]);
            var q1 = s.P(b.Points[1]);
            if (Math.Abs(Sketch.SignedDistance(q0, p0, p1)) > tol || Math.Abs(Sketch.SignedDistance(q1, p0, p1)) > tol) return null;
            var d = p1 - p0;
            var len = d.Length;
            if (len < tol) return null;
            var u = d / len;
            var (t0, t1) = (Point2.Dot(q0 - p0, u), Point2.Dot(q1 - p0, u));
            var lo = Math.Max(0, Math.Min(t0, t1));
            var hi = Math.Min(len, Math.Max(t0, t1));
            return hi - lo > tol ? p0 + u * ((lo + hi) / 2) : null;
        }
        bool Round(SketchGeometry g) => g.Kind is SketchGeometryKind.Circle or SketchGeometryKind.Arc;
        if (!Round(a) || !Round(b)) return null;
        var (ca, ra) = s.CircleOf(a);
        var (cb, rb) = s.CircleOf(b);
        if (Point2.Distance(ca, cb) > tol || Math.Abs(ra - rb) > tol) return null;
        // On one circle: check a few points of the shorter one against the other's extent.
        var (shorter, longer) = a.Kind == SketchGeometryKind.Circle ? (b, a) : (a, b);
        var sweep = shorter.Kind == SketchGeometryKind.Circle ? 2 * Math.PI
            : Sketch.ArcSweep(s.P(shorter.Points[0]), s.P(shorter.Points[1]), s.P(shorter.Points[2]));
        for (var k = 1; k < 8; k++)
        {
            var p = SketchEditing.PointAt(s, shorter, sweep * k / 8);
            if (s.DistanceTo(longer, p) <= tol * 10) return p;
        }
        return null;
    }
}
