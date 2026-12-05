using System.Globalization;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.StepImport;

/// <summary>
/// The output of bamcam-occt as a drawing: "MESH name vertices triangles" with "V x y z" and "T a b c" lines become
/// surfaces on the bodies layer, "LOOP z count" with "P x y bulge" lines closed polylines on the outlines layer. Lines
/// it does not know (also messages of Open CASCADE) are skipped.
/// </summary>
public static class OcctOutput
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static CadDocument Parse(TextReader reader, string bodiesLayer, string outlinesLayer)
    {
        // As a new drawing of BamCam: a layer for new objects and a part for the operations.
        var doc = CadDocument.CreateNew();
        Layer? bodies = null;
        Layer? outlines = null;
        var started = false;
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            if (!started)
            {
                started = parts[0] == "BAMCAM-OCCT";
                continue;
            }
            switch (parts[0])
            {
                case "MESH" when parts.Length >= 4 && Int(parts[2]) is { } vertexCount && Int(parts[3]) is { } triangleCount:
                {
                    var vertices = new List<Point3>(vertexCount);
                    var faces = new List<int>(triangleCount * 3);
                    while (vertices.Count < vertexCount && reader.ReadLine() is { } v)
                    {
                        var p = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length >= 4 && p[0] == "V") vertices.Add(new Point3(Num(p[1]), Num(p[2]), Num(p[3])));
                    }
                    while (faces.Count < triangleCount * 3 && reader.ReadLine() is { } t)
                    {
                        var p = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length < 4 || p[0] != "T") continue;
                        var a = Int(p[1]) ?? -1;
                        var b = Int(p[2]) ?? -1;
                        var c = Int(p[3]) ?? -1;
                        if (Math.Min(a, Math.Min(b, c)) < 0 || Math.Max(a, Math.Max(b, c)) >= vertices.Count) continue;
                        faces.AddRange([a, b, c]);
                    }
                    if (faces.Count == 0) break;
                    var surface = new SurfaceEntity();
                    surface.ShareMesh(vertices, faces);
                    doc.AddEntity(surface, bodies ??= AddLayer(doc, bodiesLayer, new RgbColor(127, 255, 0)));
                    break;
                }
                case "LOOP" when parts.Length >= 3 && Int(parts[2]) is { } count:
                {
                    var z = Num(parts[1]);
                    var points = new List<Vertex>(count);
                    while (points.Count < count && reader.ReadLine() is { } l)
                    {
                        var p = l.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length >= 4 && p[0] == "P") points.Add(new Vertex(new Point3(Num(p[1]), Num(p[2]), z), Num(p[3])));
                    }
                    if (points.Count < 2) break;
                    doc.AddEntity(new PolylineEntity(new Path2(points, closed: true)), outlines ??= AddLayer(doc, outlinesLayer, new RgbColor(0, 170, 255)));
                    break;
                }
            }
        }
        return doc;
    }

    private static Layer AddLayer(CadDocument doc, string name, RgbColor color)
    {
        var layer = new Layer(name) { Color = color };
        doc.Layers.Add(layer);
        return layer;
    }

    private static double Num(string text) => double.TryParse(text, NumberStyles.Float, Inv, out var v) ? v : 0;

    private static int? Int(string text) => int.TryParse(text, NumberStyles.Integer, Inv, out var v) && v >= 0 ? v : null;
}
