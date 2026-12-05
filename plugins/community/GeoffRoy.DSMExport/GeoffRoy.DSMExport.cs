// ============================================================================
// DSMExport - BamCam plugin (C#, .NET 10)
//
// Plugins ▸ DSMExport...: writes the selected point lists, lines, rectangles, polylines, arcs, circles and splines as a
// text file that the free version of DesignSpark Mechanical (DSM) imports (its "+File" button). Each shape is a block
// of lines "0 x y" in drawing coordinates, the blocks separated by an empty line; DSM draws a block as a polyline or as
// a spline through its points.
// ============================================================================
using System.ComponentModel;
using System.Globalization;
using System.Text;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Plugins;

namespace GeoffRoy.DSMExport;

public sealed class DSMExportPlugin : IBamCamPlugin
{
    public void Initialize(IPluginHost host)
    {
        var german = host.Language == "de";
        host.AddCommand(new PluginCommand
        {
            Header = "_DSMExport...",
            Menu = "Plugins",
            Description = german
                ? "Exportiert die ausgewählten Formen als Importdatei (.txt) für DesignSpark Mechanical."
                : "Exports the selected shapes as an import file (.txt) for DesignSpark Mechanical.",
            RequiresSelection = true,
            Execute = ctx => DSMExportCommand.Run(ctx, german),
        });
    }
}

/// <summary>How the shapes are written for DSM.</summary>
public enum OutputType
{
    /// <summary>Every shape as a polyline of straight lines (curves flattened within the tolerance).</summary>
    [Description("Straight Lines")] StraightLine,

    /// <summary>Arcs, circles and splines as splines through points on them, straight lines as lines.</summary>
    [Description("Splines")] Spline,
}

/// <summary>The values of the export window (the English texts are the keys of lang/de.json).</summary>
public sealed class DSMExportValues
{
    [Category("Output Type"), DisplayName("Line Type"),
     Description("Straight Lines: every shape as straight lines. Splines: arcs, circles and splines as splines, straight lines as lines.")]
    public OutputType LineType { get; set; } = OutputType.StraightLine;

    [Category("Output Type"), DisplayName("Fit"),
     Description("Splines only: DSM fits the splines to the points (fit=true in the file).")]
    public bool Fit { get; set; }

    [Category("Output Type"), DisplayName("Tolerance"),
     Description("Largest distance between a curve and the straight lines that replace it. Splines take points ten times as far apart.")]
    public double Tolerance { get; set; } = 0.1;
}

internal static class DSMExportCommand
{
    /// <summary>The values of the last use in this session.</summary>
    private static readonly DSMExportValues Last = new();

    public static async Task Run(ICommandContext ctx, bool german)
    {
        if (!await ctx.AskValues("DSMExport", Last)) return;
        if (!(Last.Tolerance > 0))
        {
            ctx.Log(german ? "DSMExport: Die Toleranz muss größer als 0 sein." : "DSMExport: the tolerance must be greater than 0.");
            return;
        }
        var text = new StringBuilder(Header(Last));
        var shapes = 0;
        foreach (var entity in ctx.Selection)
            if (Write(text, entity, Last)) shapes++;
        if (shapes == 0)
        {
            ctx.Log(german
                ? "DSMExport: Keine passenden Formen ausgewählt (Punktliste, Linie, Rechteck, Polylinie, Bogen, Kreis, Spline)."
                : "DSMExport: no shapes to export selected (point list, line, rectangle, polyline, arc, circle, spline).");
            return;
        }

        var path = await ctx.AskSaveFile(german ? "DSM-Export" : "DSM Export", "shapes.txt", german ? "DSM-Import" : "DSM import", "*.txt");
        if (path == null) return;
        try
        {
            await File.WriteAllTextAsync(path, text.ToString());
            ctx.Log(german ? $"DSMExport: {shapes} Form(en) in {path} gespeichert." : $"DSMExport: {shapes} shape(s) saved as {path}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ctx.Log($"DSMExport: {ex.Message}");
        }
    }

    /// <summary>The lines at the top of the file: 2D, polylines or splines, and the spline fit.</summary>
    internal static string Header(DSMExportValues v)
    {
        var header = new StringBuilder();
        Line(header, "3d=false");
        if (v.LineType == OutputType.StraightLine)
            Line(header, "Polyline=true");
        else
        {
            Line(header, "Polyline=false");
            if (v.Fit)
            {
                Line(header, "fit=true");
                Line(header, "fittol=" + v.Tolerance.ToString(CultureInfo.InvariantCulture));
            }
            else
                Line(header, "fit=false");
        }
        return header.ToString();
    }

    /// <summary>
    /// The blocks of one drawing object, in drawing coordinates (moved, rotated and scaled as it is drawn). False for an
    /// object that is not exported.
    /// </summary>
    internal static bool Write(StringBuilder text, Entity entity, DSMExportValues v)
    {
        switch (entity)
        {
            case PointListEntity points:
                // Each point a block of its own.
                foreach (var p in points.WorldPoints())
                {
                    Point(text, p.XY);
                    Line(text, "");
                }
                return true;
            case ArcEntity or CircleEntity or SplineEntity:
                // Curves: points along them, one block (a spline in DSM in spline mode).
                foreach (var path in entity.ToPaths().Where(p => p.Count >= 2))
                    Block(text, path.Flatten(v.LineType == OutputType.Spline ? 10 * v.Tolerance : v.Tolerance), path.Closed);
                return true;
            case LineEntity or RectEntity or PolylineEntity:
                foreach (var path in entity.ToPaths().Where(p => p.Count >= 2))
                {
                    if (v.LineType == OutputType.StraightLine)
                    {
                        Block(text, path.Flatten(v.Tolerance), path.Closed);
                        continue;
                    }
                    // Splines: each straight segment a block of its two ends (a straight line in DSM), each arc (rounded
                    // corners, bulges) a spline through points on it.
                    foreach (var segment in path.Segments())
                    {
                        if (segment.IsArc)
                        {
                            var arc = segment.ToArc().Flatten(10 * v.Tolerance, includeStart: false);
                            Block(text, [segment.Start.XY, .. arc], false);
                        }
                        else if (!segment.Start.XY.AlmostEquals(segment.End.XY))
                            Block(text, [segment.Start.XY, segment.End.XY], false);
                    }
                }
                return true;
            default:
                return false;
        }
    }

    /// <summary>The points as one block; a closed shape ends at its first point again.</summary>
    private static void Block(StringBuilder text, IReadOnlyList<Point2> points, bool closed)
    {
        if (points.Count == 0) return;
        foreach (var p in points) Point(text, p);
        if (closed && points.Count > 2 && !points[^1].AlmostEquals(points[0])) Point(text, points[0]);
        Line(text, "");
    }

    /// <summary>One point: "0 x y" with a decimal point whatever the language of the computer.</summary>
    private static void Point(StringBuilder text, Point2 p) =>
        Line(text, string.Format(CultureInfo.InvariantCulture, "0 {0:0.0000} {1:0.0000}", p.X, p.Y));

    /// <summary>A line with Windows line ends, as DSM (a Windows program) expects them.</summary>
    private static void Line(StringBuilder text, string line) => text.Append(line).Append("\r\n");
}
