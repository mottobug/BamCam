using System.ComponentModel;
using BamCam.Core.Geometry;

namespace BamCam.Core.Model;

/// <summary>
/// A raster image (a photo) lying in the drawing, e.g. for the photo engraving: its lower left corner at the origin of
/// the object (moved, turned and scaled with its transform), <see cref="Width"/> wide, as high as its aspect ratio
/// gives. The picture is kept in the drawing as an encoded image (PNG, base 64). CamBam and BamCam without it show the
/// rectangle round it.
/// </summary>
public sealed class ImageEntity : ParametricEntity
{
    public const string Type = "bamcam.image";

    public override string ParametricType => Type;
    public override string TypeName => "Image";

    /// <summary>Decodes an encoded image into brightness 0 (black) … 1 (white), <c>[x, y]</c> with row 0 at the top (set by the application).</summary>
    public static Func<byte[], float[,]?>? Decoder { get; set; }

    [Category("Image"), Description("Width of the image in the drawing; the height follows the aspect ratio of the picture.")]
    public double Width
    {
        get => _width;
        set
        {
            _width = Math.Max(value, 1e-6);
            Invalidate();
        }
    }

    private double _width = 100;

    [Category("Image"), Description("Height of the image in the drawing, from its width and the aspect ratio of the picture.")]
    public double Height => PixelWidth > 0 ? Width * PixelHeight / PixelWidth : Width;

    [Category("Image"), DisplayName("File"), Description("The file the picture was imported from (only for information: the picture is kept in the drawing).")]
    public string FileName { get; set; } = "";

    /// <summary>Size of the picture in pixels.</summary>
    [Category("Image"), DisplayName("Pixels Across")]
    public int PixelWidth { get; set; }

    [Category("Image"), DisplayName("Pixels Down")]
    public int PixelHeight { get; set; }

    /// <summary>The encoded picture (PNG or JPEG), base 64.</summary>
    [Category("Image")]
    public string ImageData
    {
        get => _data;
        set
        {
            _data = value ?? "";
            _gray = null;
        }
    }

    private string _data = "";
    private float[,]? _gray;

    public override IReadOnlySet<string> HiddenParameters => Hidden;

    private static readonly HashSet<string> Hidden = [nameof(ImageData), nameof(PixelWidth), nameof(PixelHeight)];

    /// <summary>The picture as brightness 0 (black) … 1 (white), <c>[x, y]</c> with row 0 at the top; null when it cannot be read.</summary>
    public float[,]? Gray
    {
        get
        {
            if (_gray != null || _data.Length == 0 || Decoder == null) return _gray;
            try
            {
                _gray = Decoder(Convert.FromBase64String(_data));
            }
            catch (FormatException)
            {
                _gray = null;
            }
            return _gray;
        }
    }

    /// <summary>
    /// Brightness 0 … 1 at a point of the image in its own coordinates (0 … <see cref="Width"/>, 0 … <see cref="Height"/>,
    /// Y up), between the pixels; outside it white.
    /// </summary>
    public double BrightnessAt(Point2 local)
    {
        if (Gray is not { } g) return 1;
        var (w, h) = (g.GetLength(0), g.GetLength(1));
        var u = local.X / Width * w - 0.5;
        var v = (1 - local.Y / Height) * h - 0.5;
        if (u < -0.5 || v < -0.5 || u > w - 0.5 || v > h - 0.5) return 1;
        var x0 = Math.Clamp((int)Math.Floor(u), 0, w - 1);
        var y0 = Math.Clamp((int)Math.Floor(v), 0, h - 1);
        var x1 = Math.Min(x0 + 1, w - 1);
        var y1 = Math.Min(y0 + 1, h - 1);
        var fx = Math.Clamp(u - x0, 0, 1);
        var fy = Math.Clamp(v - y0, 0, 1);
        var top = g[x0, y0] * (1 - fx) + g[x1, y0] * fx;
        var bottom = g[x0, y1] * (1 - fx) + g[x1, y1] * fx;
        return top * (1 - fy) + bottom * fy;
    }

    /// <summary>The rectangle of the image.</summary>
    protected override IEnumerable<Path2>? Generate() =>
        [Path2.FromPoints([new(0, 0), new(Width, 0), new(Width, Height), new(0, Height)], closed: true)];
}
