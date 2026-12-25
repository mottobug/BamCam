using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>
/// Tools ▸ Speeds and Feeds for a turning operation: spindle speed from the diameter of the workpiece (not of the tool, as in
/// milling) and feeds per turn of the spindle; <see cref="ApplyTo"/> writes them into the operation.
/// </summary>
public sealed class TurningSpeedsWindow : Window
{
    private readonly List<CuttingMaterial> _materials;
    private readonly SpeedsFeedsSettings _settings;
    private readonly DrawingUnits _units;
    private readonly TurningOp _op;
    private readonly double _toolDiameter;
    private readonly ComboBox _material = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _toolMaterial = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown _diameter = Number(1, 3);
    private readonly NumericUpDown _speed = Number(5, 0);
    private readonly NumericUpDown _feed = Number(0.01m, 5);
    private readonly NumericUpDown _plunge = Number(0.01m, 5);
    private readonly NumericUpDown _maxRpm = Number(100, 0);
    private readonly CheckBox _constant = new() { Content = T("Constant Surface Speed") + " (G96)" };
    private readonly TextBlock _result = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _note = new() { Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, FontSize = 11 };
    private readonly Button _apply = new() { Content = T("Apply"), IsDefault = true, MinWidth = 90 };
    private bool _updating;

    /// <summary>The user pressed Apply.</summary>
    public bool Applied { get; private set; }

    public TurningSpeedsWindow(List<CuttingMaterial> materials, SpeedsFeedsSettings settings, CadDocument doc, TurningOp op, string name)
    {
        _materials = materials;
        _settings = settings;
        _units = doc.Units;
        _op = op;
        _toolDiameter = op.EffectiveToolDiameter(doc);
        Title = T("Speeds and Feeds") + " – " + name;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var unit = _units == DrawingUnits.Inches ? "in" : _units == DrawingUnits.Millimeters ? "mm" : T("units");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(12), ColumnSpacing = 8, RowSpacing = 6 };
        void Row(string label, Control input, string? suffix = null)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            void Put(Control c, int column)
            {
                Grid.SetRow(c, row);
                Grid.SetColumn(c, column);
                grid.Children.Add(c);
            }
            Put(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, 0);
            Put(input, 1);
            if (suffix != null) Put(new TextBlock { Text = suffix, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray }, 2);
        }
        var drill = op is LatheDrillOp;
        var thread = op is LatheThreadOp;
        Row(T("Material"), _material);
        Row(T("Tool Material"), _toolMaterial);
        Row(drill ? T("Drill Diameter") : T("Workpiece Diameter"), _diameter, unit);
        Row(T("Cutting Speed"), _speed, SpeedUnit);
        if (!thread) Row(T("Feed per Revolution"), _feed, F("{0}/turn", unit));
        if (op is LatheGrooveOp) Row(T("Plunge Feed per Revolution"), _plunge, F("{0}/turn", unit));
        Row(T("Maximum Spindle Speed"), _maxRpm, T("rpm"));
        if (op is SurfaceSpeedTurningOp) Row("", _constant);

        _material.ItemsSource = materials.Select(m => T(m.Name)).ToList();
        _material.SelectedIndex = Math.Max(0, materials.FindIndex(m => m.Name == settings.TurningMaterial));
        _toolMaterial.ItemsSource = new List<string> { T("Carbide"), T("High speed steel (HSS)") };
        _toolMaterial.SelectedIndex = settings.HighSpeedSteel ? 1 : 0;
        // The stock: its diameter is the largest one cut, so the speed is not too high anywhere.
        var radius = op.AutoValue(doc, nameof(MachineOp.StockSurface)) as double? ?? op.StockSurface.Value;
        _diameter.Value = (decimal)Math.Max(0, drill ? _toolDiameter : 2 * radius);
        _maxRpm.Value = (decimal)Math.Max(0, op is SurfaceSpeedTurningOp { MaxSpindleSpeed.Value: > 0 } limited ? limited.MaxSpindleSpeed.Value : settings.TurningMaxRpm);
        _constant.IsChecked = settings.ConstantSurfaceSpeed;
        FromMaterial();

        _material.SelectionChanged += (_, _) => FromMaterial();
        _toolMaterial.SelectionChanged += (_, _) => FromMaterial();
        foreach (var n in new[] { _diameter, _speed, _feed, _plunge, _maxRpm })
            n.ValueChanged += (_, _) =>
            {
                if (!_updating) Update();
            };
        _constant.IsCheckedChanged += (_, _) => Update();

        _apply.Click += (_, _) =>
        {
            Applied = true;
            Close();
        };
        var close = new Button { Content = T("Close"), IsCancel = true, MinWidth = 90 };
        close.Click += (_, _) => Close();
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(grid);
        panel.Children.Add(new StackPanel { Spacing = 4, Margin = new Thickness(12, 0), Children = { new Separator(), _result, _note } });
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 4, 12, 0),
            Children = { _apply, close },
        });
        Content = panel;
        Closing += (_, _) => Remember();
    }

    private static NumericUpDown Number(decimal increment, int decimals) => new()
    {
        Minimum = 0,
        Maximum = 1_000_000,
        Increment = increment,
        FormatString = decimals == 0 ? "0" : "0." + new string('#', decimals),
        NumberFormat = BamCam.Core.Localization.Tr.Culture.NumberFormat,
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    private static double D(NumericUpDown n) => (double)(n.Value ?? 0);

    private bool Imperial => _units is DrawingUnits.Inches or DrawingUnits.Thousandths;
    private string SpeedUnit => Imperial ? "ft/min" : "m/min";
    private double SpeedFactor => Imperial ? 1000 / 304.8 : 1;
    private bool Constant => _op is SurfaceSpeedTurningOp && _constant.IsChecked == true;
    private CuttingMaterial Material => _materials[Math.Clamp(_material.SelectedIndex, 0, _materials.Count - 1)];

    private void FromMaterial()
    {
        var start = CuttingData.ForTurning(Material, _op, _toolDiameter, _toolMaterial.SelectedIndex == 1, _units);
        _updating = true;
        _speed.Value = (decimal)Math.Round(start.CuttingSpeed * SpeedFactor);
        _feed.Value = (decimal)start.Feed;
        _plunge.Value = (decimal)start.PlungeFeed;
        _updating = false;
        Update();
    }

    private TurningResult? Calculate() => D(_diameter) <= 0 || D(_speed) <= 0 ? null
        : CuttingData.Turning(D(_diameter), D(_speed) / SpeedFactor, D(_feed), D(_plunge), _units, D(_maxRpm));

    private void Update()
    {
        _apply.IsEnabled = Calculate() != null;
        if (Calculate() is not { } r)
        {
            _result.Text = T("Enter a diameter and a cutting speed.");
            _note.Text = "";
            return;
        }
        var unit = _units == DrawingUnits.Inches ? "in/min" : _units == DrawingUnits.Millimeters ? "mm/min" : T("units/min");
        _result.Text = F("Spindle speed: {0:0} rpm", r.SpindleSpeed)
            + (_op is LatheThreadOp ? "" : "\n" + F("Feed there: {0:0.#} {1}", r.CutFeedrate, unit));
        _note.Text = string.Join("\n", new[]
        {
            r.CuttingSpeed * SpeedFactor < D(_speed) - 0.5
                ? F("Limited by the spindle speed range: effective cutting speed {0:0} {1}.", r.CuttingSpeed * SpeedFactor, SpeedUnit) : null,
            Constant && D(_maxRpm) <= 0 ? T("Set a maximum spindle speed: towards the axis the speed rises sharply.") : null,
            _op is LatheThreadOp ? null : T("The feed per turn (G95) needs a spindle encoder on the machine."),
            T("Starting values: check them against the data of the insert or tool maker."),
        }.OfType<string>());
    }

    /// <summary>
    /// Writes the values into the operation. The feeds per minute go along for CamBam and for post processors without a feed
    /// per turn.
    /// </summary>
    public void ApplyTo(TurningOp op)
    {
        if (Calculate() is not { } r) return;
        op.SpindleSpeed.Set(r.SpindleSpeed);
        if (op is SurfaceSpeedTurningOp css)
        {
            css.SurfaceSpeed.Set(Constant ? D(_speed) : 0);
            if (Constant) css.MaxSpindleSpeed.Set(D(_maxRpm));
        }
        if (op is LatheThreadOp) return;
        op.FeedPerRevolution.Set(D(_feed));
        if (op is LatheGrooveOp) op.PlungeFeedPerRevolution.Set(D(_plunge));
        if (r.CutFeedrate <= 0) return;
        op.CutFeedrate.Set(r.CutFeedrate);
        op.PlungeFeedrate.Set(r.PlungeFeedrate);
    }

    private void Remember()
    {
        _settings.TurningMaterial = Material.Name;
        _settings.HighSpeedSteel = _toolMaterial.SelectedIndex == 1;
        _settings.TurningMaxRpm = D(_maxRpm);
        if (_op is SurfaceSpeedTurningOp) _settings.ConstantSurfaceSpeed = Constant;
    }
}
