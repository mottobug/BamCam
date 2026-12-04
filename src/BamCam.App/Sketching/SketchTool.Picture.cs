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
