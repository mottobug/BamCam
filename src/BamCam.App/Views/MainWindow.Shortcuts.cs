using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BamCam.App.Sketching;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>
/// Help ▸ Keyboard Shortcuts (and the ? key): the keys as a half transparent overlay over the window. In the sketch
/// mode those of the sketch, else those of the menus and of the drawing view. Esc, ? or a click closes it.
/// </summary>
public partial class MainWindow
{
    private Border? _shortcutOverlay;

    private bool ShortcutsShown => _shortcutOverlay?.IsVisible == true;

    private void ToggleShortcuts()
    {
        if (ShortcutsShown)
        {
            HideShortcuts();
            return;
        }
        if (_shortcutOverlay == null)
        {
            _shortcutOverlay = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x10, 0x12, 0x18)),
                IsVisible = false,
                ZIndex = 1000,
            };
            _shortcutOverlay.PointerPressed += (_, e) =>
            {
                HideShortcuts();
                e.Handled = true;
            };
            // Over the whole window (as the overlay of a recorded tutorial).
            var content = (Control)Content!;
            Content = null;
            var root = new Grid();
            root.Children.Add(content);
            root.Children.Add(_shortcutOverlay);
            Content = root;
        }
        _shortcutOverlay.Child = ShortcutPanel(View.Tool is SketchTool);
        _shortcutOverlay.IsVisible = true;
    }

    private void HideShortcuts()
    {
        if (_shortcutOverlay == null) return;
        _shortcutOverlay.IsVisible = false;
        _shortcutOverlay.Child = null;
        View.Focus();
    }

    /// <summary>The groups of keys: in the sketch mode its own, else the menus (as they are now, with plugins) and the drawing view.</summary>
    private List<(string Title, List<(string Keys, string Text)> Keys)> ShortcutGroups(bool sketch)
    {
        if (sketch)
            return
            [
                (T("Draw"), [
                    ("S", T("Select")), ("L", T("Line")), ("R", T("Rectangle")), ("C", T("Circle")), ("A", T("Arc")),
                    ("Shift+A", T("Arc (Centre)")), ("A", T("Tangent Arc") + " " + T("(in a line chain)")), ("P", T("Point")),
                    ("X", T("Construction")), (T("Space"), T("Quick menu at the pointer")),
                ]),
                (T("Constraints"), [
                    ("K", T("Coincident")), ("H", T("Horizontal")), ("V", T("Vertical")), ("T", T("Tangent")), ("E", T("Equal")),
                    ("M", T("Midpoint")), ("F", T("Fix")), ("D", T("Dimension")),
                ]),
                (T("Edit"), [
                    ("G", T("Fillet")), ("N", T("Chamfer")), (KeyName(Key.Delete), T("Delete")), (MenuKeys("Ctrl+Z"), T("Undo")), (MenuKeys("Ctrl+Y"), T("Redo")),
                    ("Ctrl / Shift + " + T("Click"), T("Add to the selection")),
                    ("Enter", T("Finish")), ("Esc", T("End the tool, then clear the selection, then finish")),
                ]),
            ];

        var groups = new List<(string, List<(string, string)>)>();
        foreach (var top in MainMenu.Items.OfType<MenuItem>())
        {
            var keys = new List<(string, string)>();
            void Collect(MenuItem item)
            {
                foreach (var child in item.Items.OfType<MenuItem>())
                {
                    if (child.InputGesture is { } g) keys.Add((GestureText(g), Plain(child.Header)));
                    else if (child.Header is DockPanel panel && panel.Children.OfType<TextBlock>().FirstOrDefault() is { Text: { Length: > 0 } shown })
                        keys.Add((shown, Plain(panel.Children.OfType<AccessText>().FirstOrDefault()?.Text)));
                    Collect(child);
                }
            }
            Collect(top);
            if (keys.Count > 0) groups.Add((Plain(top.Header), keys));
        }
        groups.Add((T("Drawing view"), [
            ("P / A / C / R", T("Polyline, arc, circle, rectangle")), ("D / T", T("Points, text")), ("M", T("Measure")),
            ("F2", T("Rename")), ("F5", T("Run script objects again")), (MenuKeys("Ctrl+L"), T("Align")),
            ("Esc", T("Cancel the tool")),
            (T("Arrow keys"), T("Pan the view")), (T("Space") + " + " + T("left drag"), T("Pan the view")),
            ("Page Down / +", T("Zoom in")), ("Page Up / −", T("Zoom out")), ("Home", T("Reset view (XY, zoom to fit)")),
            ("Alt + " + T("left drag"), T("Rotate the view")),
            (T("Double-click into empty space"), T("Reset view (XY, zoom to fit)")),
            ("Shift + " + T("Arrow keys"), T("Move the selection by a grid step (Ctrl: a major step)")),
        ]));
        return groups;
    }

    private static string Plain(object? header) =>
        (header switch { string s => s, AccessText a => a.Text, TextBlock t => t.Text, _ => null } ?? "").Replace("_", "");

    private static string KeyName(Key key) => key switch
    {
        Key.Delete => T("Del"),
        Key.OemPlus or Key.Add => "+",
        Key.OemMinus or Key.Subtract => "−",
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
        _ => key.ToString(),
    };

    private static string GestureText(KeyGesture g)
    {
        var parts = new List<string>();
        if (g.KeyModifiers.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
        if (g.KeyModifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        if (g.KeyModifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        parts.Add(KeyName(g.Key));
        // The command key (the menu shortcuts on macOS) is written in front without a plus, as on the Mac: ⌘S.
        return (g.KeyModifiers.HasFlag(KeyModifiers.Meta) ? "⌘" : "") + string.Join("+", parts);
    }

    private Control ShortcutPanel(bool sketch)
    {
        var white = Brushes.White;
        var grey = new SolidColorBrush(Color.FromRgb(0xC8, 0xCC, 0xD4));
        var columns = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var (title, keys) in ShortcutGroups(sketch))
        {
            var group = new StackPanel { Margin = new Thickness(18, 0, 18, 18), MinWidth = 250, MaxWidth = 340 };
            group.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = white, Margin = new Thickness(0, 0, 0, 6) });
            var table = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            for (var i = 0; i < keys.Count; i++)
            {
                table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var chip = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(6, 1),
                    Margin = new Thickness(0, 2, 10, 2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = keys[i].Keys, Foreground = white, FontSize = 12, FontFamily = new FontFamily("Consolas, Menlo, monospace") },
                };
                var text = new TextBlock { Text = keys[i].Text, Foreground = grey, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 2) };
                Grid.SetRow(chip, i);
                Grid.SetRow(text, i);
                Grid.SetColumn(text, 1);
                table.Children.Add(chip);
                table.Children.Add(text);
            }
            group.Children.Add(table);
            columns.Children.Add(group);
        }
        var page = new StackPanel { Margin = new Thickness(30, 24), MaxWidth = 1200, HorizontalAlignment = HorizontalAlignment.Center };
        page.Children.Add(new TextBlock
        {
            Text = sketch ? T("Keyboard Shortcuts – Sketch") : T("Keyboard Shortcuts"),
            FontSize = 22, FontWeight = FontWeight.SemiBold, Foreground = white, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 20),
        });
        page.Children.Add(columns);
        page.Children.Add(new TextBlock
        {
            Text = (sketch ? T("Outside the sketch mode, ? shows the keys of the menus and the drawing view.") : T("In the sketch mode, ? shows the keys of the sketch."))
                   + "  " + T("Esc, ? or a click closes this overview."),
            Foreground = grey, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
        });
        return new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
