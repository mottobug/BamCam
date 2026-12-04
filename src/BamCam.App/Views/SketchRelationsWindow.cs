using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BamCam.App.Sketching;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>
/// Display / Delete Relations (as in SolidWorks): the constraints and dimensions of the sketch being edited, with what
/// they apply to and whether they contradict or repeat others. Rows chosen in the list are selected in the sketch
/// (with what they apply to); Delete removes them. It follows the sketch while it is open.
/// </summary>
public sealed class SketchRelationsWindow : Window
{
    private readonly SketchTool _tool;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple };
    private readonly ComboBox _filter = new() { MinWidth = 220 };
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray };
    private IReadOnlyList<int> _focus;
    private bool _updating;

    public SketchRelationsWindow(SketchTool tool)
    {
        _tool = tool;
        _focus = tool.SelectedElements;
        Title = T("Sketch Relations");
        Width = 620;
        Height = 480;
        MinWidth = 420;
        MinHeight = 260;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _filter.ItemsSource = new[] { T("All"), T("Of the selected elements"), T("Problems only") };
        _filter.SelectedIndex = _focus.Count > 0 ? 1 : 0;
        _filter.SelectionChanged += (_, _) => Refresh();

        _list.ItemTemplate = new FuncDataTemplate<SketchRelation>((r, _) =>
        {
            var panel = new StackPanel { Spacing = 1, Margin = new Thickness(2) };
            if (r == null) return panel;
            panel.Children.Add(new TextBlock { Text = r.Kind, FontWeight = FontWeight.SemiBold });
            panel.Children.Add(new TextBlock { Text = r.Elements, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            panel.Children.Add(new TextBlock
            {
                Text = r.State, FontSize = 12,
                Foreground = r.Problem ? new SolidColorBrush(Color.FromRgb(200, 30, 30)) : Brushes.Gray,
            });
            return panel;
        });
        _list.SelectionChanged += (_, _) =>
        {
            if (_updating) return;
            _tool.SelectRelations(_list.SelectedItems?.OfType<SketchRelation>().Select(r => r.Id) ?? []);
        };
        _list.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Delete) return;
            DeleteSelected();
            e.Handled = true;
        };

        var delete = new Button { Content = T("Delete") };
        delete.Click += (_, _) => DeleteSelected();
        var deleteAll = new Button { Content = T("Delete All Shown") };
        deleteAll.Click += (_, _) => _tool.DeleteRelations(_list.Items.OfType<SketchRelation>().Select(r => r.Id).ToList());
        var close = new Button { Content = T("Close"), IsCancel = true };
        close.Click += (_, _) => Close();

        var top = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8),
            Children = { new TextBlock { Text = T("Show:"), VerticalAlignment = VerticalAlignment.Center }, _filter, _count },
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0),
            Children = { delete, deleteAll, close },
        };
        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(buttons);
        root.Children.Add(_list);
        Content = root;

        _tool.StateChanged += OnSketchChanged;
        _tool.Ended += OnSketchEnded;
        Closed += (_, _) =>
        {
            _tool.StateChanged -= OnSketchChanged;
            _tool.Ended -= OnSketchEnded;
        };
        Refresh();
    }

    private void OnSketchChanged(object? sender, EventArgs e)
    {
        if (_updating) return;
        // Elements selected in the sketch become what "of the selected elements" shows.
        if (_tool.SelectedElements is { Count: > 0 } elements) _focus = elements;
        Refresh();
    }

    private void OnSketchEnded(object? sender, EventArgs e) => Close();

    private void DeleteSelected()
    {
        var ids = _list.SelectedItems?.OfType<SketchRelation>().Select(r => r.Id).ToList() ?? [];
        if (ids.Count > 0) _tool.DeleteRelations(ids);
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            var selected = _list.SelectedItems?.OfType<SketchRelation>().Select(r => r.Id).ToHashSet() ?? [];
            var all = _tool.Relations();
            var focus = _focus.ToHashSet();
            var shown = _filter.SelectedIndex switch
            {
                1 => all.Where(r => r.Refs.Any(focus.Contains)).ToList(),
                2 => all.Where(r => r.Problem).ToList(),
                _ => all.ToList(),
            };
            _list.ItemsSource = shown;
            foreach (var r in shown.Where(r => selected.Contains(r.Id))) _list.SelectedItems?.Add(r);
            var problems = all.Count(r => r.Problem);
            _count.Text = problems > 0 ? F("{0} shown of {1}, {2} with problems", shown.Count, all.Count, problems) : F("{0} shown of {1}", shown.Count, all.Count);
        }
        finally
        {
            _updating = false;
        }
    }
}
