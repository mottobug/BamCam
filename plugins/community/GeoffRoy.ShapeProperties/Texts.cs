using System.Globalization;

namespace BamCam.ShapeProperties;

/// <summary>All texts of the plugin (menu, messages, results) in English and German.</summary>
internal sealed class Texts(bool german)
{
    /// <summary>Numbers in the results: decimal comma in German, decimal point in English.</summary>
    private readonly CultureInfo culture = german ? CultureInfo.GetCultureInfo("de-DE") : CultureInfo.InvariantCulture;

    public string Header => german ? "_Querschnittswerte..." : "Shape _Properties...";

    public string Description => german
        ? "Fläche, Umfang, Schwerpunkt und Flächenträgheitsmomente geschlossener ebener Formen (Polylinie, Rechteck, Kreis, Spline, Region), auch um eine ausgewählte Linie."
        : "Area, perimeter, centroid and second moments of area of closed plane shapes (polyline, rectangle, circle, spline, region), also about a selected line.";

    public string Undo => german ? "Querschnittswerte: Markierungen" : "Shape properties: markers";

    public string NoShape => german
        ? "Querschnittswerte: Wählen Sie mindestens eine geschlossene Form (Polylinie, Rechteck, Kreis, Spline oder Region) und bei Bedarf eine Linie als Achse."
        : "Shape properties: select at least one closed shape (polyline, rectangle, circle, spline or region) and, if wanted, a line as an axis.";

    public string OpenSkipped(int count) => german
        ? $"Querschnittswerte: {count} offene Polylinie(n)/Spline(s) werden übergangen; nur geschlossene Formen haben eine Fläche."
        : $"Shape properties: {count} open polyline(s)/spline(s) skipped; only closed shapes have an area.";

    public string OthersSkipped(int count) => german
        ? $"Querschnittswerte: {count} ausgewählte Objekte sind weder eine geschlossene Form noch eine Linie und werden übergangen."
        : $"Shape properties: {count} selected objects are neither a closed shape nor a line and are skipped.";

    public string BadLine => german
        ? "Querschnittswerte: Eine ausgewählte Linie hat die Länge 0 und wird als Achse übergangen."
        : "Shape properties: a selected line has zero length and is skipped as an axis.";

    public string LineMorePoints(int index, int count) => german
        ? $"Querschnittswerte: Linie {index} hat {count} Punkte; die Achse geht durch ihren ersten und letzten Punkt."
        : $"Shape properties: line {index} has {count} points; the axis goes through its first and last point.";

    public string Heading(int shapes, int lines, string units) => german
        ? $"===== Querschnittswerte: {shapes} Form(en){(lines > 0 ? $", {lines} Achse(n)" : "")}{(units == "" ? "" : $", Einheit {units}")} ====="
        : $"===== Shape properties: {shapes} shape(s){(lines > 0 ? $", {lines} axis line(s)" : "")}{(units == "" ? "" : $", units {units}")} =====";

    public string ShapeTitle(int index, string type, int holes, string? layer)
    {
        var holeText = holes == 0 ? "" : german ? $" mit {holes} Loch/Löchern" : $" with {holes} hole(s)";
        var layerText = string.IsNullOrEmpty(layer) ? "" : german ? $", Ebene „{layer}“" : $", layer \"{layer}\"";
        return german ? $"Form {index}: {type}{holeText}{layerText}" : $"Shape {index}: {type}{holeText}{layerText}";
    }

    public string TypeName(string type) => (type, german) switch
    {
        ("Polyline", true) => "Polylinie",
        ("Rectangle", true) => "Rechteck",
        ("Circle", true) => "Kreis",
        ("Spline", true) => "Spline",
        ("Region", true) => "Region",
        _ => type,
    };

    public string NotAtZ0(double zMin, double zMax) => german
        ? $"  Hinweis: Die Form liegt nicht bei Z = 0 (Z von {N(zMin)} bis {N(zMax)}); gerechnet wird mit ihrer Projektion in die X,Y-Ebene."
        : $"  Note: the shape is not at Z = 0 (Z from {N(zMin)} to {N(zMax)}); it is measured as projected onto the X,Y plane.";

    public string NoArea => german
        ? "  Die Fläche ist 0; es gibt keine Werte."
        : "  The area is zero; there are no values.";

    public string Area(double a, string u) => german
        ? $"  Fläche A = {N(a)}{Unit(u, "²")}"
        : $"  Area A = {N(a)}{Unit(u, "²")}";

    public string Perimeter(double outer, double holes, int holeCount, string u) => (holeCount, german) switch
    {
        (0, true) => $"  Umfang U = {N(outer)}{Unit(u, "")}",
        (0, false) => $"  Perimeter P = {N(outer)}{Unit(u, "")}",
        (_, true) => $"  Umfang U = {N(outer + holes)}{Unit(u, "")} (Außenkontur {N(outer)}{Unit(u, "")}, Löcher {N(holes)}{Unit(u, "")})",
        (_, false) => $"  Perimeter P = {N(outer + holes)}{Unit(u, "")} (outline {N(outer)}{Unit(u, "")}, holes {N(holes)}{Unit(u, "")})",
    };

    public string TotalPerimeter(int shapes, double p, string u) => german
        ? $"Querschnittswerte: Gesamtumfang aller {shapes} Formen U = {N(p)}{Unit(u, "")}"
        : $"Shape properties: total perimeter of all {shapes} shapes P = {N(p)}{Unit(u, "")}";

    public string Centroid(double x, double y, string u) => german
        ? $"  Schwerpunkt Xs = {N(x)}{Unit(u, "")}, Ys = {N(y)}{Unit(u, "")}"
        : $"  Centroid Xc = {N(x)}{Unit(u, "")}, Yc = {N(y)}{Unit(u, "")}";

    public string Ixc(double i, string u) => german
        ? $"  Flächenträgheitsmoment um die X-Achse durch den Schwerpunkt Ix = {N(i)}{Unit(u, "⁴")}"
        : $"  Second moment of area about the X axis through the centroid Ixc = {N(i)}{Unit(u, "⁴")}";

    public string Iyc(double i, string u) => german
        ? $"  Flächenträgheitsmoment um die Y-Achse durch den Schwerpunkt Iy = {N(i)}{Unit(u, "⁴")}"
        : $"  Second moment of area about the Y axis through the centroid Iyc = {N(i)}{Unit(u, "⁴")}";

    public string Ixyc(double i, string u) => german
        ? $"  Deviationsmoment (Zentrifugalmoment) um diese Achsen Ixy = {N(i)}{Unit(u, "⁴")}"
        : $"  Product moment of area about these axes Ixyc = {N(i)}{Unit(u, "⁴")}";

    public string AboutLine(int index, double x1, double y1, double x2, double y2, double i, double d, string u) => german
        ? $"  Flächenträgheitsmoment um Linie {index} ({N(x1)}; {N(y1)}) – ({N(x2)}; {N(y2)}) IL = {N(i)}{Unit(u, "⁴")} (Abstand des Schwerpunkts von der Linie {N(d)}{Unit(u, "")})"
        : $"  Second moment of area about line {index} ({N(x1)}, {N(y1)}) – ({N(x2)}, {N(y2)}) IL = {N(i)}{Unit(u, "⁴")} (centroid {N(d)}{Unit(u, "")} from the line)";

    public string Markers(string layer) => german
        ? $"Querschnittswerte: Schwerpunkte und Achsen auf der neuen Ebene {layer}."
        : $"Shape properties: centroids and axes on the new layer {layer}.";

    public string Failed(string message) => german
        ? $"Querschnittswerte: Fehler: {message}"
        : $"Shape properties: error: {message}";

    private static string Unit(string unit, string power) => unit == "" ? "" : $" {unit}{power}";

    /// <summary>A number with about 7 significant digits, without trailing zeros and without exponent where sensible.</summary>
    public string N(double v)
    {
        if (v == 0 || double.IsNaN(v) || double.IsInfinity(v)) return v.ToString(culture);
        var magnitude = (int)Math.Floor(Math.Log10(Math.Abs(v)));
        if (magnitude >= 12 || magnitude < -6) return v.ToString("0.######E+0", culture);
        var decimals = Math.Clamp(6 - magnitude, 0, 12);
        var text = Math.Round(v, decimals).ToString("F" + decimals, culture);
        var separator = culture.NumberFormat.NumberDecimalSeparator;
        if (text.Contains(separator)) text = text.TrimEnd('0').TrimEnd(separator.ToCharArray());
        return text == "-0" ? "0" : text;
    }
}
