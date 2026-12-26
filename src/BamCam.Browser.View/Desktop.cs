using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace BamCam.App;

/// <summary>
/// The page of the browser version: the main window fills it, the others lie on it in frames that can be moved and
/// resized. A dialog blocks everything below it.
/// </summary>
public sealed class Desktop : Panel
{
    public static Desktop Current { get; } = new();

    private readonly List<Window> _windows = [];
    private Window? _active;

    private Desktop()
    {
        Background = Brushes.WhiteSmoke;
        AttachedToVisualTree += (_, _) =>
        {
            // Nothing has the focus (at the start, or after a window has closed): keys belong to the active window.
            if (this.GetVisualRoot() is Avalonia.Controls.TopLevel root) root.AddHandler(KeyDownEvent, OnRootKey, RoutingStrategies.Tunnel);
        };
        // Buttons marked as Cancel and Default listen at the root of the page: those of every open window would answer.
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Bubble);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<WindowFrame>(includeSelf: true)?.Window is { } framed) Activate(framed, focus: false);
            else if (Main is { } main && (e.Source as Visual)?.FindAncestorOfType<Window>(includeSelf: true) == main) Activate(main, focus: false);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        SizeChanged += (_, _) =>
        {
            foreach (var w in _windows) w.Frame?.KeepInside();
        };
    }

    public Window? Main { get; private set; }

    internal void Open(Window window)
    {
        _windows.Add(window);
        if (Main == null)
        {
            Main = window;
            (window.Width, window.Height, window.MinWidth, window.MinHeight) = (double.NaN, double.NaN, 0, 0);
            Children.Add(window);
            window.PropertyChanged += (_, e) =>
            {
                if (e.Property == Window.TitleProperty) BrowserHost.Current.SetTitle(window.Title ?? "BamCam");
            };
            BrowserHost.Current.SetTitle(window.Title ?? "BamCam");
        }
        else
        {
            if (window.IsModal) Children.Add(new Border { Background = new SolidColorBrush(Colors.Black, 0.15), Tag = window });
            Children.Add(new WindowFrame(window));
        }
        if (window.ShowActivated) Dispatcher.UIThread.Post(() => Activate(window), DispatcherPriority.Loaded);
    }

    internal void Remove(Window window)
    {
        _windows.Remove(window);
        foreach (var blocker in Children.Where(c => c is Border { Tag: Window w } && w == window).ToList()) Children.Remove(blocker);
        if (window.Frame is { } frame) Children.Remove(frame);
        else Children.Remove(window);
        if (_active != window) return;
        _active = null;
        if ((_windows.LastOrDefault(w => w.IsModal) ?? window.Owner ?? Main) is { } next && _windows.Contains(next)) Activate(next);
    }

    internal void Activate(Window window, bool focus = true)
    {
        if (!_windows.Contains(window)) return;
        // Not past a dialog that is open.
        if (_windows.LastOrDefault(w => w.IsModal) is { } modal && modal != window && !OwnedBy(window, modal)) window = modal;
        if (window.Frame is { } frame && !window.IsModal && Children[^1] != frame && !_windows.Any(w => w.IsModal))
        {
            // To the front, without taking it out of the page (that would close its drop-down lists).
            Children.Move(Children.IndexOf(frame), Children.Count - 1);
        }
        if (_active != window)
        {
            var before = _active;
            _active = window;
            before?.RaiseActivated(false);
            window.RaiseActivated(true);
            foreach (var w in _windows) w.Frame?.ShowActive(w == window);
        }
        if (focus && !window.IsKeyboardFocusWithin) window.Focus();
    }

    private static bool OwnedBy(Window window, Window owner)
    {
        for (var w = window.Owner; w != null; w = w.Owner)
            if (w == owner) return true;
        return false;
    }

    private void OnRootKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is not Avalonia.Controls.TopLevel || _active is not { } window) return;
        window.Focus();
        var again = new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = e.Key, KeyModifiers = e.KeyModifiers, PhysicalKey = e.PhysicalKey, KeySymbol = e.KeySymbol, Source = window };
        window.RaiseEvent(again);
        e.Handled = true;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key is not (Key.Enter or Key.Escape) || _active is not { } window) return;
        var button = window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && (e.Key == Key.Enter ? b.IsDefault : b.IsCancel));
        // Handled also without such a button: that of another window must not answer.
        e.Handled = true;
        if (button == null) return;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}

/// <summary>Title bar and border of a window on the page.</summary>
internal sealed class WindowFrame : Border
{
    private static readonly IBrush ActiveTitle = new SolidColorBrush(Color.FromRgb(214, 227, 243)), InactiveTitle = new SolidColorBrush(Color.FromRgb(236, 236, 236));
    private readonly Border _bar;
    private Point _start;
    private Thickness _startMargin;
    private Size _startSize;
    private bool _placed;

    public WindowFrame(Window window)
    {
        Window = window;
        window.Frame = this;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Background = Brushes.White;
        BorderBrush = Brushes.Gray;
        BorderThickness = new Thickness(1);
        BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 3, Blur = 14, Color = Color.FromArgb(90, 0, 0, 0) });
        // A window without a given size is as large as its content, at most the page.
        if (window.SizeToContent is SizeToContent.Height or SizeToContent.WidthAndHeight) window.Height = double.NaN;
        if (window.SizeToContent is SizeToContent.Width or SizeToContent.WidthAndHeight) window.Width = double.NaN;

        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        title.Bind(TextBlock.TextProperty, window.GetObservable(Window.TitleProperty));
        var close = new Button { Content = "✕", Focusable = false, Background = Brushes.Transparent, BorderThickness = default, Padding = new Thickness(9, 3), VerticalAlignment = VerticalAlignment.Stretch };
        close.Click += (_, _) => window.Close();
        DockPanel.SetDock(close, Dock.Right);
        _bar = new Border { Height = 28, Background = ActiveTitle, Child = new DockPanel { Children = { close, title } } };
        _bar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_bar).Properties.IsLeftButtonPressed) return;
            (_start, _startMargin) = (e.GetPosition(Desktop.Current), Margin);
            e.Pointer.Capture(_bar);
        };
        _bar.PointerMoved += (_, e) =>
        {
            if (e.Pointer.Captured != _bar) return;
            var d = e.GetPosition(Desktop.Current) - _start;
            Margin = new Thickness(_startMargin.Left + d.X, _startMargin.Top + d.Y, 0, 0);
            KeepInside();
        };
        _bar.PointerReleased += (_, e) => e.Pointer.Capture(null);
        DockPanel.SetDock(_bar, Dock.Top);

        var content = new Panel { Children = { window } };
        if (window.CanResize) content.Children.Add(Grip());
        Child = new DockPanel { Children = { _bar, content } };
        LayoutUpdated += FirstPlace;
    }

    public Window Window { get; }

    public PixelPoint Place
    {
        get => new((int)Margin.Left, (int)Margin.Top);
        set
        {
            Margin = new Thickness(value.X, value.Y, 0, 0);
            KeepInside();
        }
    }

    public void ShowActive(bool active) => _bar.Background = active ? ActiveTitle : InactiveTitle;

    private Control Grip()
    {
        var grip = new Border
        {
            Width = 16, Height = 16, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.BottomRightCorner),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Child = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M14,4 L4,14 M14,9 L9,14"), Stroke = Brushes.Gray, StrokeThickness = 1 },
        };
        grip.PointerPressed += (_, e) =>
        {
            (_start, _startSize) = (e.GetPosition(Desktop.Current), Window.Bounds.Size);
            e.Pointer.Capture(grip);
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (e.Pointer.Captured != grip) return;
            var d = e.GetPosition(Desktop.Current) - _start;
            var page = Desktop.Current.Bounds.Size;
            Window.Width = Math.Clamp(_startSize.Width + d.X, Math.Max(Window.MinWidth, 160), Math.Max(160, page.Width - Margin.Left - 2));
            Window.Height = Math.Clamp(_startSize.Height + d.Y, Math.Max(Window.MinHeight, 80), Math.Max(80, page.Height - Margin.Top - 30));
        };
        grip.PointerReleased += (_, e) => e.Pointer.Capture(null);
        return grip;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Not larger than the page, however large the window wants to be.
        var page = Desktop.Current.Bounds.Size;
        if (page.Width > 0)
        {
            Window.MinWidth = Math.Min(Window.MinWidth, page.Width - 4);
            Window.MinHeight = Math.Min(Window.MinHeight, Math.Max(0, page.Height - 34));
            Window.MaxWidth = Math.Max(100, page.Width - 4);
            Window.MaxHeight = Math.Max(60, page.Height - 34);
        }
        return base.MeasureOverride(new Size(double.PositiveInfinity, double.PositiveInfinity));
    }

    /// <summary>When the size is known: in the middle of the owner, or where the window wants to be.</summary>
    private void FirstPlace(object? sender, EventArgs e)
    {
        if (_placed || Bounds.Width <= 0) return;
        _placed = true;
        LayoutUpdated -= FirstPlace;
        var page = Desktop.Current.Bounds.Size;
        if (Window.WindowStartupLocation == WindowStartupLocation.Manual && Window.StartPlace is { } start) Place = start;
        else if (Window.Owner?.Frame is { } owner)
            Place = new PixelPoint((int)(owner.Margin.Left + (owner.Bounds.Width - Bounds.Width) / 2), (int)(owner.Margin.Top + (owner.Bounds.Height - Bounds.Height) / 2));
        else Place = new PixelPoint((int)((page.Width - Bounds.Width) / 2), (int)((page.Height - Bounds.Height) / 2));
    }

    /// <summary>The title bar stays where it can be reached.</summary>
    public void KeepInside()
    {
        var page = Desktop.Current.Bounds.Size;
        if (page.Width <= 0) return;
        var x = Math.Clamp(Margin.Left, Math.Min(0, 80 - Bounds.Width), Math.Max(0, page.Width - 80));
        var y = Math.Clamp(Margin.Top, 0, Math.Max(0, page.Height - 30));
        if (x != Margin.Left || y != Margin.Top) Margin = new Thickness(x, y, 0, 0);
    }
}
