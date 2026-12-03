using BamCam.Core.Geometry;

namespace Boxes;

/// <summary>Which panels a box has.</summary>
public enum BoxKind
{
    /// <summary>Walls, bottom and lid.</summary>
    Closed,
    /// <summary>Walls and bottom.</summary>
    Open,
    /// <summary>Walls only.</summary>
    Frame,
}

/// <summary>Whether the sizes of a box are its outside or its inside.</summary>
public enum BoxMeasure { Outside, Inside }

/// <summary>The values of a box.</summary>
public sealed record BoxSpec
{
    public int Sides { get; init; } = 4;
    public double Width { get; init; } = 120;
    public double Depth { get; init; } = 80;
    public double Radius { get; init; } = 60;
    public double Height { get; init; } = 50;
    public BoxMeasure Measure { get; init; } = BoxMeasure.Outside;
    public BoxKind Kind { get; init; } = BoxKind.Open;
    public double Thickness { get; init; } = 6;
    public double FingerWidth { get; init; } = 15;
    public double Clearance { get; init; } = 0.05;
    public double Overlength { get; init; }
    public int DividersX { get; init; }
    public int DividersY { get; init; }
    public bool Dogbones { get; init; }
    public double DogboneDiameter { get; init; } = 3;
    public double Gap { get; init; } = 10;
}

/// <summary>A flat panel of a box: its outline (closed paths) and the pockets cut into its inside face.</summary>
public sealed record BoxPanel(string Name, List<Path2> Outline, List<Path2> Pockets);

/// <summary>
/// The panels of a box with finger joints, laid out flat side by side, inside face up. The walls stand on the sides of
/// a convex polygon (a rectangle, or a regular polygon of 3 to 20 sides); bottom and lid are that polygon.
/// <para>Joints: every edge where two panels meet is split into an odd number of fingers of about the finger width,
/// which belong to the two panels in turn. Between two walls the wall before the corner (going counter-clockwise round
/// the box) has the fingers at both ends; at the bottom and the lid the walls have them. Where walls meet at another
/// angle than 90° their fingers are cut square: a finger reaches the outer face of the other wall with its inner edge
/// and stands out a little at the outer edge, to be sanded flush.</para>
/// <para>The clearance is the gap on each side of a finger; the overlength lets fingers stand out of the face they go
/// through. Dogbones are round cut-outs in the inside corners, so that a round tool cuts a joint that closes.</para>
/// </summary>
public static class BoxGeometry
{
    /// <summary>Odd number of fingers of about <paramref name="width"/> on a length; at least 1.</summary>
    public static int Fingers(double length, double width)
    {
        if (width <= 0 || length <= 0) return 1;
        var n = (int)Math.Round((length / width - 1) / 2) * 2 + 1;
        return Math.Max(1, n);
    }

    private static Path2 Rect(double x0, double y0, double x1, double y1) =>
        Path2.FromPoints([new(Math.Min(x0, x1), Math.Min(y0, y1)), new(Math.Max(x0, x1), Math.Min(y0, y1)),
            new(Math.Max(x0, x1), Math.Max(y0, y1)), new(Math.Min(x0, x1), Math.Max(y0, y1))], true);

    private static Path2 Circle(Point2 c, double r) =>
        new([new Vertex((c + new Point2(r, 0)).ToPoint3(), 1), new Vertex((c - new Point2(r, 0)).ToPoint3(), 1)], true);

    /// <summary>
    /// The intervals of the fingers on an edge from <paramref name="from"/> to <paramref name="to"/>, split into
    /// <paramref name="n"/> equal parts: the parts with an even (<paramref name="even"/>) or odd index, each made
    /// narrower by <paramref name="shrink"/> where it borders another part (not at the two ends of the edge).
    /// </summary>
    internal static IEnumerable<(double A, double B)> Parts(double from, double to, int n, bool even, double shrink)
    {
        var step = (to - from) / n;
        for (var k = even ? 0 : 1; k < n; k += 2)
        {
            var a = from + k * step + (k > 0 ? shrink : 0);
            var b = from + (k + 1) * step - (k < n - 1 ? shrink : 0);
            if (b > a + 1e-9) yield return (a, b);
        }
    }

    /// <summary>The panels of the box, laid out flat; notes say what was changed to make the values fit.</summary>
    public static List<BoxPanel> Build(BoxSpec s, List<string> notes)
    {
        var t = Math.Max(s.Thickness, 0.01);
        var g = Math.Max(s.Clearance, 0) / 2;
        var o = Math.Max(s.Overlength, 0);
        var hasBottom = s.Kind != BoxKind.Frame;
        var hasLid = s.Kind == BoxKind.Closed;
        var sides = Math.Clamp(s.Sides, 3, 20);
        if (sides != s.Sides) notes.Add($"Sides limited to {sides}.");

        // The outer polygon, counter-clockwise, and the height, all outside sizes.
        List<Point2> outer;
        if (sides == 4)
        {
            var w = s.Width + (s.Measure == BoxMeasure.Inside ? 2 * t : 0);
            var d = s.Depth + (s.Measure == BoxMeasure.Inside ? 2 * t : 0);
            outer = [new(0, 0), new(w, 0), new(w, d), new(0, d)];
        }
        else
        {
            var r = s.Radius + (s.Measure == BoxMeasure.Inside ? t / Math.Cos(Math.PI / sides) : 0);
            // A side along the bottom, the polygon centred on the origin.
            outer = Enumerable.Range(0, sides)
                .Select(i => Point2.FromAngle(-Math.PI / 2 - Math.PI / sides + 2 * Math.PI * i / sides, r)).ToList();
        }
        var height = s.Height + (s.Measure == BoxMeasure.Inside ? t * ((hasBottom ? 1 : 0) + (hasLid ? 1 : 0)) : 0);
        var n = outer.Count;
        var lengths = Enumerable.Range(0, n).Select(i => Point2.Distance(outer[i], outer[(i + 1) % n])).ToArray();
        // Exterior angle at the end of side i (between side i and side i + 1).
        var turn = Enumerable.Range(0, n).Select(i =>
        {
            var a = outer[(i + 1) % n] - outer[i];
            var b = outer[(i + 2) % n] - outer[(i + 1) % n];
            return Math.Atan2(a.X * b.Y - a.Y * b.X, Point2.Dot(a, b));
        }).ToArray();
        if (lengths.Min() <= 2 * t + 1e-6 || height <= (hasBottom ? t : 0) + (hasLid ? t : 0) + 1e-6)
        {
            notes.Add("The box is too small for the thickness of the material.");
            return [];
        }

        var panels = new List<BoxPanel>();
        var vertical = Fingers(height, s.FingerWidth);

        // ---------------------------------------------------------------- walls
        for (var i = 0; i < n; i++)
        {
            var length = lengths[i];
            var atStart = turn[(i - 1 + n) % n];
            var atEnd = turn[i];
            // Where a finger ends (reaching the other wall's outer face) and where a gap ends (at its inner face).
            var startFinger = -(t / Math.Tan(atStart) + o);
            var startGap = t / Math.Sin(atStart);
            var endFinger = length + t / Math.Tan(atEnd) + o;
            var endGap = length - t / Math.Sin(atEnd);
            var material = new List<Path2> { Rect(startGap, 0, endGap, height) };
            // The wall before a corner has the even fingers there, the wall after it the odd ones.
            foreach (var (a, b) in Parts(0, height, vertical, even: true, g)) material.Add(Rect(endGap, a, endFinger, b));
            foreach (var (a, b) in Parts(0, height, vertical, even: false, g)) material.Add(Rect(startFinger, a, startGap, b));
            var cuts = new List<Path2>();
            // Bottom and lid: the fingers along the inner edge of the polygon; the walls have the even ones.
            var x0 = t * Math.Tan(atStart / 2);
            var x1 = length - t * Math.Tan(atEnd / 2);
            var along = Fingers(x1 - x0, s.FingerWidth);
            if (hasBottom)
            {
                foreach (var (a, b) in Parts(x0, x1, along, even: false, -g)) cuts.Add(Rect(a, -o - 1, b, t));
                if (o > 0) foreach (var (a, b) in Parts(x0, x1, along, even: true, g)) material.Add(Rect(a, -o, b, 0));
            }
            if (hasLid)
            {
                foreach (var (a, b) in Parts(x0, x1, along, even: false, -g)) cuts.Add(Rect(a, height - t, b, height + o + 1));
                if (o > 0) foreach (var (a, b) in Parts(x0, x1, along, even: true, g)) material.Add(Rect(a, height, b, height + o));
            }
            var outline = Polygons.Difference(Polygons.Union(material), cuts);
            panels.Add(new BoxPanel($"Wall {i + 1}", outline, []));
        }

        // ---------------------------------------------------------------- bottom and lid
        var inner = InnerPolygon(outer, t);
        Path2 Plate()
        {
            var material = new List<Path2> { Path2.FromPoints(inner, true) };
            for (var i = 0; i < n; i++)
            {
                var a = inner[i];
                var b = inner[(i + 1) % n];
                var dir = (b - a).Normalized();
                var outward = new Point2(dir.Y, -dir.X);
                var len = Point2.Distance(a, b);
                foreach (var (p, q) in Parts(0, len, Fingers(len, s.FingerWidth), even: false, g))
                {
                    var p0 = a + dir * p;
                    var p1 = a + dir * q;
                    material.Add(Polygons.EnsureOrientation(Path2.FromPoints([p0 - outward * 0.001, p1 - outward * 0.001, p1 + outward * (t + o), p0 + outward * (t + o)], true), ccw: true));
                }
            }
            return Polygons.Union(material).OrderByDescending(p => Math.Abs(p.SignedArea())).First();
        }
        var plate = Plate();
        if (hasBottom) panels.Add(new BoxPanel("Bottom", [plate], []));
        if (hasLid) panels.Add(new BoxPanel("Lid", [plate], []));

        // ---------------------------------------------------------------- dividers
        if ((s.DividersX > 0 || s.DividersY > 0) && sides != 4) notes.Add("Dividers only in a box with 4 sides.");
        else if (s.DividersX > 0 || s.DividersY > 0) Dividers(s, panels, outer, height, t, g, o, hasBottom, hasLid);

        // ---------------------------------------------------------------- dogbones
        if (s.Dogbones && s.DogboneDiameter > 0)
        {
            var r = s.DogboneDiameter / 2;
            for (var i = 0; i < panels.Count; i++)
                panels[i] = panels[i] with { Outline = Dogbones(panels[i].Outline, r), Pockets = PocketDogbones(panels[i].Pockets, r) };
        }
        return Layout(panels, Math.Max(s.Gap, 0), t);
    }

    /// <summary>The polygon <paramref name="t"/> inside a convex counter-clockwise polygon, vertex for vertex.</summary>
    internal static List<Point2> InnerPolygon(List<Point2> outer, double t)
    {
        var n = outer.Count;
        var result = new List<Point2>();
        for (var i = 0; i < n; i++)
        {
            var prev = outer[(i - 1 + n) % n];
            var p = outer[i];
            var next = outer[(i + 1) % n];
            var d1 = (p - prev).Normalized();
            var d2 = (next - p).Normalized();
            // Inward normals (left of each side) and the corner where the shifted sides meet.
            var n1 = new Point2(-d1.Y, d1.X);
            var n2 = new Point2(-d2.Y, d2.X);
            var a = prev + n1 * t;
            var b = p + n2 * t;
            var den = d1.X * d2.Y - d1.Y * d2.X;
            var k = ((b.X - a.X) * d2.Y - (b.Y - a.Y) * d2.X) / den;
            result.Add(a + d1 * k);
        }
        return result;
    }

    /// <summary>
    /// Dividers of a rectangular box: walls across it, parallel to X (between the left and right walls) and to Y. Tabs
    /// at their ends and along their lower edge go through short slots in the walls and the bottom, cut through, with
    /// full material between them, so that the walls stay whole. Where two dividers cross, each has a slot over half
    /// its height.
    /// </summary>
    private static void Dividers(BoxSpec s, List<BoxPanel> panels, List<Point2> outer, double height, double t, double g,
        double o, bool hasBottom, bool hasLid)
    {
        var w = outer[1].X;
        var d = outer[2].Y;
        var innerW = w - 2 * t;
        var innerD = d - 2 * t;
        var bottom = hasBottom ? t : 0;
        var innerH = height - bottom - (hasLid ? t : 0);
        var slot = t + 2 * g;
        var xs = Enumerable.Range(1, Math.Max(s.DividersY, 0)).Select(j => t + innerW * j / (s.DividersY + 1)).ToList();
        var ys = Enumerable.Range(1, Math.Max(s.DividersX, 0)).Select(j => t + innerD * j / (s.DividersX + 1)).ToList();

        // The tabs on an edge: the parts between the ends (an odd number of at least 3), away from the crossings.
        List<(double A, double B)> Tabs(double length, IEnumerable<double> crossings)
        {
            var tabs = Parts(0, length, Math.Max(3, Fingers(length, s.FingerWidth)), even: false, 0).ToList();
            foreach (var c in crossings)
            {
                var (c0, c1) = (c - slot / 2 - t, c + slot / 2 + t);
                tabs = tabs.SelectMany(tab => new[] { (tab.A, Math.Min(tab.B, c0)), (Math.Max(tab.A, c1), tab.B) })
                    .Where(tab => tab.Item2 - tab.Item1 >= t - 1e-9).ToList();
            }
            return tabs;
        }
        var endTabs = Tabs(innerH, []);
        var xTabs = Tabs(innerW, xs.Select(x => x - t));
        var yTabs = Tabs(innerD, ys.Select(y => y - t));

        // A divider: the inner length, the tabs through the walls and the bottom, and the crossing slots.
        Path2 Divider(double length, IEnumerable<double> crossings, List<(double A, double B)> bottomTabs, bool fromTop)
        {
            var material = new List<Path2> { Rect(0, 0, length, innerH) };
            foreach (var (a, b) in endTabs)
            {
                material.Add(Rect(-t - o, a, 0.001, b));
                material.Add(Rect(length - 0.001, a, length + t + o, b));
            }
            if (hasBottom) foreach (var (a, b) in bottomTabs) material.Add(Rect(a, -t - o, b, 0.001));
            var cuts = crossings.Select(c => fromTop ? Rect(c - slot / 2, innerH / 2, c + slot / 2, innerH + 1)
                : Rect(c - slot / 2, -t - o - 1, c + slot / 2, innerH / 2)).ToList();
            return Polygons.Difference(Polygons.Union(material), cuts).OrderByDescending(p => Math.Abs(p.SignedArea())).First();
        }
        for (var j = 0; j < ys.Count; j++)
            panels.Add(new BoxPanel($"Divider X{j + 1}", [Divider(innerW, xs.Select(x => x - t), xTabs, fromTop: true)], []));
        for (var j = 0; j < xs.Count; j++)
            panels.Add(new BoxPanel($"Divider Y{j + 1}", [Divider(innerD, ys.Select(y => y - t), yTabs, fromTop: false)], []));

        // The slots in the walls (wall coordinates: along the outer face from the corner where it starts) and the bottom,
        // with the clearance all round.
        IEnumerable<Path2> WallSlots(double along) =>
            endTabs.Select(tab => Rect(along - slot / 2, bottom + tab.A - g, along + slot / 2, bottom + tab.B + g));
        var front = panels[0];
        var right = panels[1];
        var back = panels[2];
        var left = panels[3];
        front.Pockets.AddRange(xs.SelectMany(x => WallSlots(x)));
        back.Pockets.AddRange(xs.SelectMany(x => WallSlots(w - x)));
        right.Pockets.AddRange(ys.SelectMany(y => WallSlots(y)));
        left.Pockets.AddRange(ys.SelectMany(y => WallSlots(d - y)));
        if (hasBottom && panels.FirstOrDefault(p => p.Name == "Bottom") is { } plate)
        {
            plate.Pockets.AddRange(ys.SelectMany(y => xTabs.Select(tab => Rect(t + tab.A - g, y - slot / 2, t + tab.B + g, y + slot / 2))));
            plate.Pockets.AddRange(xs.SelectMany(x => yTabs.Select(tab => Rect(x - slot / 2, t + tab.A - g, x + slot / 2, t + tab.B + g))));
        }
    }

    /// <summary>Round cut-outs at the inside corners of the outlines, through which a tool of radius r reaches them.</summary>
    internal static List<Path2> Dogbones(List<Path2> outlines, double r)
    {
        var circles = new List<Path2>();
        foreach (var path in outlines)
        {
            var p = Polygons.EnsureOrientation(path, ccw: true);
            var pts = p.Vertices.Select(v => v.XY).ToList();
            var n = pts.Count;
            for (var i = 0; i < n; i++)
            {
                var prev = pts[(i - 1 + n) % n];
                var at = pts[i];
                var next = pts[(i + 1) % n];
                var u = at - prev;
                var v = next - at;
                if (u.Length < 1e-6 || v.Length < 1e-6) continue;
                u = u.Normalized();
                v = v.Normalized();
                // A right turn of a counter-clockwise outline: an inside corner of the material.
                if (u.X * v.Y - u.Y * v.X > -0.2) continue;
                // The centre on the bisector, half a radius beyond the corner into the material: the circle takes the
                // corner and opens wide enough onto the gap for the tool to get in.
                var intoGap = (v - u).Normalized();
                circles.Add(Circle(at - intoGap * (r / 2), r));
            }
        }
        return circles.Count == 0 ? outlines : Polygons.Difference(outlines, circles);
    }

    /// <summary>Pockets with round cut-outs at their corners (outside the rectangle), for square ends of the dividers.</summary>
    internal static List<Path2> PocketDogbones(List<Path2> pockets, double r)
    {
        if (pockets.Count == 0) return pockets;
        var circles = new List<Path2>();
        foreach (var path in pockets)
        {
            var p = Polygons.EnsureOrientation(path, ccw: true);
            var pts = p.Vertices.Select(v => v.XY).ToList();
            var n = pts.Count;
            for (var i = 0; i < n; i++)
            {
                var u = (pts[i] - pts[(i - 1 + n) % n]).Normalized();
                var v = (pts[(i + 1) % n] - pts[i]).Normalized();
                // A left turn of the pocket: a corner the tool cannot reach.
                if (u.X * v.Y - u.Y * v.X < 0.2) continue;
                var outward = (u - v).Normalized();
                circles.Add(Circle(pts[i] + outward * (r / 2), r));
            }
        }
        return Polygons.Union(pockets, circles);
    }

    /// <summary>
    /// The panels side by side, inside face up: the walls (seen from inside, so mirrored) in a row, bottom, lid and
    /// dividers in a row above.
    /// </summary>
    private static List<BoxPanel> Layout(List<BoxPanel> panels, double gap, double t)
    {
        var result = new List<BoxPanel>();
        double x = 0, y = 0, rowHeight = 0;
        var firstRow = true;
        foreach (var panel in panels)
        {
            var wall = panel.Name.StartsWith("Wall", StringComparison.Ordinal);
            if (firstRow && !wall)
            {
                // Second row.
                y += rowHeight + gap;
                x = 0;
                rowHeight = 0;
                firstRow = false;
            }
            // Walls and the lid are seen from the other side: mirrored in X.
            var mirror = wall || panel.Name == "Lid";
            var m = mirror ? Matrix4.Scale(-1, 1, 1) : Matrix4.Identity;
            var outline = panel.Outline.Select(p => mirror ? p.Transformed(m).Reversed() : p).ToList();
            var pockets = panel.Pockets.Select(p => mirror ? p.Transformed(m).Reversed() : p).ToList();
            var box = outline.Aggregate(BoundingBox.Empty, (b, p) => b.Union(p.Bounds()));
            var shift = Matrix4.Translation(x - box.Min.X, y - box.Min.Y, 0);
            result.Add(new BoxPanel(panel.Name, outline.Select(p => p.Transformed(shift)).ToList(), pockets.Select(p => p.Transformed(shift)).ToList()));
            x += box.Width + gap;
            rowHeight = Math.Max(rowHeight, box.Height);
        }
        return result;
    }
}
