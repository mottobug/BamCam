using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Controls;

/// <summary>
/// A tool of a tool library drawn to scale, so that a wrong value (the approach angle of an insert, a corner radius)
/// shows at once. Lathe tools as they cut, seen from above: Z to the right, X+ up (or down towards the operator, see
/// <see cref="XTowardsOperator"/>), the tool on the side of the centre it works on; the turning insert
/// with the outline BamCam's toolpaths and simulation use (<see cref="LatheInsert"/>), its nose circle and the feed
/// direction; grooving blades, drills and 60° thread tools. Milling tools from the side.
/// </summary>
public sealed class ToolPreview : Control
{
    private static readonly IBrush Background = new SolidColorBrush(Color.FromRgb(46, 48, 58));
    private static readonly IBrush Part = new SolidColorBrush(Color.FromArgb(90, 150, 140, 120));
    private static readonly IBrush Insert = new SolidColorBrush(Color.FromArgb(200, 220, 180, 60));
    private static readonly Pen InsertPen = new(new SolidColorBrush(Color.FromRgb(240, 200, 80)), 1.5);
    private static readonly Pen NosePen = new(new SolidColorBrush(Color.FromRgb(0, 220, 255)), 1.5);
    private static readonly Pen Axis = new(new SolidColorBrush(Color.FromArgb(120, 200, 200, 200)), 1, new DashStyle([4, 4], 0));
    private static readonly IBrush Text = new SolidColorBrush(Color.FromRgb(220, 220, 220));
    private static readonly IBrush Feed = new SolidColorBrush(Color.FromRgb(0, 200, 0));

    private ToolDefinition? _tool;
    private bool _xTowardsOperator;

    /// <summary>The X axis of the lathe points to the operator: X+ is drawn down, as seen from the operator's place.</summary>
    public bool XTowardsOperator
    {
        get => _xTowardsOperator;
        set
        {
            _xTowardsOperator = value;
            InvalidateVisual();
        }
    }


    public ToolDefinition? Tool
    {
        get => _tool;
        set
        {
            _tool = value;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Background, new Rect(Bounds.Size));
        if (_tool is not { } tool || Bounds.Width < 20 || Bounds.Height < 20) return;
        var shapes = new List<(Path2 Path, IBrush? Fill, Pen Pen)>();
        var notes = new List<string>();
        Point2? feed = null;
        var lathe = tool.ToolProfile == ToolProfile.Lathe || tool.LatheToolType != LatheToolType.None || tool.InsertShape != InsertShape.None;
        var r = Math.Max(tool.Diameter / 2, 0);
        if (lathe) LatheTool(tool, r, shapes, notes, ref feed);
        else MillingTool(tool, r, shapes, notes);
        // The tool on the other side of the centre (X−), or X+ drawn down towards the operator: mirrored across the axis.
        var negative = lathe && tool.LatheSide == LatheToolSide.NegativeX;
        var below = lathe && negative != _xTowardsOperator;
        if (lathe)
            notes.Add(_xTowardsOperator ? T("Seen from above, you at the bottom: X+ points to you.") : T("Seen from above with X+ up (the turret behind the centre)."));
        if (negative) notes.Add(T("X−: the other side of the centre, against X+."));
        if (below)
        {
            var mirror = Matrix4.Scale(1, -1, 1);
            for (var i = 0; i < shapes.Count; i++) shapes[i] = (shapes[i].Path.Transformed(mirror), shapes[i].Fill, shapes[i].Pen);
            if (feed is { } f0) feed = new Point2(f0.X, -f0.Y);
        }
        if (shapes.Count == 0)
        {
            Draw(dc, [T("No size to show: set the diameter.")], new Point(10, 10));
            return;
        }

        // Fit everything into the view, with room for the notes at the top.
        var all = shapes.SelectMany(s => s.Path.Flatten(0.01)).ToList();
        double x0 = all.Min(p => p.X), x1 = all.Max(p => p.X), y0 = all.Min(p => p.Y), y1 = all.Max(p => p.Y);
        var top = 18.0 * notes.Count + 14;
        var w = Bounds.Width - 30;
        var h = Bounds.Height - top - 20;
        var scale = Math.Min(w / Math.Max(x1 - x0, 1e-6), h / Math.Max(y1 - y0, 1e-6));
        var ox = 15 + (w - (x1 - x0) * scale) / 2 - x0 * scale;
        var oy = top + (h - (y1 - y0) * scale) / 2 + y1 * scale;
        Point S(Point2 p) => new(ox + p.X * scale, oy - p.Y * scale);

        foreach (var (path, fill, pen) in shapes)
        {
            var pts = path.Flatten(0.005);
            if (pts.Count < 2) continue;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(S(pts[0]), fill != null);
                foreach (var p in pts.Skip(1)) ctx.LineTo(S(p));
                ctx.EndFigure(path.Closed);
            }
            dc.DrawGeometry(fill, pen, geo);
        }
        // The spindle axis or the tool axis, and the feed direction.
        if (lathe) dc.DrawLine(Axis, new Point(0, oy), new Point(Bounds.Width, oy));
        if (feed is { } f)
        {
            var from = S(new Point2(0, 0)) + new Vector(0, (below ? 1 : -1) * (scale * r + 4));
            var to = from + new Vector(f.X * 40, -f.Y * 40);
            dc.DrawLine(new Pen(Feed, 2), from, to);
            var u = new Vector(f.X, -f.Y);
            var n = new Vector(-u.Y, u.X);
            dc.DrawLine(new Pen(Feed, 2), to, to - u * 8 + n * 5);
            dc.DrawLine(new Pen(Feed, 2), to, to - u * 8 - n * 5);
        }
        Draw(dc, notes, new Point(10, 8));
    }

    private static void Draw(DrawingContext dc, IEnumerable<string> lines, Point at)
    {
        foreach (var line in lines)
        {
            var text = new FormattedText(line, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, Text);
            dc.DrawText(text, at);
            at += new Vector(0, 18);
        }
    }

    private static string N(double v) => v.ToString("0.###", CultureInfo.CurrentCulture);

    private static void LatheTool(ToolDefinition tool, double r, List<(Path2, IBrush?, Pen)> shapes, List<string> notes, ref Point2? feed)
    {
        var size = Math.Max(Math.Max(tool.CuttingEdgeLength, 20 * r), 4);
        // The part below the tool (external turning), the tool tip touching it.
        void PartBelow(double z0, double z1, double x) =>
            shapes.Add((Path2.FromPoints([new(z0, x), new(z1, x), new(z1, x - size * 0.4), new(z0, x - size * 0.4)], true), Part, new Pen(Part, 1)));
        switch (tool.LatheToolType)
        {
            case LatheToolType.Grooving:
            {
                var blade = LatheInsert.GroovingBlade(Math.Max(tool.Diameter, 0.01), tool.CornerRadius, Math.Max(size, 3 * tool.Diameter));
                PartBelow(-tool.Diameter * 1.5, tool.Diameter * 2.5, 0);
                shapes.Add((blade, Insert, InsertPen));
                notes.Add(F("Grooving blade {0} wide, corner radius {1}; reference point: its left corner (towards the chuck).", N(tool.Diameter), N(tool.CornerRadius)));
                feed = new Point2(0, -1);
                return;
            }
            case LatheToolType.Drilling:
            {
                // The drill along the axis, its 118° point at Z 0.
                var tip = r / Math.Tan(Math.PI * 59 / 180);
                var length = Math.Max(8 * r, 10);
                shapes.Add((Path2.FromPoints([new(0, 0), new(tip, r), new(tip + length, r), new(tip + length, -r), new(tip, -r)], true), Insert, InsertPen));
                notes.Add(F("Drill {0}, 118° point; the depth of a hole is that of the point.", N(tool.Diameter)));
                feed = new Point2(-1, 0);
                return;
            }
            case LatheToolType.Threading:
            {
                var depth = Math.Max(size * 0.3, 1);
                var half = depth * Math.Tan(Math.PI / 6);
                PartBelow(-depth * 2, depth * 2, 0);
                shapes.Add((Path2.FromPoints([new(0, 0), new(-half, depth), new(-half, depth * 3), new(half, depth * 3), new(half, depth)], true), Insert, InsertPen));
                notes.Add(T("Thread tool: 60° profile."));
                feed = new Point2(-1, 0);
                return;
            }
        }
        // What the holder designation says, and where the values differ from it (changed by hand, or a typing error).
        if (ToolHolder.Read(tool.Holder) is { } holder)
        {
            notes.Add(F("Holder {0}: {1} = {2}, {3} = {4}.", tool.Holder.Trim().ToUpperInvariant(),
                holder.ShapeLetter, holder.Shape?.ToString() ?? T("unknown insert"),
                holder.StyleLetter, holder.Approach is { } a ? N(a) + "°" : T("unknown style")));
            if (holder.Shape is { } s && s != tool.InsertShape || holder.Approach is { } k && Math.Abs(k - tool.ApproachAngle) > 1e-9)
                notes.Add(T("Insert shape or approach angle differ from the holder."));
        }
        // Turning: the insert around its nose centre, cutting towards -Z on the outside.
        var outline = LatheInsert.Outline(tool, r);
        var nose = Path2.FromPoints(Enumerable.Range(0, 48).Select(i => Point2.FromAngle(2 * Math.PI * i / 48, Math.Max(r, 0.01))), true);
        var tipX = -r;
        if (outline != null)
        {
            var pts = outline.Flatten(0.01);
            PartBelow(pts.Min(p => p.X) - size * 0.3, pts.Max(p => p.X) + size * 0.2, tipX);
            shapes.Add((outline, Insert, InsertPen));
            notes.Add(F("Insert {0} (corner angle {1}°) in a holder with approach angle {2}°.", tool.InsertShape,
                N(LatheInsert.CornerAngle(tool.InsertShape)), N(tool.ApproachAngle)));
            var plunge = LatheInsert.MaxPlungeAngle(tool);
            notes.Add(plunge > 0
                ? F("Cutting towards the chuck it goes down a contour at most {0}° steep.", N(plunge))
                : T("Approach angle and corner angle leave no room: the insert cannot cut towards the chuck."));
        }
        else
        {
            PartBelow(-size * 0.6, size * 0.6, tipX);
            notes.Add(tool.InsertShape == InsertShape.Round
                ? F("Round insert, diameter {0}.", N(tool.Diameter))
                : T("No insert shape: only the nose radius counts."));
        }
        shapes.Add((nose, null, NosePen));
        notes.Add(F("Nose radius {0} (Diameter {1}).", N(r), N(tool.Diameter)));
        feed = new Point2(-1, 0);
    }

    private static void MillingTool(ToolDefinition tool, double r, List<(Path2, IBrush?, Pen)> shapes, List<string> notes)
    {
        if (r <= 0) return;
        var flute = tool.FluteLength > 0 ? tool.FluteLength : 3 * r;
        var shank = tool.ShankDiameter > 0 ? tool.ShankDiameter / 2 : r;
        var length = Math.Max(tool.Length, flute + 2 * r);
        List<Point2> cutter;
        switch (tool.ToolProfile)
        {
            case ToolProfile.BallNose:
                cutter = [.. Enumerable.Range(0, 17).Select(i => Point2.FromAngle(Math.PI + Math.PI * i / 16, r) + new Point2(0, r))];
                break;
            case ToolProfile.VCutter when tool.VeeAngle is > 0 and < 180:
            {
                var rise = r / Math.Tan(tool.VeeAngle / 2 * Math.PI / 180);
                cutter = [new(-r, rise), new(0, 0), new(r, rise)];
                flute = Math.Max(flute, rise);
                notes.Add(F("V-bit, {0}° included angle.", N(tool.VeeAngle)));
                break;
            }
            case ToolProfile.Drill:
            {
                var rise = r / Math.Tan(Math.PI * 59 / 180);
                cutter = [new(-r, rise), new(0, 0), new(r, rise)];
                break;
            }
            default:
                cutter = [new(-r, 0), new(r, 0)];
                break;
        }
        var outline = new List<Point2>(cutter) { new(r, flute), new(shank, flute), new(shank, length), new(-shank, length), new(-shank, flute), new(-r, flute) };
        shapes.Add((Path2.FromPoints(outline, true), Insert, InsertPen));
        notes.Add(F("{0}, diameter {1}, flute length {2}.", T(tool.ToolProfile.ToString()), N(tool.Diameter), N(flute)));
    }
}
