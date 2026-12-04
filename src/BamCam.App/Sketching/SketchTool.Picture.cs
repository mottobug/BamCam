using System.ComponentModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using BamCam.Core.Geometry;
using BamCam.Core.Sketching;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Sketching;

/// <summary>Sketch Picture (as in SolidWorks): an image in the background of the sketch to draw over.</summary>
public sealed partial class SketchTool
{
    /// <summary>Asks for an image file (its path), or null when cancelled.</summary>
    public Func<Task<string?>>? PickPicture { get; set; }

    /// <summary>Shows a window of values (title, values); true on OK.</summary>
    public Func<string, object, Task<bool>>? AskValues { get; set; }

    /// <summary>The longest side of a picture kept in the sketch, in pixels (larger ones are scaled down).</summary>
    private const int MaxPicturePixels = 2000;

    /// <summary>The decoded picture of the sketch, kept while its data stays the same.</summary>
    private (string Data, Bitmap Bitmap)? _picture;

    /// <summary>Where the picture lies, in the window of values.</summary>
    public sealed class PictureValues
    {
        [Category("Picture"), DisplayName("X"), Description("The lower left corner.")]
        public double X { get; set; }

        [Category("Picture"), DisplayName("Y"), Description("The lower left corner.")]
        public double Y { get; set; }

        [Category("Picture"), DisplayName("Width"), Description("The height follows, the picture keeps its proportions.")]
        public double Width { get; set; } = 100;

        [Category("Picture"), DisplayName("Angle"), Description("Turned counter-clockwise about the lower left corner, in degrees.")]
        public double Angle { get; set; }

        [Category("Picture"), DisplayName("Opacity (%)")]
        public double Opacity { get; set; } = 50;

        [Category("Picture"), DisplayName("Remove Picture")]
        public bool Remove { get; set; }
    }

    /// <summary>
    /// Sketch Picture: without a picture an image file is chosen first; then its place, width, angle and opacity are
    /// set (or it is removed).
    /// </summary>
    public async void Picture()
    {
        if (AskValues == null) return;
        var picture = _s.Picture;
        Bitmap? bitmap = null;
        string? data = null;
        if (picture == null)
        {
            if (PickPicture == null || await PickPicture() is not { } path) return;
            try
            {
                (data, bitmap) = LoadPicture(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
            {
                _log(F("Sketch picture: {0} cannot be read ({1}).", Path.GetFileName(path), ex.Message));
                return;
            }
        }
        var values = picture == null
            ? new PictureValues()
            : new PictureValues { X = picture.X, Y = picture.Y, Width = picture.Width, Angle = picture.Angle, Opacity = picture.Opacity * 100 };
        if (!await AskValues(T("Sketch Picture"), values)) return;
        Remember();
        if (values.Remove)
        {
            _s.Picture = null;
            _pictureSelected = false;
            AfterChange(solve: false);
            return;
        }
        picture ??= new SketchPicture { Data = data! };
        bitmap ??= Decode(picture.Data);
        var aspect = bitmap == null || bitmap.PixelSize.Width == 0 ? 1 : (double)bitmap.PixelSize.Height / bitmap.PixelSize.Width;
        picture.X = values.X;
        picture.Y = values.Y;
        picture.Width = Math.Max(values.Width, 1e-6);
        picture.Height = picture.Width * aspect;
        picture.Angle = values.Angle;
        picture.Opacity = Math.Clamp(values.Opacity / 100, 0.05, 1);
        _s.Picture = picture;
        AfterChange(solve: false);
    }

    // ------------------------------------------------------------------ selecting, moving and scaling with the mouse

    /// <summary>The picture is selected: dragging it moves it, dragging a corner scales it, Del removes it.</summary>
    private bool _pictureSelected;

    /// <summary>The corner being dragged (index into <see cref="SketchPicture.Corners"/>).</summary>
    private int _pictureCorner;

    /// <summary>Where the picture was when the drag started.</summary>
    private (double X, double Y, double Width, double Height) _pictureStart;

    private (double X, double Y, double Width, double Height) PictureState() =>
        _s.Picture is { } p ? (p.X, p.Y, p.Width, p.Height) : default;

    /// <summary>Whether a point of the sketch lies on the picture.</summary>
    private bool PictureContains(Point2 local)
    {
        if (_s.Picture is not { } p) return false;
        var a = p.Angle * Math.PI / 180;
        var rel = local - new Point2(p.X, p.Y);
        var x = Point2.Dot(rel, Point2.FromAngle(a, 1));
        var y = Point2.Dot(rel, Point2.FromAngle(a + Math.PI / 2, 1));
        return x >= 0 && x <= p.Width && y >= 0 && y <= p.Height;
    }

    /// <summary>The corner of the picture within 8 pixels of a screen point.</summary>
    private int? PictureCornerAt(Point screen)
    {
        if (_s.Picture is not { } p) return null;
        var corners = p.Corners();
        for (var i = 0; i < 4; i++)
            if (Distance(ToScreen(corners[i]), screen) < 8) return i;
        return null;
    }

    /// <summary>While dragging the picture or one of its corners.</summary>
    private void DragPicture()
    {
        if (_s.Picture is not { } p) return;
        var start = _pictureStart;
        if (_drag == DragKind.Picture)
        {
            var delta = _cursor - _pressLocal;
            p.X = start.X + delta.X;
            p.Y = start.Y + delta.Y;
            return;
        }
        // A corner: scaled about the opposite one, keeping its proportions.
        var before = new SketchPicture { X = start.X, Y = start.Y, Width = start.Width, Height = start.Height, Angle = p.Angle }.Corners();
        var fixedCorner = before[(_pictureCorner + 2) % 4];
        var diagonal = before[_pictureCorner] - fixedCorner;
        var k = Math.Max(0.01, Point2.Dot(_cursor - fixedCorner, diagonal) / Math.Max(Point2.Dot(diagonal, diagonal), 1e-12));
        var origin = fixedCorner + (new Point2(start.X, start.Y) - fixedCorner) * k;
        p.X = origin.X;
        p.Y = origin.Y;
        p.Width = start.Width * k;
        p.Height = start.Height * k;
    }

    /// <summary>The frame and corner handles of the selected picture.</summary>
    private void DrawPictureSelection(DrawingContext dc)
    {
        if (!_pictureSelected || _s.Picture is not { } p) return;
        var corners = p.Corners().Select(ToScreen).ToArray();
        var pen = new Pen(new SolidColorBrush(SelectedColor), 1.5, DashStyle.Dash);
        for (var i = 0; i < 4; i++) dc.DrawLine(pen, corners[i], corners[(i + 1) % 4]);
        foreach (var c in corners) dc.FillRectangle(new SolidColorBrush(SelectedColor), new Rect(c.X - 4, c.Y - 4, 8, 8));
    }

    /// <summary>Scale Picture: on while its two points are clicked; the first once clicked.</summary>
    private bool _scalingPicture;
    private Point2? _scaleFrom;

    /// <summary>The last real distance given for Scale Picture.</summary>
    private static string _lastPictureDistance = "100";

    /// <summary>
    /// Scale Picture: click two points on the picture whose distance is known, then give that distance; the picture is
    /// scaled about the first point so that they lie that far apart.
    /// </summary>
    public void StartPictureScale()
    {
        if (_s.Picture == null)
        {
            _log(T("Scale picture: first put a picture into the sketch (Sketch Picture)."));
            return;
        }
        SetMode(SketchMode.Select);
        _selection.Clear();
        _scalingPicture = true;
        _scaleFrom = null;
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private string PictureScalePrompt => _scaleFrom == null
        ? T("Scale picture: click the first of two points on the picture whose distance you know  [Esc = cancel]")
        : T("Scale picture: click the second point  [Esc = cancel]");

    /// <summary>Ends Scale Picture; true when it was on.</summary>
    private bool EndPictureScale()
    {
        if (!_scalingPicture) return false;
        _scalingPicture = false;
        _scaleFrom = null;
        UpdatePrompt();
        Host.Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private async void PictureScaleAt(Point2 at)
    {
        if (_scaleFrom is not { } from)
        {
            _scaleFrom = at;
            UpdatePrompt();
            Host.Invalidate();
            return;
        }
        var measured = Point2.Distance(from, at);
        EndPictureScale();
        if (measured < 1e-9 || _s.Picture is not { } picture) return;
        var answer = await _ask(T("Scale Picture"),
            F("Real distance between the two points (now {0}; value or formula):", SketchCommands.Format(measured)), _lastPictureDistance);
        if (answer == null || answer.Trim().Length == 0) return;
        double real;
        try
        {
            var values = _s.NamedValues(out _);
            real = SketchExpression.Evaluate(answer.Trim(), n => values.TryGetValue(n, out var v) ? v : null);
        }
        catch (FormatException ex)
        {
            _log(ex.Message);
            return;
        }
        if (real <= 0)
        {
            _log(T("Scale picture: the distance must be greater than 0."));
            return;
        }
        _lastPictureDistance = answer.Trim();
        var k = real / measured;
        Remember();
        // About the first point: it stays where it is.
        picture.X = from.X + (picture.X - from.X) * k;
        picture.Y = from.Y + (picture.Y - from.Y) * k;
        picture.Width *= k;
        picture.Height *= k;
        AfterChange(solve: false);
        _log(F("Sketch picture scaled by {0}: now {1} x {2}.", SketchCommands.Format(k), SketchCommands.Format(picture.Width), SketchCommands.Format(picture.Height)));
    }

    /// <summary>While Scale Picture waits for the second point: the line measured and its length now.</summary>
    private void DrawPictureScale(DrawingContext dc)
    {
        if (!_scalingPicture || _scaleFrom is not { } from) return;
        dc.DrawLine(PreviewPen, ToScreen(from), ToScreen(_cursor));
        Label(dc, SketchCommands.Format(Point2.Distance(from, _cursor)), _cursorScreen + new Point(30, 18), HoverColor, small: true);
    }

    /// <summary>An image file as PNG data (scaled down when large) and its bitmap.</summary>
    private static (string Data, Bitmap Bitmap) LoadPicture(string path)
    {
        using var stream = File.OpenRead(path);
        var bitmap = new Bitmap(stream);
        var size = bitmap.PixelSize;
        if (Math.Max(size.Width, size.Height) > MaxPicturePixels)
        {
            var k = (double)MaxPicturePixels / Math.Max(size.Width, size.Height);
            var scaled = bitmap.CreateScaledBitmap(new PixelSize(Math.Max(1, (int)(size.Width * k)), Math.Max(1, (int)(size.Height * k))));
            bitmap.Dispose();
            bitmap = scaled;
        }
        using var png = new MemoryStream();
        bitmap.Save(png);
        return (Convert.ToBase64String(png.ToArray()), bitmap);
    }

    private static Bitmap? Decode(string data)
    {
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(data));
            return new Bitmap(stream);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The picture of the sketch under the geometry, turned and placed as set.</summary>
    private void DrawPicture(DrawingContext dc)
    {
        if (_s.Picture is not { Data.Length: > 0 } picture) return;
        if (_picture is not { } cached || cached.Data != picture.Data)
        {
            if (Decode(picture.Data) is not { } decoded) return;
            _picture = (picture.Data, decoded);
            cached = _picture.Value;
        }
        var c = picture.Corners();
        // The image's unit square onto the screen: its top left at the upper left corner, X along the lower edge.
        var topLeft = ToScreen(c[3]);
        var topRight = ToScreen(c[2]);
        var bottomLeft = ToScreen(c[0]);
        var m = new Matrix(topRight.X - topLeft.X, topRight.Y - topLeft.Y, bottomLeft.X - topLeft.X, bottomLeft.Y - topLeft.Y, topLeft.X, topLeft.Y);
        using (dc.PushTransform(m))
        using (dc.PushOpacity(picture.Opacity))
            dc.DrawImage(cached.Bitmap, new Rect(0, 0, 1, 1));
    }
}
