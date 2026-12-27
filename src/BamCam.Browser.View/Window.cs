using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace BamCam.App;

/// <summary>
/// The window of the browser version: a control on the page (<see cref="Desktop"/>) with the members of Avalonia's Window
/// that BamCam uses. Being in the namespace BamCam.App, the sources of the desktop program find this one.
/// </summary>
public class Window : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<Window, string?>(nameof(Title));

    private readonly List<Window> _owned = [];
    private TaskCompletionSource<object?>? _dialog;
    private bool _closed;

    public Window()
    {
        Focusable = true;
        FocusAdorner = null;
        // As the style for Window in Classic.axaml.
        FontSize = 12;
        Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xF0, 0xF0, 0xF0));
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
    }

    protected override Type StyleKeyOverride => typeof(ContentControl);

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public WindowIcon? Icon { get; set; }
    public SizeToContent SizeToContent { get; set; }
    public bool CanResize { get; set; } = true;
    public bool ShowInTaskbar { get; set; } = true;
    public bool ShowActivated { get; set; } = true;
    public bool Topmost { get; set; }
    public WindowStartupLocation WindowStartupLocation { get; set; }
    public WindowState WindowState { get; set; }
    public Window? Owner { get; private set; }
    public IReadOnlyList<Window> OwnedWindows => _owned;

    /// <summary>The place on the page; before the window is shown the one it opens at.</summary>
    public PixelPoint Position
    {
        get => Frame is { } f ? f.Place : _position ?? default;
        set
        {
            _position = value;
            if (Frame is { } f) f.Place = value;
        }
    }

    private PixelPoint? _position;

    /// <summary>The place given before the window was shown.</summary>
    internal PixelPoint? StartPlace => _position;

    internal WindowFrame? Frame { get; set; }
    internal bool IsModal => _dialog != null;

    public BrowserFiles StorageProvider => BrowserFiles.Instance;
    public IClipboard? Clipboard => Avalonia.Controls.TopLevel.GetTopLevel(Desktop.Current)?.Clipboard;
    public IFocusManager? FocusManager => Avalonia.Controls.TopLevel.GetTopLevel(Desktop.Current)?.FocusManager;
    public double RenderScaling => Avalonia.Controls.TopLevel.GetTopLevel(Desktop.Current)?.RenderScaling ?? 1;
    /// <summary>What lies behind the page is not known to it.</summary>
    public IReadOnlyList<WindowTransparencyLevel> TransparencyLevelHint { get; set; } = [];
    public WindowTransparencyLevel ActualTransparencyLevel => WindowTransparencyLevel.None;
    public Size ClientSize => Bounds.Size;
    public Screens Screens { get; } = new();

    public event EventHandler? Opened;
    public event EventHandler? Closed;
    public event EventHandler? Activated;
    public event EventHandler? Deactivated;
    public event EventHandler<WindowClosingEventArgs>? Closing;

    public void Show() => Show(null);

    public void Show(Window? owner)
    {
        Owner = owner;
        owner?._owned.Add(this);
        Desktop.Current.Open(this);
        Dispatcher.UIThread.Post(() => Opened?.Invoke(this, EventArgs.Empty), DispatcherPriority.Loaded);
    }

    public Task ShowDialog(Window owner) => ShowDialog<object?>(owner);

    public async Task<TResult> ShowDialog<TResult>(Window owner)
    {
        _dialog = new TaskCompletionSource<object?>();
        Show(owner);
        return await _dialog.Task is TResult result ? result : default!;
    }

    public void Close() => Close(null);

    public void Close(object? result) => TryClose(result, WindowCloseReason.WindowClosing);

    /// <summary>False when the window did not want to close.</summary>
    internal bool TryClose(object? result, WindowCloseReason reason)
    {
        if (_closed) return true;
        var e = new WindowClosingEventArgs(reason);
        Closing?.Invoke(this, e);
        if (e.Cancel) return false;
        foreach (var w in _owned.ToList())
            if (!w.TryClose(null, WindowCloseReason.OwnerWindowClosing)) return false;
        _closed = true;
        _position = Position;
        Desktop.Current.Remove(this);
        Owner?._owned.Remove(this);
        Closed?.Invoke(this, EventArgs.Empty);
        _dialog?.TrySetResult(result);
        if (Desktop.Current.Main == this) BrowserFiles.Instance.Leave();
        return true;
    }

    public void Activate() => Desktop.Current.Activate(this);

    internal void RaiseActivated(bool active) => (active ? Activated : Deactivated)?.Invoke(this, EventArgs.Empty);
}

public sealed class WindowClosingEventArgs(WindowCloseReason reason) : EventArgs
{
    public WindowCloseReason CloseReason { get; } = reason;
    public bool Cancel { get; set; }
}

/// <summary>The page as the only screen.</summary>
public sealed class Screens
{
    public Screen? Primary => Desktop.Current.Bounds.Width > 0 ? new Screen(new PixelRect(PixelSize.FromSize(Desktop.Current.Bounds.Size, 1))) : null;
    public Screen? ScreenFromWindow(Window window) => Primary;
}

public sealed record Screen(PixelRect WorkingArea)
{
    public double Scaling => 1;
}

/// <summary>Finds the window a control is in, also from a menu or a drop-down list opened there.</summary>
public static class TopLevel
{
    public static Window? GetTopLevel(Visual? visual) => visual == null ? null
        : visual.FindAncestorOfType<Window>(includeSelf: true)
          ?? (visual as ILogical)?.GetSelfAndLogicalAncestors().OfType<Window>().FirstOrDefault()
          ?? Desktop.Current.Main;
}
