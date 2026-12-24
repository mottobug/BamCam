using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using BamCam.App.Controls;
using BamCam.App.Services;
using SkiaSharp;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>File ▸ Print and File ▸ Export ▸ PDF: the options on the left, the pages as they will come out on the right.</summary>
public sealed class PrintWindow : Window
{
    /// <summary>Demo mode: shows the window without waiting for it; the recording sets its fields and accepts it.</summary>
    public static Func<PrintWindow, Window, Task<bool>>? Demo { get; set; }

    /// <summary>The options of the window (for the demo mode).</summary>
    public PropertyGrid Fields { get; }

    private readonly PrintOptions _options;
    private readonly Func<PrintOptions, PrintJob> _prepare;
    private readonly PagePreview _page = new();
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(8, 4) };
    private readonly TextBlock _number = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 90, TextAlignment = TextAlignment.Center };
    private readonly Button _back = new() { Content = "◀" }, _next = new() { Content = "▶" };
    private readonly Button _ok;
    private readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private PrintJob? _job;
    private int _index;
    private bool _accepted;

    /// <param name="options">Changed by the window; use them when <see cref="ShowFor"/> returns true.</param>
    /// <param name="prepare">Lays the drawing out with the options.</param>
    public PrintWindow(bool export, PrintOptions options, Func<PrintOptions, PrintJob> prepare)
    {
        _options = options;
        _prepare = prepare;
        Title = export ? T("Export PDF") : T("Print");
        Width = 1040;
        Height = 700;
        MinWidth = 640;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var grid = Fields = new PropertyGrid { NameColumnWidth = 180, Width = 400, SelectedObject = options, Title = Title };
        grid.PropertyShown = (_, property) => options.Shows(property);
        grid.Refresh();
        grid.ValueChanged += (_, _) =>
        {
            _wait.Stop();
            _wait.Start();
        };
        _wait.Tick += (_, _) => Prepare();

        _ok = new Button { Content = export ? T("Export...") : T("Print"), IsDefault = true, MinWidth = 90 };
        _ok.Click += (_, _) =>
        {
            _accepted = true;
            Close();
        };
        var cancel = new Button { Content = T("Cancel"), IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();
        _back.Click += (_, _) => Show(_index - 1);
        _next.Click += (_, _) => Show(_index + 1);

        var buttons = new DockPanel { Margin = new Thickness(8) };
        var pages = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _back, _number, _next } };
        DockPanel.SetDock(pages, Dock.Left);
        buttons.Children.Add(pages);
        buttons.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { _ok, cancel } });

        var hint = new TextBlock
        {
            Text = T("The drawing is written as PDF true to scale; printing happens in your PDF viewer (use \"actual size\" there for 1:1)."),
            TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(8, 6),
        };
        var root = new DockPanel();
        DockPanel.SetDock(hint, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(grid, Dock.Left);
        DockPanel.SetDock(_info, Dock.Bottom);
        foreach (var c in new Control[] { hint, buttons, grid, _info, _page }) root.Children.Add(c);
        Content = root;
        Prepare();
        Closed += (_, _) =>
        {
            _wait.Stop();
            _job?.Dispose();
        };
    }

    private void Prepare()
    {
        _wait.Stop();
        PrintJob? job = null;
        string? error = null;
        try
        {
            job = _prepare(_options);
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        _job?.Dispose();
        _job = job;
        _ok.IsEnabled = job != null;
        if (job == null)
        {
            _info.Text = error;
            _info.Foreground = Brushes.DarkRed;
            _page.Set(null, 0);
            return;
        }
        var s = job.Layout.Scale;
        var lines = new List<string>
        {
            F("Scale {0}, {1} page(s)", s >= 1 ? string.Format(Culture, "{0:0.###}:1", s) : string.Format(Culture, "1:{0:0.###}", 1 / s), job.Pages),
        };
        lines.AddRange(Notes(job));
        _info.Text = string.Join("\n", lines);
        _info.Foreground = lines.Count > 1 ? Brushes.DarkRed : Brushes.Gray;
        Show(_index);
    }

    /// <summary>What was left out, for the preview and the message window.</summary>
    public static IEnumerable<string> Notes(PrintJob job)
    {
        if (job.TooManyPositions)
            yield return F("Automatic dimensions: more than {0} positions along an edge, so the positions were left out. Hide layers that need no dimensions.", Core.Cad.DrawingDimensions.MaxPositions);
        if (job.LostDimensions > 0)
            yield return F("{0} placed dimension(s) left out, as their object is gone (red in the drawing).", job.LostDimensions);
    }

    private void Show(int index)
    {
        if (_job == null) return;
        _index = Math.Clamp(index, 0, _job.Pages - 1);
        _back.IsEnabled = _index > 0;
        _next.IsEnabled = _index < _job.Pages - 1;
        _number.Text = F("Page {0} of {1}", _index + 1, _job.Pages);
        _page.Set(_job, _index);
    }

    /// <summary>The button that accepts the window (for the demo mode).</summary>
    public Button AcceptButton => _ok;

    /// <summary>Demo mode: a place of the page (0 to 1 from its left and top edge) enlarged; 1 = the whole page.</summary>
    public (double Factor, Point At) Look
    {
        get => _page.Look;
        set => _page.Look = value;
    }

    /// <summary>OK (for the demo mode).</summary>
    public void Accept()
    {
        _accepted = true;
        Close();
    }

    public async Task<bool> ShowFor(Window owner)
    {
        if (Demo is { } demo) return await demo(this, owner);
        await ShowDialog(owner);
        return _accepted;
    }

    /// <summary>One page, as large as it fits, drawn by the same code as the PDF.</summary>
    private sealed class PagePreview : Control
    {
        private PrintJob? _job;
        private int _index;
        private WriteableBitmap? _bitmap;

        private (double Factor, Point At) _look = (1, new Point(0.5, 0.5));

        public PagePreview() => ClipToBounds = true;

        public (double Factor, Point At) Look
        {
            get => _look;
            set
            {
                _look = value;
                InvalidateVisual();
            }
        }

        public void Set(PrintJob? job, int index)
        {
            (_job, _index) = (job, index);
            _bitmap?.Dispose();
            _bitmap = null;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(new SolidColorBrush(Color.FromRgb(150, 150, 150)), new Rect(Bounds.Size));
            if (_job is not { } job || Bounds.Width < 40 || Bounds.Height < 40) return;
            var (pw, ph) = (job.Layout.PaperWidth, job.Layout.PaperHeight);
            var fit = Math.Min((Bounds.Width - 24) / pw, (Bounds.Height - 24) / ph) * _look.Factor;
            var size = new Size(pw * fit, ph * fit);
            // In the pixels of the screen, so that the thin lines stay sharp on a scaled display.
            var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            var pixels = new PixelSize(Math.Max(1, (int)(size.Width * scaling)), Math.Max(1, (int)(size.Height * scaling)));
            if (_bitmap == null || _bitmap.PixelSize != pixels)
            {
                _bitmap?.Dispose();
                _bitmap = new WriteableBitmap(pixels, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
                using var buffer = _bitmap.Lock();
                using var surface = SKSurface.Create(new SKImageInfo(pixels.Width, pixels.Height, SKColorType.Bgra8888, SKAlphaType.Premul), buffer.Address, buffer.RowBytes);
                surface.Canvas.Clear(SKColors.White);
                surface.Canvas.Scale((float)(pixels.Width / pw));
                job.DrawPage(surface.Canvas, _index);
                surface.Canvas.Flush();
            }
            var at = new Rect(new Point(Bounds.Width / 2 - size.Width * _look.At.X, Bounds.Height / 2 - size.Height * _look.At.Y), size);
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), at.Translate(new Vector(4, 4)));
            context.DrawImage(_bitmap, new Rect(0, 0, pixels.Width, pixels.Height), at);
        }
    }
}
