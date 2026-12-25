using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using BamCam.Core.Cam;
using BamCam.Core.Simulation;
using System.Runtime.InteropServices;

namespace BamCam.App.Controls;

/// <summary>
/// Shaded 3D view of a <see cref="HeightField"/> (software rendered with a depth buffer).
/// Left drag rotates, right or middle drag pans, the wheel zooms, a double click resets the view. Material above the
/// target height (rest material) is yellow to red, material cut below it magenta.
/// </summary>
public sealed class SimulationView : Control
{
    private HeightField? _field;
    private double _yaw = -Math.PI / 6, _pitch = Math.PI / 4, _zoom = 1;
    private Vector _pan;
    private Point _dragStart;
    private (double Yaw, double Pitch, Vector Pan) _dragFrom;
    private bool _rotating, _panning;
    private WriteableBitmap? _bitmap;
    private WriteableBitmap? _quickBitmap;
    private double _renderScale = 1; // pixels drawn per pixel of the view (0.5 while it moves)

    public SimulationView()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    /// <summary>Material left above the target that is shown as rest material.</summary>
    public double Tolerance { get; set; } = 0.05;

    /// <summary>Tool tip position and the tool, drawn as its outline with the shape it cuts with (null = none).</summary>
    public (Core.Geometry.Point3 Tip, SimTool Tool)? Tool { get; set; }

    /// <summary>The clamps, drawn see-through over the material, each in its colour.</summary>
    public IReadOnlyList<(MillingSimulation.ClampBlock Block, Color Colour)> Clamps { get; set; } = [];

    /// <summary>The tool cuts from below (a back face operation, the part turned over): drawn pointing up.</summary>
    public bool ToolFromBelow { get; set; }

    public HeightField? Field
    {
        get => _field;
        set
        {
            var reset = _field == null || value == null || value.Nx != _field.Nx || value.Ny != _field.Ny;
            _field = value;
            if (value != null) _turned = null;
            if (reset) ResetView();
            InvalidateVisual();
        }
    }

    /// <summary>A turned part: triangles in drawing coordinates (nine floats each) inside a box that sets the view.</summary>
    public sealed record TurnedModel(float[] Triangles, Core.Geometry.Point3 Min, Core.Geometry.Point3 Max)
    {
        /// <summary>The surface each triangle belongs to (with <see cref="Inside"/>); <see cref="NoTest"/>: drawn whole.</summary>
        public int[]? Owners { get; init; }

        /// <summary>A triangle far from where the others cut: drawn without asking <see cref="Inside"/>.</summary>
        public const int NoTest = int.MinValue;

        /// <summary>
        /// Whether a point (x, y, z) on the surface given lies in all the other surfaces: only those points are drawn (the
        /// workpiece on a rotary axis with indexed cuts: the cylinder and the cut surfaces of each index angle).
        /// </summary>
        public Func<double, double, double, int, bool>? Inside { get; init; }
    }

    private TurnedModel? _turned;

    /// <summary>The turned part, shown instead of the height field (null = none).</summary>
    public TurnedModel? Turned
    {
        get => _turned;
        set
        {
            var reset = _turned == null || value == null || _turned.Min != value.Min || _turned.Max != value.Max;
            _turned = value;
            if (value != null) _field = null;
            if (reset) ResetView();
            InvalidateVisual();
        }
    }

    /// <summary>The rotary axis at a move: its angle in degrees and the tool tip in the machine frame on the axis.</summary>
    public sealed record RotaryState(double Angle, Core.Geometry.Point3? Tip);

    /// <summary>
    /// A workpiece on a rotary axis (issue 54): the height field holds its radius per angle and position along the axis
    /// (see <see cref="RotarySimulation"/>) and is shown as a cylinder turned to the angle, the tool upright above it
    /// (null = a block).
    /// </summary>
    public RotaryState? Rotary { get; set; }

    /// <summary>
    /// The axis of rotation lies along X (Y is the wrapped axis): the workpiece is shown in the machine frame, its
    /// across and along directions swapped.
    /// </summary>
    public bool RotaryAlongX { get; set; }

    // Moving the view or playing renders a coarse grid at half the pixels at once; once it rests, the full grid at all
    // pixels follows.
    private const int QuickNodes = 250, FineNodes = 1500;
    private bool _fine;
    private DispatcherTimer? _fineTimer;

    /// <summary>Always the full grid at all pixels: a recording (demo mode) draws every frame itself, and would else
    /// only ever get the coarse picture.</summary>
    public static bool AlwaysFine { get; set; }

    private void FineLater()
    {
        _fineTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) =>
        {
            _fineTimer!.Stop();
            _fine = true;
            InvalidateVisual();
        });
        _fineTimer.Stop();
        _fineTimer.Start();
    }

    /// <summary>The outline of the turning tool, as lines in drawing coordinates (with <see cref="Turned"/>).</summary>
    public List<(Core.Geometry.Point3 From, Core.Geometry.Point3 To)>? TurnedTool { get; set; }

    /// <summary>Diagnostics: looks at the stock from below (the underside a back face operation cut).</summary>
    public void ViewFromBelow()
    {
        _pitch = 3 * Math.PI / 4;
        InvalidateVisual();
    }

    public void ResetView()
    {
        _yaw = -Math.PI / 6;
        _pitch = Math.PI / 4;
        _zoom = 1;
        _pan = default;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Focus();
        var p = e.GetCurrentPoint(this);
        if (e.ClickCount == 2)
        {
            ResetView();
            return;
        }
        _dragStart = p.Position;
        _dragFrom = (_yaw, _pitch, _pan);
        _rotating = p.Properties.IsLeftButtonPressed;
        _panning = p.Properties.IsRightButtonPressed || p.Properties.IsMiddleButtonPressed;
        e.Pointer.Capture(this);
    }

    /// <summary>Turns the view as dragging with the left button over these pixels does (recorded tutorials).</summary>
    public void RotateByDrag(double dx, double dy)
    {
        _yaw += (Math.Sin(_pitch) < 0 ? -1 : 1) * dx * 0.01;
        _pitch -= dy * 0.01;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var d = e.GetPosition(this) - _dragStart;
        if (_rotating)
        {
            // Turning about Z: the side facing the viewer follows the mouse (dragged to the right it goes to the right),
            // as when the object is turned by hand; before it went the other way, as if the camera were moved. Seen
            // upside down (Z pointing down on the screen), turning about Z runs the other way, so that it still follows.
            var yawSign = Math.Sin(_dragFrom.Pitch) < 0 ? -1 : 1;
            _yaw = _dragFrom.Yaw + yawSign * d.X * 0.01;
            var pitch = _dragFrom.Pitch - d.Y * 0.01;
            if (_turned != null || Rotary != null)
                // A turned or wrapped part is a closed body: it tilts all round, without a stop.
                _pitch = Math.IEEERemainder(pitch, 2 * Math.PI);
            else
            {
                // A block from above down to below (the underside of a part cut from both sides, back face).
                _pitch = Math.Clamp(pitch, 0, Math.PI);
                // At the stop the drag starts afresh, so that moving back tilts at once.
                if (_pitch != pitch) RestartDrag(e.GetPosition(this));
            }
            InvalidateVisual();
        }
        else if (_panning)
        {
            _pan = _dragFrom.Pan + d;
            InvalidateVisual();
        }
    }

    private void RestartDrag(Point at)
    {
        _dragStart = at;
        _dragFrom = (_yaw, _pitch, _pan);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _rotating = _panning = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        _zoom = Math.Clamp(_zoom * (e.Delta.Y > 0 ? 1.2 : 1 / 1.2), 0.1, 50);
        InvalidateVisual();
    }


    public override void Render(DrawingContext context)
    {
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(46, 48, 58)), new Rect(Bounds.Size));
        var w = (int)Bounds.Width;
        var h = (int)Bounds.Height;
        if ((_field == null && _turned == null) || w < 2 || h < 2) return;
        int[] pixels;
        List<(Point, Point)> toolLines;
        var fine = _fine;
        _fine = false;
        // While the view moves or the simulation plays: half the pixels each way, drawn larger; once it rests, the full
        // picture follows.
        var quick = !fine && !AlwaysFine && _turned == null;
        _renderScale = quick ? 0.5 : 1;
        var (rw, rh) = quick ? (Math.Max(2, w / 2), Math.Max(2, h / 2)) : (w, h);
        ref var bitmap = ref quick ? ref _quickBitmap : ref _bitmap;
        if (bitmap == null || bitmap.PixelSize.Width != rw || bitmap.PixelSize.Height != rh)
        {
            bitmap?.Dispose();
            bitmap = new WriteableBitmap(new PixelSize(rw, rh), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        }
        try
        {
            if (_turned is { } turned) (pixels, toolLines) = DrawTurned(turned, w, h);
            else
            {
                var nodes = quick ? QuickNodes : FineNodes;
                if (Rotary is { } rotary)
                    (pixels, toolLines) = DrawTurned(CachedRotaryModel(_field!, rotary, nodes), rw, rh, RotaryTool(rotary));
                else if (quick)
                    (pixels, toolLines) = Draw(_field!, rw, rh, nodes);
                else
                {
                    // At rest: twice the pixels each way, then each 2 x 2 averaged. Fine grooves (an engraving) a few
                    // pixels apart then show their mean brightness instead of stripes of top and wall.
                    _renderScale = 2;
                    var (big, lines) = Draw(_field!, rw * 2, rh * 2, nodes);
                    _renderScale = 1;
                    pixels = HalfSize(big, rw, rh);
                    toolLines = lines.Select(l => (l.Item1 / 2, l.Item2 / 2)).ToList();
                }
                if (quick) FineLater();
            }
        }
        catch (Exception ex)
        {
            // A drawing error must never close BamCam: show it instead.
            context.DrawText(new FormattedText(ex.Message, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                Typeface.Default, 12, Brushes.OrangeRed), new Point(10, 10));
            return;
        }
        using (var buffer = bitmap.Lock())
            for (var y = 0; y < rh; y++)
                Marshal.Copy(pixels, y * rw, buffer.Address + y * buffer.RowBytes, rw);
        context.DrawImage(bitmap, new Rect(0, 0, w, h));
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0, 220, 255)), 1.5);
        var up = (double)w / rw;
        foreach (var (a, b) in toolLines) context.DrawLine(pen, a * up, b * up);
        DrawTriad(context);
    }

    private static readonly (double X, double Y, double Z, string Label, IBrush Brush)[] TriadAxes =
    [
        (1, 0, 0, "X", Brushes.Red),
        (0, 1, 0, "Y", Brushes.Lime),
        (0, 0, 1, "Z", Brushes.DodgerBlue),
    ];

    /// <summary>X, Y and Z in the lower left corner, turning with the view (as in the drawing).</summary>
    private void DrawTriad(DrawingContext dc)
    {
        const double length = 34, margin = 56;
        var c = new Point(margin, Bounds.Height - margin);
        double cy = Math.Cos(_yaw), sy = Math.Sin(_yaw), cp = Math.Cos(_pitch), sp = Math.Sin(_pitch);
        (Point Tip, double Depth) Tip((double X, double Y, double Z, string, IBrush) a)
        {
            var ry = sy * a.X + cy * a.Y;
            return (new Point(c.X + (cy * a.X - sy * a.Y) * length, c.Y - (ry * cp + a.Z * sp) * length), -ry * sp + a.Z * cp);
        }
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), null, c, length + 14, length + 14);
        // Axes pointing away from the viewer first, so that the nearer ones are drawn over them.
        foreach (var axis in TriadAxes.OrderBy(a => Tip(a).Depth))
        {
            var (tip, depth) = Tip(axis);
            var pen = new Pen(axis.Brush, 2);
            var along = tip - c;
            var l = Math.Sqrt(along.X * along.X + along.Y * along.Y);
            if (l > 4)
            {
                dc.DrawLine(pen, c, tip);
                var u = along / l;
                var n = new Vector(-u.Y, u.X);
                var head = new StreamGeometry();
                using (var ctx = head.Open())
                {
                    ctx.BeginFigure(tip + u * 2, true);
                    ctx.LineTo(tip - u * 7 + n * 4);
                    ctx.LineTo(tip - u * 7 - n * 4);
                    ctx.EndFigure(true);
                }
                dc.DrawGeometry(axis.Brush, null, head);
            }
            else
                // Pointing straight at the viewer or away: a dot, filled when towards the viewer.
                dc.DrawEllipse(depth > 0 ? axis.Brush : null, pen, c, 4, 4);
            var text = new FormattedText(axis.Label, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(Typeface.Default.FontFamily, FontStyle.Normal, FontWeight.Bold), 12, axis.Brush);
            var at = l > 4 ? tip + along / l * 9 : c + new Vector(7, -7);
            dc.DrawText(text, new Point(at.X - text.Width / 2, at.Y - text.Height / 2));
        }
        dc.DrawEllipse(Brushes.Gray, null, c, 3, 3);
    }

    /// <summary>A light face can be brighter than its colour: held at 255 (full red ran over and showed nearly black).</summary>
    public static int Argb(int r, int g, int b) =>
        unchecked((int)0xFF000000) | (Math.Clamp(r, 0, 255) << 16) | (Math.Clamp(g, 0, 255) << 8) | Math.Clamp(b, 0, 255);

    /// <summary>
    /// Renders the height field into BGRA pixels with a depth buffer (own rasteriser: robust for any view, also
    /// with very large or degenerate triangles), and returns the outline of the tool as screen lines.
    /// </summary>
    private (int[] Pixels, List<(Point, Point)> ToolLines) Draw(HeightField f, int width, int height, int maxNodes)
    {
        // Display grid: at most about maxNodes x maxNodes nodes; each node shows the lowest cell of its block, so that
        // narrow grooves stay visible. The heights may change meanwhile (simulation thread): copied once here.
        // Not finer than the pixels the longer side of the stock covers: with several cells to a pixel, each pixel showed
        // whichever little triangle it hit, a flat top or a steep groove wall, and close grooves (a photo engraving)
        // turned into dots. Zoomed in, the grid gets finer again.
        var pixelsAcross = _zoom * 0.8 * Math.Min(width, height);
        maxNodes = Math.Min(maxNodes, Math.Max(16, (int)Math.Ceiling(pixelsAcross)));
        var step =Math.Max(1, (int)Math.Ceiling(Math.Max(f.Nx, f.Ny) / (double)maxNodes));
        var nx = (f.Nx - 1) / step + 1;
        var ny = (f.Ny - 1) / step + 1;
        var z = new float[nx * ny];
        var target = new float[nx * ny];
        // The underside likewise, with the highest cell of each block (grooves cut from below stay visible).
        var under = new float[nx * ny];
        var targetUnder = new float[nx * ny];
        var cutBelow = false;
        for (var j = 0; j < ny; j++)
        for (var i = 0; i < nx; i++)
        {
            var low = float.MaxValue;
            var tgt = float.NaN;
            var high = float.MinValue;
            var tgtUnder = float.NaN;
            for (var bj = j * step; bj < Math.Min(f.Ny, (j + 1) * step); bj++)
            for (var bi = i * step; bi < Math.Min(f.Nx, (i + 1) * step); bi++)
            {
                var k = bj * f.Nx + bi;
                var v = f.Z[k];
                if (v < low) low = v;
                if (!float.IsNaN(f.Target[k]) && (float.IsNaN(tgt) || f.Target[k] < tgt)) tgt = f.Target[k];
                if (f.Low[k] > high) high = f.Low[k];
                if (!float.IsNaN(f.TargetLow[k]) && (float.IsNaN(tgtUnder) || f.TargetLow[k] > tgtUnder)) tgtUnder = f.TargetLow[k];
            }
            var top = float.IsFinite(low) ? low : (float)f.Top;
            z[j * nx + i] = top;
            target[j * nx + i] = tgt;
            var bottom = float.IsFinite(high) ? Math.Min(high, top) : (float)f.Bottom;
            under[j * nx + i] = bottom;
            targetUnder[j * nx + i] = tgtUnder;
            if (bottom > f.Bottom + 1e-4) cutBelow = true;
        }
        if (cutBelow) HeightField.EndWallsAtUnderside(z, under, nx, ny);

        // Orthographic camera: yaw about Z, then tilt by pitch (0 = from above).
        double cy = Math.Cos(_yaw), sy = Math.Sin(_yaw), cp = Math.Cos(_pitch), sp = Math.Sin(_pitch);
        var cell = f.Cell * step;
        double sizeX = (nx - 1) * cell, sizeY = (ny - 1) * cell, midZ = (f.Top + f.Bottom) / 2;
        var scale = _zoom * 0.8 * Math.Min(width, height) / Math.Max(Math.Max(sizeX, sizeY), 1e-6);
        (double X, double Y, double Depth) Project(double x, double y, double zz)
        {
            x -= sizeX / 2;
            y -= sizeY / 2;
            zz -= midZ;
            var rx = cy * x - sy * y;
            var ry = sy * x + cy * y;
            var up = ry * cp + zz * sp;
            var depth = -ry * sp + zz * cp;
            return (width / 2.0 + _pan.X * _renderScale + rx * scale, height / 2.0 + _pan.Y * _renderScale - up * scale, depth);
        }
        // Two lights. One from straight above the stock (below it when the view looks at the underside): slopes are the
        // darker the steeper they are, so the walls of V grooves show dark, as on the real piece, and an engraving shows
        // its picture. A weaker one from the viewer, a little from the upper left (world coordinates of the view axes),
        // so that walls and the sides of the stock stay visible.
        (double X, double Y, double Z) toViewer = (-sy * sp, -cy * sp, cp), up = (sy * cp, cy * cp, sp), right = (cy, -sy, 0);
        var above = cp >= 0 ? 1.0 : -1.0;
        var light = Normalize(0.8 * toViewer.X + 0.4 * up.X - 0.3 * right.X, 0.8 * toViewer.Y + 0.4 * up.Y - 0.3 * right.Y,
            0.8 * toViewer.Z + 0.4 * up.Z - 0.3 * right.Z);

        var pixels = new int[width * height];
        Array.Fill(pixels, Argb(46, 48, 58));
        var depthBuffer = new float[width * height];
        Array.Fill(depthBuffer, float.NegativeInfinity);

        void Triangle((double X, double Y, double Depth) p0, (double X, double Y, double Depth) p1, (double X, double Y, double Depth) p2, int color) =>
            Raster(pixels, depthBuffer, width, height, p0, p1, p2, color);

        var projected = new (double X, double Y, double Depth)[nx * ny];
        for (var j = 0; j < ny; j++)
        for (var i = 0; i < nx; i++)
            projected[j * nx + i] = Project(i * cell, j * cell, z[j * nx + i]);

        // Cavities (grooves, engravings) darker, as shadows: lit almost from the viewer they would hardly show.
        var shadow = Cavities(z, nx, ny, cell, MillimetersPerUnit);

        int Shade(double nx_, double ny_, double nz, (int R, int G, int B) baseColor, double dim = 0)
        {
            var n = Normalize(nx_, ny_, nz);
            // From above squared: a slope of 60° (the wall of a 60° V-bit groove) gets a quarter of the light of a flat face.
            var fromAbove = Math.Max(0, n.Z * above);
            var fromViewer = Math.Max(0, n.X * light.X + n.Y * light.Y + n.Z * light.Z);
            var lambert = (0.25 + 0.4 * fromAbove * fromAbove + 0.45 * fromViewer) * (1 - CavityShade * dim);
            return Argb((int)(baseColor.R * lambert), (int)(baseColor.G * lambert), (int)(baseColor.B * lambert));
        }

        var projectedUnder = new (double X, double Y, double Depth)[nx * ny];
        for (var j = 0; j < ny; j++)
        for (var i = 0; i < nx; i++)
            projectedUnder[j * nx + i] = Project(i * cell, j * cell, under[j * nx + i]);

        for (var j = 0; j + 1 < ny; j++)
        for (var i = 0; i + 1 < nx; i++)
        {
            int a = j * nx + i, b = a + 1, c = a + nx, d = c + 1;
            // Cut through to the underside (a plasma kerf, a cut-out profile, a part cut free from both sides): no
            // material, the background shows.
            const float Through = 1e-4f;
            if (z[a] <= under[a] + Through && z[b] <= under[b] + Through && z[c] <= under[c] + Through && z[d] <= under[d] + Through) continue;
            var dzdx = (z[b] + z[d] - z[a] - z[c]) / (2 * cell);
            var dzdy = (z[c] + z[d] - z[a] - z[b]) / (2 * cell);
            var color = Shade(-dzdx, -dzdy, 1, ColorOf(HeightField.Deviation(z, target, false, a, b, c, d), f),
                shadow == null ? 0 : (shadow[a] + shadow[b] + shadow[c] + shadow[d]) / 4);
            Triangle(projected[a], projected[b], projected[d], color);
            Triangle(projected[a], projected[d], projected[c], color);
            // The underside, seen from below (only when the view is turned under the stock, or through a hole).
            if (!cutBelow && cp >= 0) continue;
            var udx = (under[b] + under[d] - under[a] - under[c]) / (2 * cell);
            var udy = (under[c] + under[d] - under[a] - under[b]) / (2 * cell);
            // Material left below the underside target (cut from below) counts like rest material on top.
            var underColor = Shade(udx, udy, -1, ColorOf(HeightField.Deviation(under, targetUnder, true, a, b, c, d), f));
            Triangle(projectedUnder[a], projectedUnder[b], projectedUnder[d], underColor);
            Triangle(projectedUnder[a], projectedUnder[d], projectedUnder[c], underColor);
        }
        // Sides of the stock block from the top down to the underside.
        void Side(int from, int to, double x0, double y0, double x1, double y1, double nxs, double nys)
        {
            var bottom0 = projectedUnder[from];
            var bottom1 = projectedUnder[to];
            var color = Shade(nxs, nys, 0, (150, 140, 120));
            Triangle(projected[from], projected[to], bottom1, color);
            Triangle(projected[from], bottom1, bottom0, color);
        }
        for (var i = 0; i + 1 < nx; i++)
        {
            Side(i, i + 1, i * cell, 0, (i + 1) * cell, 0, 0, -1);
            Side((ny - 1) * nx + i, (ny - 1) * nx + i + 1, i * cell, sizeY, (i + 1) * cell, sizeY, 0, 1);
        }
        for (var j = 0; j + 1 < ny; j++)
        {
            Side(j * nx, (j + 1) * nx, 0, j * cell, 0, (j + 1) * cell, -1, 0);
            Side(j * nx + nx - 1, (j + 1) * nx + nx - 1, sizeX, j * cell, sizeX, (j + 1) * cell, 1, 0);
        }

        DrawClamps(pixels, depthBuffer, width, height, light, (x, y, zz) => Project(x - f.X0 - f.Cell / 2, y - f.Y0 - f.Cell / 2, zz));

        var lines = new List<(Point, Point)>();
        if (Tool is { } tool)
        {
            var (tip, simTool) = tool;
            Point Screen(double dx, double dy, double zz)
            {
                var q = Project(tip.X - f.X0 - f.Cell / 2 + dx, tip.Y - f.Y0 - f.Cell / 2 + dy, zz);
                return new Point(q.X, q.Y);
            }
            var flip = ToolFromBelow ? -1 : 1;
            lines.AddRange(ToolOutline(simTool, Math.Max(4 * simTool.Radius, (f.Top - f.Bottom) * 1.5), (cy, -sy))
                .Select(l => (Screen(l.From.X, l.From.Y, tip.Z + flip * l.From.Z), Screen(l.To.X, l.To.Y, tip.Z + flip * l.To.Z))));
            lines.RemoveAll(l => !double.IsFinite(l.Item1.X + l.Item1.Y + l.Item2.X + l.Item2.Y));
        }
        return (pixels, lines);
    }

    /// <summary>The nearest faces of the clamps, mixed half and half with what lies behind them.</summary>
    private void DrawClamps(int[] pixels, float[] depthBuffer, int width, int height, (double X, double Y, double Z) light,
        Func<double, double, double, (double X, double Y, double Depth)> project)
    {
        if (Clamps.Count == 0) return;
        var faces = new int[pixels.Length]; // 0: no clamp there
        var depths = (float[])depthBuffer.Clone();
        foreach (var (block, colour) in Clamps)
        {
            int Shade(double x, double y, double z)
            {
                var n = Normalize(x, y, z);
                var lit = 0.45 + 0.6 * Math.Abs(n.X * light.X + n.Y * light.Y + n.Z * light.Z);
                return Argb((int)(colour.R * lit), (int)(colour.G * lit), (int)(colour.B * lit));
            }
            void Face(Core.Geometry.Point2 a, double za, Core.Geometry.Point2 b, double zb, Core.Geometry.Point2 c, double zc, int shade) =>
                Raster(faces, depths, width, height, project(a.X, a.Y, za), project(b.X, b.Y, zb), project(c.X, c.Y, zc), shade);
            var flat = Shade(0, 0, 1);
            foreach (var (a, b, c) in Core.Cad.SurfaceBuilder.Triangulate(Core.Geometry.Path2.FromPoints(block.Outline, true), []))
            {
                Face(a, block.Top, b, block.Top, c, block.Top, flat);
                Face(a, block.Bottom, b, block.Bottom, c, block.Bottom, flat);
            }
            for (var i = 0; i < block.Outline.Count; i++)
            {
                var (a, b) = (block.Outline[i], block.Outline[(i + 1) % block.Outline.Count]);
                var wall = Shade(b.Y - a.Y, a.X - b.X, 0);
                Face(a, block.Bottom, b, block.Bottom, b, block.Top, wall);
                Face(a, block.Bottom, b, block.Top, a, block.Top, wall);
            }
        }
        for (var i = 0; i < pixels.Length; i++)
        {
            if (faces[i] == 0) continue;
            int p = pixels[i], q = faces[i];
            pixels[i] = Argb((((p >> 16) & 0xFF) + ((q >> 16) & 0xFF)) / 2, (((p >> 8) & 0xFF) + ((q >> 8) & 0xFF)) / 2, ((p & 0xFF) + (q & 0xFF)) / 2);
        }
    }

    /// <summary>A picture of 2w x 2h pixels at w x h, each pixel the mean of its 2 x 2 (opaque BGRA).</summary>
    private static int[] HalfSize(int[] big, int w, int h)
    {
        var result = new int[w * h];
        var bw = w * 2;
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                int r = 0, g = 0, b = 0;
                var k = 2 * y * bw + 2 * x;
                foreach (var p in (ReadOnlySpan<int>)[big[k], big[k + 1], big[k + bw], big[k + bw + 1]])
                {
                    r += (p >> 16) & 0xFF;
                    g += (p >> 8) & 0xFF;
                    b += p & 0xFF;
                }
                result[y * w + x] = Argb(r / 4, g / 4, b / 4);
            }
        });
        return result;
    }

    /// <summary>Drawing units per millimetre is 1 / this: the size of the surroundings a cavity is measured against.</summary>
    public double MillimetersPerUnit { get; set; } = 1;

    // How far round a node its surroundings reach, how deep below their mean a node is fully in shadow (both in mm), and
    // how much darker it then is.
    private const double CavityRadius = 1.5, CavityDepth = 0.8, CavityShade = 0.4;

    /// <summary>
    /// How much each node lies in a cavity, 0 … 1: how far it is below the mean height of the square round it (about
    /// <see cref="CavityRadius"/> each way). Grooves and engravings show dark, like shadows; a large flat floor does not
    /// (only near its walls a little). Null when a node is wider than the surroundings.
    /// </summary>
    private static float[]? Cavities(float[] z, int nx, int ny, double cell, double mmPerUnit)
    {
        var unitsPerMm = 1 / Math.Max(mmPerUnit, 1e-9);
        var r = (int)Math.Round(CavityRadius * unitsPerMm / cell);
        if (r < 1) return null;
        // Summed heights: the mean of any rectangle in four lookups.
        var sum = new double[(nx + 1) * (ny + 1)];
        for (var j = 0; j < ny; j++)
        {
            double row = 0;
            for (var i = 0; i < nx; i++)
            {
                row += z[j * nx + i];
                sum[(j + 1) * (nx + 1) + i + 1] = sum[j * (nx + 1) + i + 1] + row;
            }
        }
        var depth = CavityDepth * unitsPerMm;
        var result = new float[nx * ny];
        Parallel.For(0, ny, j =>
        {
            int j0 = Math.Max(0, j - r), j1 = Math.Min(ny, j + r + 1);
            for (var i = 0; i < nx; i++)
            {
                int i0 = Math.Max(0, i - r), i1 = Math.Min(nx, i + r + 1);
                var total = sum[j1 * (nx + 1) + i1] - sum[j0 * (nx + 1) + i1] - sum[j1 * (nx + 1) + i0] + sum[j0 * (nx + 1) + i0];
                var mean = total / ((i1 - i0) * (j1 - j0));
                result[j * nx + i] = (float)Math.Clamp((mean - z[j * nx + i]) / depth, 0, 1);
            }
        });
        return result;
    }

    /// <summary>
    /// Flat shaded triangle into the pixels; the nearer surface (larger depth) wins. With <paramref name="inside"/> only
    /// the pixels whose point (between the corners <paramref name="a"/>, <paramref name="b"/>, <paramref name="c"/>) it keeps,
    /// asked once the pixel is nearer.
    /// </summary>
    private static void Raster(int[] pixels, float[] depthBuffer, int width, int height,
        (double X, double Y, double Depth) p0, (double X, double Y, double Depth) p1, (double X, double Y, double Depth) p2, int color,
        Func<double, double, double, int, bool>? inside = null, int owner = 0, (double X, double Y, double Z) a = default,
        (double X, double Y, double Z) b = default, (double X, double Y, double Z) c = default)
    {
        if (!double.IsFinite(p0.X + p0.Y + p1.X + p1.Y + p2.X + p2.Y + p0.Depth + p1.Depth + p2.Depth)) return;
        var area = (p1.X - p0.X) * (p2.Y - p0.Y) - (p1.Y - p0.Y) * (p2.X - p0.X);
        if (Math.Abs(area) < 1e-12) return;
        var minX = (int)Math.Max(0, Math.Floor(Math.Min(p0.X, Math.Min(p1.X, p2.X))));
        var maxX = (int)Math.Min(width - 1, Math.Ceiling(Math.Max(p0.X, Math.Max(p1.X, p2.X))));
        var minY = (int)Math.Max(0, Math.Floor(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y))));
        var maxY = (int)Math.Min(height - 1, Math.Ceiling(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));
        if (minX > maxX || minY > maxY) return;
        var inv = 1 / area;
        for (var y = minY; y <= maxY; y++)
        {
            var py = y + 0.5;
            for (var x = minX; x <= maxX; x++)
            {
                var px = x + 0.5;
                var w0 = ((p1.X - px) * (p2.Y - py) - (p1.Y - py) * (p2.X - px)) * inv;
                var w1 = ((p2.X - px) * (p0.Y - py) - (p2.Y - py) * (p0.X - px)) * inv;
                var w2 = 1 - w0 - w1;
                if (w0 < -1e-9 || w1 < -1e-9 || w2 < -1e-9) continue;
                var d = (float)(w0 * p0.Depth + w1 * p1.Depth + w2 * p2.Depth);
                var idx = y * width + x;
                if (d <= depthBuffer[idx]) continue;
                if (inside != null && !inside(w0 * a.X + w1 * b.X + w2 * c.X, w0 * a.Y + w1 * b.Y + w2 * c.Y, w0 * a.Z + w1 * b.Z + w2 * c.Z, owner))
                    continue;
                depthBuffer[idx] = d;
                pixels[idx] = color;
            }
        }
    }

    /// <summary>
    /// Renders a turned part (triangles in drawing coordinates) with the same camera as the height field, and the
    /// outline of the turning tool as screen lines.
    /// </summary>
    private (int[] Pixels, List<(Point, Point)> ToolLines) DrawTurned(TurnedModel model, int width, int height,
        List<(Core.Geometry.Point3 From, Core.Geometry.Point3 To)>? toolLines = null)
    {
        double cy = Math.Cos(_yaw), sy = Math.Sin(_yaw), cp = Math.Cos(_pitch), sp = Math.Sin(_pitch);
        double midX = (model.Min.X + model.Max.X) / 2, midY = (model.Min.Y + model.Max.Y) / 2, midZ = (model.Min.Z + model.Max.Z) / 2;
        var size = Math.Max(Math.Max(model.Max.X - model.Min.X, model.Max.Y - model.Min.Y), model.Max.Z - model.Min.Z);
        var scale = _zoom * 0.8 * Math.Min(width, height) / Math.Max(size, 1e-6);
        (double X, double Y, double Depth) Project(double x, double y, double zz)
        {
            x -= midX;
            y -= midY;
            zz -= midZ;
            var rx = cy * x - sy * y;
            var ry = sy * x + cy * y;
            var up = ry * cp + zz * sp;
            var depth = -ry * sp + zz * cp;
            return (width / 2.0 + _pan.X * _renderScale + rx * scale, height / 2.0 + _pan.Y * _renderScale - up * scale, depth);
        }
        (double X, double Y, double Z) toViewer = (-sy * sp, -cy * sp, cp), upV = (sy * cp, cy * cp, sp), right = (cy, -sy, 0);
        var light = Normalize(0.8 * toViewer.X + 0.4 * upV.X - 0.3 * right.X, 0.8 * toViewer.Y + 0.4 * upV.Y - 0.3 * right.Y,
            0.8 * toViewer.Z + 0.4 * upV.Z - 0.3 * right.Z);

        var pixels = new int[width * height];
        Array.Fill(pixels, Argb(46, 48, 58));
        var depthBuffer = new float[width * height];
        Array.Fill(depthBuffer, float.NegativeInfinity);

        var t = model.Triangles;
        for (var i = 0; i + 8 < t.Length; i += 9)
        {
            double ax = t[i], ay = t[i + 1], az = t[i + 2], bx = t[i + 3], by = t[i + 4], bz = t[i + 5], qx = t[i + 6], qy = t[i + 7], qz = t[i + 8];
            // Normal, turned towards the viewer (both sides of a triangle are lit alike).
            double ux = bx - ax, uy = by - ay, uz = bz - az, vx = qx - ax, vy = qy - ay, vz = qz - az;
            var n = Normalize(uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx);
            if (n.X * toViewer.X + n.Y * toViewer.Y + n.Z * toViewer.Z < 0) n = (-n.X, -n.Y, -n.Z);
            var lambert = 0.35 + 0.65 * Math.Max(0, n.X * light.X + n.Y * light.Y + n.Z * light.Z);
            var color = Argb((int)(205 * lambert), (int)(200 * lambert), (int)(190 * lambert));
            if (model.Inside is { } inside && model.Owners is { } owners && owners[i / 9] != TurnedModel.NoTest)
                Raster(pixels, depthBuffer, width, height, Project(ax, ay, az), Project(bx, by, bz), Project(qx, qy, qz), color,
                    inside, owners[i / 9], (ax, ay, az), (bx, by, bz), (qx, qy, qz));
            else Raster(pixels, depthBuffer, width, height, Project(ax, ay, az), Project(bx, by, bz), Project(qx, qy, qz), color);
        }

        var lines = new List<(Point, Point)>();
        if ((toolLines ?? TurnedTool) is { } tool)
            foreach (var (a, b) in tool)
            {
                var pa = Project(a.X, a.Y, a.Z);
                var pb = Project(b.X, b.Y, b.Z);
                if (double.IsFinite(pa.X + pa.Y + pb.X + pb.Y)) lines.Add((new Point(pa.X, pa.Y), new Point(pb.X, pb.Y)));
            }
        return (pixels, lines);
    }

    // The last workpiece made for the view: turning or moving the view draws it again without making it anew.
    private (HeightField Field, int Version, double Angle, int Nodes, bool AlongX, TurnedModel Model)? _rotaryModel;

    private TurnedModel CachedRotaryModel(HeightField f, RotaryState rotary, int nodes)
    {
        if (_rotaryModel is { } c && c.Field == f && c.Version == f.Version && c.Angle == rotary.Angle && c.Nodes == nodes && c.AlongX == RotaryAlongX)
            return c.Model;
        // The version before making it: a move cut meanwhile makes it anew next time.
        var version = f.Version;
        var model = RotaryModel(f, rotary, nodes, RotaryAlongX);
        _rotaryModel = (f, version, rotary.Angle, nodes, RotaryAlongX, model);
        return model;
    }

    /// <summary>
    /// The workpiece on the rotary axis as triangles, turned to the angle of the axis. With indexed cuts: the cylinder
    /// and the cut surface of each index angle, each drawn only where it lies in all the others.
    /// </summary>
    private static TurnedModel RotaryModel(HeightField f, RotaryState rotary, int maxNodes, bool alongX)
    {
        var parts = f.IndexFields.Count == 0
            ? new List<(Core.Model.SurfaceEntity Mesh, int Id)> { (RotarySimulation.Mesh(f, rotary.Angle, maxNodes), -1) }
            : RotarySimulation.Parts(f, rotary.Angle, maxNodes);
        var tris = new float[parts.Sum(p => p.Mesh.Faces.Count) * 3];
        var owners = new int[tris.Length / 9];
        var t = 0;
        // The cylinder away from the indexed cuts is drawn whole, without asking each pixel.
        var near = f.IndexFields.Count == 0 ? null : RotarySimulation.NearCuts(f, rotary.Angle);
        foreach (var (mesh, id) in parts)
            for (var k = 0; k < mesh.Faces.Count; k++, t++)
            {
                var v = mesh.Vertices[mesh.Faces[k]];
                // The machine frame shown: across and along swapped when the axis lies along X.
                (tris[3 * t], tris[3 * t + 1], tris[3 * t + 2]) = alongX ? ((float)v.Y, (float)v.X, (float)v.Z) : ((float)v.X, (float)v.Y, (float)v.Z);
                if (k % 3 == 2)
                    owners[t / 3] = id == -1 && near != null
                        && !near(mesh.Vertices[mesh.Faces[k - 2]], mesh.Vertices[mesh.Faces[k - 1]], v) ? TurnedModel.NoTest : id;
            }
        // The box of the whole cylinder, so that the view does not move while it turns.
        var r = f.Top;
        var (y0, y1) = (f.Y0, f.Y0 + f.Ny * f.Cell);
        var model = alongX
            ? new TurnedModel(tris, new Core.Geometry.Point3(y0, -r, -r), new Core.Geometry.Point3(y1, r, r))
            : new TurnedModel(tris, new Core.Geometry.Point3(-r, y0, -r), new Core.Geometry.Point3(r, y1, r));
        if (f.IndexFields.Count == 0) return model;
        // Thinned meshes lie a little lower than the cells they stand for: that much slack in the test.
        var slack = f.Cell * (0.3 + Math.Ceiling(Math.Max(f.Nx, f.Ny) / (double)maxNodes) / 2);
        var inside = RotarySimulation.InsideTest(f, rotary.Angle, slack);
        return model with { Owners = owners, Inside = alongX ? (x, y, z, id) => inside(y, x, z, id) : inside };
    }

    /// <summary>The tool upright above the workpiece on the rotary axis: its axis and its sides.</summary>
    private List<(Core.Geometry.Point3 From, Core.Geometry.Point3 To)>? RotaryTool(RotaryState rotary)
    {
        if (rotary.Tip is not { } tip || Tool is not { } tool) return null;
        // The tip is across, along, up; the view shows the machine frame.
        if (RotaryAlongX) tip = new Core.Geometry.Point3(tip.Y, tip.X, tip.Z);
        var r = tool.Tool.Radius;
        var length = Math.Max(4 * r, 10);
        var lines = new List<(Core.Geometry.Point3, Core.Geometry.Point3)>();
        foreach (var d in new[] { -r, 0, r })
            lines.Add((new Core.Geometry.Point3(tip.X + d, tip.Y, tip.Z), new Core.Geometry.Point3(tip.X + d, tip.Y, tip.Z + length)));
        for (var k = 0; k < 24; k++)
        {
            double a0 = k * Math.PI / 12, a1 = (k + 1) * Math.PI / 12;
            lines.Add((new Core.Geometry.Point3(tip.X + r * Math.Cos(a0), tip.Y + r * Math.Sin(a0), tip.Z),
                new Core.Geometry.Point3(tip.X + r * Math.Cos(a1), tip.Y + r * Math.Sin(a1), tip.Z)));
        }
        return lines;
    }

    /// <summary>
    /// Lines of a tool around its tip at (0, 0, 0): its profile across the view (ball, corner radius, cone or flat end),
    /// a circle where the cutting part ends, the sides of the shank and a circle at its top. <paramref name="across"/> is
    /// the direction in XY that runs across the screen.
    /// </summary>
    public static List<(Core.Geometry.Point3 From, Core.Geometry.Point3 To)> ToolOutline(SimTool tool, double length, (double X, double Y) across)
    {
        var lines = new List<(Core.Geometry.Point3, Core.Geometry.Point3)>();
        var r = tool.Radius;
        if (tool.Profile == ToolProfile.Laser)
        {
            // A beam: the spot at the tip, focused from a lens above it, with the axis of the beam.
            var lens = Math.Max(4 * r, length / 12);
            lines.Add((new(0, 0, 0), new(0, 0, length)));
            for (var k = 0; k < 32; k++)
            {
                double a0 = k * Math.PI / 16, a1 = (k + 1) * Math.PI / 16;
                lines.Add((new(r * Math.Cos(a0), r * Math.Sin(a0), 0), new(r * Math.Cos(a1), r * Math.Sin(a1), 0)));
                lines.Add((new(lens * Math.Cos(a0), lens * Math.Sin(a0), length), new(lens * Math.Cos(a1), lens * Math.Sin(a1), length)));
                if (k % 8 == 0) lines.Add((new(r * Math.Cos(a0), r * Math.Sin(a0), 0), new(lens * Math.Cos(a0), lens * Math.Sin(a0), length)));
            }
            return lines;
        }
        var shoulder = tool.HeightAt(r); // where the cutting part meets the shank
        var top = Math.Max(length, shoulder + r);
        Core.Geometry.Point3 Across(double d, double z) => new(d * across.X, d * across.Y, z);
        Core.Geometry.Point3 Round(double angle, double z) => new(r * Math.Cos(angle), r * Math.Sin(angle), z);

        // The profile, from one side through the tip to the other.
        const int Steps = 24;
        for (var k = 0; k < 2 * Steps; k++)
        {
            double d0 = r * (k - Steps) / Steps, d1 = r * (k + 1 - Steps) / Steps;
            lines.Add((Across(d0, tool.HeightAt(Math.Abs(d0))), Across(d1, tool.HeightAt(Math.Abs(d1)))));
        }
        for (var k = 0; k < 32; k++)
        {
            double a0 = k * Math.PI / 16, a1 = (k + 1) * Math.PI / 16;
            lines.Add((Round(a0, shoulder), Round(a1, shoulder)));
            lines.Add((Round(a0, top), Round(a1, top)));
            // Rings on the cutting part, so that a ball, a corner radius or a cone shows from every side (the profile
            // alone lies on the shoulder ring when seen from 45 degrees).
            if (shoulder > 1e-9)
                foreach (var part in new[] { 0.35, 0.65, 0.85 })
                {
                    var d = r * part;
                    var z = tool.HeightAt(d);
                    lines.Add((new(d * Math.Cos(a0), d * Math.Sin(a0), z), new(d * Math.Cos(a1), d * Math.Sin(a1), z)));
                }
        }
        foreach (var side in new[] { 1, -1 }) lines.Add((Across(side * r, shoulder), Across(side * r, top)));
        return lines;
    }

    private static (double X, double Y, double Z) Normalize(double x, double y, double z)
    {
        var l = Math.Sqrt(x * x + y * y + z * z);
        return l < 1e-12 || !double.IsFinite(l) ? (0, 0, 1) : (x / l, y / l, z / l);
    }

    /// <summary>Material colour, or the deviation from the target: rest material yellow to red, cut too deep magenta.</summary>
    private (int R, int G, int B) ColorOf(double excess, HeightField f)
    {
        if (double.IsNaN(excess)) return (205, 200, 190);
        if (excess > Tolerance)
        {
            var t = Math.Clamp(excess / Math.Max(4 * Tolerance, (f.Top - f.Bottom) / 4), 0, 1);
            return (255, (int)(220 * (1 - t)), 0);
        }
        if (excess < -Tolerance) return (220, 0, 220);
        return (205, 200, 190);
    }
}
