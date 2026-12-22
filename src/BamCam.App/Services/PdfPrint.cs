using System.ComponentModel;
using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using SkiaSharp;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Services;

/// <summary>Settings of File ▸ Print and File ▸ Export ▸ PDF.</summary>
public sealed class PrintOptions
{
    [Category("Page"), DisplayName("Paper Size")] public PaperSize Paper { get; set; } = PaperSize.A4;
    [Category("Page")] public PaperOrientation Orientation { get; set; } = PaperOrientation.Auto;
    [Category("Page"), Description("Free border around the printed area (mm).")] public double Margin { get; set; } = 10;

    [Category("Scale"), Description("Fit to page, true size 1:1 or a custom factor; a drawing larger than the page at 1:1 or the custom factor is split over several pages.")]
    public PrintScale Scale { get; set; } = PrintScale.FitToPage;

    [Category("Scale"), DisplayName("Scale Factor"), Description("Used with Scale = Custom, e.g. 0.5 for 1:2 or 2 for 2:1.")]
    public double Factor { get; set; } = 1;

    [Category("Content"), DisplayName("Toolpaths"), Description("Print the generated toolpaths (cut moves) too.")]
    public bool Toolpaths { get; set; }

    [Category("Content"), DisplayName("Layer Colours"), Description("Draw objects in their layer colour instead of black.")]
    public bool LayerColors { get; set; }

    [Category("Content"), DisplayName("Line Width"), Description("Width of the drawn lines (mm).")]
    public double LineWidth { get; set; } = 0.25;

    [Category("Content"), Description("Drawing name, scale, page and date below the drawing.")]
    public bool Caption { get; set; } = true;

    [Category("Dimensions"), DisplayName("Sketch Dimensions"), Description("Prints the dimensions of sketches where they were placed, and their construction lines. Only the values, without names and formulas.")]
    public bool SketchDimensions { get; set; } = true;

    [Category("Dimensions"), DisplayName("Automatic Dimensions"), Description("Dimensions all other objects by itself: overall size, positions from the machining origin along the edges, diameters and radii (equal ones once with their number). Of texts, splines and outlines with very many corners only the size is given.")]
    public bool AutomaticDimensions { get; set; }

    [Category("Dimensions"), DisplayName("Text Height"), Description("Height of the numbers on the paper (mm).")]
    public double TextHeight { get; set; } = 3;

    [Category("Dimensions"), DisplayName("Decimal Places"), Description("Decimal places of the dimensions at most; zeros at the end are left out.")]
    public int DecimalPlaces { get; set; } = 2;

    public override string ToString() => "Print";
}

/// <summary>Writes the drawing as PDF (vector, true to scale) for printing.</summary>
public static class PdfPrint
{
    private const float PointsPerMm = 72f / 25.4f;
    private const double CaptionHeight = 6;

    /// <summary>Writes the PDF and returns the number of pages.</summary>
    public static int Write(CadDocument doc, IReadOnlyDictionary<MachineOp, Toolpath> toolpaths, PrintOptions o, string path) => Write(doc, toolpaths, o, path, out _);

    /// <param name="tooManyPositions">Automatic positions were left out, as there are too many.</param>
    public static int Write(CadDocument doc, IReadOnlyDictionary<MachineOp, Toolpath> toolpaths, PrintOptions o, string path, out bool tooManyPositions)
    {
        tooManyPositions = false;
        var mm = CuttingData.MillimetresPerUnit(doc.Units);
        var entities = doc.Layers.Where(l => l.Visible).SelectMany(l => l.Entities.Where(e => !e.Hidden).Select(e => (Layer: l, Entity: e)))
            .Where(x => x.Entity is not SurfaceEntity).ToList();
        var cuts = o.Toolpaths
            ? toolpaths.Values.SelectMany(t => t.DisplaySegments()).Where(s => s.Kind != MoveKind.Rapid).ToList()
            : [];

        var extents = BoundingBox.Empty;
        foreach (var (_, e) in entities) extents = extents.Union(e.Bounds());
        foreach (var s in cuts) extents = extents.Include(s.From.XY).Include(s.To.XY);
        if (extents.IsEmpty) throw new InvalidOperationException(T("The drawing is empty."));

        PrintLayout Layout(BoundingBox b) => PrintLayout.Create(new BoundingBox(b.Min * mm, b.Max * mm), o.Paper, o.Orientation, o.Scale, o.Factor, o.Margin, o.Caption ? CaptionHeight : 0);
        var layout = Layout(extents);
        // The dimensions have a fixed size on the paper, so with Fit To Page they change the scale they are made for.
        DrawingDimensions? dimensions = null;
        var textHeight = Math.Clamp(o.TextHeight, 1, 20);
        using var dimensionFont = new SKFont(SKTypeface.Default, (float)(textHeight / 0.72)) // the height of the digits
        {
            // Sizes in millimetres are tiny for a font: without these the widths are rounded to whole ones.
            Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None,
        };
        using var textPaint = new SKPaint(dimensionFont);
        if (o.SketchDimensions || o.AutomaticDimensions)
            for (var pass = 0; pass < 8; pass++)
            {
                var paper = new DimensionPaper(1 / (mm * layout.Scale), textHeight, Math.Clamp(o.DecimalPlaces, 0, 6), t => textPaint.MeasureText(t));
                dimensions = DrawingDimensions.Create(entities.Select(x => x.Entity).ToList(), ZeroPoint(doc), o.SketchDimensions, o.AutomaticDimensions, paper);
                var next = Layout(extents.Union(dimensions.Bounds()));
                var settled = Math.Abs(next.Scale / layout.Scale - 1) < 1e-3;
                layout = next;
                if (settled) break;
            }
        tooManyPositions = dimensions?.TooMany == true;
        // As in a technical drawing: the edges of the part stand out from the thin grey lines of the dimensions.
        var dimensioned = dimensions is { Texts.Count: > 0 };
        using var stream = File.Create(path);
        using var pdf = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = doc.Name, Creator = "BamCam" });
        var number = 0;
        foreach (var page in layout.Pages)
        {
            number++;
            using var canvas = pdf.BeginPage((float)layout.PaperWidth * PointsPerMm, (float)layout.PaperHeight * PointsPerMm);
            canvas.Scale(PointsPerMm); // from here on: paper millimetres, y downwards
            var area = new SKRect((float)layout.Margin, (float)layout.Margin,
                (float)(layout.Margin + layout.AreaWidth), (float)(layout.PaperHeight - layout.Margin - (o.Caption ? CaptionHeight : 0)));
            SKPoint Map(Point2 p) => new(
                (float)(layout.Margin + (p.X * mm - page.Window.Min.X) * layout.Scale),
                (float)(layout.Margin + (page.Window.Max.Y - p.Y * mm) * layout.Scale));

            canvas.Save();
            canvas.ClipRect(area);
            using var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)(Math.Max(o.LineWidth, 0.05) * (dimensioned ? 1.6 : 1)), IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
            foreach (var (layer, e) in entities)
            {
                pen.Color = o.LayerColors ? new SKColor(layer.Color.R, layer.Color.G, layer.Color.B) : SKColors.Black;
                if (e is PointListEntity pl)
                {
                    foreach (var p in pl.WorldPoints())
                    {
                        var s = Map(p.XY);
                        canvas.DrawLine(s.X - 1, s.Y, s.X + 1, s.Y, pen);
                        canvas.DrawLine(s.X, s.Y - 1, s.X, s.Y + 1, pen);
                    }
                    continue;
                }
                foreach (var outline in e.ToPaths())
                {
                    var pts = outline.Flatten(0.02 / Math.Max(mm * layout.Scale, 1e-9));
                    if (pts.Count < 2) continue;
                    using var skPath = new SKPath();
                    skPath.MoveTo(Map(pts[0]));
                    foreach (var p in pts.Skip(1)) skPath.LineTo(Map(p));
                    if (outline.Closed) skPath.Close();
                    canvas.DrawPath(skPath, pen);
                }
            }
            if (cuts.Count > 0)
            {
                pen.Color = new SKColor(0, 90, 200);
                pen.StrokeWidth = (float)Math.Max(o.LineWidth * 0.6, 0.05);
                foreach (var s in cuts) canvas.DrawLine(Map(s.From.XY), Map(s.To.XY), pen);
            }
            if (dimensioned) DrawDimensions(canvas, dimensions!, Map, dimensionFont, Math.Max(o.LineWidth / 2, 0.05));
            canvas.Restore();

            if (o.Caption)
            {
                using var font = new SKFont(SKTypeface.Default, 3);
                using var text = new SKPaint { Color = SKColors.Black, IsAntialias = true };
                // Numbers and date in the interface language.
                var scaleText = layout.Scale >= 1 ? string.Format(Culture, "{0:0.###}:1", layout.Scale) : string.Format(Culture, "1:{0:0.###}", 1 / layout.Scale);
                var pageText = layout.Pages.Count > 1 ? $"   {F("Page {0}/{1} (row {2}, column {3})", number, layout.Pages.Count, page.Row + 1, page.Column + 1)}" : "";
                var unitText = dimensioned ? "   " + (doc.Units == DrawingUnits.Inches ? T("Dimensions in inches") : T("Dimensions in mm")) : "";
                var caption = $"{doc.Name}   {T("Scale")} {scaleText}{pageText}{unitText}   {DateTime.Now.ToString("d", Culture)}";
                canvas.DrawText(caption, (float)layout.Margin, (float)(layout.PaperHeight - layout.Margin - 1), font, text);
            }
            pdf.EndPage();
        }
        pdf.Close();
        return layout.Pages.Count;
    }

    /// <summary>The machining origin of the drawing, or of its only part with one of its own.</summary>
    private static Point2 ZeroPoint(CadDocument doc)
    {
        var own = doc.Parts.Where(p => p.Enabled).Select(p => p.MachiningOrigin.Point).OfType<Point3>().Distinct().ToList();
        return (own.Count == 1 ? own[0] : doc.Machining.MachiningOrigin.Point ?? Point3.Zero).XY;
    }

    private static void DrawDimensions(SKCanvas canvas, DrawingDimensions d, Func<Point2, SKPoint> map, SKFont font, double lineWidth)
    {
        using var line = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)lineWidth, Color = new SKColor(90, 90, 90), IsAntialias = true };
        using var centre = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = (float)lineWidth, Color = new SKColor(130, 130, 130), IsAntialias = true, PathEffect = SKPathEffect.CreateDash([4, 1, 0.5f, 1], 0) };
        using var fill = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.Black, IsAntialias = true };
        using var white = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.White };
        foreach (var (a, b) in d.CentreLines) canvas.DrawLine(map(a), map(b), centre);
        foreach (var (a, b) in d.Lines) canvas.DrawLine(map(a), map(b), line);
        foreach (var (tip, direction) in d.Arrows)
        {
            // Up on the paper is minus.
            var p = map(tip);
            var (x, y) = ((float)direction.X, (float)-direction.Y);
            const float length = (float)DrawingDimensions.ArrowLength, half = 0.4f;
            using var arrow = new SKPath();
            arrow.MoveTo(p);
            arrow.LineTo(p.X - x * length - y * half, p.Y - y * length + x * half);
            arrow.LineTo(p.X - x * length + y * half, p.Y - y * length - x * half);
            arrow.Close();
            canvas.DrawPath(arrow, fill);
        }
        if (d.Zero is { } zero)
        {
            var p = map(zero);
            canvas.DrawCircle(p, 1.5f, line);
            canvas.DrawCircle(p, 0.4f, fill);
        }
        using var measure = new SKPaint(font);
        var height = font.Size * 0.72f;
        foreach (var t in d.Texts)
        {
            var p = map(t.At);
            var width = measure.MeasureText(t.Text);
            canvas.Save();
            canvas.Translate(p.X, p.Y);
            if (t.Upright) canvas.RotateDegrees(-90);
            if (t.Clear) canvas.DrawRect(-width / 2 - 0.4f, -height / 2 - 0.4f, width + 0.8f, height + 0.8f, white);
            canvas.DrawText(t.Text, -width / 2, height / 2, font, fill);
            canvas.Restore();
        }
    }
}
