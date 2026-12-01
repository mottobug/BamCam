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
    private readonly List<(ToggleButton Button, ConstraintKind? Kind, bool Dimension)> _sketchPickButtons = [];
    private ToggleButton? _constructionButton;
    private TextBlock? _sketchStatus;

    private void BuildSketchBar(SketchTool tool)
    {
        var p = SketchBarPanel;
        p.Children.Clear();
        _sketchModeButtons.Clear();
        _sketchPickButtons.Clear();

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

        Cmd(null, T("Finish"), T("Keep the sketch and leave the sketch mode (Enter)"), tool.Finish).FontWeight = FontWeight.Bold;
        Cmd(null, T("Cancel"), T("Drop the changes of this sketch session"), tool.Cancel);
        Gap();
        ModeButton("IconSkSelect", T("Select"), T("Select and drag geometry, double-click a dimension to change it (S)"), SketchMode.Select);
        ModeButton("IconSkLine", T("Line"), T("Lines in a chain; nearly horizontal or vertical lines get the constraint (L)"), SketchMode.Line);
        ModeButton("IconRect", T("Rectangle"), T("Rectangle with horizontal and vertical sides (R)"), SketchMode.Rectangle);
        ModeButton("IconCircle", T("Circle"), T("Circle: centre, then a point on it (C)"), SketchMode.Circle);
        ModeButton("IconArc", T("Arc"), T("Arc: start, end, then a point on the arc (A)"), SketchMode.Arc);
        ModeButton("IconSkArcCenter", T("Arc (Centre)"), T("Arc: centre, start, end, counter-clockwise (Shift+A)"), SketchMode.ArcCenter);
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
        PickButton("IconSkFix", T("Fix"), T("Selected points (or the points of selected geometry) fixed where they are (F)"), ConstraintKind.Fix, false, () => tool.Constrain(ConstraintKind.Fix));
        Gap();
        Cmd("IconSkFillet", T("Fillet"), T("Round the selected corners (points where two lines meet, or two lines) with a radius (G)"), () => tool.RoundCorners(chamfer: false));
        Cmd("IconSkChamfer", T("Chamfer"), T("Chamfer the selected corners: the same length off both lines (N)"), () => tool.RoundCorners(chamfer: true));
        Cmd("IconSkMirror", T("Mirror"), T("Mirror the selected geometry about a line: a selected construction line, or the line clicked next. The copy follows the original"), tool.Mirror);
        Gap();
        PickButton("IconSkDimension", T("Dimension"), T("Click a line, two points, a point and a line, two lines (angle or distance) or a circle, then place the dimension: above or below along X, left or right along Y, between direct; in a circle the radius, outside the diameter (D)"), null, true, () => tool.Dimension());
        Cmd(null, T("Variables..."), T("Named values the dimensions can use in formulas, e.g. Width = 60, Height = Width / 3"), tool.EditVariables);
        Gap();
        Cmd("IconSkDelete", T("Delete"), T("Delete the selected geometry and constraints (Del)"), tool.DeleteSelection);
        _sketchStatus = new TextBlock { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Thickness(8, 0) };
        p.Children.Add(_sketchStatus);
        SketchBar.IsVisible = true;
        UpdateSketchBar(tool);
    }

    private void UpdateSketchBar(SketchTool tool)
    {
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
        if (_sketchStatus != null)
        {
            _sketchStatus.Text = tool.StatusText;
            _sketchStatus.Foreground = tool.Result.Status switch
            {
                SketchStatus.FullyConstrained => new SolidColorBrush(Color.FromRgb(30, 140, 50)),
                SketchStatus.OverConstrained => Brushes.Red,
                _ => new SolidColorBrush(Color.FromRgb(30, 90, 170)),
            };
        }
    }
}
