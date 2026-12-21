using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BamCam.App.Controls;
using BamCam.Core.Cam;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>
/// Edits one tool of a tool library (double click in the System tab): its values, and beside them the tool drawn to
/// scale, so that a wrong value shows at once (a turning insert in its holder angle, a grooving blade, a drill, a milling
/// cutter). Every change is saved as when edited in the properties.
/// </summary>
public sealed class ToolEditorWindow : Window
{
    private readonly PropertyGrid _grid = new() { NameColumnWidth = 170, DescriptionOnValues = true };
    private readonly ToolPreview _preview = new() { MinWidth = 260 };

    /// <summary>The lathe's X axis points to the operator: the preview shows X+ down (configuration).</summary>
    public bool XTowardsOperator
    {
        get => _preview.XTowardsOperator;
        set => _preview.XTowardsOperator = value;
    }

    /// <param name="changed">Called after each change with the value's key (saves the library); true when other values
    /// changed with it (a holder sets the insert shape and the approach angle), so that they are shown again.</param>
    public ToolEditorWindow(ToolLibrary library, ToolDefinition tool, bool readOnly, Func<string, bool> changed)
    {
        Title = F("Tool: {0} ({1})", tool, library.Name);
        Width = 940;
        Height = 620;
        MinWidth = 600;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // Only the values that mean something for this kind of tool.
        _grid.PropertyShown = (target, property) => target is not ToolDefinition t || t.Shows(property);
        _grid.SelectedObject = tool;
        _preview.Tool = tool;
        _grid.ValueChanged += (_, key) =>
        {
            if (changed(key)) _grid.Refresh();
            Title = F("Tool: {0} ({1})", tool, library.Name);
            _preview.InvalidateVisual();
        };

        var hint = new TextBlock
        {
            Text = readOnly
                ? T("This library belongs to CamBam and is not changed on disk. Right-click it in the System tab and choose Copy to BamCam to edit it.")
                : T("Every change is saved in the library at once. The drawing on the right is to scale: lathe tools as they cut, Z to the right and X up, the part below and the feed direction in green."),
            TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = readOnly ? Brushes.DarkRed : Brushes.DimGray, Margin = new Thickness(10, 8, 10, 6),
        };
        var close = new Button { Content = T("Close"), IsCancel = true, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10) };
        close.Click += (_, _) => Close();

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("420,6,*") };
        Grid.SetColumn(_grid, 0);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(_preview, 2);
        body.Children.Add(_grid);
        body.Children.Add(splitter);
        body.Children.Add(_preview);

        var root = new DockPanel();
        DockPanel.SetDock(hint, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(hint);
        root.Children.Add(close);
        root.Children.Add(body);
        Content = root;
    }
}
