using System.ComponentModel;
using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using SkiaSharp;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Services;

/// <summary>Which objects are printed.</summary>
public enum PrintContent
{
    [Description("All visible objects")] Everything,
    [Description("Selected objects")] Selection,
    [Description("Active part")] ActivePart,
}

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

    [Category("Scale"), Description("Strip that neighbouring pages both show (mm), when the drawing is split over several.")]
    public double Overlap { get; set; } = 10;

    [Category("Scale"), DisplayName("Marks For Gluing"), Description("Crosses with the same letter on neighbouring pages, and a dashed line to cut along: cut one page there and lay it on the other, cross on cross.")]
    public bool Marks { get; set; } = true;

    [Category("Scale"), DisplayName("Check Ruler"), Description("A ruler below the drawing to measure whether the printer kept the true size (it does not when it fits the page to the paper).")]
    public bool Ruler { get; set; } = true;

    /// <summary>Whether an option means something with the scale chosen.</summary>
    public bool Shows(string property) => property switch
    {
        nameof(Factor) => Scale == PrintScale.Custom,
        nameof(Overlap) or nameof(Marks) or nameof(Ruler) => Scale != PrintScale.FitToPage,
        _ => true,
    };

    /// <summary>Only for this time: the next print starts with everything again.</summary>
    [Category("Content"), DisplayName("Print What"), Description("All visible objects, only the selected ones, or those the operations of the active part machine (with the toolpaths and the machining origin of that part). Hidden objects and layers are never printed."), System.Text.Json.Serialization.JsonIgnore]
    public PrintContent What { get; set; }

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

    [Category("Dimensions"), DisplayName("Placed Dimensions"), Description("Prints the dimensions placed with Draw > Dimension. Those whose object is gone (red in the drawing) are left out.")]
    public bool PlacedDimensions { get; set; } = true;

    [Category("Dimensions"), DisplayName("Automatic Dimensions"), Description("Dimensions all other objects by itself: overall size, positions from the machining origin along the edges, diameters and radii (equal ones once with their number). Of texts, splines and outlines with very many corners only the size is given.")]
    public bool AutomaticDimensions { get; set; }

    [Category("Dimensions"), Description("Writes how deep the operations go behind diameters, and to pockets and other outlines: from the top of the stock, \"through\" where they reach its bottom. Drilled points get the diameter of the drill. Only with dimensions; not for 3D, V-engraving, engraving and turning.")]
    public bool Depths { get; set; } = true;

    [Category("Dimensions"), DisplayName("Text Height"), Description("Height of the numbers on the paper (mm).")]
    public double TextHeight { get; set; } = 3;

    [Category("Dimensions"), DisplayName("Decimal Places"), Description("Decimal places of the dimensions at most; zeros at the end are left out.")]
    public int DecimalPlaces { get; set; } = 2;

    public PrintOptions Clone() => (PrintOptions)MemberwiseClone();

    public override string ToString() => "Print";
}

/// <summary>A drawing laid out on pages: saved as PDF, or drawn page by page for a preview.</summary>
public sealed class PrintJob(string title, PrintLayout layout, Action<SKCanvas, int> draw, IDisposable font) : IDisposable
{
    private const float PointsPerMm = 72f / 25.4f;

    public PrintLayout Layout => layout;
    [Browsable(false)] public int Pages => layout.Pages.Count;

    /// <summary>Automatic positions were left out, as there are too many.</summary>
    [Browsable(false)] public bool TooManyPositions { get; init; }

    /// <summary>How many placed dimensions were left out, as their object is gone.</summary>
    [Browsable(false)] public int LostDimensions { get; init; }

    /// <summary>Draws a page (from 0) in paper millimetres, y downwards.</summary>
    public void DrawPage(SKCanvas canvas, int page) => draw(canvas, page);

    public void Save(string path)
    {
        using var stream = File.Create(path);
        using var pdf = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = title, Creator = "BamCam" });
        for (var i = 0; i < Pages; i++)
        {
            using var canvas = pdf.BeginPage((float)layout.PaperWidth * PointsPerMm, (float)layout.PaperHeight * PointsPerMm);
            canvas.Scale(PointsPerMm);
            DrawPage(canvas, i);
            pdf.EndPage();
        }
        pdf.Close();
    }

    public void Dispose() => font.Dispose();
}

/// <summary>Writes the drawing as PDF (vector, true to scale) for printing.</summary>
public static class PdfPrint
{
    private const double CaptionHeight = 6, RulerHeight = 8;

    /// <summary>Writes the PDF and returns the number of pages.</summary>
    public static int Write(CadDocument doc, IReadOnlyDictionary<MachineOp, Toolpath> toolpaths, PrintOptions o, string path)
    {
        using var job = Prepare(doc, toolpaths, o);
        job.Save(path);
        return job.Pages;
    }

    /// <summary>Lays the drawing out on its pages, for a file or a preview. Fails for an empty drawing.</summary>
    /// <param name="selection">Ids of the selected objects, for <see cref="PrintContent.Selection"/>.</param>
    public static PrintJob Prepare(CadDocument doc, IReadOnlyDictionary<MachineOp, Toolpath> toolpaths, PrintOptions o, IReadOnlyCollection<int>? selection = null)
    {
        var mm = CuttingData.MillimetresPerUnit(doc.Units);
        var entities = doc.Layers.Where(l => l.Visible).SelectMany(l => l.Entities.Where(e => !e.Hidden).Select(e => (Layer: l, Entity: e)))
            .Where(x => x.Entity is not SurfaceEntity).ToList();
        var part = o.What == PrintContent.ActivePart ? doc.ActivePart : null;
        var only = part != null ? part.Operations.Where(op => op.Enabled).SelectMany(op => op.PrimitiveIds).ToHashSet()
            : o.What == PrintContent.Selection ? (selection ?? []).ToHashSet() : null;
        if (only != null)
        {
            entities.RemoveAll(x => !only.Contains(x.Entity.Id));
            if (entities.Count == 0)
                throw new InvalidOperationException(part != null ? F("The operations of the part {0} use no visible objects that can be printed.", part.Name)
                    : T("Nothing is selected that can be printed."));
        }
        // The toolpaths that belong to what is printed.
        var cuts = o.Toolpaths
            ? toolpaths.Where(t => part != null ? part.Operations.Contains(t.Key) : only == null || t.Key.PrimitiveIds.Any(only.Contains)).Select(t => t.Value).SelectMany(t => t.DisplaySegments()).Where(s => s.Kind != MoveKind.Rapid).ToList()
            : [];

        var extents = BoundingBox.Empty;
        foreach (var (_, e) in entities) extents = extents.Union(e.Bounds());
        foreach (var s in cuts) extents = extents.Include(s.From.XY).Include(s.To.XY);
        if (extents.IsEmpty) throw new InvalidOperationException(T("The drawing is empty."));

        // Below the drawing: the ruler and the caption.
        var ruler = o.Ruler && o.Scale != PrintScale.FitToPage;
        var reserved = (o.Caption ? CaptionHeight : 0) + (ruler ? RulerHeight : 0);
        PrintLayout Layout(BoundingBox b) => PrintLayout.Create(new BoundingBox(b.Min * mm, b.Max * mm), o.Paper, o.Orientation, o.Scale, o.Factor, o.Margin, reserved, o.Overlap);
        var layout = Layout(extents);
        // Placed dimensions: not those of hidden objects, and none that lost their object (its value may be wrong).
        var shown = entities.Select(x => x.Entity.Id).ToHashSet();
        var visible = o.PlacedDimensions ? doc.Dimensions.Where(d => d.Anchors.All(a => shown.Contains(a.Entity)) || d.Lost).ToList() : [];
        var placed = visible.Where(d => !d.Lost).ToList();
        var depths = o.Depths ? MachinedDepths.Of(doc, part) : null;
        var zero = part?.MachiningOrigin.Point is { } own ? own.XY : ZeroPoint(doc);
        // The dimensions have a fixed size on the paper, so with Fit To Page they change the scale they are made for.
        DrawingDimensions? dimensions = null;
        var textHeight = Math.Clamp(o.TextHeight, 1, 20);
        var dimensionFont = new SKFont(TextOutlines.PlainFace, (float)(textHeight / 0.72)) // the height of the digits
        {
            // Sizes in millimetres are tiny for a font: without these the widths are rounded to whole ones.
            Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None,
        };
        using var textPaint = new SKPaint(dimensionFont);
        if (o.SketchDimensions || o.AutomaticDimensions || placed.Count > 0)
            for (var pass = 0; pass < 8; pass++)
            {
                var paper = new DimensionPaper(1 / (mm * layout.Scale), textHeight, Math.Clamp(o.DecimalPlaces, 0, 6), t => textPaint.MeasureText(t));
                dimensions = DrawingDimensions.Create(entities.Select(x => x.Entity).ToList(), zero, o.SketchDimensions, o.AutomaticDimensions, paper, placed, depths);
                var next = Layout(extents.Union(dimensions.Bounds()));
                var settled = Math.Abs(next.Scale / layout.Scale - 1) < 1e-3;
                layout = next;
                if (settled) break;
            }
        return new PrintJob(doc.Name, layout, Draw, dimensionFont) { TooManyPositions = dimensions?.TooMany == true, LostDimensions = visible.Count - placed.Count };

        void Draw(SKCanvas canvas, int number)
        {
            var page = layout.Pages[number];
            // As in a technical drawing: the edges of the part stand out from the thin grey lines of the dimensions.
            var dimensioned = dimensions is { Texts.Count: > 0 };
            var area = new SKRect((float)layout.Margin, (float)layout.Margin,
                (float)(layout.Margin + layout.AreaWidth), (float)(layout.PaperHeight - layout.Margin - reserved));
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

            if (o.Marks && o.Scale != PrintScale.FitToPage) DrawMarks(canvas, layout, number, area, p => Map(p * (1 / mm)));
            if (ruler) DrawRuler(canvas, area, doc.Units == DrawingUnits.Inches);
            if (o.Caption)
            {
                using var font = new SKFont(TextOutlines.PlainFace, 3);
                using var text = new SKPaint { Color = SKColors.Black, IsAntialias = true };
                // Numbers and date in the interface language.
                var scaleText = layout.Scale >= 1 ? string.Format(Culture, "{0:0.###}:1", layout.Scale) : string.Format(Culture, "1:{0:0.###}", 1 / layout.Scale);
                var pageText = layout.Pages.Count > 1 ? $"   {F("Page {0}/{1} (row {2}, column {3})", number + 1, layout.Pages.Count, page.Row + 1, page.Column + 1)}" : "";
                var unitText = dimensioned ? "   " + (doc.Units == DrawingUnits.Inches ? T("Dimensions in inches") : T("Dimensions in mm")) : "";
                var caption = $"{doc.Name}{(part != null ? " - " + part.Name : "")}   {T("Scale")} {scaleText}{pageText}{unitText}   {DateTime.Now.ToString("d", Culture)}";
                canvas.DrawText(caption, (float)layout.Margin, (float)(layout.PaperHeight - layout.Margin - 1), font, text);
            }
        }
    }

    /// <summary>The crosses a page shares with its neighbours, and the lines to cut along through them.</summary>
    private static void DrawMarks(SKCanvas canvas, PrintLayout layout, int number, SKRect area, Func<Point2, SKPoint> map)
    {
        using var line = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.13f, Color = SKColors.Black, IsAntialias = true };
        using var cut = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.13f, Color = new SKColor(120, 120, 120), IsAntialias = true, PathEffect = SKPathEffect.CreateDash([2, 2], 0) };
        using var font = new SKFont(TextOutlines.PlainFace, 3.5f) { Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None };
        using var text = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        var marks = layout.Marks().Where(m => m.First == number || m.Second == number).ToList();
        // Two marks lie on each line.
        foreach (var m in marks.DistinctBy(m => (m.First, m.Second)))
        {
            var p = map(m.At);
            if (m.Beside) canvas.DrawLine(p.X, area.Top, p.X, area.Bottom, cut);
            else canvas.DrawLine(area.Left, p.Y, area.Right, p.Y, cut);
        }
        foreach (var m in marks)
        {
            var p = map(m.At);
            canvas.DrawLine(p.X - 4, p.Y, p.X + 4, p.Y, line);
            canvas.DrawLine(p.X, p.Y - 4, p.X, p.Y + 4, line);
            canvas.DrawCircle(p, 2, line);
            // On the side of the line that stays on this page.
            var (dx, dy) = m.Beside ? (m.First == number ? -5.5f : 3f, -2f) : (3f, m.First == number ? -2f : 4.5f);
            canvas.DrawText(m.Name, p.X + dx, p.Y + dy, font, text);
        }
    }

    /// <summary>100 mm (4 inches) to measure on the paper, as far as the page is wide enough.</summary>
    private static void DrawRuler(SKCanvas canvas, SKRect area, bool inches)
    {
        var (unit, count) = inches ? (25.4f, 4) : (10f, 10);
        while (count > 1 && unit * count > area.Width - 60) count--;
        using var line = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0.2f, Color = SKColors.Black, IsAntialias = true };
        using var font = new SKFont(TextOutlines.PlainFace, 3);
        using var text = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        var y = area.Bottom + (float)RulerHeight - 1.5f;
        canvas.DrawLine(area.Left, y, area.Left + unit * count, y, line);
        for (var i = 0; i <= count; i++)
        {
            var high = i == 0 || i == count ? 4 : 2;
            canvas.DrawLine(area.Left + unit * i, y, area.Left + unit * i, y - high, line);
        }
        var length = inches ? F("{0} inches", count) : $"{10 * count} mm";
        canvas.DrawText(F("{0}: measure to check the size", length), area.Left + unit * count + 3, y, font, text);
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
