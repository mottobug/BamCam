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
        // Standing upright it is a line from above: nothing could be clicked or drawn in it.
        if (Math.Abs(entity.Transform.DeterminantXY) < 1e-6)
        {
            Log(T("This sketch stands upright on the XY plane and cannot be edited there. Turn it back first (Edit > Transform > Numeric)."));
            return;
        }
        var tool = new SketchTool(entity, isNew,
            (title, label, value) => Dialogs.Prompt(this, title, label, value, remember: false),
            text => Dialogs.EditText(this, T("Sketch variables (one per line: name = value or formula)"), text),
            Log);
        tool.PickPicture = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = T("Sketch Picture"),
                AllowMultiple = false,
                FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType(T("Images")) { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif"] }],
            });
            return files.Count == 0 ? null : Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]);
        };
        tool.AskValues = (title, values) => new ValuesDialog(title, values, null).ShowFor(this);
        tool.QuickMenu = () => ShowSketchQuickMenu(tool);
        tool.StateChanged += (_, _) => UpdateSketchBar(tool);
        tool.Ended += (_, _) =>
        {
            SketchBar.IsVisible = false;
            SketchBarPanel.Children.Clear();
        };
        BuildSketchBar(tool);
        View.SetTool(tool);
        if (isNew) Log(T("Sketch: draw with Line (L), Rectangle (R), Circle (C) or Arc (A); select and add constraints and dimensions (D). The space bar opens a quick menu at the pointer. Enter finishes."));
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

        _sketchQuickItems.Clear();
        Control Icon(string key) => SketchIcon(key);
        void Setup(Button b, string? icon, string text, string tip, Action action)
        {
            if (icon != null) _sketchQuickItems.TryAdd(icon, (text, tip, null, action));
            b.Content = icon != null ? Icon(icon) : text;
            b.Margin = new Thickness(1);
            b.Padding = icon != null ? new Thickness(2) : new Thickness(6, 2);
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
            _sketchQuickItems[icon] = (text, tip, mode, () => tool.SetMode(mode));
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
        void Gap() => p.Children.Add(new Border { Width = 1, Margin = new Thickness(3, 3), Background = Brushes.Gray });

        // A group of related tools (as the flyouts of SolidWorks): the button runs the one last chosen, the arrow beside
        // it lists them all. A drawing mode chosen by its key shows on the button too.
        void Group(string name, params (string Icon, string Text, string Tip, SketchMode? Mode, Action Action)[] items)
        {
            foreach (var it in items) _sketchQuickItems[it.Icon] = (it.Text, it.Tip, it.Mode, it.Action);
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
            ("IconSkCenterRect", T("Centre Rectangle"), T("Rectangle from its centre and a corner, with horizontal and vertical sides"), SketchMode.CenterRectangle, () => tool.SetMode(SketchMode.CenterRectangle)),
            ("IconSkRect3", T("3-Point Rectangle"), T("Turned rectangle: two corners (the first side), then the width"), SketchMode.Rectangle3, () => tool.SetMode(SketchMode.Rectangle3)),
            ("IconSkCenterRect3", T("3-Point Centre Rectangle"), T("Turned rectangle from its centre: the middle of a side, then the width"), SketchMode.CenterRectangle3, () => tool.SetMode(SketchMode.CenterRectangle3)),
            ("IconSkSlot", T("Slot"), T("Straight slot: the centre of one end, of the other end, then the width"), SketchMode.Slot, () => tool.SetMode(SketchMode.Slot)),
            ("IconSkPolygon", T("Polygon"), T("Regular polygon: the number of sides, then the centre and a corner"), SketchMode.Polygon, tool.StartPolygon));
        Group("circle",
            ("IconCircle", T("Circle"), T("Circle: centre, then a point on it (C)"), SketchMode.Circle, () => tool.SetMode(SketchMode.Circle)),
            ("IconSkCircle3", T("Circle (3 Points)"), T("Circle through three points; points of the sketch clicked stay on it"), SketchMode.Circle3, () => tool.SetMode(SketchMode.Circle3)));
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
            ("IconSkExtend", T("Extend"), T("Click a line or arc near the end to extend it to the next geometry"), SketchMode.Extend, () => tool.SetMode(SketchMode.Extend)),
            ("IconSkConvert", T("Convert Entities"), T("Click objects of the drawing to take their lines, arcs and circles into the sketch, fixed where they are; they follow the objects when the sketch is opened again"), SketchMode.Convert, () => tool.SetMode(SketchMode.Convert)),
            ("IconSkSplit", T("Split"), T("Click a line, arc or circle where to split it in two; the parts stay joined and in line"), SketchMode.Split, () => tool.SetMode(SketchMode.Split)),
            ("IconSkSegment", T("Segment"), T("Points dividing the selected line or arc into equal parts; they stay so when it changes"), null, tool.Segment));
        Cmd("IconSkOffset", T("Offset"), T("Copy the selected lines, arcs and circles at a distance to the side clicked; joined pieces stay joined, one dimension holds the distance"), tool.Offset);
        Group("copy",
            ("IconSkMirror", T("Mirror"), T("Mirror the selected geometry about a line: a selected construction line, or the line clicked next. The copy follows the original"), null, tool.Mirror),
            ("IconSkLinearPattern", T("Linear Pattern"), T("Copies of the selected geometry in a row: number and spacing; the copies follow the original"), null, tool.LinearPattern),
            ("IconSkCircularPattern", T("Circular Pattern"), T("Copies of the selected geometry round a centre: number and angle, then the centre; the copies follow the original"), null, tool.CircularPattern),
            ("IconSkMove", T("Move"), T("Move the selected geometry: click a base point, then where it goes. Constraints to the rest of the sketch are removed"), null, () => tool.StartTransform(SketchTool.TransformKind.Move)),
            ("IconSkCopyEntities", T("Copy"), T("Copy the selected geometry with its constraints and dimensions: click a base point, then where the copy goes"), null, () => tool.StartTransform(SketchTool.TransformKind.Copy)),
            ("IconSkRotate", T("Rotate"), T("Rotate the selected geometry: click the centre, then give the angle. Constraints to the rest of the sketch are removed"), null, () => tool.StartTransform(SketchTool.TransformKind.Rotate)),
            ("IconSkScale", T("Scale"), T("Scale the selected geometry: click the centre, then give the factor; its dimensions are scaled too. Constraints to the rest of the sketch are removed"), null, () => tool.StartTransform(SketchTool.TransformKind.Scale)));
        Gap();
        PickButton("IconSkDimension", T("Dimension"), T("Click a line, two points, a point and a line, two lines (angle or distance), a circle, or an arc and its two ends (arc length), then place the dimension: above or below along X, left or right along Y, between direct; in a circle the radius, outside the diameter (D)"), null, true, () => tool.Dimension());
        Group("ordinate",
            ("IconSkOrdinateH", T("Horizontal Ordinate"), T("Ordinate dimensions along X: click the zero point, then the points to dimension; Enter ends"), null, () => tool.StartOrdinate(horizontal: true)),
            ("IconSkOrdinateV", T("Vertical Ordinate"), T("Ordinate dimensions along Y: click the zero point, then the points to dimension; Enter ends"), null, () => tool.StartOrdinate(horizontal: false)));
        Group("lists",
            ("IconSkVariables", T("Variables..."), T("Named values the dimensions can use in formulas, e.g. Width = 60, Height = Width / 3"), null, tool.EditVariables),
            ("IconSkRelations", T("Relations..."), T("List of the constraints and dimensions: what they apply to, which contradict or repeat others; select and delete them"), null, () => ShowSketchRelations(tool)),
            ("IconSkCheck", T("Check Sketch"), T("Look for open ends, branches, crossings, duplicates and overlaps in the outlines, which spoil pockets and profiles; they are marked in red"), null, tool.CheckSketch),
            ("IconSkPicture", T("Sketch Picture..."), T("A picture in the background of the sketch to draw over: choose the image, then its place, width, angle and opacity; again to change or remove it"), null, tool.Picture),
            ("IconSkPictureScale", T("Scale Picture"), T("Scale the sketch picture: click two points on it whose distance you know, then give that distance; the first point stays where it is"), null, tool.StartPictureScale));
        Gap();
        Cmd("IconSkDelete", T("Delete"), T("Delete the selected geometry and constraints (Del)"), tool.DeleteSelection);
        SketchBar.IsVisible = true;
        UpdateSketchBar(tool);
    }

    /// <summary>An icon of the 24 x 24 box scaled to 18 px, as in the main toolbar.</summary>
    private Control SketchIcon(string key)
    {
        var geo = ((Geometry)this.FindResource(key)!).Clone();
        geo.Transform = new ScaleTransform(0.75, 0.75);
        return new Avalonia.Controls.Shapes.Path
        {
            Data = geo, Stroke = Brushes.Black, StrokeThickness = 1.4, Width = 18, Height = 18, Stretch = Stretch.None,
            StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round,
        };
    }

    /// <summary>The commands of the sketch bar by icon, for the quick menu: name, tooltip, drawing mode, action.</summary>
    private readonly Dictionary<string, (string Text, string Tip, SketchMode? Mode, Action Action)> _sketchQuickItems = [];

    /// <summary>The tools always in the quick menu, in rows.</summary>
    private static readonly string[][] SketchQuickTools =
    [
        ["IconSkSelect", "IconSkLine", "IconRect", "IconSkCenterRect", "IconSkSlot", "IconCircle", "IconArc", "IconSkTangentArc", "IconSkPoint", "IconSkConstruction"],
        ["IconSkTrim", "IconSkExtend", "IconSkFillet", "IconSkOffset", "IconSkMirror", "IconSkLinearPattern", "IconSkCircularPattern", "IconSkMove", "IconSkDimension", "IconSkDelete"],
    ];

    private static readonly (string Icon, ConstraintKind Kind)[] SketchQuickConstraints =
    [
        ("IconSkCoincident", ConstraintKind.Coincident), ("IconSkHorizontal", ConstraintKind.Horizontal), ("IconSkVertical", ConstraintKind.Vertical),
        ("IconSkParallel", ConstraintKind.Parallel), ("IconSkPerpendicular", ConstraintKind.Perpendicular), ("IconSkTangent", ConstraintKind.Tangent),
        ("IconSkEqual", ConstraintKind.Equal), ("IconSkMidpoint", ConstraintKind.Midpoint), ("IconSkSymmetric", ConstraintKind.Symmetric),
        ("IconSkConcentric", ConstraintKind.Concentric), ("IconSkCollinear", ConstraintKind.Collinear), ("IconSkFix", ConstraintKind.Fix),
    ];

    /// <summary>
    /// The quick menu of the sketch mode (space bar, as the S key of SolidWorks): the common tools as icons at the
    /// pointer, and below them the constraints that fit the selection. A click runs one and closes the menu.
    /// </summary>
    private void ShowSketchQuickMenu(SketchTool tool)
    {
        Flyout? flyout = null;
        Button Item(string icon)
        {
            var (text, tip, mode, action) = _sketchQuickItems[icon];
            var b = mode is { } m ? new ToggleButton { IsChecked = tool.Mode == m } : new Button();
            b.Content = SketchIcon(icon);
            b.Padding = new Thickness(3);
            b.Margin = new Thickness(1);
            ToolTip.SetTip(b, $"{text}: {tip}");
            b.Click += (_, _) =>
            {
                flyout?.Hide();
                action();
                View.Focus();
            };
            return b;
        }
        var rows = new StackPanel { Spacing = 2 };
        foreach (var row in SketchQuickTools)
        {
            var line = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };
            foreach (var icon in row)
                if (_sketchQuickItems.ContainsKey(icon)) line.Children.Add(Item(icon));
            rows.Children.Add(line);
        }
        var fitting = tool.Mode == SketchMode.Select
            ? SketchQuickConstraints.Where(c => tool.FitOf(c.Kind, false) == SketchCommands.Fit.Complete).ToList()
            : [];
        if (fitting.Count > 0)
        {
            rows.Children.Add(new Border { Height = 1, Margin = new Thickness(2, 1), Background = Brushes.Gray });
            var line = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };
            foreach (var (icon, _) in fitting) line.Children.Add(Item(icon));
            rows.Children.Add(line);
        }

        // Centred on the pointer, its first row there, as in SolidWorks; kept inside the window.
        // The size of the buttons (18 px icons, padding, margin and the flyout border), before they are laid out.
        var size = new Avalonia.Size(rows.Children.OfType<StackPanel>().Max(r => r.Children.Count) * 28 + 16, rows.Children.OfType<StackPanel>().Count() * 30 + 16);
        var at = View.CursorPosition;
        flyout = new Flyout
        {
            Content = rows,
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = Avalonia.Controls.Primitives.PopupPositioning.PopupAnchor.TopLeft,
            PlacementGravity = Avalonia.Controls.Primitives.PopupPositioning.PopupGravity.BottomRight,
            HorizontalOffset = Math.Clamp(at.X - size.Width / 2, 0, Math.Max(0, View.Bounds.Width - size.Width)),
            VerticalOffset = Math.Clamp(at.Y - 16, 0, Math.Max(0, View.Bounds.Height - size.Height)),
        };
        // Kept while open, so that a recorded tutorial can draw it (a popup is a window of its own) and click in it.
        var placed = new Point(flyout.HorizontalOffset, flyout.VerticalOffset);
        flyout.Opened += (_, _) => _sketchQuickMenu = (flyout, rows, placed);
        flyout.Closed += (_, _) =>
        {
            _sketchQuickMenu = null;
            View.Focus();
        };
        flyout.ShowAt(View);
    }

    /// <summary>The quick menu while it is open: the flyout, its buttons, and where it is in the drawing view.</summary>
    private (Flyout Flyout, Control Content, Point At)? _sketchQuickMenu;

    private SketchRelationsWindow? _sketchRelations;

    /// <summary>The list of the sketch's constraints and dimensions (one at a time).</summary>
    private void ShowSketchRelations(SketchTool tool)
    {
        if (_sketchRelations != null)
        {
            _sketchRelations.Activate();
            return;
        }
        _sketchRelations = new SketchRelationsWindow(tool);
        _sketchRelations.Closed += (_, _) => _sketchRelations = null;
        _sketchRelations.Show(this);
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
