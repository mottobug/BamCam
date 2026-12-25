using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BamCam.App.Controls;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Simulation;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>
/// 3D simulation of the milling operations on the stock (height field), with the material left above the target
/// depth of each operation shown in colour, or of the turning operations (the stock section cut move by move and
/// turned about the spindle axis). The moves can be stepped one by one, forwards and backwards.
/// </summary>
public sealed class SimulationWindow : Window
{
    private readonly CadDocument _doc;
    private readonly IReadOnlyDictionary<MachineOp, Toolpath> _toolpaths;
    private readonly List<(MachineOp Op, CheckBox Box)> _ops = [];
    private readonly SimulationView _view = new();
    private readonly Slider _slider = new()
    {
        Minimum = 0, Maximum = 1, SmallChange = 1, LargeChange = 10, TickFrequency = 1, IsSnapToTickEnabled = true,
        HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly TextBlock _progress = new() { FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _current = new() { FontSize = 11, Foreground = Brushes.DimGray };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBox _cell = new() { Width = 70 };

    // How fine the material is simulated: cells of the normal size (about 600 along the longer side) times the factor,
    // or an own cell size.
    private static readonly (string Text, double Factor)[] Resolutions =
        [("Coarse", 2), ("Normal", 1), ("Fine", 0.5), ("Very fine", 0.25), ("Own size", 0)];
    private readonly ComboBox _resolution = new() { MinWidth = 100 };

    /// <summary>The picture of the workpiece (a recording script turns it).</summary>
    public SimulationView Picture => _view;

    /// <summary>Chooses a resolution by its English name (Coarse, Normal, Fine, VeryFine), as a recording script does;
    /// the simulation starts again. False for an unknown name.</summary>
    public bool SelectResolution(string name)
    {
        var index = Array.FindIndex(Resolutions, r => r.Factor > 0
            && string.Equals(r.Text.Replace(" ", ""), name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        _resolution.SelectedIndex = index;
        return true;
    }

    // Above the target by more than this: rest material; below it: cut too deep (half a cell, set with the field).
    private readonly TextBlock _restNote = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.DimGray };
    private readonly Button _play = new() { Content = "▷", MinWidth = 36 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly ComboBox _speed = new() { MinWidth = 120, VerticalAlignment = VerticalAlignment.Center };
    private readonly Stopwatch _tickWatch = new();
    private double _due; // moves owed to the playing speed
    private double _into; // playing in real time: machine seconds into move _intoMove
    private int _intoMove;

    /// <summary>
    /// A playing speed: the machining time <see cref="Factor"/> times faster (1: real time), or else
    /// <see cref="MovesPerSecond"/> moves per second; neither: as fast as the simulation runs.
    /// </summary>
    private sealed record PlaySpeed(double Factor, int MovesPerSecond);

    private static readonly PlaySpeed[] Speeds =
    [
        .. new[] { 1, 2, 5, 10, 20, 50, 100 }.Select(f => new PlaySpeed(f, 0)),
        .. new[] { 1, 2, 5, 10, 25, 50, 100, 250, 1000 }.Select(n => new PlaySpeed(0, n)),
        new PlaySpeed(0, 0),
    ];

    /// <summary>Machining time up to each move (seconds from the first move; one entry more than moves).</summary>
    private double[] _times = [0];

    // Milling: a height field cut by the moves.
    private HeightField? _field;
    private List<MillingSimulation.SimMove> _moves = [];

    // Turning: the stock section cut by the moves, shown turned about the axis.
    private bool _turning;
    private TurningSimulation.Frame? _frame;
    private List<TurningSimulation.TurnMove> _turnMoves = [];
    private List<Path2> _section = [];

    private int _done; // moves applied
    private int _generation; // counts restarts, so that a simulation running meanwhile is dropped
    private bool _busy, _pending, _updatingSlider;

    /// <summary>Copies of the material after every n-th move, so that stepping back does not start from the beginning.</summary>
    private readonly SortedDictionary<int, object> _checkpoints = [];
    private int _checkpointEvery = int.MaxValue;

    private readonly Action<SurfaceEntity>? _addSurface;
    private string _cellNote = "";
    private readonly Control _cellRow, _exports, _millLegend, _turnLegend;

    private int Count => _turning ? _turnMoves.Count : _moves.Count;

    /// <summary>Moves of the operations before the checked ones, cut before the start (not counted, not stepped through).</summary>
    private int _pre;

    /// <summary>The workpiece is on a rotary axis (issue 54).</summary>
    private bool _rotary;

    private readonly CheckBox _showClamps = new() { Content = T("Show clamps"), IsChecked = true, IsVisible = false };
    private readonly CheckBox _withPrevious = new()
    {
        Content = T("Previous operations as cut"), IsChecked = true,
    };

    /// <param name="addSurface">Adds the simulated material to the drawing (one undo step); null hides the button.</param>
    public SimulationWindow(CadDocument doc, IReadOnlyDictionary<MachineOp, Toolpath> toolpaths, Action<SurfaceEntity>? addSurface = null)
    {
        _doc = doc;
        _toolpaths = toolpaths;
        _addSurface = addSurface;
        _view.MillimetersPerUnit = doc.Units switch
        {
            DrawingUnits.Inches => 25.4, DrawingUnits.Thousandths => 0.0254, DrawingUnits.Centimeters => 10, DrawingUnits.Meters => 1000, _ => 1,
        };
        Title = T("3D Simulation");
        Width = 1100;
        Height = 740;
        MinWidth = 480;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var left = new StackPanel { Margin = new Thickness(10), Spacing = 6, Width = 250 };
        left.Children.Add(new TextBlock { Text = T("Operations"), FontWeight = FontWeight.SemiBold });
        left.Children.Add(_opsPanel);
        ToolTip.SetTip(_withPrevious, T("Starts with the material as the operations before the checked ones (in the same part) left it, so that a later operation is seen on the part as it is then."));
        _withPrevious.IsCheckedChanged += (_, _) => { if (!_building) Restart(); };
        left.Children.Add(_withPrevious);
        ToolTip.SetTip(_showClamps, T("Shows the closed outlines on layers marked as clamps, up to their clamp height. They are not cut."));
        _showClamps.IsCheckedChanged += (_, _) => ShowClamps();
        left.Children.Add(_showClamps);
        BuildOperations(doc.Parts.SelectMany(p => p.Operations).Where(o => o.Enabled).ToList());

        _resolution.ItemsSource = Resolutions.Select(r => T(r.Text)).ToList();
        _resolution.SelectedIndex = 1;
        _cell.IsVisible = false;
        ToolTip.SetTip(_resolution, T("How fine the material is simulated: a grid with one height per cell. Normal: about 600 cells along the longer side of the stock (on a rotary axis: round it). Finer shows small details, such as an engraving or the marks of a ball end mill, but takes longer. Own size: the edge length of a cell typed in. At most 4000 cells along a side."));
        ToolTip.SetTip(_cell, T("Edge length of a cell in drawing units (smaller is finer and slower)."));
        _resolution.SelectionChanged += (_, _) =>
        {
            _cell.IsVisible = Resolutions[Math.Max(_resolution.SelectedIndex, 0)].Factor == 0;
            if (!_building) Restart();
        };
        var resolution = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _resolution, _cell } };
        left.Children.Add(_cellRow = Row(T("Resolution"), resolution));
        var apply = new Button { Content = T("Simulate"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        apply.Click += (_, _) => Restart();
        left.Children.Add(apply);
        // The material as it is now, at the move shown: a surface for the drawing or an STL file.
        var exports = new StackPanel { Spacing = 6 };
        if (_addSurface != null)
        {
            var add = new Button { Content = T("Add to Drawing"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            ToolTip.SetTip(add, T("Adds the simulated material as a surface on a new layer."));
            add.Click += (_, _) => AddToDrawing();
            exports.Children.Add(add);
        }
        var stl = new Button { Content = T("Save STL..."), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(stl, T("Saves the simulated material as an STL mesh."));
        stl.Click += (_, _) => SaveStl();
        exports.Children.Add(stl);
        left.Children.Add(_exports = exports);
        var millLegend = (StackPanel)Legend(turning: false);
        millLegend.Children.Add(_restNote);
        left.Children.Add(_millLegend = millLegend);
        left.Children.Add(_turnLegend = Legend(turning: true));
        left.Children.Add(_info);
        left.Children.Add(new TextBlock
        {
            Text = T("Left drag: rotate, right drag: move, wheel: zoom, double click: reset. Arrow keys: previous / next move, Home / End: start / end, Space: play."),
            TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.DimGray,
        });
        ShowMode();

        _slider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && !_updatingSlider) RunTo((int)Math.Round(_slider.Value));
        };
        _play.Click += (_, _) => TogglePlay();
        ToolTip.SetTip(_play, T("Play / pause (Space)"));
        _speed.ItemsSource = Speeds.Select(s =>
            s.Factor == 1 ? T("Real time")
            : s.Factor > 0 ? F("{0}× real time", s.Factor)
            : s.MovesPerSecond > 0 ? F("{0} moves/s", s.MovesPerSecond)
            : T("Maximum")).ToList();
        _speed.SelectedIndex = Array.FindIndex(Speeds, s => s.Factor == 10);
        ToolTip.SetTip(_speed, T("Speed of playing: in real time, the moves at their feeds (or faster), or a number of moves per second."));
        ToolTip.SetTip(_progress, F("Machining time at the feeds of the toolpaths, rapids at {0} per minute; acceleration and tool changes are not counted.",
            Toolpath.DefaultRapidRate));
        _timer.Tick += (_, _) =>
        {
            var elapsed = _tickWatch.Elapsed.TotalSeconds;
            _tickWatch.Restart();
            if (_busy) return;
            if (_done >= Count)
            {
                TogglePlay();
                return;
            }
            var speed = Speeds[Math.Max(0, _speed.SelectedIndex)];
            if (speed.Factor > 0)
            {
                PlayRealTime(speed.Factor, elapsed);
                return;
            }
            var perSecond = speed.MovesPerSecond;
            if (perSecond <= 0)
            {
                RunTo(_done + Math.Max(1, Count / 100));
                return;
            }
            // Moves due since the last tick (at slow speeds one every few ticks).
            _due = Math.Min(_due + perSecond * elapsed, Math.Max(1, perSecond / 5.0));
            var n = (int)_due;
            if (n < 1)
            {
                // Between two moves: the next one shown as far as it has come, so that the tool moves along it.
                if (perSecond <= MaxSpeedShownPartway) ShowPartway(_due);
                return;
            }
            _due -= n;
            RunTo(_done + n);
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(StepButton("|◀", T("To the start (Home)"), () => RunTo(0)));
        buttons.Children.Add(StepButton("◀", T("Previous move (Left)"), () => RunTo(_done - 1)));
        buttons.Children.Add(_play);
        buttons.Children.Add(StepButton("▶", T("Next move (Right)"), () => RunTo(_done + 1)));
        buttons.Children.Add(StepButton("▶|", T("To the end (End)"), () => RunTo(Count)));
        buttons.Children.Add(_speed);

        // A fixed width with the text on the right, so that the slider does not change its width with every move.
        foreach (var text in new[] { _progress, _current })
        {
            text.TextAlignment = Avalonia.Media.TextAlignment.Right;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        var status = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Width = 380 };
        status.Children.Add(_progress);
        status.Children.Add(_current);
        var bottom = new DockPanel { Margin = new Thickness(10, 4, 10, 10) };
        DockPanel.SetDock(buttons, Dock.Left);
        DockPanel.SetDock(status, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(status);
        bottom.Children.Add(_slider);
        _slider.Margin = new Thickness(10, 0, 0, 0);

        var root = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = left });
        root.Children.Add(_view);
        Content = root;
        Closed += (_, _) => _timer.Stop();
        Opened += (_, _) => Restart();
        AddHandler(KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private readonly StackPanel _opsPanel = new() { Spacing = 6 };
    private bool _building;

    /// <summary>
    /// One check box per milling or turning operation with a toolpath; the given ones are checked. Milling and turning
    /// are simulated apart (a milled block and a turned part): when the given ones hold both, the milling ones are checked.
    /// </summary>
    private void BuildOperations(IReadOnlyCollection<MachineOp> shown)
    {
        _building = true;
        _ops.Clear();
        _opsPanel.Children.Clear();
        var turning = !shown.Any(MillingSimulation.IsMilling) && shown.Any(o => o is TurningOp);
        foreach (var part in _doc.Parts)
        foreach (var op in part.Operations)
        {
            if (!MillingSimulation.CanSimulate(op) || !_toolpaths.ContainsKey(op)) continue;
            var box = new CheckBox
            {
                Content = _doc.Parts.Count > 1 ? $"{part.Name}: {op.Name}" : op.Name,
                IsChecked = shown.Contains(op) && (op is TurningOp) == turning,
            };
            box.IsCheckedChanged += (_, _) =>
            {
                if (_building) return;
                // Checking a turning operation unchecks the milling ones and the other way round.
                if (box.IsChecked == true)
                {
                    _building = true;
                    foreach (var (other, otherBox) in _ops)
                        if ((other is TurningOp) != (op is TurningOp)) otherBox.IsChecked = false;
                    _building = false;
                }
                Restart();
            };
            _ops.Add((op, box));
            _opsPanel.Children.Add(box);
        }
        if (_ops.Count == 0) _opsPanel.Children.Add(new TextBlock { Text = T("No toolpaths to simulate. Generate toolpaths first."), TextWrapping = TextWrapping.Wrap });
        _building = false;
    }

    /// <summary>
    /// Simulates only <paramref name="ops"/> (the operation or part selected in the drawing tree); the list also
    /// picks up toolpaths generated since the window opened.
    /// </summary>
    public void ShowOperations(IReadOnlyCollection<MachineOp> ops)
    {
        var turning = !ops.Any(MillingSimulation.IsMilling) && ops.Any(o => o is TurningOp);
        var same = _ops.Count == _toolpaths.Count(t => MillingSimulation.CanSimulate(t.Key)) &&
                   _ops.All(o => (o.Box.IsChecked == true) == (ops.Contains(o.Op) && (o.Op is TurningOp) == turning));
        if (same) return;
        _timer.Stop();
        _play.Content = "▷";
        BuildOperations(ops);
        if (IsVisible) Restart();
    }

    /// <summary>Shows the window at most about 85 % of the owner's screen, so that it fits and its edges can be reached.</summary>
    public void ShowFor(Window owner)
    {
        var screen = owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary;
        if (screen != null)
        {
            var area = screen.WorkingArea;
            Width = Math.Min(Width, area.Width / screen.Scaling * 0.85);
            Height = Math.Min(Height, area.Height / screen.Scaling * 0.85);
        }
        Show(owner);
    }

    private static Button StepButton(string text, string tip, Action action)
    {
        var b = new Button { Content = text, MinWidth = 36, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => action();
        return b;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox) return; // typing a cell size or tolerance
        switch (e.Key)
        {
            case Key.Left: RunTo(_done - 1); break;
            case Key.Right: RunTo(_done + 1); break;
            case Key.Home: RunTo(0); break;
            case Key.End: RunTo(Count); break;
            case Key.Space: TogglePlay(); break;
            default: return;
        }
        e.Handled = true;
    }

    private static Control Row(string label, Control editor)
    {
        var row = new DockPanel();
        DockPanel.SetDock(editor, Dock.Right);
        row.Children.Add(editor);
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private static Control Legend(bool turning)
    {
        var panel = new StackPanel { Spacing = 3, Margin = new Thickness(0, 8, 0, 0) };
        void Add(Color c, string text)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(new Border { Width = 14, Height = 14, Background = new SolidColorBrush(c), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) });
            row.Children.Add(new TextBlock { Text = text, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(row);
        }
        if (turning)
        {
            Add(Color.FromRgb(205, 200, 190), T("Material"));
            Add(Color.FromRgb(0, 220, 255), T("Tool"));
            return panel;
        }
        Add(Color.FromRgb(205, 200, 190), T("Material / reached the target"));
        Add(Color.FromRgb(255, 220, 0), T("Rest material (little)"));
        Add(Color.FromRgb(255, 0, 0), T("Rest material (much)"));
        Add(Color.FromRgb(220, 0, 220), T("Cut below the target"));
        Add(Color.FromRgb(0, 220, 255), T("Tool"));
        return panel;
    }

    /// <summary>Cell size, tolerance and the colours of rest material belong to milling only; the export is there for both.</summary>
    private void ShowMode()
    {
        _cellRow.IsVisible = _millLegend.IsVisible = !_turning;
        _turnLegend.IsVisible = _turning;
    }

    private static double ParseOr(TextBox box, double fallback) =>
        double.TryParse(box.Text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : fallback;

    /// <summary>New material and moves for the checked operations, simulated to the end.</summary>
    private void Restart()
    {
        var jobs = _ops.Where(o => o.Box.IsChecked == true && _toolpaths.ContainsKey(o.Op)).Select(o => (o.Op, _toolpaths[o.Op])).ToList();
        _generation++;
        _done = 0;
        _pre = 0;
        _checkpoints.Clear();
        _turning = jobs.Count > 0 && jobs.All(j => j.Op is TurningOp);
        ShowMode();
        if (_turning)
        {
            RestartTurning(jobs);
            return;
        }
        _frame = null;
        _turnMoves = [];
        var factor = Resolutions[Math.Max(_resolution.SelectedIndex, 0)].Factor;
        var requested = factor == 0 ? ParseOr(_cell, 0) : 0;
        // A workpiece on a rotary axis (issue 54): a cylinder round the axis, all parts using the axis as one.
        var part = jobs.Select(j => _doc.Parts.FirstOrDefault(p => p.Operations.Contains(j.Op))).FirstOrDefault(p => p != null);
        var rotary = part != null && RotarySimulation.IsRotary(part);
        // The operations before the checked ones, cut first when wanted.
        var prior = _withPrevious.IsChecked == true ? Prior(jobs.Select(j => j.Op).ToList(), rotary) : [];
        List<(MachineOp Op, Toolpath Toolpath)> all = [.. prior, .. jobs];
        HeightField Field(double cell) => rotary ? RotarySimulation.Create(_doc, all, _toolpaths, cell) : MillingSimulation.Create(_doc, all, cell);
        var field = Field(requested);
        // Coarse, fine, very fine: the normal cells scaled.
        if (factor is > 0 and not 1) field = Field(requested = field.Cell * factor);
        _cellNote = requested > 0 && field.Cell > requested * 1.0001
            ? F("Cell size enlarged from {0} to {1}: at most {2} cells along a side.", requested.ToString("0.###", CultureInfo.CurrentCulture),
                field.Cell.ToString("0.####", CultureInfo.CurrentCulture), MillingSimulation.MaxCells) + "\n"
            : "";
        if (part != null && RotaryMap.Of(_doc, part, _toolpaths.Where(t => part.Operations.Contains(t.Key)).Select(t => t.Value), out _) is { } wrap
            && wrap.CoverageHint(part, _toolpaths.Where(t => part.Operations.Contains(t.Key)).Select(t => t.Value)) is { } hint)
            _cellNote += hint + "\n";
        _cell.Text = field.Cell.ToString(field.Cell < 0.01 ? "0.####" : "0.###", CultureInfo.CurrentCulture);
        // Within half a cell of the target counts as reached: the grid cannot show finer.
        var tolerance = Math.Max(0.02, field.Cell / 2);
        _view.Tolerance = tolerance;
        _restNote.Text = F("Rest material: more than {0} above the target; cut below: more than {0} below it.",
            tolerance.ToString("0.###", CultureInfo.CurrentCulture));
        // Rest material and cuts too deep are shown on a block only.
        if (!rotary) MillingSimulation.SetTargets(field, _doc, jobs.Select(j => j.Op));
        _moves = rotary ? RotarySimulation.Moves(_doc, field, all, _toolpaths, field.Cell / 2) : MillingSimulation.Moves(_doc, all, field.Cell / 2);
        var priorOps = prior.Select(p => p.Op).ToHashSet();
        _pre = _moves.TakeWhile(m => priorOps.Contains(m.Op)).Count();
        _rotary = rotary;
        _view.RotaryAlongX = rotary && part!.Rotary.WrappedAxis == WrappedAxis.Y;
        _view.Rotary =rotary ? new SimulationView.RotaryState(_pre > 0 ? _moves[_pre - 1].Angle ?? 0 : 0, null) : null;
        _field = field;
        // About 40 copies, at most ~200 MB in all.
        var maxCopies = (int)Math.Clamp(200_000_000L / (4L * field.Size), 0, 40);
        _checkpointEvery = maxCopies == 0 ? int.MaxValue : Math.Max(20, _moves.Count / maxCopies);
        _clamps = rotary ? [] : MillingSimulation.ClampBlocks(_doc, field, jobs.Select(j => j.Op).ToList())
            .Select(b => (b, Color.FromRgb(b.Layer.Color.R, b.Layer.Color.G, b.Layer.Color.B))).ToList();
        ShowClamps();
        _view.Field = field;
        StartAtEnd();
    }

    private List<(MillingSimulation.ClampBlock Block, Color Colour)> _clamps = [];

    private void ShowClamps()
    {
        _showClamps.IsVisible = _clamps.Count > 0;
        _view.Clamps = _showClamps.IsChecked == true ? _clamps : [];
        _view.InvalidateVisual();
    }

    /// <summary>
    /// The enabled milling operations with a toolpath before the first checked one and not checked themselves: what was
    /// cut before it. In its part; on a rotary axis in all enabled parts that use it (one workpiece).
    /// </summary>
    private List<(MachineOp Op, Toolpath Toolpath)> Prior(List<MachineOp> checkedOps, bool rotary)
    {
        if (checkedOps.Count == 0) return [];
        var first = checkedOps[0];
        var part = _doc.Parts.FirstOrDefault(p => p.Operations.Contains(first));
        var result = new List<(MachineOp, Toolpath)>();
        if (part == null) return result;
        var ops = rotary
            ? _doc.Parts.Where(p => p == part || (p.Enabled && RotarySimulation.IsRotary(p))).SelectMany(p => p.Operations)
            : part.Operations;
        foreach (var op in ops)
        {
            if (op == first) break;
            if (!op.Enabled || checkedOps.Contains(op) || op is TurningOp || !MillingSimulation.CanSimulate(op)) continue;
            if (_toolpaths.TryGetValue(op, out var tp)) result.Add((op, tp));
        }
        return result;
    }

    private void RestartTurning(List<(MachineOp Op, Toolpath Toolpath)> jobs)
    {
        _field = null;
        _clamps = [];
        ShowClamps();
        _moves = [];
        _frame = TurningSimulation.FrameOf(_doc, jobs.Select(j => ((TurningOp)j.Op, j.Toolpath)).ToList());
        if (_frame is not { } frame)
        {
            _turnMoves = [];
            _section = [];
            _view.Turned = null;
            _view.InvalidateVisual();
            UpdateTimes();
            ShowPosition();
            _info.Text = T("Turning needs a stock: set it in the machining options.");
            return;
        }
        _turnMoves = TurningSimulation.Moves(_doc, frame, jobs);
        _section = [frame.Section];
        // The section is small: a copy every 25 moves.
        _checkpointEvery = 25;
        ShowTurned();
        StartAtEnd();
    }

    private void StartAtEnd()
    {
        UpdateTimes();
        _updatingSlider = true;
        _slider.Minimum = _pre;
        _slider.Maximum = Math.Max(_pre + 1, Count);
        _slider.Value = Count;
        _updatingSlider = false;
        RunTo(Count);
    }

    // ---- the material, for milling or turning

    private void ResetMaterial()
    {
        if (_turning) _section = _frame is { } f ? [f.Section] : [];
        else _field?.Reset();
    }

    private void Restore(object copy)
    {
        if (_turning) _section = (List<Path2>)copy;
        else _field!.Restore(copy);
    }

    /// <summary>
    /// Simulates up to move <paramref name="target"/> on a worker thread. Going back restarts from the nearest
    /// saved copy of the material before it.
    /// </summary>
    private async void RunTo(int target)
    {
        if (_turning ? _frame == null : _field == null) return;
        target = Math.Clamp(target, _pre, Count);
        if (_busy)
        {
            _pending = true;
            _updatingSlider = true;
            _slider.Value = target;
            _updatingSlider = false;
            return;
        }
        _busy = true;
        var generation = _generation;
        var sw = Stopwatch.StartNew();
        if (target < _done)
        {
            var restore = _checkpoints.Keys.LastOrDefault(k => k <= target);
            if (restore > 0) Restore(_checkpoints[restore]);
            else ResetMaterial();
            _done = restore;
        }
        // In chunks of about a quarter second, showing the material in between.
        // The worker keeps to these, so that a restart meanwhile does not mix old and new moves.
        var turning = _turning;
        var field = _field;
        var moves = _moves;
        var turnMoves = _turnMoves;
        var k = _done;
        while (k < target)
        {
            var chunkStart = k;
            var every = _checkpointEvery;
            var copies = new List<(int, object)>();
            var section = _section;
            k = await Task.Run(() =>
            {
                var watch = Stopwatch.StartNew();
                var i = chunkStart;
                while (i < target && watch.ElapsedMilliseconds < 250)
                {
                    if (turning) section = TurningSimulation.Cut(section, turnMoves[i]);
                    else MillingSimulation.Cut(field!, moves[i]);
                    i++;
                    if (i % every == 0) copies.Add((i, turning ? section : field!.Snapshot()));
                }
                return i;
            });
            if (generation != _generation)
            {
                // Restarted meanwhile: simulate the new material.
                _busy = false;
                _pending = false;
                RunTo((int)Math.Round(_slider.Value));
                return;
            }
            if (turning) _section = section;
            foreach (var (at, copy) in copies) _checkpoints[at] = copy;
            _done = k;
            ShowPosition();
            if (_pending) break; // the slider moved on: follow it
        }
        _busy = false;
        ShowPosition();
        if (!_pending)
        {
            _updatingSlider = true;
            _slider.Value = _done;
            _updatingSlider = false;
        }
        UpdateInfo(sw.Elapsed);
        if (_pending)
        {
            _pending = false;
            RunTo((int)Math.Round(_slider.Value));
        }
    }

    /// <summary>The section as it is now (or <paramref name="section"/>, a move partway), turned about the axis.</summary>
    private void ShowTurned(List<Path2>? section = null)
    {
        if (_frame is not { } frame) return;
        var r = frame.Radius;
        var box = frame.Section.Vertices.Select(v => v.XY).ToList();
        var min = new Point3(frame.Origin.X + box.Min(p => p.X), frame.Origin.Y - r, -r);
        var max = new Point3(frame.Origin.X + box.Max(p => p.X), frame.Origin.Y + r, r);
        _view.Turned = new SimulationView.TurnedModel(TurningSimulation.Revolve(frame, section ?? _section), min, max);
    }

    /// <summary>Up to this speed (moves per second) playing shows each move while it runs, not only where it ends.</summary>
    private const int MaxSpeedShownPartway = 100;

    /// <summary>
    /// The move after the last one done, shown <paramref name="fraction"/> (0 … 1) of its way while playing: the tool
    /// on its way along it, and for turning the material cut so far (the material simulated stays as it is; the move
    /// counts when it is done). Milling moves the tool only, the material follows at the end of the move.
    /// </summary>
    private void ShowPartway(double fraction)
    {
        if (_busy || _done < _pre || _done >= Count) return;
        ShowProgress(_done, fraction);
        if (_rotary) return;
        if (_turning)
        {
            if (_frame is not { } frame || TurningSimulation.Partway(_doc, frame, _section, _turnMoves[_done], fraction) is not { } partway) return;
            ShowTurned(partway.Section);
            _view.TurnedTool = TurningSimulation.ToolLines(_doc, _turnMoves[_done], frame, partway.Tip);
        }
        else
        {
            var m = _moves[_done];
            if (m.Pieces.Count == 0) return;
            _view.Tool = (AlongPieces(m.Pieces, fraction), MillingSimulation.ToolOf(_doc, m.Op));
            _view.ToolFromBelow = m.FromBelow;
        }
        _view.InvalidateVisual();
    }

    /// <summary>The point <paramref name="fraction"/> of the way along the straight pieces of a milling move, by length.</summary>
    private static Point3 AlongPieces(IReadOnlyList<MillingSimulation.Step> pieces, double fraction)
    {
        var total = pieces.Sum(s => Point3.Distance(s.From, s.To));
        var left = total * Math.Clamp(fraction, 0, 1);
        foreach (var s in pieces)
        {
            var d = Point3.Distance(s.From, s.To);
            if (d >= left) return d < 1e-12 ? s.To : s.From + (s.To - s.From) * (left / d);
            left -= d;
        }
        return pieces[^1].To;
    }

    private double SecondsOf(int move) => _turning ? _turnMoves[move].Seconds : _moves[move].Seconds;

    /// <summary>Sums the machining time up to each move, after the moves changed.</summary>
    private void UpdateTimes()
    {
        _times = new double[Count + 1];
        for (var i = 0; i < Count; i++) _times[i + 1] = _times[i] + SecondsOf(i);
        _into = 0;
        _intoMove = -1;
    }

    /// <summary>
    /// Plays in real time, <paramref name="factor"/> times faster: the moves whose machining time has passed since the
    /// last tick are simulated, the one running is shown as far as it has come.
    /// </summary>
    private void PlayRealTime(double factor, double elapsed)
    {
        if (_intoMove != _done)
        {
            _into = 0;
            _intoMove = _done;
        }
        // At most a quarter of a second behind, so that a slow simulation does not pile up moves owed.
        var into = _into + factor * Math.Min(elapsed, 0.25);
        var target = _done;
        while (target < Count && into >= SecondsOf(target))
        {
            into -= SecondsOf(target);
            target++;
        }
        _into = into;
        _intoMove = target;
        if (target > _done) RunTo(target);
        else if (SecondsOf(_done) > 0) ShowPartway(into / SecondsOf(_done));
    }

    /// <summary>Move counter and machining time, <paramref name="fraction"/> of the way into the move after <paramref name="done"/> moves.</summary>
    private void ShowProgress(int done, double fraction = 0)
    {
        var t = _times.Length > done ? _times[done] - _times[Math.Min(_pre, done)] : 0;
        if (fraction > 0 && done < Count) t += fraction * SecondsOf(done);
        var total = _times.Length > Count ? _times[Count] - _times[Math.Min(_pre, Count)] : 0;
        _progress.Text = F("Move {0} of {1} · {2} of {3}", done - _pre, Count - _pre, Clock(t), Clock(total));
    }

    /// <summary>A time as m:ss, from an hour on as h:mm:ss.</summary>
    private static string Clock(double seconds)
    {
        var s = (long)Math.Max(0, seconds);
        return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
    }

    /// <summary>Move counter, the last move done and the tool at its end.</summary>
    private void ShowPosition()
    {
        ShowProgress(_done);
        if (_turning) ShowTurned();
        if (_done <= _pre || _done > Count)
        {
            _current.Text = _pre > 0 ? T("Start: the operations before are cut.") : T("Start: nothing cut yet.");
            _view.Tool = null;
            if (_rotary) _view.Rotary = new SimulationView.RotaryState(_pre > 0 ? _moves[_pre - 1].Angle ?? 0 : 0, null);
            _view.TurnedTool = null;
        }
        else if (_turning)
        {
            var m = _turnMoves[_done - 1];
            _current.Text = $"{m.Op.Name} · {Describe(m.Move)}";
            _view.TurnedTool = TurningSimulation.ToolLines(_doc, m, _frame!);
        }
        else
        {
            var m = _moves[_done - 1];
            _current.Text = $"{m.Op.Name} · {Describe(m.Move)}";
            _view.Tool = (m.End, MillingSimulation.ToolOf(_doc, m.Op));
            if (_rotary) _view.Rotary = new SimulationView.RotaryState(m.Angle ?? 0, m.Tip);
            _view.ToolFromBelow = m.FromBelow;
        }
        ToolTip.SetTip(_current, _current.Text);
        _view.InvalidateVisual();
    }

    private static string Describe(Move move)
    {
        var p = move.To;
        var xyz = string.Format(CultureInfo.InvariantCulture, "X{0:0.###} Y{1:0.###} Z{2:0.###}", p.X, p.Y, p.Z);
        var feed = move.PerRevolution > 0 ? string.Format(CultureInfo.InvariantCulture, " G95 F{0:0.####}", move.PerRevolution)
            : move.Feed > 0 ? string.Format(CultureInfo.InvariantCulture, " F{0:0.#}", move.Feed) : "";
        return move.Kind switch
        {
            MoveKind.Rapid => $"G0 {xyz}",
            MoveKind.Feed => $"G1 {xyz}{feed}",
            MoveKind.ArcCW => $"G2 {xyz}{feed}",
            MoveKind.ArcCCW => $"G3 {xyz}{feed}",
            MoveKind.DrillCycle => T("Drilling cycle") + " " + xyz,
            MoveKind.ThreadCycle => T("Threading cycle") + " " + xyz,
            _ => xyz,
        };
    }

    private void UpdateInfo(TimeSpan elapsed)
    {
        if (_turning)
        {
            if (_frame != null) _info.Text = F("Turned part, {0:0.##} s.", elapsed.TotalSeconds);
            return;
        }
        if (_field is not { } f) return;
        // Counted as the picture is coloured.
        var (rest, maxRest, gouge) = f.CompareWithTarget(_view.Tolerance);
        var area = f.Cell * f.Cell;
        var unit = _doc.Units == DrawingUnits.Inches ? "in²" : "mm²";
        _info.Text = _cellNote + F("{0} x {1} cells, {2:0.##} s.", f.Nx, f.Ny, elapsed.TotalSeconds) + "\n" +
                     (rest == 0 ? T("No rest material.") : F("Rest material on {0:0.#} {1}, at most {2:0.###} from the target surface.", rest * area, unit, maxRest)) +
                     (gouge == 0 ? "" : "\n" + F("Cut below the target on {0:0.#} {1}.", gouge * area, unit));
    }

    /// <summary>The material at the move shown, as a mesh; null (with a note) while the simulation is still running.</summary>
    private SurfaceEntity? CurrentSurface()
    {
        if (_busy)
        {
            _info.Text = T("Please wait until the simulation has stopped.");
            return null;
        }
        if (_turning)
        {
            // The turned part as it is at the move shown: its section (lathe coordinates) turned round the spindle axis.
            if (_frame is not { } frame || _section.Count == 0) return null;
            var section = _section.Select(p => p.Transformed(Matrix4.Scale(1, frame.Side, 1) * Matrix4.Translation(frame.Origin.X, frame.Origin.Y, 0)));
            return Core.Cad.SurfaceBuilder.RevolveSolid(section, frame.Origin, new Point2(1, 0), out _);
        }
        if (_field is not { } field) return null;
        // On a rotary axis: the cylinder where the first checked part has its axis, at the angle 0.
        if (_rotary && _ops.FirstOrDefault(o => o.Box.IsChecked == true).Op is { } first && _doc.Parts.FirstOrDefault(p => p.Operations.Contains(first)) is { } part)
            return RotarySimulation.ToSurface(field, _doc, part, maxNodes: 1500);
        return MillingSimulation.ToSurface(field);
    }

    private void AddToDrawing()
    {
        if (_addSurface == null || CurrentSurface() is not { } surface) return;
        _addSurface(surface);
        _info.Text = F("Surface with {0} triangles added to the drawing.", surface.Faces.Count / 3);
    }

    private async void SaveStl()
    {
        if (CurrentSurface() is not { } surface) return;
        var file = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = T("Save STL..."),
            SuggestedFileName = (string.IsNullOrEmpty(_doc.Name) ? "simulation" : _doc.Name) + "-simulation.stl",
            DefaultExtension = "stl",
            FileTypeChoices = [new Avalonia.Platform.Storage.FilePickerFileType(T("STL mesh")) { Patterns = ["*.stl"] }],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            BamCam.IO.Stl.StlWriter.Save(surface, path);
            _info.Text = F("Saved {0} ({1} triangles).", path, surface.Faces.Count / 3);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _info.Text = F("Could not save {0}: {1}", path, ex.Message);
        }
    }

    /// <summary>Pictures (--sim-at): the material in fine cells after this share of the moves, in percent.</summary>
    public async Task ShowAtAsync(double percent)
    {
        _resolution.SelectedIndex = 2;
        var at = (int)Math.Round(_pre + (Count - _pre) * Math.Clamp(percent, 0, 100) / 100);
        RunTo(at);
        for (var i = 0; i < 600 && (_done != at || _busy); i++) await Task.Delay(100);
        await Task.Delay(1500); // drawn finely once the view rests
    }

    /// <summary>Diagnostics (--sim-view below): the stock seen from below.</summary>
    public async Task ViewFromBelowAsync()
    {
        RunTo(Count);
        _view.ViewFromBelow();
        for (var i = 0; i < 300 && (_done < Count || _busy); i++) await Task.Delay(100);
    }

    /// <summary>Diagnostic: jumps back and forth and steps single moves, as a user would (--window simulation).</summary>
    public async Task ExerciseAsync()
    {
        var random = new Random(1);
        for (var i = 0; i < 40; i++)
        {
            var target = i % 4 == 0 ? random.Next(Count + 1) : _done + (i % 2 == 0 ? 1 : -1);
            RunTo(target);
            await Task.Delay(60);
        }
        RunTo(Count / 2);
        await Task.Delay(1500);
    }

    private void TogglePlay()
    {
        if (_timer.IsEnabled)
        {
            _timer.Stop();
            _play.Content = "▷";
            return;
        }
        if (_done >= Count) RunTo(0);
        _due = 1; // the first move at once
        _tickWatch.Restart();
        _timer.Start();
        _play.Content = "❚❚";
    }
}
