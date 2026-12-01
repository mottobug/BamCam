using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using BamCam.App.Sketching;
using BamCam.Core.Model;
using BamCam.Core.Sketching;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>Draw ▸ Sketch and the sketch mode's bar of commands.</summary>
public partial class MainWindow
{
    /// <summary>Draw ▸ Sketch: a new, empty sketch in the active layer, opened in the sketch mode.</summary>
    private void NewSketch()
    {
        // Already sketching: the toolbar button or Draw ▸ Sketch again starts no second sketch.
        if (View.Tool is SketchTool) return;
        var entity = new SketchEntity();
        entity.SetSketch(Sketch.CreateNew());
        var doc = _session.Document;
        _session.Execute(T("New sketch"), () => doc.AddEntity(entity, doc.ActiveLayer));
        StartSketch(entity, isNew: true);
    }

    private void StartSketch(SketchEntity entity, bool isNew = false)
    {
        var tool = new SketchTool(entity, isNew,
            (title, label, value) => Dialogs.Prompt(this, title, label, value, remember: false),
            text => Dialogs.EditText(this, T("Sketch variables (one per line: name = value or formula)"), text),
            Log);
        tool.StateChanged += (_, _) => UpdateSketchBar(tool);
        tool.Ended += (_, _) =>
        {
            SketchBar.IsVisible = false;
            SketchBarPanel.Children.Clear();
        };
        BuildSketchBar(tool);
        View.SetTool(tool);
        if (isNew) Log(T("Sketch: draw with Line (L), Rectangle (R), Circle (C) or Arc (A); select and add constraints and dimensions (D). Enter finishes."));
    }

    private readonly List<(ToggleButton Button, SketchMode Mode)> _sketchModeButtons = [];
    /// <summary>The groups of the sketch bar follow the drawing mode (chosen by its key).</summary>
    private readonly List<Action<SketchMode>> _sketchGroupFollow = [];
    /// <summary>The tool last chosen in each group of the sketch bar.</summary>
    private static readonly Dictionary<string, int> _sketchGroupChoice = [];
    private readonly List<(ToggleButton Button, ConstraintKind? Kind, bool Dimension)> _sketchPickButtons = [];
    private ToggleButton? _constructionButton;

    private void BuildSketchBar(SketchTool tool)
    {
        var p = SketchBarPanel;
        p.Children.Clear();
        _sketchModeButtons.Clear();
        _sketchPickButtons.Clear();
        _sketchGroupFollow.Clear();

        // The icons of the 24 x 24 box scaled to 18 px, as in the main toolbar; the name is in the tooltip.
        Control Icon(string key)
        {
            var geo = ((Geometry)this.FindResource(key)!).Clone();
            geo.Transform = new ScaleTransform(0.75, 0.75);
            return new Avalonia.Controls.Shapes.Path
            {
                Data = geo, Stroke = Brushes.Black, StrokeThickness = 1.4, Width = 18, Height = 18, Stretch = Stretch.None,
                StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round,
            };
        }
        void Setup(Button b, string? icon, string text, string tip, Action action)
        {
            b.Content = icon != null ? Icon(icon) : text;
            b.Margin = new Thickness(1);
            b.Padding = icon != null ? new Thickness(3) : new Thickness(6, 2);
            b.FontSize = 12;
            ToolTip.SetTip(b, icon != null ? $"{text}: {tip}" : tip);
            b.Click += (_, _) =>
            {
                action();
                View.Focus();
            };
            p.Children.Add(b);
        }
        Button Cmd(string? icon, string text, string tip, Action action)
        {
            var b = new Button();
            Setup(b, icon, text, tip, action);
            return b;
        }
        void ModeButton(string icon, string text, string tip, SketchMode mode)
        {
            var b = new ToggleButton();
            Setup(b, icon, text, tip, () => tool.SetMode(mode));
            _sketchModeButtons.Add((b, mode));
        }
        // A constraint or dimension: applied to a fitting selection, or chosen first and then the elements are clicked.
        void PickButton(string icon, string text, string tip, ConstraintKind? kind, bool dimension, Action action)
        {
            var b = new ToggleButton();
            Setup(b, icon, text, tip, action);
            ToolTip.SetShowOnDisabled(b, true);
            _sketchPickButtons.Add((b, kind, dimension));
        }
        void Gap() => p.Children.Add(new Border { Width = 1, Margin = new Thickness(5, 3), Background = Brushes.Gray });

        // A group of related tools (as the flyouts of SolidWorks): the button runs the one last chosen, the arrow beside
        // it lists them all. A drawing mode chosen by its key shows on the button too.
        void Group(string name, params (string Icon, string Text, string Tip, SketchMode? Mode, Action Action)[] items)
        {
            var current = _sketchGroupChoice.TryGetValue(name, out var chosen) && chosen < items.Length ? chosen : 0;
            var isMode = items.Any(it => it.Mode != null);
            var main = isMode ? new ToggleButton() : new Button();
            Setup(main, items[current].Icon, items[current].Text, items[current].Tip, () => items[current].Action());
            var arrow = new Button
            {
                Content = "▾", FontSize = 13, MinWidth = 0, Padding = new Thickness(2, 0), Margin = new Thickness(-1, 1, 1, 1),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
            };
            ToolTip.SetTip(arrow, string.Join(", ", items.Select(it => it.Text)));
            p.Children.Add(arrow);
            void Choose(int k)
            {
                current = k;
                _sketchGroupChoice[name] = k;
                main.Content = Icon(items[k].Icon);
                ToolTip.SetTip(main, $"{items[k].Text}: {items[k].Tip}");
                if (main is ToggleButton toggle && items[k].Mode is { } m)
                {
                    _sketchModeButtons.RemoveAll(x => x.Button == toggle);
                    _sketchModeButtons.Add((toggle, m));
                }
            }
            if (main is ToggleButton t && items[current].Mode is { } first) _sketchModeButtons.Add((t, first));
            var menu = new MenuFlyout();
            for (var k = 0; k < items.Length; k++)
            {
                var index = k;
                var item = new MenuItem { Header = items[k].Text, Icon = Icon(items[k].Icon) };
                ToolTip.SetTip(item, items[k].Tip);
                item.Click += (_, _) =>
                {
                    Choose(index);
                    items[index].Action();
                    View.Focus();
                };
                menu.Items.Add(item);
            }
            arrow.Flyout = menu;
            if (isMode)
                _sketchGroupFollow.Add(mode =>
                {
                    var k = Array.FindIndex(items, it => it.Mode == mode);
                    if (k >= 0 && k != current) Choose(k);
                });
        }
        void Colour(Button b, Color color)
        {
            if (b.Content is Avalonia.Controls.Shapes.Path path)
            {
                path.Stroke = new SolidColorBrush(color);
                path.StrokeThickness = 2;
            }
        }

        Colour(Cmd("IconSkFinish", T("Finish"), T("Keep the sketch and leave the sketch mode (Enter)"), tool.Finish), Color.FromRgb(20, 140, 40));
        Colour(Cmd("IconSkCancel", T("Cancel"), T("Drop the changes of this sketch session"), tool.Cancel), Color.FromRgb(200, 30, 30));
        Gap();
        ModeButton("IconSkSelect", T("Select"), T("Select and drag geometry, double-click a dimension to change it (S)"), SketchMode.Select);
        ModeButton("IconSkLine", T("Line"), T("Lines in a chain; nearly horizontal or vertical lines get the constraint (L)"), SketchMode.Line);
        Group("rectangle",
            ("IconRect", T("Rectangle"), T("Rectangle with horizontal and vertical sides (R)"), SketchMode.Rectangle, () => tool.SetMode(SketchMode.Rectangle)),
            ("IconSkSlot", T("Slot"), T("Straight slot: the centre of one end, of the other end, then the width"), SketchMode.Slot, () => tool.SetMode(SketchMode.Slot)),
            ("IconSkPolygon", T("Polygon"), T("Regular polygon: the number of sides, then the centre and a corner"), SketchMode.Polygon, tool.StartPolygon));
        ModeButton("IconCircle", T("Circle"), T("Circle: centre, then a point on it (C)"), SketchMode.Circle);
        Group("arc",
            ("IconArc", T("Arc"), T("Arc: start, end, then a point on the arc (A)"), SketchMode.Arc, () => tool.SetMode(SketchMode.Arc)),
            ("IconSkArcCenter", T("Arc (Centre)"), T("Arc: centre, start, end, counter-clockwise (Shift+A)"), SketchMode.ArcCenter, () => tool.SetMode(SketchMode.ArcCenter)),
            ("IconSkTangentArc", T("Tangent Arc"), T("Arc going on tangent from the end of a line or arc; in a line chain press A"), SketchMode.TangentArc, tool.StartTangentArc));
        ModeButton("IconSkPoint", T("Point"), T("Point (P)"), SketchMode.Point);
        _constructionButton = new ToggleButton();
        Setup(_constructionButton, "IconSkConstruction", T("Construction"),
            T("Construction geometry helps with constraints but is not part of the outlines. Switches the selected geometry, or what is drawn next (X)"),
            tool.ToggleConstruction);
        Gap();
        PickButton("IconSkCoincident", T("Coincident"), T("Selected points on one place, or points on a line, circle or arc (K)"), ConstraintKind.Coincident, false, () => tool.Constrain(ConstraintKind.Coincident));
        PickButton("IconSkHorizontal", T("Horizontal"), T("Selected lines, or two points, horizontal (H)"), ConstraintKind.Horizontal, false, () => tool.Constrain(ConstraintKind.Horizontal));
        PickButton("IconSkVertical", T("Vertical"), T("Selected lines, or two points, vertical (V)"), ConstraintKind.Vertical, false, () => tool.Constrain(ConstraintKind.Vertical));
        PickButton("IconSkParallel", T("Parallel"), T("Selected lines parallel"), ConstraintKind.Parallel, false, () => tool.Constrain(ConstraintKind.Parallel));
        PickButton("IconSkPerpendicular", T("Perpendicular"), T("Two selected lines at right angles"), ConstraintKind.Perpendicular, false, () => tool.Constrain(ConstraintKind.Perpendicular));
        PickButton("IconSkTangent", T("Tangent"), T("A line and a circle or arc, or two circles or arcs, touching (T)"), ConstraintKind.Tangent, false, () => tool.Constrain(ConstraintKind.Tangent));
        PickButton("IconSkEqual", T("Equal"), T("Selected lines of equal length, or circles and arcs of equal radius (E)"), ConstraintKind.Equal, false, () => tool.Constrain(ConstraintKind.Equal));
        PickButton("IconSkMidpoint", T("Midpoint"), T("A point in the middle of a line (M)"), ConstraintKind.Midpoint, false, () => tool.Constrain(ConstraintKind.Midpoint));
        PickButton("IconSkSymmetric", T("Symmetric"), T("Two points symmetric about a line"), ConstraintKind.Symmetric, false, () => tool.Constrain(ConstraintKind.Symmetric));
        PickButton("IconSkConcentric", T("Concentric"), T("Circles and arcs with one centre, or a point on the centre of a circle or arc"), ConstraintKind.Concentric, false, () => tool.Constrain(ConstraintKind.Concentric));
        PickButton("IconSkCollinear", T("Collinear"), T("Selected lines on one straight line"), ConstraintKind.Collinear, false, () => tool.Constrain(ConstraintKind.Collinear));
        PickButton("IconSkFix", T("Fix"), T("Selected points (or the points of selected geometry) fixed where they are (F)"), ConstraintKind.Fix, false, () => tool.Constrain(ConstraintKind.Fix));
        Gap();
        Group("round",
            ("IconSkFillet", T("Fillet"), T("Round the selected corners (points where two lines meet, or two lines) with a radius (G)"), null, () => tool.RoundCorners(chamfer: false)),
            ("IconSkChamfer", T("Chamfer"), T("Chamfer the selected corners: the same length off both lines (N)"), null, () => tool.RoundCorners(chamfer: true)));
        Group("trim",
            ("IconSkTrim", T("Trim"), T("Click the piece of a line, circle or arc to remove, up to where other geometry crosses it; without crossings it goes"), SketchMode.Trim, () => tool.SetMode(SketchMode.Trim)),
            ("IconSkExtend", T("Extend"), T("Click a line or arc near the end to extend it to the next geometry"), SketchMode.Extend, () => tool.SetMode(SketchMode.Extend)));
        Cmd("IconSkOffset", T("Offset"), T("Copy the selected lines, arcs and circles at a distance to the side clicked; joined pieces stay joined, one dimension holds the distance"), tool.Offset);
        Group("copy",
            ("IconSkMirror", T("Mirror"), T("Mirror the selected geometry about a line: a selected construction line, or the line clicked next. The copy follows the original"), null, tool.Mirror),
            ("IconSkLinearPattern", T("Linear Pattern"), T("Copies of the selected geometry in a row: number and spacing; the copies follow the original"), null, tool.LinearPattern),
            ("IconSkCircularPattern", T("Circular Pattern"), T("Copies of the selected geometry round a centre: number and angle, then the centre; the copies follow the original"), null, tool.CircularPattern));
        Gap();
        PickButton("IconSkDimension", T("Dimension"), T("Click a line, two points, a point and a line, two lines (angle or distance) or a circle, then place the dimension: above or below along X, left or right along Y, between direct; in a circle the radius, outside the diameter (D)"), null, true, () => tool.Dimension());
        Cmd("IconSkVariables", T("Variables..."), T("Named values the dimensions can use in formulas, e.g. Width = 60, Height = Width / 3"), tool.EditVariables);
        Gap();
        Cmd("IconSkDelete", T("Delete"), T("Delete the selected geometry and constraints (Del)"), tool.DeleteSelection);
        SketchBar.IsVisible = true;
        UpdateSketchBar(tool);
    }

    private void UpdateSketchBar(SketchTool tool)
    {
        foreach (var follow in _sketchGroupFollow) follow(tool.Mode);
        foreach (var (button, mode) in _sketchModeButtons) button.IsChecked = tool.Mode == mode && !(mode == SketchMode.Select && tool.Picking);
        // The chosen constraint or dimension is pressed; those that do not fit the selection are greyed out.
        foreach (var (button, kind, dimension) in _sketchPickButtons)
        {
            button.IsChecked = tool.IsPicking(kind, dimension);
            var fits = tool.Mode != SketchMode.Select || tool.FitOf(kind, dimension) != SketchCommands.Fit.No;
            button.IsEnabled = fits;
            button.Opacity = fits ? 1 : 0.35;
        }
        if (_constructionButton != null) _constructionButton.IsChecked = tool.ConstructionMode;
    }
}
