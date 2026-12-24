using System.Globalization;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;
using BamCam.Core.Sketching;

namespace BamCam.Core.Cad;

/// <summary>A text of a dimension: its middle, whether it is written upwards, and whether what lies behind it is cleared.</summary>
public readonly record struct DimensionText(string Text, Point2 At, bool Upright = false, bool Clear = true);

/// <summary>What the dimensions of a printed drawing need to know about the paper.</summary>
/// <param name="Unit">Drawing units per paper millimetre.</param>
/// <param name="TextHeight">Height of the numbers in paper millimetres.</param>
/// <param name="Decimals">Decimal places at most.</param>
/// <param name="Width">Width of a text in paper millimetres.</param>
public sealed record DimensionPaper(double Unit, double TextHeight, int Decimals, Func<string, double> Width);

/// <summary>
/// Dimensions of a drawing for printing, in drawing coordinates: those of its sketches as they were placed there, and
/// automatic ones for all other objects (overall size, positions from the zero point along the edges, diameters and
/// radii with their number).
/// </summary>
public sealed class DrawingDimensions
{
    /// <summary>Objects with more corners than this are free forms (traced outlines, texts): only their size is given.</summary>
    public const int MaxCorners = 40;

    /// <summary>At most this many positions along an edge; with more, only sizes, diameters and radii are given.</summary>
    public const int MaxPositions = 80;

    private readonly DimensionPaper _paper;

    public List<(Point2 A, Point2 B)> Lines { get; } = [];

    /// <summary>Construction lines of sketches and centre lines (dash-dotted).</summary>
    public List<(Point2 A, Point2 B)> CentreLines { get; } = [];

    /// <summary>Arrows: the tip and the direction they point.</summary>
    public List<(Point2 Tip, Point2 Direction)> Arrows { get; } = [];

    public List<DimensionText> Texts { get; } = [];

    /// <summary>The zero point of the automatic positions, when it lies in or near the drawing.</summary>
    public Point2? Zero { get; private set; }

    /// <summary>The positions along an edge were left out, as there are more than <see cref="MaxPositions"/>.</summary>
    public bool TooMany { get; private set; }

    /// <summary>Circles and arcs that have a placed diameter or radius.</summary>
    private readonly List<(Point2 Center, double Radius)> _given = [];

    private readonly MachinedDepths? _depths;

    private DrawingDimensions(DimensionPaper paper, MachinedDepths? depths) => (_paper, _depths) = (paper, depths);

    private double Mm(double paper) => paper * _paper.Unit;

    /// <summary>Length of an arrow in paper millimetres.</summary>
    public const double ArrowLength = 2.5;

    public string Format(double v)
    {
        var text = Math.Round(v, _paper.Decimals).ToString("0." + new string('#', _paper.Decimals), Tr.Culture);
        return text.TrimEnd('0', '.', ',') is "" or "-" ? "0" : text;
    }

    /// <summary>The box of a text on the paper with a little room round it, in drawing units.</summary>
    private BoundingBox BoxOf(DimensionText t)
    {
        var (w, h) = (Mm(_paper.Width(t.Text) / 2 + 0.6), Mm(_paper.TextHeight * 0.6));
        if (t.Upright) (w, h) = (h, w);
        return BoundingBox.FromCorners(t.At - new Point2(w, h), t.At + new Point2(w, h));
    }

    public BoundingBox Bounds()
    {
        var b = BoundingBox.Empty;
        foreach (var (p, q) in Lines.Concat(CentreLines)) b = b.Include(p).Include(q);
        foreach (var t in Texts) b = b.Union(BoxOf(t));
        return b;
    }

    /// <param name="zero">The zero point the positions are measured from.</param>
    /// <param name="placed">Dimensions placed in the drawing.</param>
    /// <param name="depths">Adds how deep things are machined: to diameters, and to the outlines of what is dimensioned.</param>
    public static DrawingDimensions Create(IReadOnlyList<Entity> entities, Point2 zero, bool sketches, bool automatic, DimensionPaper paper,
        IReadOnlyList<DrawingDimension>? placed = null, MachinedDepths? depths = null)
    {
        var result = new DrawingDimensions(paper, depths);
        foreach (var (s, c) in (placed ?? []).Select(d => d.ToSketch())) result.AddDimension(s, c, Matrix4.Identity);
        result._given.AddRange((placed ?? []).Where(d => d.Kind is DrawingDimensionKind.Radius or DrawingDimensionKind.Diameter).Select(d => (d.Anchors[0].At, d.Anchors[0].Radius)));
        var dimensioned = new HashSet<Entity>();
        if (sketches)
            foreach (var e in entities.OfType<SketchEntity>())
                if (result.AddSketch(e)) dimensioned.Add(e);
        // Nothing to add where every object is a sketch with its own dimensions.
        var others = entities.Where(e => !dimensioned.Contains(e)).ToList();
        if (automatic && others.Count > 0) result.AddAutomatic(entities, others, zero);
        if (depths != null) result.AddDepths(automatic ? entities : dimensioned.ToList(), entities);
        return result;
    }

    // ------------------------------------------------------------------ sketches

    /// <summary>The dimensions of a sketch and its construction lines; false when it has none.</summary>
    private bool AddSketch(SketchEntity entity)
    {
        var m = entity.Transform;
        if (!m.KeepsArcs) return false; // turned in space: its lengths are not those on the paper
        var s = entity.GetSketch();
        var dimensions = s.Constraints.Where(c => c.IsDimension).ToList();
        if (dimensions.Count == 0) return false;
        foreach (var g in s.Geometry.Where(g => g.Construction && g.Kind != SketchGeometryKind.Point))
            AddPath(CentreLines, s.PathOf(g).Transformed(m));
        foreach (var c in dimensions) AddDimension(s, c, m);
        return true;
    }

    private void AddDimension(Sketch s, SketchConstraint c, Matrix4 m)
    {
        var scale = m.ScaleXY;
        // Two points held at the same height, say: nothing to measure.
        if (Format(s.Measure(c)) == "0") return;
        var layout = SketchDimensionLayout.Of(s, c, Mm(6) / scale, Mm(0.3) / scale);
        foreach (var (a, b) in layout.Lines) Lines.Add((m.Transform(a), m.Transform(b)));
        var ends = layout.Ends.Select(e => (Tip: m.Transform(e.At), Direction: (m.Transform(e.At + e.Direction) - m.Transform(e.At)).Normalized())).ToList();
        // No room between them: the arrows point at each other from outside.
        var outside = ends.Count == 2 && c.Kind != ConstraintKind.Diameter && Point2.Distance(ends[0].Tip, ends[1].Tip) < Mm(2.4 * ArrowLength);
        foreach (var (tip, direction) in ends)
        {
            Arrows.Add((tip, outside ? direction * -1 : direction));
            if (outside) Lines.Add((tip, tip + direction * Mm(1.6 * ArrowLength)));
        }
        // What it spans straight along X or Y, so that the automatic dimensions do not say it again.
        if (ends.Count == 2 && c.Kind is (ConstraintKind.Distance or ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance or ConstraintKind.Offset))
        {
            var (a, b) = (ends[0].Tip, ends[1].Tip);
            if (Math.Abs(a.Y - b.Y) < 1e-6) _spansX.Add((Math.Min(a.X, b.X), Math.Max(a.X, b.X)));
            if (Math.Abs(a.X - b.X) < 1e-6) _spansY.Add((Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y)));
        }
        var angle = c.Kind == ConstraintKind.Angle;
        var value = Format(s.Measure(c) * (angle ? 1 : scale));
        var text = c.Kind switch
        {
            ConstraintKind.Radius => "R " + value,
            ConstraintKind.Diameter => "Ø " + value + DepthOfCircle(s, c, m),
            ConstraintKind.ArcLength => Tr.F("arc {0}", value),
            ConstraintKind.Angle => value + "°",
            _ => value,
        };
        if (layout.ZeroAt is { } zero) AddOnce(new DimensionText("0", m.Transform(zero)));
        Texts.Add(new DimensionText(c.Reference ? $"({text})" : text, m.Transform(layout.LabelAt)));
    }

    /// <summary>Lengths along X and Y that have a dimension already.</summary>
    private readonly List<(double From, double To)> _spansX = [], _spansY = [];

    private static bool Spans(List<(double From, double To)> spans, double a, double b) =>
        spans.Any(s => Math.Abs(s.From - Math.Min(a, b)) < 1e-6 && Math.Abs(s.To - Math.Max(a, b)) < 1e-6);

    /// <summary>Diameters written with their depth: others of the same size and depth need no text of their own.</summary>
    private readonly HashSet<string> _written = [];

    private string DepthText(MachinedDepth? depth) =>
        depth is not { } d ? "" : d.Through ? Tr.T("through") : Tr.F("{0} deep", Format(d.Depth));

    /// <summary>", 10 deep" behind a diameter; nothing when no operation machines the circle.</summary>
    private string DepthOfCircle(Sketch s, SketchConstraint c, Matrix4 m)
    {
        if (_depths == null || s.Geo(c.Refs[0]) is not { } g) return "";
        var (center, r) = s.CircleOf(g);
        var text = DepthText(_depths.OfCircle(m.Transform(center), r * m.ScaleXY));
        if (text.Length == 0) return "";
        _written.Add(Format(2 * r * m.ScaleXY) + "|" + text);
        return ", " + text;
    }

    /// <summary>
    /// The depths that stand behind no diameter yet: drilled points and circles with their diameter, and other outlines
    /// that are not cut through (an outline cut through is the edge of the part).
    /// </summary>
    private void AddDepths(IReadOnlyList<Entity> objects, IReadOnlyList<Entity> all)
    {
        var strokes = new List<(Point2 A, Point2 B)>(Lines);
        foreach (var path in all.Where(e => e is not PointListEntity).SelectMany(e => e.ToPaths()))
            if (strokes.Count < 6000) AddPath(strokes, path);
        var holes = new List<Round>();
        var outlines = 0;
        foreach (var e in objects.Where(e => e is not (TextEntity or ImageEntity)))
        {
            if (e is PointListEntity points)
            {
                foreach (var p in points.WorldPoints())
                    if (_depths!.OfPoint(p.XY) is { } hole)
                    {
                        // The drawing has only a cross there: the hole as the drill makes it, thin.
                        AddPath(Lines, new CircleEntity { Center = p, Diameter = hole.Diameter }.ToPaths().Single());
                        holes.Add(new Round(p.XY, hole.Diameter / 2, Math.PI / 4, DepthText(hole.Depth)));
                    }
                continue;
            }
            foreach (var path in e.ToPaths().Where(p => p.SegmentCount > 0))
            {
                if (MachinedDepths.CircleOf(path) is { } c)
                {
                    if (_depths!.OfCircle(c.Center, c.Radius) is { } depth) holes.Add(new Round(c.Center, c.Radius, Math.PI / 4, DepthText(depth)));
                }
                else if (_depths!.OfOutline(path) is { Through: false } depth && outlines++ < MaxCorners)
                {
                    // Touched in the middle of one of its edges.
                    var edges = path.Segments().OrderByDescending(s => s.Length).Take(8).Select(s => s.IsArc ? s.ToArc().PointAt(0.5) : (s.Start.XY + s.End.XY) / 2);
                    AddLeader(edges.Select(p => new Round(p, 0, 0)).ToList(), DepthText(depth), anywhere: true, strokes);
                }
            }
        }
        holes.RemoveAll(h => _written.Contains(Format(2 * h.Radius) + "|" + h.Depth));
        AddSizes(holes, "Ø ", 2, strokes);
    }

    /// <summary>Several ordinate dimensions share a zero point: marked once.</summary>
    private void AddOnce(DimensionText t)
    {
        if (!Texts.Any(o => o.Text == t.Text && Point2.Distance(o.At, t.At) < Mm(0.5))) Texts.Add(t);
    }

    private void AddPath(List<(Point2, Point2)> to, Path2 path)
    {
        var points = path.Flatten(Mm(0.02));
        for (var i = 1; i < points.Count; i++) to.Add((points[i - 1], points[i]));
        if (path.Closed && points.Count > 2) to.Add((points[^1], points[0]));
    }

    // ------------------------------------------------------------------ automatic dimensions

    /// <summary>A circle or arc to be given: where an arrow can touch it, seen from its centre.</summary>
    private readonly record struct Round(Point2 Center, double Radius, double Middle, string Depth = "");

    private void AddAutomatic(IReadOnlyList<Entity> all, IReadOnlyList<Entity> objects, Point2 zero)
    {
        var holes = new List<Round>();
        var arcs = new List<Round>();
        // Position → where its line starts (the point nearest to the edge the numbers stand at).
        var xs = new List<Point2>();
        var ys = new List<Point2>();
        void Corner(Point2 p)
        {
            xs.Add(p);
            ys.Add(p);
        }

        var size = BoundingBox.Empty;
        var strokes = new List<(Point2 A, Point2 B)>();
        foreach (var e in all)
        {
            if (e is PointListEntity points)
            {
                foreach (var p in points.WorldPoints()) size = size.Include(p.XY);
                continue;
            }
            foreach (var path in e.ToPaths())
            {
                size = size.Union(path.Bounds());
                if (strokes.Count < 6000) AddPath(strokes, path);
            }
        }
        if (size.IsEmpty) return;

        foreach (var e in objects)
        {
            if (e is PointListEntity points)
            {
                foreach (var p in points.WorldPoints()) Corner(p.XY);
                continue;
            }
            if (e is ImageEntity) continue;
            var paths = e is DashedLineEntity ? DashedLineEntity.LinesOf(e) : e.ToPaths().Where(p => p.SegmentCount > 0).ToList();
            if (e is SplineEntity or TextEntity || paths.Sum(p => p.SegmentCount) > MaxCorners)
            {
                foreach (var end in Extremes(paths)) (end.Along ? xs : ys).Add(end.At);
                continue;
            }
            foreach (var path in paths) Features(path, holes, arcs, xs, ys, Corner);
        }

        var box = size.Union(Bounds());
        AddPositions(xs, ys, zero, box);
        // The overall size on the other two sides.
        box = size.Union(Bounds());
        var (left, right, bottom, top) = (size.Min.X, size.Max.X, size.Min.Y, size.Max.Y);
        if (size.Width > 1e-9 && !Spans(_spansX, left, right))
        {
            var y = box.Max.Y + Mm(9);
            Linear(new(left, top), new(right, top), new(left, y), new(right, y), Format(size.Width), new(0, 1));
        }
        if (size.Height > 1e-9 && !Spans(_spansY, bottom, top))
        {
            var x = box.Max.X + Mm(9);
            Linear(new(right, bottom), new(right, top), new(x, bottom), new(x, top), Format(size.Height), new(-1, 0));
        }

        foreach (var h in holes)
        {
            var r = h.Radius + Mm(1.5);
            CentreLines.Add((h.Center - new Point2(r, 0), h.Center + new Point2(r, 0)));
            CentreLines.Add((h.Center - new Point2(0, r), h.Center + new Point2(0, r)));
        }
        strokes.AddRange(Lines);
        if (_depths != null) holes = holes.Select(h => h with { Depth = DepthText(_depths.OfCircle(h.Center, h.Radius)) }).ToList();
        AddSizes(holes, "Ø ", 2, strokes);
        AddSizes(arcs, "R ", 1, strokes);
    }

    /// <summary>Circles, arcs and the edges and corners whose positions make up an outline.</summary>
    private static void Features(Path2 path, List<Round> holes, List<Round> arcs, List<Point2> xs, List<Point2> ys, Action<Point2> corner)
    {
        // Arcs of one circle in a row (a half circle or more comes in pieces) count as one.
        var parts = new List<(Segment First, Segment Last, Arc2? Arc)>();
        foreach (var s in path.Segments())
        {
            if (s.Start.XY.AlmostEquals(s.End.XY)) continue;
            Arc2? arc = s.IsArc ? s.ToArc() : null;
            if (parts.Count > 0 && Continues(parts[^1].Arc, arc))
                parts[^1] = (parts[^1].First, s, parts[^1].Arc!.Value with { Sweep = parts[^1].Arc!.Value.Sweep + arc!.Value.Sweep });
            else
                parts.Add((s, s, arc));
        }
        if (path.Closed && parts.Count > 1 && Continues(parts[^1].Arc, parts[0].Arc))
        {
            var (first, last) = (parts[0], parts[^1]);
            parts[0] = (last.First, first.Last, last.Arc!.Value with { Sweep = last.Arc!.Value.Sweep + first.Arc!.Value.Sweep });
            parts.RemoveAt(parts.Count - 1);
        }
        if (parts is [{ Arc: { } whole }] && Math.Abs(Math.Abs(whole.Sweep) - Angles.TwoPi) < 1e-6)
        {
            holes.Add(new Round(whole.Center, whole.Radius, Math.PI / 4));
            corner(whole.Center);
            return;
        }

        static bool Continues(Arc2? a, Arc2? b) => a is { } p && b is { } q && Math.Sign(p.Sweep) == Math.Sign(q.Sweep) &&
            Point2.Distance(p.Center, q.Center) < 1e-4 * p.Radius && Math.Abs(p.Radius - q.Radius) < 1e-4 * p.Radius;
        static Point2 Direction((Segment First, Segment Last, Arc2? Arc) p, bool atEnd)
        {
            if (p.Arc is not { } a) return (p.Last.End.XY - p.First.Start.XY).Normalized();
            return Point2.FromAngle((atEnd ? a.EndAngle : a.StartAngle) + Math.Sign(a.Sweep) * Math.PI / 2, 1);
        }

        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var (from, to) = (part.First.Start.XY, part.Last.End.XY);
            var before = i > 0 ? parts[i - 1] : path.Closed ? parts[^1] : ((Segment, Segment, Arc2?)?)null;
            var after = i < parts.Count - 1 ? parts[i + 1] : path.Closed ? parts[0] : ((Segment, Segment, Arc2?)?)null;
            if (before == null) corner(from);
            if (after == null) corner(to);
            if (part.Arc is { } arc)
            {
                arcs.Add(new Round(arc.Center, arc.Radius, arc.StartAngle + arc.Sweep / 2));
                bool Smooth((Segment, Segment, Arc2?)? other, bool atEnd) =>
                    other is { } o && Point2.Dot(Direction(o, !atEnd), Direction(part, atEnd)) > 1 - 1e-6;
                // A fillet between two edges is given by its radius; anything else also by its centre and its corners.
                if (Math.Abs(arc.Sweep) > 170 * Math.PI / 180 || before is { Item3: not null } || after is { Item3: not null } || before == null || after == null)
                    corner(arc.Center);
                if (!Smooth(before, false)) corner(from);
                if (!Smooth(after, true)) corner(to);
                continue;
            }
            var d = (to - from).Normalized();
            if (Math.Abs(d.X) < 1e-5) xs.Add(from.Y < to.Y ? from : to);
            else if (Math.Abs(d.Y) < 1e-5) ys.Add(from.X < to.X ? from : to);
            else
            {
                corner(from);
                corner(to);
            }
        }
    }

    /// <summary>The leftmost, rightmost, lowest and highest point of a free form.</summary>
    private IEnumerable<(Point2 At, bool Along)> Extremes(List<Path2> paths)
    {
        var points = paths.SelectMany(p => p.Flatten(Mm(0.05))).ToList();
        if (points.Count == 0) yield break;
        yield return (points.MinBy(p => p.X), true);
        yield return (points.MaxBy(p => p.X), true);
        yield return (points.MinBy(p => p.Y), false);
        yield return (points.MaxBy(p => p.Y), false);
    }

    /// <summary>
    /// The positions from the zero point: X values in a row below the drawing, Y values in a column on its left, each with a
    /// line from what it belongs to. Values too close to each other are moved apart.
    /// </summary>
    private void AddPositions(List<Point2> xs, List<Point2> ys, Point2 zero, BoundingBox box)
    {
        var near = Math.Max(Math.Max(box.Width, box.Height) * 0.2, Mm(5));
        if (zero.X >= box.Min.X - near && zero.X <= box.Max.X + near && zero.Y >= box.Min.Y - near && zero.Y <= box.Max.Y + near)
        {
            Zero = zero;
            xs.Add(zero);
            ys.Add(zero);
            box = box.Include(zero);
        }
        var step = Math.Pow(10, -_paper.Decimals) / 2;
        // One entry per value, the point nearest to the row or column.
        static List<(double Value, Point2 From)> Distinct(IEnumerable<(double Value, Point2 At, double Distance)> all, double step)
        {
            var result = new List<(double Value, Point2 From, double Distance)>();
            foreach (var p in all.OrderBy(p => p.Value))
                if (result.Count > 0 && p.Value - result[^1].Value <= step)
                {
                    if (p.Distance < result[^1].Distance) result[^1] = (result[^1].Value, p.At, p.Distance);
                }
                else result.Add((p.Value, p.At, p.Distance));
            return result.Select(r => (r.Value, r.From)).ToList();
        }
        // Not what a dimension from the zero line gives already.
        var columns = Distinct(xs.Where(p => !Spans(_spansX, zero.X, p.X)).Select(p => (p.X, p, p.Y)), step);
        var rows = Distinct(ys.Where(p => !Spans(_spansY, zero.Y, p.Y)).Select(p => (p.Y, p, p.X)), step);
        if (columns.Count > MaxPositions || rows.Count > MaxPositions)
        {
            TooMany = true;
            return;
        }
        var gap = Mm(_paper.TextHeight * 1.35);
        var spread = Spread(columns.Select(c => c.Value).ToList(), gap);
        for (var i = 0; i < columns.Count; i++)
        {
            var (x, from) = columns[i];
            var text = Format(x - zero.X);
            var (y1, y2) = (box.Min.Y - Mm(4), box.Min.Y - Mm(8));
            Lines.Add((from, new(x, y1)));
            Lines.Add((new(x, y1), new(spread[i], y2)));
            Texts.Add(new DimensionText(text, new(spread[i], y2 - Mm(_paper.Width(text) / 2 + 1)), Upright: true, Clear: false));
        }
        spread = Spread(rows.Select(c => c.Value).ToList(), gap);
        for (var i = 0; i < rows.Count; i++)
        {
            var (y, from) = rows[i];
            var text = Format(y - zero.Y);
            var (x1, x2) = (box.Min.X - Mm(4), box.Min.X - Mm(8));
            Lines.Add((from, new(x1, y)));
            Lines.Add((new(x1, y), new(x2, spread[i])));
            Texts.Add(new DimensionText(text, new(x2 - Mm(_paper.Width(text) / 2 + 1), spread[i]), Clear: false));
        }
    }

    /// <summary>
    /// Ascending values moved as little as possible so that neighbours are at least <paramref name="gap"/> apart (least
    /// squares: values pushing each other form a block round their mean).
    /// </summary>
    public static List<double> Spread(IReadOnlyList<double> values, double gap)
    {
        var blocks = new List<(double Sum, int Count)>();
        for (var i = 0; i < values.Count; i++)
        {
            blocks.Add((values[i] - i * gap, 1));
            while (blocks.Count > 1 && blocks[^2].Sum / blocks[^2].Count > blocks[^1].Sum / blocks[^1].Count)
            {
                blocks[^2] = (blocks[^2].Sum + blocks[^1].Sum, blocks[^2].Count + blocks[^1].Count);
                blocks.RemoveAt(blocks.Count - 1);
            }
        }
        var result = new List<double>();
        foreach (var (sum, count) in blocks)
            for (var k = 0; k < count; k++) result.Add(sum / count + result.Count * gap);
        return result;
    }

    /// <summary>A dimension line from <paramref name="a2"/> to <paramref name="b2"/> with extension lines from the object.</summary>
    private void Linear(Point2 a, Point2 b, Point2 a2, Point2 b2, string text, Point2 side)
    {
        var d = (b2 - a2).Normalized();
        var outwards = (a2 - a).Normalized();
        Lines.Add((a + outwards * Mm(1), a2 + outwards * Mm(1.5)));
        Lines.Add((b + outwards * Mm(1), b2 + outwards * Mm(1.5)));
        Lines.Add((a2, b2));
        Arrows.Add((a2, d * -1));
        Arrows.Add((b2, d));
        Texts.Add(new DimensionText(text, (a2 + b2) * 0.5 + side * Mm(_paper.TextHeight * 0.5 + 1), Upright: Math.Abs(d.Y) > 0.5, Clear: false));
    }

    /// <summary>
    /// Diameters or radii, equal ones once with their number ("4× Ø 6"): an arrow to one of them and the text where it
    /// covers the least.
    /// </summary>
    private void AddSizes(List<Round> rounds, string sign, double factor, List<(Point2 A, Point2 B)> strokes)
    {
        foreach (var group in rounds.GroupBy(r => (Size: Format(r.Radius * factor), r.Depth)).OrderByDescending(g => g.First().Radius))
        {
            // The same circle drawn twice (or an arc on top of another) is one.
            var members = group.Aggregate(new List<Round>(), (list, r) =>
            {
                if (!list.Any(o => Point2.Distance(o.Center, r.Center) < 1e-6 && Math.Abs(Math.Cos(o.Middle - r.Middle) - 1) < 1e-9)) list.Add(r);
                return list;
            });
            // All of them dimensioned by hand: nothing to add.
            if (members.All(r => _given.Any(g => Point2.Distance(g.Center, r.Center) < 1e-6 && Math.Abs(g.Radius - r.Radius) < 1e-6))) continue;
            var text = (members.Count > 1 ? $"{members.Count}× " : "") + sign + group.Key.Size + (group.Key.Depth.Length > 0 ? ", " + group.Key.Depth : "");
            if (group.Key.Depth.Length > 0) _written.Add(group.Key.Size + "|" + group.Key.Depth);
            AddLeader(members, text, anywhere: factor > 1, strokes);
        }
    }

    /// <summary>A text with an arrow to one of the members, where it covers the least.</summary>
    /// <param name="anywhere">The members may be touched from any side, else (arcs) in their middle.</param>
    private void AddLeader(List<Round> members, string text, bool anywhere, List<(Point2 A, Point2 B)> strokes)
    {
        var half = Mm(_paper.Width(text) / 2 + 0.6);
        (double Cost, Point2 Tip, Point2 Bend, Point2 End, Point2 At)? best = null;
        foreach (var member in members.Take(8))
            for (var k = 0; k < 8; k++)
            {
                // A circle may be touched anywhere, an arc in its middle.
                var leader = Point2.FromAngle(Math.PI / 4 + k * Math.PI / 4 + (k % 2 == 0 ? 0 : 0.3), 1);
                var touch = anywhere ? leader : Point2.FromAngle(member.Middle, 1);
                if (!anywhere && Math.Abs(Point2.Dot(touch, leader)) < 0.3) continue;
                var tip = member.Center + touch * member.Radius;
                foreach (var length in new[] { 6.0, 11, 18 })
                {
                    var bend = tip + leader * Mm(length);
                    var way = leader.X < 0 ? -1 : 1;
                    var end = bend + new Point2(way * Mm(1.5), 0);
                    var at = end + new Point2(way * half, 0);
                    var box = BoxOf(new DimensionText(text, at));
                    var cost = length * 0.05
                               + 20 * Texts.Count(t => Overlap(BoxOf(t), box))
                               + 3 * strokes.Count(s => Crosses(box, s.A, s.B))
                               + strokes.Count(s => Cross(tip + leader * Mm(0.3), bend, s.A, s.B));
                    if (best is null || cost < best.Value.Cost - 1e-9) best = (cost, tip, bend, end, at);
                }
            }
        if (best is not { } b) return;
        Lines.Add((b.Tip, b.Bend));
        Lines.Add((b.Bend, b.End));
        strokes.Add((b.Tip, b.Bend));
        Arrows.Add((b.Tip, (b.Tip - b.Bend).Normalized()));
        Texts.Add(new DimensionText(text, b.At));
    }

    private static bool Overlap(BoundingBox a, BoundingBox b) =>
        a.Min.X < b.Max.X && b.Min.X < a.Max.X && a.Min.Y < b.Max.Y && b.Min.Y < a.Max.Y;

    private static bool Cross(Point2 a, Point2 b, Point2 c, Point2 d)
    {
        static double Side(Point2 p, Point2 q, Point2 r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
    }

    private static bool Crosses(BoundingBox box, Point2 a, Point2 b)
    {
        if (Math.Max(a.X, b.X) < box.Min.X || Math.Min(a.X, b.X) > box.Max.X || Math.Max(a.Y, b.Y) < box.Min.Y || Math.Min(a.Y, b.Y) > box.Max.Y) return false;
        bool Inside(Point2 p) => p.X >= box.Min.X && p.X <= box.Max.X && p.Y >= box.Min.Y && p.Y <= box.Max.Y;
        if (Inside(a) || Inside(b)) return true;
        return Cross(a, b, box.Min.XY, box.Max.XY) || Cross(a, b, new(box.Min.X, box.Max.Y), new(box.Max.X, box.Min.Y));
    }
}
