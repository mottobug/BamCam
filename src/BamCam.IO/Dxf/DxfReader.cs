using System.Globalization;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.IO.Dxf;

/// <summary>
/// Minimal ASCII DXF reader: LINE, ARC, CIRCLE, LWPOLYLINE, POLYLINE/VERTEX, POINT, SPLINE, ELLIPSE,
/// and INSERT of blocks. Entities are placed on layers named after their DXF layer.
/// </summary>
public sealed class DxfReader
{
    private readonly List<(int Code, string Value)> _pairs = [];
    private int _pos;
    private readonly Dictionary<string, (Point3 Base, List<RawEntity> Entities)> _blocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RgbColor> _layerColors = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Warnings { get; } = [];

    /// <summary>
    /// Whether the file says its units ($INSUNITS in the header): the drawing is then in inches or millimetres, other
    /// units (feet, centimetres, metres, mils) scaled into those. Without it the numbers are taken as they are.
    /// </summary>
    public bool UnitsFromFile { get; private set; }

    private int _insUnits;

    private sealed class RawEntity
    {
        public required string Type { get; init; }
        public List<(int Code, string Value)> Data { get; } = [];
        public List<RawEntity> Vertices { get; } = [];

        public string Layer => Get(8) ?? "0";
        public string? Get(int code) => Data.FirstOrDefault(d => d.Code == code).Value;
        public double D(int code, double fallback = 0) =>
            Data.FirstOrDefault(d => d.Code == code) is { Value: { } v } && double.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : fallback;
        public int I(int code) => (int)D(code);
        public IEnumerable<double> All(int code) => Data.Where(d => d.Code == code)
            .Select(d => double.TryParse(d.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0);
    }

    public static CadDocument Load(string path, out List<string> warnings) => Load(path, out warnings, out _);

    /// <summary>Reads a DXF file; <paramref name="unitsFromFile"/>: it says its units (see <see cref="UnitsFromFile"/>).</summary>
    public static CadDocument Load(string path, out List<string> warnings, out bool unitsFromFile)
    {
        var reader = new DxfReader();
        var doc = reader.Read(File.ReadAllLines(path));
        doc.Name = Path.GetFileNameWithoutExtension(path);
        warnings = reader.Warnings;
        unitsFromFile = reader.UnitsFromFile;
        return doc;
    }

    public CadDocument Read(string[] lines)
    {
        for (var i = 0; i + 1 < lines.Length; i += 2)
        {
            if (!int.TryParse(lines[i].Trim(), out var code)) continue;
            _pairs.Add((code, lines[i + 1].TrimEnd()));
        }

        var doc = new CadDocument();
        var entities = new List<RawEntity>();
        while (_pos < _pairs.Count)
        {
            var (code, value) = _pairs[_pos];
            if (code == 0 && value == "SECTION" && _pos + 1 < _pairs.Count)
            {
                var name = _pairs[_pos + 1].Value;
                _pos += 2;
                switch (name)
                {
                    case "HEADER": ReadHeader(); break;
                    case "TABLES": ReadTables(); break;
                    case "BLOCKS": ReadBlocks(); break;
                    case "ENTITIES": entities = ReadEntityList("ENDSEC"); break;
                    default: SkipTo("ENDSEC"); break;
                }
                continue;
            }
            _pos++;
        }

        foreach (var raw in entities) AddEntity(doc, raw, Matrix4.Identity, 0);
        ApplyUnits(doc);
        if (doc.Layers.Count == 0) doc.Layers.Add(new Layer("Default"));
        doc.ActiveLayerName = doc.Layers[0].Name;
        doc.Parts.Add(new Core.Cam.Part { Name = "Part1" });
        doc.ActivePartName = "Part1";
        doc.IsModified = false;
        return doc;
    }

    /// <summary>The header variables BamCam uses: $INSUNITS, the units of the drawing.</summary>
    private void ReadHeader()
    {
        while (_pos < _pairs.Count && !(_pairs[_pos].Code == 0 && _pairs[_pos].Value == "ENDSEC"))
        {
            if (_pairs[_pos] is (9, "$INSUNITS") && _pos + 1 < _pairs.Count && _pairs[_pos + 1].Code == 70
                && int.TryParse(_pairs[_pos + 1].Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var units))
                _insUnits = units;
            _pos++;
        }
        _pos++;
    }

    /// <summary>
    /// The drawing in the units of the file: inches or millimetres as they are; feet and mils into inches, centimetres
    /// and metres into millimetres. Unitless (0) and other units leave the numbers as they are.
    /// </summary>
    private void ApplyUnits(CadDocument doc)
    {
        (DrawingUnits Units, double Scale)? map = _insUnits switch
        {
            1 => (DrawingUnits.Inches, 1),
            2 => (DrawingUnits.Inches, 12),
            9 => (DrawingUnits.Inches, 0.001),
            4 => (DrawingUnits.Millimeters, 1),
            5 => (DrawingUnits.Millimeters, 10),
            6 => (DrawingUnits.Millimeters, 1000),
            _ => null,
        };
        if (map is not { } m) return;
        doc.Units = m.Units;
        UnitsFromFile = true;
        if (m.Scale != 1)
            foreach (var e in doc.AllEntities().ToList()) e.ApplyTransform(Matrix4.Scale(m.Scale, m.Scale, m.Scale));
    }

    private void SkipTo(string marker)
    {
        while (_pos < _pairs.Count && !(_pairs[_pos].Code == 0 && _pairs[_pos].Value == marker)) _pos++;
        _pos++;
    }

    private void ReadTables()
    {
        while (_pos < _pairs.Count)
        {
            var (code, value) = _pairs[_pos];
            if (code == 0 && value == "ENDSEC") { _pos++; return; }
            if (code == 0 && value == "LAYER")
            {
                _pos++;
                string? name = null;
                var color = 7;
                int? trueColor = null;
                while (_pos < _pairs.Count && _pairs[_pos].Code != 0)
                {
                    if (_pairs[_pos].Code == 2) name = _pairs[_pos].Value.Trim();
                    if (_pairs[_pos].Code == 62) int.TryParse(_pairs[_pos].Value.Trim(), out color);
                    // A true colour (newer files) goes before the index, which is only the nearest of the 255.
                    if (_pairs[_pos].Code == 420 && int.TryParse(_pairs[_pos].Value.Trim(), out var rgb)) trueColor = rgb;
                    _pos++;
                }
                if (name != null) _layerColors[name] = trueColor is { } tc ? DxfColors.FromTrueColor(tc) : DxfColors.FromIndex(color);
                continue;
            }
            _pos++;
        }
    }

    private void ReadBlocks()
    {
        while (_pos < _pairs.Count)
        {
            var (code, value) = _pairs[_pos];
            if (code == 0 && value == "ENDSEC") { _pos++; return; }
            if (code == 0 && value == "BLOCK")
            {
                _pos++;
                // The base point (10, 20, 30) is the point of the block that an INSERT puts at its place.
                var head = new RawEntity { Type = value };
                while (_pos < _pairs.Count && _pairs[_pos].Code != 0)
                {
                    head.Data.Add(_pairs[_pos]);
                    _pos++;
                }
                var list = ReadEntityList("ENDBLK");
                if (head.Get(2)?.Trim() is { } name) _blocks[name] = (new Point3(head.D(10), head.D(20), head.D(30)), list);
                continue;
            }
            _pos++;
        }
    }

    private List<RawEntity> ReadEntityList(string end)
    {
        var list = new List<RawEntity>();
        RawEntity? polyline = null;
        while (_pos < _pairs.Count)
        {
            var (code, value) = _pairs[_pos];
            if (code != 0)
            {
                _pos++;
                continue;
            }
            if (value == end)
            {
                _pos++;
                break;
            }
            _pos++;
            var e = new RawEntity { Type = value };
            while (_pos < _pairs.Count && _pairs[_pos].Code != 0)
            {
                e.Data.Add(_pairs[_pos]);
                _pos++;
            }
            switch (value)
            {
                case "POLYLINE":
                    polyline = e;
                    list.Add(e);
                    break;
                case "VERTEX" when polyline != null:
                    polyline.Vertices.Add(e);
                    break;
                case "SEQEND":
                    polyline = null;
                    break;
                default:
                    list.Add(e);
                    break;
            }
        }
        return list;
    }

    private Layer LayerFor(CadDocument doc, string name)
    {
        var layer = doc.Layers.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (layer != null) return layer;
        layer = new Layer(name) { Color = _layerColors.TryGetValue(name, out var c) ? c : RgbColor.DefaultLayer };
        doc.Layers.Add(layer);
        return layer;
    }

    private void AddEntity(CadDocument doc, RawEntity e, Matrix4 m, int depth)
    {
        var layer = LayerFor(doc, e.Layer);
        Entity? result = null;
        switch (e.Type)
        {
            case "LINE":
            {
                var l = new LineEntity();
                l.Points.Add(new Point3(e.D(10), e.D(20), e.D(30)));
                l.Points.Add(new Point3(e.D(11), e.D(21), e.D(31)));
                result = l;
                break;
            }
            case "CIRCLE":
                result = new CircleEntity { Center = new Point3(e.D(10), e.D(20), e.D(30)), Diameter = 2 * e.D(40) };
                break;
            case "ARC":
            {
                var start = e.D(50);
                var end = e.D(51);
                var sweep = end - start;
                if (sweep <= 0) sweep += 360;
                result = new ArcEntity { Center = new Point3(e.D(10), e.D(20), e.D(30)), Radius = e.D(40), StartAngle = start, Sweep = sweep };
                break;
            }
            case "POINT":
            {
                var p = new PointListEntity();
                p.Points.Add(new Point3(e.D(10), e.D(20), e.D(30)));
                result = p;
                break;
            }
            case "LWPOLYLINE":
            {
                var xs = new List<double>();
                var ys = new List<double>();
                var bulges = new List<double>();
                // Bulge (42) belongs to the preceding vertex.
                foreach (var (code, value) in e.Data)
                {
                    var v = double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0;
                    if (code == 10) { xs.Add(v); bulges.Add(0); }
                    else if (code == 20) ys.Add(v);
                    else if (code == 42 && bulges.Count > 0) bulges[^1] = v;
                }
                var elev = e.D(38);
                var pl = new PolylineEntity { Closed = (e.I(70) & 1) != 0 };
                for (var i = 0; i < Math.Min(xs.Count, ys.Count); i++) pl.Points.Add(new Vertex(new Point3(xs[i], ys[i], elev), bulges[i]));
                result = pl;
                break;
            }
            case "POLYLINE":
            {
                var flags = e.I(70);
                if ((flags & (16 | 64)) != 0)
                {
                    Warnings.Add(Tr.T("Polygon meshes in DXF are not supported and were skipped."));
                    break;
                }
                var pl = new PolylineEntity { Closed = (flags & 1) != 0 };
                foreach (var v in e.Vertices)
                    pl.Points.Add(new Vertex(new Point3(v.D(10), v.D(20), v.D(30)), v.D(42)));
                result = pl;
                break;
            }
            case "SPLINE":
                result = Spline(e);
                break;
            case "ELLIPSE":
                result = Ellipse(e);
                break;
            case "INSERT":
            {
                var name = e.Get(2)?.Trim() ?? "";
                if (depth > 8 || !_blocks.TryGetValue(name, out var block))
                {
                    Warnings.Add(Tr.F("Block '{0}' not found.", name));
                    break;
                }
                var sx = e.D(41, 1);
                var sy = e.D(42, 1);
                var t = Matrix4.Translation(-block.Base.X, -block.Base.Y, -block.Base.Z) *
                        Matrix4.Scale(sx, sy, e.D(43, 1)) * Matrix4.RotationZ(Angles.ToRadians(e.D(50))) *
                        Matrix4.Translation(e.D(10), e.D(20), e.D(30)) * FromObjectAxes(e);
                foreach (var child in block.Entities) AddEntity(doc, child, t * m, depth + 1);
                return;
            }
            case "TEXT" or "MTEXT" or "DIMENSION" or "HATCH" or "SOLID" or "3DFACE" or "VIEWPORT" or "ATTDEF" or "ATTRIB":
                break;
            default:
                Warnings.Add(Tr.F("DXF entity type {0} is not supported.", e.Type));
                break;
        }
        if (result == null) return;
        // These are given in the axes of the object. The others (and polylines in space, flag 8) are in those of the drawing.
        if (e.Type is "CIRCLE" or "ARC" or "LWPOLYLINE" || (e.Type == "POLYLINE" && (e.I(70) & 8) == 0)) m = FromObjectAxes(e) * m;
        if (!m.IsIdentity) result.ApplyTransform(m);
        doc.AddEntity(result, layer);
    }

    /// <summary>
    /// From the axes of a flat object to those of the drawing: its Z axis is the extrusion direction (210, 220, 230), its
    /// X axis follows from that by the "arbitrary axis" rule of the format. Seen from below (0, 0, -1), as Rhino writes some
    /// circles, X counts the other way (reported in the cnc-aus-holz.at forum).
    /// </summary>
    private static Matrix4 FromObjectAxes(RawEntity e)
    {
        var (x, y, z) = (e.D(210), e.D(220), e.D(230, 1));
        var length = Math.Sqrt(x * x + y * y + z * z);
        if (length < 1e-12) return Matrix4.Identity;
        (x, y, z) = (x / length, y / length, z / length);
        if (z > 0 && Math.Abs(x) < 1e-12 && Math.Abs(y) < 1e-12) return Matrix4.Identity;
        // The Y axis of the drawing (near its Z axis) or its Z axis, crossed with the direction.
        var (ax, ay, az) = Math.Abs(x) < 1.0 / 64 && Math.Abs(y) < 1.0 / 64 ? (z, 0.0, -x) : (-y, x, 0.0);
        var l = Math.Sqrt(ax * ax + ay * ay + az * az);
        (ax, ay, az) = (ax / l, ay / l, az / l);
        return new Matrix4(
            ax, ay, az, 0,
            y * az - z * ay, z * ax - x * az, x * ay - y * ax, 0,
            x, y, z, 0,
            0, 0, 0, 1);
    }

    /// <summary>
    /// SPLINE: kept as a <see cref="SplineEntity"/> (control points 10/20/30, knots 40, weights 41, degree 71,
    /// flags 70: 1 = closed). Splines defined only by fit points become a polyline through those points.
    /// </summary>
    private static Entity? Spline(RawEntity e)
    {
        var degree = Math.Max(e.I(71), 1);
        var knots = e.All(40).ToList();
        var weights = e.All(41).ToList();
        var cx = e.All(10).ToList();
        var cy = e.All(20).ToList();
        var cz = e.All(30).ToList();
        var closed = (e.I(70) & 1) != 0;
        if (cx.Count >= 2 && cy.Count == cx.Count)
        {
            var ctrl = cx.Select((x, i) => new Point3(x, cy[i], i < cz.Count ? cz[i] : 0)).ToList();
            if (knots.Count != ctrl.Count + Math.Min(degree, ctrl.Count - 1) + 1) knots = [];
            var s = new SplineEntity(degree, ctrl, knots, weights.Count == ctrl.Count ? weights : null, closed)
            {
                KnotTolerance = e.D(42), ControlPointTolerance = e.D(43), FitTolerance = e.D(44),
            };
            var fx = e.All(11).ToList();
            var fy = e.All(21).ToList();
            var fz = e.All(31).ToList();
            for (var i = 0; i < fx.Count && i < fy.Count; i++) s.FitPoints.Add(new Point3(fx[i], fy[i], i < fz.Count ? fz[i] : 0));
            return s;
        }
        var fitX = e.All(11).ToList();
        var fitY = e.All(21).ToList();
        if (fitX.Count < 2) return null;
        var pts = fitX.Zip(fitY, (x, y) => new Point2(x, y)).ToList();
        if (closed && pts[0].AlmostEquals(pts[^1], 1e-9)) pts.RemoveAt(pts.Count - 1);
        return new PolylineEntity(ArcFitter.Fit(Path2.FromPoints(pts, closed), 0.005));
    }
    private static PolylineEntity Ellipse(RawEntity e)
    {
        var c = new Point2(e.D(10), e.D(20));
        var major = new Point2(e.D(11), e.D(21));
        var ratio = e.D(40, 1);
        var t0 = e.D(41, 0);
        var t1 = e.D(42, Math.PI * 2);
        if (t1 <= t0) t1 += Math.PI * 2;
        // Seen from below it runs the other way round (its centre and axis are in the axes of the drawing).
        var minor = major.Perp * (e.D(230, 1) < 0 ? -ratio : ratio);
        var full = Math.Abs(t1 - t0 - Math.PI * 2) < 1e-6;
        var steps = 96;
        var pts = new List<Point2>();
        for (var i = 0; i <= (full ? steps - 1 : steps); i++)
        {
            var t = t0 + (t1 - t0) * i / steps;
            pts.Add(c + major * Math.Cos(t) + minor * Math.Sin(t));
        }
        return new PolylineEntity(ArcFitter.Fit(Path2.FromPoints(pts, full), 0.005));
    }

}
