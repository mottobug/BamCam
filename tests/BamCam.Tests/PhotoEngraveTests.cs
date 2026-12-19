using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;
using SkiaSharp;

namespace BamCam.Tests;

/// <summary>
/// Photo engraving with a V-bit (Machining ▸ Photo Engrave): grooves across an image object, deeper where the picture
/// is darker.
/// </summary>
public class PhotoEngraveTests
{
    /// <summary>A picture 100 x 50 pixels: the left half black, the right half white, as PNG.</summary>
    private static byte[] HalfBlack()
    {
        using var bitmap = new SKBitmap(100, 50);
        for (var y = 0; y < 50; y++)
        for (var x = 0; x < 100; x++)
            bitmap.SetPixel(x, y, x < 50 ? SKColors.Black : SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>An image object 50 wide (25 high) at the origin with an engraving on it.</summary>
    private static (CadDocument Doc, ImageEntity Image, PhotoEngraveOp Op) Setup(PhotoPattern pattern)
    {
        ImageEntity.Decoder = ImageImport.DecodeGray;
        var doc = CadDocument.CreateNew();
        var image = new ImageEntity { Width = 50, PixelWidth = 100, PixelHeight = 50, ImageData = Convert.ToBase64String(HalfBlack()) };
        doc.AddEntity(image);
        var op = new PhotoEngraveOp { Name = "Photo" };
        op.PrimitiveIds.Add(image.Id);
        op.Pattern.Set(pattern);
        op.LineSpacing.Set(2);
        op.MaxDepth.Set(1);
        op.StockSurface.Set(0);
        op.ClearancePlane.Set(5);
        doc.ActivePart.Operations.Add(op);
        return (doc, image, op);
    }

    private static List<Point3> Cuts(Toolpath tp) => tp.Moves.Where(m => m.Kind == MoveKind.Feed).Select(m => m.To).ToList();

    [Fact]
    public void Dark_is_deep_and_white_stays_uncut()
    {
        var (doc, image, op) = Setup(PhotoPattern.Lines);
        Assert.Equal(25, image.Height, 9);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp);
        // Lines along X, 2 apart, over the 25 high picture.
        Assert.InRange(cuts.Where(p => p.Z < -0.5).Select(p => Math.Round(p.Y, 3)).Distinct().Count(), 12, 13);
        // The black half 1 deep, the white half just above the surface.
        Assert.All(cuts.Where(p => p.X < 24 && p.X > 0.5 && p.Y > 0.5 && p.Y < 24.5 && p.Z < 0), p => Assert.Equal(-1, p.Z, 6));
        Assert.All(cuts.Where(p => p.X > 26), p => Assert.True(p.Z >= 0, $"{p}"));
        Assert.Equal(-1, cuts.Min(p => p.Z), 6);
    }

    [Fact]
    public void Invert_and_a_minimum_depth_turn_it_round()
    {
        var (doc, _, op) = Setup(PhotoPattern.Lines);
        op.Invert.Set(true);
        op.MinDepth.Set(0.2);
        var cuts = Cuts(ToolpathGenerator.Generate(doc, op));
        // Now the white half is 1 deep and the black half 0.2.
        Assert.Contains(cuts, p => p.X > 30 && Math.Abs(p.Z + 1) < 1e-6);
        Assert.All(cuts.Where(p => p.X < 20 && p.X > 0.5 && p.Z < 0), p => Assert.Equal(-0.2, p.Z, 6));
    }

    [Theory]
    [InlineData(PhotoPattern.Circles)]
    [InlineData(PhotoPattern.Spiral)]
    [InlineData(PhotoPattern.Waves)]
    public void Every_pattern_stays_on_the_picture(PhotoPattern pattern)
    {
        var (doc, _, op) = Setup(pattern);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp).Where(p => p.Z < 0).ToList();
        Assert.NotEmpty(cuts);
        Assert.All(cuts, p => Assert.True(p.X >= -1e-6 && p.X <= 50 + 1e-6 && p.Y >= -1e-6 && p.Y <= 25 + 1e-6, $"{p}"));
    }

    [Fact]
    public void The_picture_moves_with_its_object()
    {
        var (doc, image, op) = Setup(PhotoPattern.Lines);
        image.ApplyTransform(Matrix4.Translation(100, 50, 0));
        var cuts = Cuts(ToolpathGenerator.Generate(doc, op)).Where(p => p.Z < 0).ToList();
        // On the picture where it lies now (50 x 25 from 100, 50), the black half on the left.
        Assert.All(cuts, p => Assert.True(p.X >= 100 - 1e-6 && p.X <= 150 + 1e-6 && p.Y >= 50 - 1e-6 && p.Y <= 75 + 1e-6, $"{p}"));
        Assert.Contains(cuts, p => p.X < 110 && Math.Abs(p.Z + 1) < 1e-6);
    }

    [Fact]
    public void Grooves_wider_than_the_spacing_are_reported()
    {
        // 90° V-bit 1 deep: 2 wide, wider than a spacing of 1.5.
        var (doc, _, op) = Setup(PhotoPattern.Lines);
        op.VBitAngle.Set(90);
        op.LineSpacing.Set(1.5);
        Assert.Single(ToolpathGenerator.Generate(doc, op).Warnings);
    }

    [Fact]
    public void Image_and_operation_are_saved_in_drawings()
    {
        var (doc, image, op) = Setup(PhotoPattern.Spiral);
        op.Gamma.Set(1.4);
        var again = CbReader.Parse(CbWriter.ToString(doc));
        var read = again.AllEntities().OfType<ImageEntity>().Single();
        Assert.Equal(image.ImageData, read.ImageData);
        Assert.Equal(25, read.Height, 9);
        Assert.NotNull(read.Gray);
        var readOp = Assert.IsType<PhotoEngraveOp>(again.Parts.SelectMany(p => p.Operations).Single());
        Assert.Equal(PhotoPattern.Spiral, readOp.Pattern.Value);
        Assert.Equal(1.4, readOp.Gamma.Value, 9);
    }

    [Fact]
    public void Maximum_depth_is_auto_so_that_black_fills_the_spacing()
    {
        var op = new PhotoEngraveOp();
        op.LineSpacing.Set(1.5);
        op.VBitAngle.Set(60);
        Assert.Equal(ParamState.Auto, op.MaxDepth.State);
        // 60°: a groove is 2 · tan 30° ≈ 1.155 times as wide as deep.
        Assert.Equal(1.5 / (2 * Math.Tan(Math.PI / 6)), op.EffectiveMaxDepth, 9);
        Assert.Equal(1.5, op.MaxGrooveWidth, 9);
        Assert.Equal(Math.Round(op.EffectiveMaxDepth, 4), op.AutoValue(CadDocument.CreateNew(), nameof(PhotoEngraveOp.MaxDepth)));
        // A value typed in replaces it.
        op.MaxDepth.Set(0.8);
        Assert.Equal(0.8, op.EffectiveMaxDepth, 9);
        Assert.Null(op.AutoValue(CadDocument.CreateNew(), nameof(PhotoEngraveOp.MaxDepth)));
    }

    [Fact]
    public void Tone_correction_makes_mid_grey_look_mid_grey()
    {
        var op = new PhotoEngraveOp();
        // sRGB 128 sends back about 22 % of the light: about 78 % of the area must be dark.
        Assert.Equal(0.784, op.Darkness(128 / 255.0), 3);
        Assert.Equal(1, op.Darkness(0), 9);
        Assert.Equal(0, op.Darkness(1), 9);
        op.ToneCorrection.Set(false);
        Assert.Equal(1 - 128 / 255.0, op.Darkness(128 / 255.0), 9);
        // Inverted, the light grooves show the light of the picture.
        op.ToneCorrection.Set(true);
        op.Invert.Set(true);
        Assert.Equal(0.216, op.Darkness(128 / 255.0), 3);
    }
}
