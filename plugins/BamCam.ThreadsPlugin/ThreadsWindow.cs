// The window of Machining ▸ Thread Data: a tab per thread standard with a table of its sizes, on the right where and
// what to add, and setting the values of an operation. Built in code with BamCam's Avalonia.

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Plugins;

namespace Threads;

internal static class ThreadsWindow
{
    // The column widths of the table: size, pitch, TPI, major, minor, tapping drill, clearance fine / medium / coarse.
    private static readonly double[] Widths = [100, 74, 46, 70, 70, 72, 96, 62, 62];

    /// <summary>The last tab, size and choices of the session: the window opens with them.</summary>
    private static string _lastStandard = "M";
    private static string? _lastSize;
    private static ThreadOptions _lastOptions = new();

    public static async Task Show(ICommandContext ctx, bool german)
    {
        string T(string en, string de) => german ? de : en;
        var doc = ctx.Document;
        var units = doc.Units;
        var k = 1 / ThreadActions.MmPerUnit(units);
        var inch = units is DrawingUnits.Inches or DrawingUnits.Thousandths;
        string Value(double mm) => (mm * k).ToString(inch ? "0.0000" : "0.###", CultureInfo.CurrentCulture);
        var unitName = units switch
        {
            DrawingUnits.Inches => T("inches", "Zoll"),
            DrawingUnits.Centimeters => T("centimetres", "Zentimeter"),
            DrawingUnits.Meters => T("metres", "Meter"),
            DrawingUnits.Thousandths => T("thousandths", "Tausendstel"),
            _ => T("millimetres", "Millimeter"),
        };

        var window = new Window
        {
            Title = T("Thread Data", "Gewindedaten"),
            Width = 1080,
            Height = 600,
            MinWidth = 1000,
            MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };

        // ---------------------------------------------------------------- the table, a tab per standard
        var tabs = new TabControl();
        var lists = new List<(ThreadStandard Standard, ListBox List)>();
        Control Cell(string text, int column, bool bold = false, bool left = false) => new TextBlock
        {
            Text = text,
            Width = Widths[column],
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
            TextAlignment = left ? Avalonia.Media.TextAlignment.Left : Avalonia.Media.TextAlignment.Right,
            TextWrapping = TextWrapping.NoWrap,
            Padding = new Thickness(4, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var standard in ThreadData.Standards)
        {
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 4, 0, 4) };
            string[] titles =
            [
                T("Size", "Größe"), T("Pitch", "Steigung"), "TPI", T("Major Ø", "Nenn-Ø"), T("Minor Ø", "Kern-Ø"),
                T("Tap drill", "Kernloch"), T("Clear. fine", "Durchg. fein"), T("medium", "mittel"), T("coarse", "grob"),
            ];
            for (var i = 0; i < titles.Length; i++) header.Children.Add(Cell(titles[i], i, bold: true, left: i == 0));
            var list = new ListBox
            {
                ItemsSource = standard.Sizes,
                // Room on the right for the scroll bar, which is drawn over the list.
                Padding = new Thickness(0, 0, 18, 0),
                ItemTemplate = new FuncDataTemplate<ThreadSize>((size, _) =>
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal };
                    if (size == null) return row;
                    row.Children.Add(Cell(size.Name, 0, left: true));
                    row.Children.Add(Cell(Value(size.Pitch), 1));
                    row.Children.Add(Cell(size.Tpi is { } tpi ? tpi.ToString("0.#", CultureInfo.CurrentCulture) : "", 2));
                    row.Children.Add(Cell(Value(size.Major), 3));
                    row.Children.Add(Cell(Value(size.Minor), 4));
                    row.Children.Add(Cell(Value(size.TapDrill), 5));
                    row.Children.Add(Cell(Value(size.Clearance(ClearanceFit.Fine)), 6));
                    row.Children.Add(Cell(Value(size.Clearance(ClearanceFit.Medium)), 7));
                    row.Children.Add(Cell(Value(size.Clearance(ClearanceFit.Coarse)), 8));
                    return row;
                }),
            };
            // Every second row a little darker, so that a row is easy to follow; selection and hover still show.
            list.Styles.Add(new Avalonia.Styling.Style(s => s.OfType<ListBoxItem>().NthChild(2, 0))
            {
                Setters = { new Avalonia.Styling.Setter(ListBoxItem.BackgroundProperty, new SolidColorBrush(Color.FromArgb(24, 0, 0, 0))) },
            });
            var rule = new TextBlock
            {
                Text = (german ? standard.RuleDe : standard.Rule) + " " + T("Clearance holes after ISO 273.", "Durchgangslöcher nach ISO 273."),
                Foreground = Brushes.Gray, Margin = new Thickness(12, 4), TextWrapping = TextWrapping.Wrap,
            };
            var panel = new DockPanel();
            DockPanel.SetDock(header, Dock.Top);
            DockPanel.SetDock(rule, Dock.Bottom);
            panel.Children.Add(header);
            panel.Children.Add(rule);
            panel.Children.Add(list);
            tabs.Items.Add(new TabItem { Header = german ? standard.German : standard.English, Content = panel });
            lists.Add((standard, list));
        }
        var startTab = Math.Max(0, lists.FindIndex(l => l.Standard.Key == _lastStandard));
        tabs.SelectedIndex = startTab;
        if (lists[startTab].Standard.Sizes.FirstOrDefault(s => s.Name == _lastSize) is { } lastSize) lists[startTab].List.SelectedItem = lastSize;

        ThreadSize? Selected() => tabs.SelectedIndex >= 0 ? lists[tabs.SelectedIndex].List.SelectedItem as ThreadSize : null;

        // ---------------------------------------------------------------- where and what to add
        var holes = ThreadActions.Holes(ctx.Selection);
        var atSelection = new RadioButton
        {
            GroupName = "where", IsEnabled = holes.Count > 0, IsChecked = holes.Count > 0,
            Content = T($"At the selected circles and points ({holes.Count})", $"An den ausgewählten Kreisen und Punkten ({holes.Count})"),
        };
        var atPoint = new RadioButton { GroupName = "where", IsChecked = holes.Count == 0, Content = T("At X, Y:", "Bei X, Y:") };
        NumericUpDown Number(double value, double minimum = double.MinValue) => new()
        {
            Value = (decimal)value, Minimum = (decimal)Math.Max(minimum, -1e9), Maximum = 1_000_000_000m,
            Increment = 1, FormatString = "0.####", Width = 110,
        };
        var x = Number(0);
        var y = Number(0);
        var o = _lastOptions;
        var centre = new CheckBox { Content = T("Centre point", "Mittelpunkt"), IsChecked = o.CentrePoint };
        var tapHole = new CheckBox { Content = T("Tapping hole", "Kernloch"), IsChecked = o.TappingHole };
        var outline = new CheckBox { Content = T("Thread (major Ø)", "Gewinde (Nenn-Ø)"), IsChecked = o.ThreadOutline };
        var clearance = new CheckBox { Content = T("Clearance hole", "Durchgangsloch"), IsChecked = o.ClearanceHole };
        var fit = new ComboBox
        {
            ItemsSource = new[] { T("fine", "fein"), T("medium", "mittel"), T("coarse", "grob") },
            SelectedIndex = (int)o.Fit, Width = 110,
        };
        var drill = new CheckBox { Content = T("Drilling for the tapping holes", "Bohren der Kernlöcher"), IsChecked = o.Drill };
        var operation = new ComboBox
        {
            ItemsSource = new[] { T("no thread operation", "keine Gewindebearbeitung"), T("Thread milling", "Gewindefräsen"), T("Tapping", "Gewindebohren") },
            SelectedIndex = (int)o.Operation, Width = 230,
        };
        var depth = Number(o.Depth, 0);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkGreen, MaxWidth = 250 };
        var ops = new ComboBox { Width = 230 };
        var set = new Button { Content = T("Set Values", "Werte setzen") };

        var add = new Button { Content = T("Add to Drawing", "In die Zeichnung einfügen"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        add.Click += (_, _) =>
        {
            if (Selected() is not { } size)
            {
                status.Text = T("Choose a thread in the table first.", "Zuerst ein Gewinde in der Tabelle wählen.");
                return;
            }
            var options = new ThreadOptions
            {
                CentrePoint = centre.IsChecked == true, TappingHole = tapHole.IsChecked == true, ThreadOutline = outline.IsChecked == true,
                ClearanceHole = clearance.IsChecked == true, Fit = (ClearanceFit)Math.Max(0, fit.SelectedIndex),
                Drill = drill.IsChecked == true, Operation = (ThreadOperation)Math.Max(0, operation.SelectedIndex),
                Depth = (double)(depth.Value ?? 0),
            };
            _lastOptions = options;
            var at = atSelection.IsChecked == true ? holes : [new Point2((double)(x.Value ?? 0), (double)(y.Value ?? 0))];
            List<Entity> created = [];
            ctx.Change(T($"Thread {size.Name}", $"Gewinde {size.Name}"), () => created = ThreadActions.Add(doc, size, at, options, german));
            ctx.Select(created);
            status.Text = T($"{size.Name}: {created.Count} object(s) added at {at.Count} hole(s).",
                $"{size.Name}: {created.Count} Objekt(e) an {at.Count} Loch/Löchern eingefügt.");
            RefreshOperations();
        };

        // ---------------------------------------------------------------- the values of an operation
        void RefreshOperations()
        {
            var list = ThreadActions.Operations(doc).ToList();
            ops.ItemsSource = list.Select(op => $"{op.Name} ({op.DisplayType})").ToList();
            ops.Tag = list;
            ops.SelectedIndex = list.Count > 0 ? 0 : -1;
            set.IsEnabled = list.Count > 0;
        }
        RefreshOperations();
        set.Click += (_, _) =>
        {
            if (Selected() is not { } size)
            {
                status.Text = T("Choose a thread in the table first.", "Zuerst ein Gewinde in der Tabelle wählen.");
                return;
            }
            if (ops.Tag is not List<MachineOp> list || ops.SelectedIndex < 0) return;
            var op = list[ops.SelectedIndex];
            ctx.Change(T($"Thread {size.Name} in {op.Name}", $"Gewinde {size.Name} in {op.Name}"), () => ThreadActions.SetThread(op, size, units));
            status.Text = T($"{op.Name}: values of {size.Name} set.", $"{op.Name}: Werte von {size.Name} gesetzt.");
        };

        var close = new Button { Content = T("Close", "Schließen"), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => window.Close();

        TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) };
        var xy = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(22, 0, 0, 0), Children = { x, y } };
        var clearanceRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { clearance, fit } };
        var depthRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { new TextBlock { Text = T("Depth:", "Tiefe:"), VerticalAlignment = VerticalAlignment.Center }, depth },
        };
        var right = new StackPanel
        {
            Width = 280, Spacing = 4, Margin = new Thickness(12, 0, 0, 0),
            Children =
            {
                new TextBlock { Text = T($"Values in {unitName} (the units of the drawing)", $"Werte in {unitName} (Einheiten der Zeichnung)"), Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap },
                Heading(T("Where", "Wo")), atSelection, atPoint, xy,
                Heading(T("Draw", "Zeichnen")), centre, tapHole, outline, clearanceRow,
                Heading(T("Operations", "Bearbeitungen")), drill, operation, depthRow,
                new Border { Height = 6 }, add,
                Heading(T("Values in an operation", "Werte in eine Bearbeitung")), ops, set,
                new Border { Height = 6 }, status,
            },
        };
        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        bottom.Children.Add(close);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(right, Dock.Right);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = right, Width = 300, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        DockPanel.SetDock(root.Children[^1], Dock.Right);
        root.Children.Add(tabs);
        window.Content = root;

        window.Closed += (_, _) =>
        {
            _lastStandard = lists[Math.Max(0, tabs.SelectedIndex)].Standard.Key;
            _lastSize = Selected()?.Name;
        };
#if BROWSER
        await window.ShowDialog(BamCam.App.Desktop.Current.Main!);
#else
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner })
            await window.ShowDialog(owner);
        else
            window.Show();
#endif
    }
}
