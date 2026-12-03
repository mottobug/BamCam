using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>
/// Tools ▸ Mass Properties: of the selected objects, as SolidWorks shows them. Closed outlines: area, perimeter,
/// centroid and second moments of area (nested outlines are holes); open ones: their length; with a thickness the
/// outlines are a plate cut out of a sheet. Closed meshes: volume, surface, mass, centre of mass and moments of
/// inertia. The centre of mass can be inserted as a point.
/// </summary>
public sealed class MassPropertiesWindow : Window
{
    /// <summary>Densities in g/cm³ of common materials.</summary>
    private static readonly (string Name, double Density)[] Materials =
    [
        ("Steel", 7.85), ("Stainless steel", 7.9), ("Cast iron", 7.2), ("Aluminium", 2.7), ("Brass", 8.5),
        ("Copper", 8.96), ("Titanium", 4.43), ("POM", 1.41), ("Polyamide (PA6)", 1.14), ("PE-HD", 0.95),
        ("Acrylic (PMMA)", 1.19), ("PVC", 1.39), ("MDF", 0.75), ("Birch plywood", 0.68), ("Beech", 0.72),
        ("Oak", 0.75), ("Pine", 0.52),
    ];

    /// <summary>The choices of the session.</summary>
    private static int _lastMaterial = 3;
    private static double _lastDensity = 2.7;

    private readonly AreaProperties? _area;
    private readonly double _length;
    private readonly int _open;
    private readonly SolidProperties? _solid;
    private readonly double _meshArea;
    private readonly bool _meshOpen;
    private readonly double _mmPerUnit;
    private readonly string _unit;
    private readonly NumericUpDown _thickness;
    private readonly NumericUpDown _density = new() { Minimum = 0, Maximum = 100, Increment = 0.01m, FormatString = "0.###", Width = 120 };
    private readonly ComboBox _material = new() { MinWidth = 200 };
    private readonly TextBox _report = new()
    {
        IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Consolas, Menlo, DejaVu Sans Mono, monospace"),
        FontSize = 13, TextWrapping = TextWrapping.NoWrap, MinHeight = 380,
    };
    private bool _updating;

    /// <param name="insertPoint">Inserts a point (the centre of mass) into the drawing.</param>
    public MassPropertiesWindow(IReadOnlyList<Entity> entities, DrawingUnits units, double stockThickness, Action<Point3> insertPoint)
    {
        Title = T("Mass Properties");
        Width = 640;
        Height = 640;
        MinWidth = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _mmPerUnit = units switch
        {
            DrawingUnits.Inches => 25.4, DrawingUnits.Centimeters => 10, DrawingUnits.Meters => 1000, DrawingUnits.Thousandths => 0.0254,
            _ => 1,
        };
        _unit = units switch
        {
            DrawingUnits.Inches => "in", DrawingUnits.Centimeters => "cm", DrawingUnits.Meters => "m", DrawingUnits.Thousandths => "thou",
            _ => "mm",
        };

        // Outlines and meshes of the selection, in drawing coordinates.
        var closed = new List<Path2>();
        var open = new List<Path2>();
        var triangles = new List<(Point3, Point3, Point3)>();
        foreach (var e in entities)
        {
            if (e is SurfaceEntity mesh)
            {
                var v = mesh.WorldVertices().ToList();
                for (var i = 0; i + 2 < mesh.Faces.Count; i += 3) triangles.Add((v[mesh.Faces[i]], v[mesh.Faces[i + 1]], v[mesh.Faces[i + 2]]));
                continue;
            }
            foreach (var p in e.ToPaths())
                if (p.Count >= 2) (p.Closed ? closed : open).Add(p);
        }
        _area = MassProperties.Area(closed);
        _open = open.Count;
        _length = open.Sum(p => p.Length);
        if (triangles.Count > 0)
        {
            _solid = MassProperties.Solid(triangles);
            _meshArea = MassProperties.SurfaceArea(triangles);
            _meshOpen = _solid == null;
        }

        _thickness = new NumericUpDown { Minimum = 0, Maximum = 1_000_000, Increment = 1, FormatString = "0.###", Width = 120, Value = (decimal)Math.Max(0, stockThickness) };
        _material.ItemsSource = Materials.Select(m => $"{T(m.Name)} ({m.Density.ToString("0.##", CultureInfo.CurrentCulture)} g/cm³)").Append(T("Own density")).ToList();
        _material.SelectedIndex = Math.Clamp(_lastMaterial, 0, Materials.Length);
        _density.Value = (decimal)(_lastMaterial < Materials.Length ? Materials[_lastMaterial].Density : _lastDensity);
        _material.SelectionChanged += (_, _) =>
        {
            if (_updating || _material.SelectedIndex < 0) return;
            _lastMaterial = _material.SelectedIndex;
            if (_material.SelectedIndex < Materials.Length)
            {
                _updating = true;
                _density.Value = (decimal)Materials[_material.SelectedIndex].Density;
                _updating = false;
            }
            Update();
        };
        _density.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            _lastDensity = (double)(_density.Value ?? 0);
            // A density typed in: the material is "own density" unless it is the one of the material.
            if (_material.SelectedIndex < Materials.Length && Math.Abs(Materials[_material.SelectedIndex].Density - _lastDensity) > 1e-9)
            {
                _updating = true;
                _material.SelectedIndex = Materials.Length;
                _lastMaterial = Materials.Length;
                _updating = false;
            }
            Update();
        };
        _thickness.ValueChanged += (_, _) => Update();

        var copy = new Button { Content = T("Copy") };
        copy.Click += async (_, _) =>
        {
            if (Clipboard is { } clipboard) await clipboard.SetTextAsync(_report.Text ?? "");
        };
        var insert = new Button { Content = T("Insert Centre of Mass") };
        insert.Click += (_, _) =>
        {
            if (CentreOfMass() is { } c) insertPoint(c);
        };
        var close = new Button { Content = T("Close"), IsCancel = true };
        close.Click += (_, _) => Close();

        var options = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,16,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 6 };
        void Put(Control c, int row, int column)
        {
            Grid.SetRow(c, row);
            Grid.SetColumn(c, column);
            if (c is TextBlock) c.VerticalAlignment = VerticalAlignment.Center;
            options.Children.Add(c);
        }
        Put(new TextBlock { Text = T("Material:") }, 0, 0);
        Put(_material, 0, 1);
        Put(new TextBlock { Text = T("Density (g/cm³):") }, 0, 3);
        Put(_density, 0, 4);
        Put(new TextBlock { Text = F("Plate thickness ({0}):", _unit) }, 1, 0);
        Put(_thickness, 1, 1);
        Put(new TextBlock { Text = T("0 = outlines only"), Foreground = Brushes.Gray }, 1, 3);
        Grid.SetColumnSpan(options.Children[^1], 2);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { copy, insert, close } };
        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(options, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        options.Margin = new Thickness(0, 0, 0, 10);
        buttons.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(options);
        root.Children.Add(buttons);
        root.Children.Add(_report);
        Content = root;
        insert.IsEnabled = _area != null || _solid != null;
        Update();
    }

    private double Thickness => (double)(_thickness.Value ?? 0);

    /// <summary>The density in g per cubic drawing unit.</summary>
    private double DensityPerUnit => (double)(_density.Value ?? 0) * Math.Pow(_mmPerUnit / 10, 3);

    /// <summary>The centre of mass shown: of the meshes, else of the plate, else of the area.</summary>
    private Point3? CentreOfMass()
    {
        if (_solid != null) return _solid.Centroid;
        if (_area == null) return null;
        return Thickness > 0 ? MassProperties.Plate(_area, Thickness).Centroid : new Point3(_area.Centroid.X, _area.Centroid.Y, _area.Z);
    }

    private static string N(double v) => v.ToString(Math.Abs(v) >= 1e6 ? "#,0" : Math.Abs(v) >= 100 ? "#,0.##" : "0.####", CultureInfo.CurrentCulture);

    private void Update()
    {
        var u = _unit;
        var s = new StringBuilder();
        void Line(string label, string value) => s.AppendLine($"  {label,-34} {value}");
        if (_area == null && _open == 0 && _solid == null && !_meshOpen)
        {
            _report.Text = T("Select closed outlines, lines or 3D meshes first.");
            return;
        }
        if (_area is { } a)
        {
            s.AppendLine(F("Outlines ({0} shape(s), {1} hole(s))", a.Shapes, a.Holes));
            Line(T("Area"), $"{N(a.Area)} {u}²");
            Line(T("Perimeter"), $"{N(a.Perimeter)} {u}");
            Line(T("Centroid X, Y"), $"{N(a.Centroid.X)}, {N(a.Centroid.Y)} {u}");
            s.AppendLine(T("  Second moments of area at the centroid:"));
            Line(T("Ix (about X, ∫y² dA)"), $"{N(a.Ix)} {u}⁴");
            Line(T("Iy (about Y, ∫x² dA)"), $"{N(a.Iy)} {u}⁴");
            Line(T("Ixy (∫xy dA)"), $"{N(a.Sxy)} {u}⁴");
            Line(T("Polar Ip"), $"{N(a.Polar)} {u}⁴");
            var (angle, max, min) = a.Principal();
            Line(F("I1 (axis at {0}° to X)", angle.ToString("0.##", CultureInfo.CurrentCulture)), $"{N(max)} {u}⁴");
            Line(F("I2 (axis at {0}° to X)", (angle > 0 ? angle - 90 : angle + 90).ToString("0.##", CultureInfo.CurrentCulture)), $"{N(min)} {u}⁴");
            s.AppendLine();
        }
        if (_open > 0)
        {
            s.AppendLine(F("Open outlines ({0})", _open));
            Line(T("Length"), $"{N(_length)} {u}");
            s.AppendLine();
        }
        if (_area != null && Thickness > 0)
        {
            s.AppendLine(F("Plate {0} {1} thick (from the outlines down)", N(Thickness), u));
            Solid(MassProperties.Plate(_area, Thickness));
        }
        if (_solid != null)
        {
            s.AppendLine(T("Solid (closed meshes)"));
            Solid(_solid);
        }
        else if (_meshOpen)
        {
            s.AppendLine(T("Meshes (not closed: no volume)"));
            Line(T("Surface area"), $"{N(_meshArea)} {u}²");
        }
        _report.Text = s.ToString();

        void Solid(SolidProperties p)
        {
            var rho = DensityPerUnit;
            var mass = p.Volume * rho;
            Line(T("Volume"), $"{N(p.Volume)} {u}³");
            Line(T("Surface area"), $"{N(p.SurfaceArea)} {u}²");
            Line(T("Mass"), mass >= 1000 ? $"{N(mass / 1000)} kg" : $"{N(mass)} g");
            Line(T("Centre of mass X, Y, Z"), $"{N(p.Centroid.X)}, {N(p.Centroid.Y)}, {N(p.Centroid.Z)} {u}");
            s.AppendLine(T("  Moments of inertia at the centre of mass:"));
            Line("Ixx, Iyy, Izz", $"{N(p.Ixx * rho)}, {N(p.Iyy * rho)}, {N(p.Izz * rho)} g·{u}²");
            Line(T("Ixy, Ixz, Iyz (∫xy dm …)"), $"{N(p.Ixy * rho)}, {N(p.Ixz * rho)}, {N(p.Iyz * rho)} g·{u}²");
            var pr = p.Principal();
            Line(T("Principal moments"), $"{N(pr[0] * rho)}, {N(pr[1] * rho)}, {N(pr[2] * rho)} g·{u}²");
            s.AppendLine();
        }
    }
}
