using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BamCam.App.Drawing;
using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.Core.Model;
using BamCam.Core.Post;
using BamCam.IO.Cb;
using BamCam.IO.Dxf;
using BamCam.IO.Svg;
using static BamCam.Core.Localization.Tr;

namespace BamCam.Browser;

/// <summary>
/// Prototype of BamCam in the browser: open a drawing, look at it, generate toolpaths and G-code and download both.
/// Files are read and written as streams only; there are no folders, windows or other programs.
/// </summary>
public sealed class BrowserView : UserControl
{
    private readonly DrawingView _view = new();
    private readonly DocumentSession _session;
    private readonly StackPanel _operations = new() { Margin = new Thickness(6), Spacing = 2 };
    private readonly TextBox _log = new() { IsReadOnly = true, AcceptsReturn = true, FontSize = 12, BorderThickness = default };
    private readonly TextBox _gcode = new() { IsReadOnly = true, AcceptsReturn = true, FontSize = 12, BorderThickness = default };
    private readonly TextBlock _status = new() { Margin = new Thickness(6, 3) };
    private readonly TextBlock _cursor = new() { Margin = new Thickness(6, 3), HorizontalAlignment = HorizontalAlignment.Right };
    private readonly ComboBox _posts = new() { MinWidth = 150 };
    private readonly WrapPanel _tools = new() { Margin = new Thickness(4) };
    private readonly List<PostProcessorDefinition> _definitions = PostProcessorDefinition.BuiltIn().ToList();
    private bool _busy;

    public BrowserView()
    {
        var meshes = new CbMeshStore();
        _session = new DocumentSession(CadDocument.CreateNew())
        {
            Snapshot = doc => CbWriter.ToSnapshot(doc, meshes),
            Restore = text => CbReader.FromSnapshot(text, meshes),
            HistoryCleared = meshes.Clear,
        };
        _view.Session = _session;
        _session.Message += (_, m) => Log(m);
        _view.Message += (_, m) => Log(m);
        _view.PromptChanged += (_, text) => _status.Text = text ?? T("Ready");
        _view.CursorMoved += (_, p) => _cursor.Text = $"X {p.X:0.###}  Y {p.Y:0.###}";
        _session.Changed += (_, _) => ShowOperations();
        _session.DocumentReplaced += (_, _) => ShowOperations();

        _posts.ItemsSource = _definitions.Select(p => p.Name).ToList();
        _posts.SelectedIndex = Math.Max(0, _definitions.FindIndex(p => p.Name == CamLibraries.DefaultPostProcessor));
        _status.Text = T("Ready");
        BuildTools();
        Content = Build();
        ShowOperations();
        AttachedToVisualTree += OnStarted;
    }

    private bool _started;

    private async void OnStarted(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_started) return;
        _started = true;
        try
        {
            // The first picture is shown before anything is calculated.
            await Task.Delay(300);
            if (BrowserApp.Option("open") is { } name && Examples().FirstOrDefault(x => x == name) is { } example) OpenExample(example);
            if (BrowserApp.Has("generate")) await Generate();
            if (BrowserApp.Has("print")) Console.WriteLine(Post().Text);
            if (BrowserApp.Has("benchmark")) await Benchmark();
        }
        catch (Exception ex) { Report(ex); }
    }

    private Control Build()
    {
        var right = new DockPanel();
        var head = new TextBlock { Text = "G-code", FontWeight = FontWeight.Bold, Margin = new Thickness(6, 3) };
        DockPanel.SetDock(head, Dock.Top);
        right.Children.Add(head);
        right.Children.Add(_gcode);

        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("230,4,*,4,260") };
        Put(new ScrollViewer { Content = _operations }, 0);
        Put(new GridSplitter(), 1);
        Put(_view, 2);
        Put(new GridSplitter(), 3);
        Put(right, 4);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,4,110,Auto"), Background = Brushes.WhiteSmoke };
        Row(_tools, 0);
        Row(middle, 1);
        Row(new GridSplitter { ResizeDirection = GridResizeDirection.Rows }, 2);
        Row(_log, 3);
        Row(new Panel { Children = { _status, _cursor } }, 4);
        return root;

        void Put(Control c, int column) { Grid.SetColumn(c, column); middle.Children.Add(c); }
        void Row(Control c, int row) { Grid.SetRow(c, row); root.Children.Add(c); }
    }

    private void BuildTools()
    {
        var examples = new Button { Content = T("Open Example"), Margin = new Thickness(2) };
        var menu = new MenuFlyout();
        foreach (var name in Examples())
        {
            var item = new MenuItem { Header = Path.GetFileNameWithoutExtension(name) };
            item.Click += (_, _) => Guard(() => OpenExample(name));
            menu.Items.Add(item);
        }
        examples.Flyout = menu;

        Add(T("New"), () => Replace(CadDocument.CreateNew()));
        AddAsync(T("Open"), OpenFile);
        _tools.Children.Add(examples);
        AddAsync(T("Save"), SaveDrawing);
        Add(T("Undo"), _session.Undo);
        Add(T("Redo"), _session.Redo);
        Add(T("Line"), () => _view.SetTool(new PolylineTool()));
        Add(T("Circle"), () => _view.SetTool(new CircleTool()));
        Add(T("Rectangle"), () => _view.SetTool(new RectangleTool()));
        Add("XY", () => _view.SetStandardView("XY"));
        Add("ISO", () => _view.SetStandardView("ISO"));
        Add(T("Zoom to fit"), _view.ZoomToFit);
        AddAsync(T("Generate Toolpaths"), Generate);
        _tools.Children.Add(_posts);
        AddAsync(T("Produce G-code"), ProduceGCode);

        void Add(string text, Action action) => AddAsync(text, () => { action(); return Task.CompletedTask; });
        void AddAsync(string text, Func<Task> action)
        {
            var button = new Button { Content = text, Margin = new Thickness(2) };
            button.Click += async (_, _) => await Guarded(action);
            _tools.Children.Add(button);
        }
    }

    private void Guard(Action action) => _ = Guarded(() => { action(); return Task.CompletedTask; });

    private async Task Guarded(Func<Task> action)
    {
        if (_busy) return;
        try { await action(); }
        catch (Exception ex) { Report(ex); }
    }

    private void Report(Exception ex)
    {
        Console.WriteLine(ex);
        Log(F("Error: {0}", ex.Message));
    }

    private void Log(string text)
    {
        _log.Text = string.IsNullOrEmpty(_log.Text) ? text : _log.Text + "\n" + text;
        _log.CaretIndex = _log.Text.Length;
        Console.WriteLine(text);
    }

    // ---- Files -------------------------------------------------------------------------------------------------

    private static IEnumerable<string> Examples() => typeof(BrowserView).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith("examples/", StringComparison.Ordinal)).Select(n => n["examples/".Length..]).Order();

    private void OpenExample(string name)
    {
        using var stream = typeof(BrowserView).Assembly.GetManifestResourceStream("examples/" + name)!;
        Load(name, stream);
    }

    private async Task OpenFile()
    {
        var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            FileTypeFilter = [new FilePickerFileType(T("Drawings")) { Patterns = ["*.cb", "*.dxf", "*.svg"] }, FilePickerFileTypes.All],
        });
        if (files.Count == 0) return;
        // The streams of the browser can only be read asynchronously.
        using var buffer = new MemoryStream();
        await using (var stream = await files[0].OpenReadAsync()) await stream.CopyToAsync(buffer);
        buffer.Position = 0;
        Load(files[0].Name, buffer);
    }

    private void Load(string name, Stream stream)
    {
        var watch = Stopwatch.StartNew();
        CadDocument doc;
        List<string> warnings = [];
        switch (Path.GetExtension(name).ToLowerInvariant())
        {
            case ".dxf":
                var dxf = new DxfReader();
                doc = dxf.Read(new StreamReader(stream).ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray());
                warnings = dxf.Warnings;
                break;
            case ".svg":
                var svg = new SvgReader();
                doc = svg.Read(new StreamReader(stream).ReadToEnd(), Path.GetFileNameWithoutExtension(name));
                warnings = svg.Warnings;
                break;
            case ".cb":
                doc = CbReader.Load(stream);
                break;
            default:
                Log(F("Error: {0}", name));
                return;
        }
        doc.Name = Path.GetFileNameWithoutExtension(name);
        foreach (var w in warnings) Log(F("Warning: {0}", w));
        Replace(doc);
        Log($"{name}: {doc.AllEntities().Count()} / {watch.ElapsedMilliseconds} ms");
    }

    private void Replace(CadDocument doc)
    {
        _gcode.Text = "";
        _session.Replace(doc);
        // The post processor of the drawing, when it is one of those built in.
        var own = _definitions.FindIndex(p => p.Name == doc.Machining.PostProcessor);
        if (own >= 0) _posts.SelectedIndex = own;
        Dispatcher.UIThread.Post(_view.ZoomToFit, DispatcherPriority.Background);
    }

    private async Task SaveDrawing()
    {
        using var buffer = new MemoryStream();
        CbWriter.Save(_session.Document, buffer);
        await Download(FileName(".cb"), buffer.ToArray());
    }

    private string FileName(string extension) =>
        (string.IsNullOrWhiteSpace(_session.Document.Name) ? "drawing" : _session.Document.Name) + extension;

    private async Task Download(string name, byte[] data)
    {
        var file = await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = name });
        if (file == null) return;
        await using var stream = await file.OpenWriteAsync();
        await stream.WriteAsync(data);
        Log(F("Saved: {0}", file.Name));
    }

    // ---- Machining ---------------------------------------------------------------------------------------------

    private void ShowOperations()
    {
        _operations.Children.Clear();
        foreach (var part in _session.Document.Parts)
        {
            _operations.Children.Add(new TextBlock { Text = part.Name, FontWeight = FontWeight.Bold, Opacity = part.Enabled ? 1 : 0.5 });
            foreach (var op in part.Operations)
            {
                var box = new CheckBox { Content = op.Name, IsChecked = op.Enabled, Margin = new Thickness(10, 0, 0, 0) };
                box.Click += (_, _) => _session.Execute(op.Name, () => op.Enabled = box.IsChecked == true);
                _operations.Children.Add(box);
            }
        }
    }

    private async Task Generate()
    {
        _busy = true;
        _tools.IsEnabled = false;
        try
        {
            var total = Stopwatch.StartNew();
            var doc = _session.Document;
            foreach (var part in doc.Parts.Where(p => p.Enabled))
                foreach (var op in part.Operations.Where(o => o.Enabled))
                {
                    _status.Text = F("Generating toolpaths: {0} ({1}/{2})…", op.Name, part.Operations.IndexOf(op) + 1, part.Operations.Count);
                    // Without threads the calculation holds up the page: let it draw between two operations.
                    await Task.Delay(20);
                    LibraryFiles.ApplyStyle(doc, op);
                    var watch = Stopwatch.StartNew();
                    var path = await Task.Run(() => ToolpathGenerator.Generate(doc, op));
                    _session.SetToolpath(op, path);
                    foreach (var w in path.Warnings) Log(F("Warning: {0}", w));
                    Log($"{op.Name}: {path.Moves.Count} / {watch.ElapsedMilliseconds} ms");
                }
            foreach (var part in doc.Parts) NestingLayout.Update(doc, part, _session.Toolpaths);
            Log(F("Toolpaths generated in {0} ms.", total.ElapsedMilliseconds));
            _view.Invalidate();
        }
        finally
        {
            _status.Text = T("Ready");
            _tools.IsEnabled = true;
            _busy = false;
        }
    }

    private PostResult Post()
    {
        var result = GCodePoster.Post(_session.Document, _session.Toolpaths, _definitions[_posts.SelectedIndex]);
        foreach (var w in result.Warnings.Distinct()) Log(F("Post: {0}", w));
        return result;
    }

    private async Task ProduceGCode()
    {
        var result = Post();
        // A text box is slow with many thousand lines: the beginning is enough to look at, the file has all of it.
        _gcode.Text = result.Text.Length > 20000 ? result.Text[..20000] + "\n..." : result.Text;
        await Download(FileName(".nc"), System.Text.Encoding.UTF8.GetBytes(result.Text));
    }

    /// <summary>Generates the examples one after the other and writes one line of times for each to the console.</summary>
    private async Task Benchmark()
    {
        Console.WriteLine($"BENCH processors={Environment.ProcessorCount} threads={(OperatingSystem.IsBrowser() ? "browser" : "desktop")}");
        foreach (var name in Examples())
        {
            var watch = Stopwatch.StartNew();
            OpenExample(name);
            var load = watch.ElapsedMilliseconds;
            watch.Restart();
            await Generate();
            var generate = watch.ElapsedMilliseconds;
            watch.Restart();
            var text = Post().Text;
            // Without comments (date and time) the program must be the same everywhere.
            var code = string.Join("\n", text.Split('\n').Where(l => !l.TrimStart().StartsWith('(')));
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(code)))[..12];
            Console.WriteLine($"BENCH {name}|load {load}|generate {generate}|post {watch.ElapsedMilliseconds}|chars {text.Length}|{hash}");
        }
        Console.WriteLine("BENCH done");
    }
}
