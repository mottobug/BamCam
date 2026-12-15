using BamCam.App.Services;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>
/// Text is set with HarfBuzz, as word processors do: kerning pulls "AV" together. Reported in the cnc-aus-holz.at
/// forum: letters of handwriting fonts ran into each other, script fonts did not join.
/// </summary>
public class TextShapingTests
{
    private static double Left(string text, TextAlignment align)
    {
        var t = new TextEntity { Text = text, Height = 10, Font = "Arial", HorizontalAlignment = align };
        return TextOutlines.Build(t).SelectMany(p => p.Vertices).Min(v => v.Point.X);
    }

    [Fact]
    public void Kerning_pulls_AV_together()
    {
        // Right aligned at 0 the text starts its advance width to the left: advance = left bearing - leftmost point.
        double Advance(string s) => Left(s, TextAlignment.Left) - Left(s, TextAlignment.Right);
        var kern = Advance("AV") - Advance("A") - Advance("V");
        Assert.True(kern < -0.1, $"kerning {kern:0.###}");
    }

    [Fact]
    public void Letter_spacing_moves_the_letters_apart_in_percent_of_the_height()
    {
        double Width(double spacing)
        {
            var t = new TextEntity { Text = "HHHH", Height = 10, Font = "Arial", LetterSpacing = spacing };
            var xs = TextOutlines.Build(t).SelectMany(p => p.Vertices).Select(v => v.Point.X).ToList();
            return xs.Max() - xs.Min();
        }
        // Three gaps between four letters: 10 % of 10 is 1 each.
        Assert.Equal(3, Width(10) - Width(0), 2);
        Assert.Equal(-1.5, Width(-5) - Width(0), 2);
    }

    [Fact]
    public void Letter_spacing_is_saved_in_drawings()
    {
        var doc = CadDocument.CreateNew();
        doc.AddEntity(new TextEntity { Text = "Abc", LetterSpacing = -4.5 });
        var path = Path.Combine(Path.GetTempPath(), $"spacing-{Guid.NewGuid():N}.cb");
        try
        {
            BamCam.IO.Cb.CbWriter.Save(doc, path);
            var again = BamCam.IO.Cb.CbReader.Load(path).AllEntities().OfType<TextEntity>().Single();
            Assert.Equal((-4.5, "Abc"), (again.LetterSpacing, again.Text));
            Assert.Equal(-4.5, ((TextEntity)again.CloneEntity()).LetterSpacing);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void The_font_style_lists_the_faces_of_the_font()
    {
        var choices = TextOutlines.FaceChoices("Arial", "400,5,0").Select(c => c.Key).ToList();
        foreach (var face in new[] { "400,5,0", "400,5,1", "700,5,0", "700,5,1" }) Assert.Contains(face, choices);
        // A face the font does not have is still shown when the text uses it.
        Assert.Contains(TextOutlines.FaceChoices("Arial", "300,3,1"), c => c.Key == "300,3,1");
    }

    [Fact]
    public void A_bold_face_is_wider_than_the_regular_one()
    {
        double Width(string style)
        {
            var t = new TextEntity { Text = "Wood", Height = 10, Font = "Arial", FontStyle = style };
            var xs = TextOutlines.Build(t).SelectMany(p => p.Vertices).Select(v => v.Point.X).ToList();
            return xs.Max() - xs.Min();
        }
        Assert.True(Width("700,5,0") > Width("400,5,0") + 0.2);
    }

    [Theory]
    [InlineData("700,5,1", "bold,italic", false)]
    [InlineData("300,5,0", null, true)]
    [InlineData("900,3,1", "bold,italic", true)]
    public void The_font_style_is_saved_as_CamBam_knows_it(string face, string? cambamStyle, bool ownElement)
    {
        var doc = CadDocument.CreateNew();
        doc.AddEntity(new TextEntity { Text = "Abc", FontStyle = face });
        var path = Path.Combine(Path.GetTempPath(), $"face-{Guid.NewGuid():N}.cb");
        try
        {
            BamCam.IO.Cb.CbWriter.Save(doc, path);
            var el = System.Xml.Linq.XDocument.Load(path).Descendants("text").Single();
            Assert.Equal(cambamStyle, (string?)el.Attribute("style"));
            Assert.Equal(ownElement, el.Element("BamCamFontFace") != null);
            var again = BamCam.IO.Cb.CbReader.Load(path).AllEntities().OfType<TextEntity>().Single();
            Assert.Equal(face, again.FontStyle);
            Assert.Equal(face, ((TextEntity)again.CloneEntity()).FontStyle);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Lines_keep_their_letters()
    {
        var t = new TextEntity { Text = "Hallo\nWelt", Height = 10, Font = "Arial" };
        var outlines = TextOutlines.Build(t).ToList();
        // H, a, l, l, o (o and a with holes) and W, e, l, t: at least one outline per letter.
        Assert.True(outlines.Count >= 9, $"{outlines.Count} outlines");
        // Two lines: more than a line and a cap height high.
        var high = outlines.Max(p => p.Vertices.Max(v => v.Point.Y)) - outlines.Min(p => p.Vertices.Min(v => v.Point.Y));
        Assert.True(high > 15, $"{high:0.##} high");
    }
}
