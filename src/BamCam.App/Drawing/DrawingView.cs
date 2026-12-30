using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BamCam.App.Services;
using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.App.Drawing;

/// <summary>
/// The main drawing window: renders entities, grid, axes, stock and toolpaths, and routes
/// mouse/keyboard input to navigation and the active <see cref="ViewTool"/>.
/// </summary>
public sealed partial class DrawingView : Control, IToolHost
{
    private DocumentSession? _session;
    private ViewTool _tool = new SelectTool();
    private readonly ViewTransform _view = new();
    private bool _initialFitDone;

    private enum DragMode { None, Pan, Rotate }
    private DragMode _drag;
    private Point _dragStart;
    private Point _dragLast;
    private bool _dragMoved;
    private double _rotYaw0, _rotPitch0;
    /// <summary>Button whose release ends the drag (other buttons may be released meanwhile).</summary>
    private MouseButton _dragButton;
    /// <summary>The right button helped to rotate: its release must not open the context menu.</summary>
    private bool _rightUsedForRotation;

    private Point _cursorScreen;
    private SnapPoint? _snapMarker;

    public DrawingView()
    {
        Focusable = true;
        ClipToBounds = true;
        // The initial selection tool must be attached too, or the first click has no host.
        _tool.Attach(this);
    }

    public ViewSettings Settings { get; } = new();

    public DocumentSession? Session
    {
        get => _session;
        set
        {
            if (_session != null)
            {
                _session.Changed -= OnSessionChanged;
                _session.SelectionChanged -= OnSessionChanged;
                _session.ToolpathsChanged -= OnSessionChanged;
                _session.ToolpathsChanged -= OnToolpathsChanged;
                _session.InspectedChanged -= OnSessionChanged;
                _session.DocumentReplaced -= OnDocumentReplaced;
            }
            _session = value;
            _turnedStock = [];
            if (_session != null)
            {
                _session.Changed += OnSessionChanged;
                _session.SelectionChanged += OnSessionChanged;
                _session.ToolpathsChanged += OnSessionChanged;
                _session.ToolpathsChanged += OnToolpathsChanged;
                _session.InspectedChanged += OnSessionChanged;
                _session.DocumentReplaced += OnDocumentReplaced;
            }
            _initialFitDone = false;
            InvalidateVisual();
        }
    }

    DocumentSession IToolHost.Session => _session ?? throw new InvalidOperationException("No session");
    public ViewTransform View => _view;

    public ViewTool Tool => _tool;

    /// <summary>Raised with the (snapped) world coordinate under the cursor.</summary>
    public event EventHandler<Point2>? CursorMoved;

    /// <summary>Raised when the active tool changes its prompt text.</summary>
    public event EventHandler<string?>? PromptChanged;

    /// <summary>Raised when an object is double-clicked with the selection tool.</summary>
    public event EventHandler<Entity>? EntityDoubleClicked;

    /// <summary>Raised on right-click without drag, so the window can show a context menu.</summary>
    public event EventHandler<Point>? ContextMenuRequested;

    /// <summary>Raised after the active tool changed (the toolbar shows it).</summary>
    public event EventHandler? ToolChanged;

    public void SetTool(ViewTool? tool)
    {
        _tool.OnDetached();
        _tool = tool ?? new SelectTool();
        _toolPrompt = null;
        _tool.Attach(this);
        // The hint about the side view follows the new tool (shown for a drawing tool, gone for selecting).
        EdgeOnBlocksTool();
        // Typed values and keys of the tool must reach it, also when it was started from the tree or a menu.
        if (tool != null) Focus();
        // Cursor and point square follow the new tool at once, not only at the next mouse move.
        UpdateHoverCursor(_cursorScreen);
        _pointCursor = IsPointerOver ? PointCursorAt(_cursorScreen) : null;
        InvalidateVisual();
        ToolChanged?.Invoke(this, EventArgs.Empty);
    }

    public void EndTool() => SetTool(null);

    /// <summary>Raised when a tool has a message for the message window.</summary>
    public event EventHandler<string>? Message;

    public void Log(string text) => Message?.Invoke(this, text);

    public void SetPrompt(string? text)
    {
        _toolPrompt = text;
        PromptChanged?.Invoke(this, _edgeOnHint ? EdgeOnHint : text);
    }

    /// <summary>The last prompt of the tool (shown again when the hint about the side view goes).</summary>
    private string? _toolPrompt;

    /// <summary>The hint that drawing needs a view onto the XY plane is shown instead of the prompt of the tool.</summary>
    private bool _edgeOnHint;

    private static string EdgeOnHint => BamCam.Core.Localization.Tr.T("To draw, switch to a view onto the XY plane, e.g. the top view (XY).");

    /// <summary>
    /// The tool takes points here: a drawing tool, and the XY plane it draws in is not seen edge-on (in XZ or YZ every
    /// point would fall onto one axis).
    /// </summary>
    private bool PicksPointsHere => _tool.PicksPoints && !_view.SeesXYEdgeOn;

    /// <summary>
    /// The point the cross cursor of a point-taking tool marks: the snapped point in the XY plane; where that plane is
    /// seen edge-on, for a tool that picks in space (measuring) the point under the cursor it would take, which can lie
    /// above or below the XY plane (issue 61), and none for the drawing tools.
    /// </summary>
    private Point3? PointCursorAt(Point pos, Point2? snapped = null)
    {
        if (!_tool.PicksPoints) return null;
        if (!_view.SeesXYEdgeOn) return (snapped ?? Snap(_view.ToWorld(pos), pos)).ToPoint3();
        return _tool.PicksInSpace ? _tool.SpaceCursor(pos) ?? _view.OnViewPlane(pos) : null;
    }

    /// <summary>
    /// A drawing tool in a view that sees the XY plane edge-on: the status bar says so (instead of the prompt of the
    /// tool) and clicks are ignored. True while that is so.
    /// </summary>
    private bool EdgeOnBlocksTool()
    {
        var blocked = _tool.PicksPoints && !_tool.PicksInSpace && _view.SeesXYEdgeOn;
        if (blocked != _edgeOnHint)
        {
            _edgeOnHint = blocked;
            PromptChanged?.Invoke(this, blocked ? EdgeOnHint : _toolPrompt);
        }
        return blocked;
    }

    public void Invalidate() => InvalidateVisual();

    private void OnSessionChanged(object? sender, EventArgs e) => InvalidateVisual();

    private void OnDocumentReplaced(object? sender, EventArgs e)
    {
        _initialFitDone = false;
        InvalidateVisual();
    }

    // ----------------------------------------------------------------- view commands

    /// <summary>
    /// Height of what lies over the top of the view (the prompt line and the sketch bar): zooming to fit leaves it free,
    /// so the drawing does not disappear beneath them.
    /// </summary>
    public double TopInset { get; set; }

    public void ZoomToFit()
    {
        if (_session == null) return;
        var box = _session.Document.Bounds();
        foreach (var tp in _session.Toolpaths.Values) box = box.Union(tp.Bounds());
        if (_tool.ExtraBounds is { } extra) box = box.Union(extra);
        if (box.IsEmpty) box = BoundingBox.FromCorners(Settings.GridMin, Settings.GridMax);
        FitBelowInset(box, Bounds.Size);
        InvalidateVisual();
    }

    /// <summary>Fits <paramref name="box"/> (e.g. objects just inserted) into the view; nothing for an empty box.</summary>
    public void ZoomTo(BoundingBox box)
    {
        if (box.IsEmpty) return;
        FitBelowInset(box, Bounds.Size);
        InvalidateVisual();
    }

    /// <summary>Fits the box into the view below <see cref="TopInset"/>.</summary>
    private void FitBelowInset(BoundingBox box, Size size)
    {
        var inset = Math.Clamp(TopInset, 0, Math.Max(0, size.Height - 50));
        _view.Fit(box, new Size(size.Width, size.Height - inset));
        _view.Pan = new Point(_view.Pan.X, _view.Pan.Y + inset);
    }

    public void ResetView()
    {
        _view.ResetRotation();
        ZoomToFit();
    }

    public void SetStandardView(string plane)
    {
        switch (plane)
        {
            case "XZ": _view.SetRotation(0, -Math.PI / 2); break;
            case "YZ": _view.SetRotation(-Math.PI / 2, -Math.PI / 2); break;
            case "ISO": _view.SetRotation(-Math.PI / 4, -Math.PI / 3); break;
            default: _view.ResetRotation(); break;
        }
        ZoomToFit();
    }

    /// <summary>Zooms about the middle of the view to <paramref name="scale"/> screen units per drawing unit.</summary>
    public void ZoomTo(double scale)
    {
        if (scale <= 0 || _view.Scale <= 0) return;
        ZoomBy(scale / _view.Scale);
    }

    public void ZoomBy(double factor)
    {
        _view.ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), factor);
        InvalidateVisual();
    }

    // ----------------------------------------------------------------- input

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var pt = e.GetCurrentPoint(this);
        var pos = pt.Position;
        var props = pt.Properties;

        if (props.IsLeftButtonPressed && AxisIndicatorHit(pos) is { } plane)
        {
            SetStandardView(plane);
            return;
        }
        if (props.IsLeftButtonPressed && (e.KeyModifiers.HasFlag(KeyModifiers.Alt) || AltGrHeld))
        {
            if (e.ClickCount == 2)
            {
                ResetView();
                return;
            }
            BeginDrag(DragMode.Rotate, pos, e, MouseButton.Left);
            return;
        }
        if (TryBeginButtonRotation(e, props, pos)) return;
        // Space held + left drag pans, for notebooks without a middle button.
        if (props.IsLeftButtonPressed && _spaceHeld)
        {
            _spacePanned = true;
            BeginDrag(DragMode.Pan, pos, e, MouseButton.Left);
            return;
        }
        if (props.IsMiddleButtonPressed)
        {
            // Middle Drag: the middle button rotates, with Ctrl or Shift it pans.
            var rotate = Settings.RotationMode == RotationMode.MiddleDrag &&
                         !e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            BeginDrag(rotate ? DragMode.Rotate : DragMode.Pan, pos, e, MouseButton.Middle);
            return;
        }
        if (props.IsRightButtonPressed)
        {
            // Right Drag: the right button rotates; released without moving it opens the context menu.
            if (Settings.RotationMode == RotationMode.RightDrag) BeginDrag(DragMode.Rotate, pos, e, MouseButton.Right);
            return;
        }

        if (props.IsLeftButtonPressed && e.ClickCount == 2 && _tool is SelectTool && HitTest(pos).FirstOrDefault() is { } hit)
        {
            EntityDoubleClicked?.Invoke(this, hit);
            return;
        }
        // A double click into empty space: back to the top view (XY plane), reported in the cnc-aus-holz.at forum.
        if (props.IsLeftButtonPressed && e.ClickCount == 2 && _tool is SelectTool)
        {
            ResetView();
            return;
        }
        // A drawing tool in a side view (XZ, YZ) takes no points: they would all fall onto one axis.
        if (props.IsLeftButtonPressed && EdgeOnBlocksTool()) return;
        if (props.IsLeftButtonPressed && e.ClickCount == 2 && _tool is not SelectTool && _tool.DoubleClick(pos, Snap(_view.ToWorld(pos), pos)))
        {
            InvalidateVisual();
            return;
        }

        if (props.IsLeftButtonPressed && e.ClickCount == 1 && BeginTabDrag(pos))
        {
            e.Pointer.Capture(this);
            InvalidateVisual();
            return;
        }

        var world = Snap(_view.ToWorld(pos), pos);
        _tool.PointerPressed(pos, world, props, e.KeyModifiers);
        e.Pointer.Capture(this);
    }

    /// <summary>
    /// Diagnostics: runs a hover, left press and release at a drawing coordinate through the same code
    /// paths as real mouse input (tab dragging, active tool, selection).
    /// </summary>
    /// <summary>Diagnostics: screen position of a drawing coordinate.</summary>
    public Point WorldToScreen(Point2 worldPoint) => _view.ToScreen(worldPoint);

    /// <summary>Diagnostics: moves the cursor to a drawing point (tools see a mouse move).</summary>
    public void SimulateMove(Point2 worldPoint)
    {
        var pos = _view.ToScreen(worldPoint);
        _cursorScreen = pos;
        _tool.PointerMoved(pos, Snap(_view.ToWorld(pos), pos), KeyModifiers.None);
        _pointCursor = PointCursorAt(pos);
        InvalidateVisual();
    }

    /// <summary>A recorded tutorial: the mouse moved to a point of the view (previews follow, as when moving the mouse).</summary>
    public void SimulatePointerAt(Point pos)
    {
        _cursorScreen = pos;
        UpdateHoverCursor(pos);
        _tool.PointerMoved(pos, Snap(_view.ToWorld(pos), pos), KeyModifiers.None);
        InvalidateVisual();
    }

    /// <summary>Where a drawing coordinate is in the view (device independent pixels from its top left corner).</summary>
    public Point ToViewPoint(Point2 worldPoint) => _view.ToScreen(worldPoint);

    /// <summary>A double-click at a drawing point (tutorials): opens the object there, or goes to the tool.</summary>
    public void SimulateDoubleClick(Point2 worldPoint)
    {
        var pos = _view.ToScreen(worldPoint);
        _cursorScreen = pos;
        if (_tool is SelectTool)
        {
            if (HitTest(pos).FirstOrDefault() is { } hit) EntityDoubleClicked?.Invoke(this, hit);
            return;
        }
        if (_tool.DoubleClick(pos, Snap(_view.ToWorld(pos), pos))) InvalidateVisual();
    }

    /// <summary>The left button pressed or released at a drawing point (a recorded drag).</summary>
    public void SimulateButton(Point2 worldPoint, bool pressed)
    {
        var pos = _view.ToScreen(worldPoint);
        _cursorScreen = pos;
        var props = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        if (pressed) _tool.PointerPressed(pos, Snap(_view.ToWorld(pos), pos), props, KeyModifiers.None);
        else _tool.PointerReleased(pos, Snap(_view.ToWorld(pos), pos), MouseButton.Left, KeyModifiers.None);
        InvalidateVisual();
    }

    public void SimulateClick(Point2 worldPoint, KeyModifiers mods = KeyModifiers.None)
    {
        var pos = _view.ToScreen(worldPoint);
        _cursorScreen = pos;
        UpdateHoverCursor(pos);
        _tool.PointerMoved(pos, Snap(_view.ToWorld(pos), pos), mods);
        if (BeginTabDrag(pos))
        {
            EndTabDrag();
            return;
        }
        var props = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        _tool.PointerPressed(pos, Snap(_view.ToWorld(pos), pos), props, mods);
        _tool.PointerReleased(pos, Snap(_view.ToWorld(pos), pos), MouseButton.Left, mods);
        InvalidateVisual();
    }

    /// <summary>
    /// Rotation Mode Left Middle / Left Right: the left button pressed while the middle / right one is held starts
    /// rotating (a double click resets the view). Also called from pointer moves: a second button pressed while
    /// another is down may arrive as a move.
    /// </summary>
    private bool TryBeginButtonRotation(PointerEventArgs e, PointerPointProperties props, Point pos)
    {
        var held = Settings.RotationMode switch
        {
            RotationMode.LeftRight => props.IsRightButtonPressed,
            RotationMode.LeftMiddle => props.IsMiddleButtonPressed,
            _ => false,
        };
        if (!props.IsLeftButtonPressed || !held) return false;
        if (Settings.RotationMode == RotationMode.LeftRight) _rightUsedForRotation = true;
        if (e is PointerPressedEventArgs { ClickCount: 2 })
        {
            _drag = DragMode.None;
            ResetView();
            return true;
        }
        BeginDrag(DragMode.Rotate, pos, e, MouseButton.Left);
        return true;
    }

    private void BeginDrag(DragMode mode, Point pos, PointerEventArgs e, MouseButton button)
    {
        _dragButton = button;
        _drag = mode;
        _dragStart = pos;
        _dragLast = pos;
        _dragMoved = false;
        _rotYaw0 = _view.Yaw;
        _rotPitch0 = _view.Pitch;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);
        _cursorScreen = pos;

        var point = e.GetCurrentPoint(this);
        if (point.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed && _drag != DragMode.Rotate &&
            TryBeginButtonRotation(e, point.Properties, pos))
            return;

        if (_drag != DragMode.None)
        {
            if (Math.Abs(pos.X - _dragStart.X) + Math.Abs(pos.Y - _dragStart.Y) > 3) _dragMoved = true;
            if (_drag == DragMode.Pan)
            {
                _view.Pan += pos - _dragLast;
            }
            else
            {
                var d = pos - _dragStart;
                _view.SetRotation(_rotYaw0 + d.X * 0.01, _rotPitch0 + d.Y * 0.01);
            }
            _dragLast = pos;
            InvalidateVisual();
            return;
        }

        if (_dragTab != null)
        {
            CursorMoved?.Invoke(this, _view.ToWorld(pos));
            DragTab(pos);
            return;
        }
        UpdateHoverCursor(pos);

        var world = Snap(_view.ToWorld(pos), pos);
        CursorMoved?.Invoke(this, world);
        if (EdgeOnBlocksTool())
        {
            if (_pointCursor != null)
            {
                _pointCursor = null;
                InvalidateVisual();
            }
            return;
        }
        _tool.PointerMoved(pos, world, e.KeyModifiers);
        _pointCursor = PointCursorAt(pos, world);
        if (_snapMarker != null || Settings.SnapToObjects || _pointCursor != null) InvalidateVisual();
    }

    /// <summary>The snapped point a click of a point-taking tool would give (drawn as a small square), null otherwise.</summary>
    private Point3? _pointCursor;

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_pointCursor == null) return;
        _pointCursor = null;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pos = e.GetPosition(this);
        e.Pointer.Capture(null);

        if (_dragTab != null)
        {
            EndTabDrag();
            return;
        }

        if (_drag != DragMode.None)
        {
            if (e.InitialPressMouseButton != _dragButton)
            {
                // The held button of Left Middle / Left Right may be released while rotating.
                if (e.InitialPressMouseButton == MouseButton.Right) _rightUsedForRotation = false;
                e.Pointer.Capture(this);
                return;
            }
            var wasRotate = _drag == DragMode.Rotate;
            _drag = DragMode.None;
            if (!_dragMoved && wasRotate && e.InitialPressMouseButton == MouseButton.Left)
            {
                // Alt + click without moving: picks a single edge of a sketch (Alt + drag rotates).
                _view.SetRotation(_rotYaw0, _rotPitch0);
                _tool.AltClicked(pos, e.KeyModifiers);
                InvalidateVisual();
                return;
            }
            if (!_dragMoved && wasRotate && e.InitialPressMouseButton is MouseButton.Middle or MouseButton.Right)
            {
                // A click of the button that rotates (Middle Drag, Right Drag) is a click: the view stays as it was.
                _view.SetRotation(_rotYaw0, _rotPitch0);
                InvalidateVisual();
            }
            // A middle click without movement is a "finish" command for tools.
            if (!_dragMoved && e.InitialPressMouseButton == MouseButton.Middle)
                _tool.PointerReleased(pos, Snap(_view.ToWorld(pos), pos), MouseButton.Middle, e.KeyModifiers);
            // Right Drag: a right click without movement opens the context menu.
            if (!_dragMoved && wasRotate && e.InitialPressMouseButton == MouseButton.Right)
                ContextMenuRequested?.Invoke(this, pos);
            return;
        }

        if (e.InitialPressMouseButton == MouseButton.Right)
        {
            if (_rightUsedForRotation)
            {
                _rightUsedForRotation = false; // it was held for rotating, not clicked
                return;
            }
            ContextMenuRequested?.Invoke(this, pos);
            return;
        }

        if (e.InitialPressMouseButton == MouseButton.Left && EdgeOnBlocksTool()) return;
        var world = Snap(_view.ToWorld(pos), pos);
        _tool.PointerReleased(pos, world, e.InitialPressMouseButton, e.KeyModifiers);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var factor = Math.Pow(1.2, e.Delta.Y);
        _view.ZoomAt(e.GetPosition(this), factor);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_tool.KeyDown(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }
        if (HandleNavigationKey(e.Key, e.KeyModifiers)) e.Handled = true;
    }

    /// <summary>
    /// Whether AltGr (the right Alt key) is held: then a left drag rotates the view as with Alt. Windows reports AltGr as
    /// Ctrl+Alt, but Linux (X11) as a key of its own without the Alt modifier, so the main window tracks the key.
    /// </summary>
    public bool AltGrHeld { get; set; }

    /// <summary>Whether a key event is AltGr, the right Alt key (by key or by position on the keyboard).</summary>
    public static bool IsAltGr(KeyEventArgs e) => e.Key == Key.RightAlt || e.PhysicalKey == PhysicalKey.AltRight;

    private bool _spaceHeld;
    private bool _spacePanned;

    /// <summary>Whether the space bar is held for panning.</summary>
    public bool SpaceHeld => _spaceHeld;

    /// <summary>Where the pointer was last over the view, in its own coordinates.</summary>
    public Point CursorPosition => _cursorScreen;

    /// <summary>
    /// The space bar went down (key repeats included): while it is held, a left drag pans the view.
    /// </summary>
    public void SpacePressed()
    {
        if (_spaceHeld) return;
        _spaceHeld = true;
        _spacePanned = false;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    /// <summary>
    /// The space bar was released (or the window lost focus). True when it was not used for panning: then it was a
    /// plain key press, which the active tool gets now.
    /// </summary>
    public bool SpaceReleased()
    {
        if (!_spaceHeld) return false;
        _spaceHeld = false;
        Cursor = Cursor.Default;
        return !_spacePanned;
    }

    /// <summary>Keyboard navigation; public so the main window can forward keys.</summary>
    public bool HandleNavigationKey(Key key, KeyModifiers mods)
    {
        if (mods.HasFlag(KeyModifiers.Shift)) return false; // Shift+arrows are nudges, handled by the window.
        const double step = 40;
        switch (key)
        {
            case Key.Left: _view.Pan += new Vector(step, 0); break;
            case Key.Right: _view.Pan += new Vector(-step, 0); break;
            case Key.Up: _view.Pan += new Vector(0, step); break;
            case Key.Down: _view.Pan += new Vector(0, -step); break;
            case Key.PageDown:
            case Key.Add:
                ZoomBy(1.25); return true;
            case Key.PageUp:
            case Key.Subtract:
                ZoomBy(0.8); return true;
            case Key.Home: ResetView(); return true;
            default: return false;
        }
        InvalidateVisual();
        return true;
    }

    /// <summary>Forwards a key to the active tool (used by the window for global shortcuts).</summary>
    public bool ForwardKeyToTool(Key key, KeyModifiers mods) => _tool.KeyDown(key, mods);

    // ----------------------------------------------------------------- snapping & picking

    public Point2 Snap(Point2 world, Point screen)
    {
        _snapMarker = null;
        if (Settings.SnapToObjects && Settings.ObjectSnapKinds != SnapKinds.None && _session != null)
        {
            // Catch radius of 8 pixels in drawing units.
            var radius = Point2.Distance(_view.ToWorld(screen), _view.ToWorld(new Point(screen.X + 8, screen.Y)));
            var entities = _session.Document.Layers.Where(l => l.Visible).SelectMany(l => l.Entities).Where(e => !e.Hidden);
            if (ObjectSnap.Find(entities, _view.ToWorld(screen), radius, Settings.ObjectSnapKinds) is { } found)
            {
                _snapMarker = found;
                return found.Point;
            }
        }
        if (Settings.SnapToGrid)
        {
            var g = Settings.GridMinor;
            return new Point2(Math.Round(world.X / g) * g, Math.Round(world.Y / g) * g);
        }
        return world;
    }

    public bool SnappedToObject => _snapMarker != null;

    public IReadOnlyList<Entity> HitTest(Point screen, double pixelTolerance = 5)
    {
        var hits = new List<(Entity E, double D)>();
        if (_session == null) return [];
        var (shaded, shadedOwners) = Settings.ShadeSurfaces ? ShadedSurfaces() : ([], []);
        foreach (var layer in _session.Document.Layers)
        {
            if (!layer.Visible || layer.Locked) continue;
            foreach (var ent in layer.Entities)
            {
                if (ent.Hidden) continue;
                double d;
                if (ent is SurfaceEntity shadedSurface && Settings.ShadeSurfaces)
                    d = _surfaceShader.DistanceTo(shaded, shadedOwners.IndexOf(shadedSurface), _view, Bounds.Size, RenderScaling, screen, pixelTolerance);
                else if (ent is SurfaceEntity { IsLarge: true } surface)
                    d = _surfaceRasters.GetOrCreateValue(surface).DistanceTo(surface, _view, Bounds.Size, RenderScaling, screen, pixelTolerance);
                else
                    d = ScreenDistance(ent, screen);
                if (d <= pixelTolerance) hits.Add((ent, d));
            }
        }
        return hits.OrderBy(h => h.D).Select(h => h.E).ToList();
    }

    private double ScreenDistance(Entity ent, Point screen)
    {
        var best = double.PositiveInfinity;
        var tol = FlattenTolerance;
        foreach (var path in ent.ToPaths())
        {
            var pts = path.Flatten(tol);
            if (pts.Count == 1)
            {
                var s = _view.ToScreen(path.StartPoint);
                best = Math.Min(best, Distance(s, screen));
                continue;
            }
            var prev = _view.ToScreen(pts[0]);
            var n = path.Closed ? pts.Count + 1 : pts.Count;
            for (var i = 1; i < n; i++)
            {
                var cur = _view.ToScreen(pts[i % pts.Count]);
                best = Math.Min(best, SegmentDistance(screen, prev, cur));
                prev = cur;
            }
        }
        // Clicking inside a text outline or region counts as a hit.
        if (best > 0 && ent is TextEntity or RegionEntity && _view.IsTopView)
        {
            var w = _view.ToWorld(screen);
            if (ent.Bounds().Contains(w) && ent is TextEntity) best = 0;
            else if (ent is RegionEntity r && r.ToPaths().First().Contains(w)) best = 0;
        }
        return best;
    }

    public IReadOnlyList<Entity> WindowSelect(Point a, Point b, bool crossing)
    {
        if (_session == null) return [];
        var rect = new Rect(a, b).Normalize();
        var result = new List<Entity>();
        var tol = FlattenTolerance;
        foreach (var layer in _session.Document.Layers)
        {
            if (!layer.Visible || layer.Locked) continue;
            foreach (var ent in layer.Entities)
            {
                if (ent.Hidden) continue;
                // A mesh is read point by point: it can have a million triangles.
                var pts = ent is SurfaceEntity surface
                    ? surface.WorldVertices().Select(p => _view.ToScreen(p))
                    : ent.ToPaths().SelectMany(p => p.Flatten(tol)).Select(p => _view.ToScreen(p)).ToList();
                if (!pts.Any()) continue;
                var inside = crossing ? pts.Any(rect.Contains) : pts.All(rect.Contains);
                if (inside) result.Add(ent);
            }
        }
        return result;
    }

    private double FlattenTolerance => Math.Max(_view.ToWorldLength(0.35), 1e-5);

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static double SegmentDistance(Point p, Point a, Point b)
    {
        var abx = b.X - a.X;
        var aby = b.Y - a.Y;
        var len2 = abx * abx + aby * aby;
        if (len2 < 1e-12) return Distance(p, a);
        var t = Math.Clamp(((p.X - a.X) * abx + (p.Y - a.Y) * aby) / len2, 0, 1);
        return Distance(p, new Point(a.X + abx * t, a.Y + aby * t));
    }

    // ----------------------------------------------------------------- rendering

    public override void Render(DrawingContext dc)
    {
        var size = Bounds.Size;
        dc.FillRectangle(new SolidColorBrush(Settings.Background), new Rect(size));
        if (_session == null) return;

        if (!_initialFitDone && size.Width > 1)
        {
            _initialFitDone = true;
            var box = _session.Document.Bounds();
            if (box.IsEmpty)
            {
                _view.Scale = 4;
                _view.Pan = new Point(size.Width * 0.15, size.Height * 0.85);
            }
            else
            {
                FitBelowInset(box, size);
            }
        }

        using (dc.PushClip(new Rect(size)))
        {
            if (Settings.ShowGrid) RenderGrid(dc, size);
            if (Settings.ShowAxis) RenderAxes(dc, size);
            if (Settings.ShowStock) RenderStock(dc);
            if (Settings.ShadeSurfaces) RenderShadedSurfaces(dc);
            if (Settings.ShowToolpaths) RenderToolpaths(dc, cutWidthsPass: true);
            RenderEntities(dc);
            if (Settings.ShowToolpaths)
            {
                if (Settings.Filter.Active) RenderFilteredToolpaths(dc);
                else RenderToolpaths(dc, cutWidthsPass: false);
                RenderInspectedGeometry(dc);
            }
            RenderNests(dc);
            RenderTabs(dc);
            RenderMachiningOrigins(dc);
            if (Settings.ShowDimensions)
                foreach (var d in _session.Document.Dimensions) DimensionDrawing.Draw(dc, _view, d);
            _tool.RenderOverlay(dc, _view);
            RenderSnapMarker(dc);
            RenderPointCursor(dc);
            if (TransformPreview is { } preview)
            {
                var previewPen = new Pen(Brushes.Orange, 1, DashStyle.Dash);
                foreach (var (from, to) in preview) dc.DrawLine(previewPen, _view.ToScreen(from), _view.ToScreen(to));
            }
            (_tool as DrawTool)?.RenderCursorLabel(dc, _view);
            if (Settings.ShowAxisIndicator) RenderAxisIndicator(dc);
        }
    }

    private void RenderGrid(DrawingContext dc, Size size)
    {
        var minor = Settings.GridMinor;
        var major = Settings.GridMajor;
        var min = Settings.GridMin;
        var max = Settings.GridMax;
        var minorPen = new Pen(new SolidColorBrush(Settings.GridMinorColor), 1);
        var majorPen = new Pen(new SolidColorBrush(Settings.GridMajorColor), 1);
        var drawMinor = _view.ToScreenLength(minor) >= 5;

        void Line(Point2 a, Point2 b, IPen pen) => dc.DrawLine(pen, _view.ToScreen(a), _view.ToScreen(b));

        if (drawMinor)
        {
            for (var x = Math.Ceiling(min.X / minor) * minor; x <= max.X + 1e-9; x += minor)
                if (!IsMultiple(x, major)) Line(new(x, min.Y), new(x, max.Y), minorPen);
            for (var y = Math.Ceiling(min.Y / minor) * minor; y <= max.Y + 1e-9; y += minor)
                if (!IsMultiple(y, major)) Line(new(min.X, y), new(max.X, y), minorPen);
        }
        if (_view.ToScreenLength(major) >= 4)
        {
            for (var x = Math.Ceiling(min.X / major) * major; x <= max.X + 1e-9; x += major)
                Line(new(x, min.Y), new(x, max.Y), majorPen);
            for (var y = Math.Ceiling(min.Y / major) * major; y <= max.Y + 1e-9; y += major)
                Line(new(min.X, y), new(max.X, y), majorPen);
        }
    }

    private static bool IsMultiple(double v, double step)
    {
        var r = Math.Abs(v / step - Math.Round(v / step));
        return r < 1e-6;
    }

    private void RenderAxes(DrawingContext dc, Size size)
    {
        var len = Math.Max(_view.ToWorldLength(Math.Max(size.Width, size.Height)) * 2, 1000);
        var o = Point3.Zero;
        dc.DrawLine(new Pen(Brushes.Red, 1), _view.ToScreen(new Point3(-len, 0, 0)), _view.ToScreen(new Point3(len, 0, 0)));
        dc.DrawLine(new Pen(Brushes.Lime, 1), _view.ToScreen(new Point3(0, -len, 0)), _view.ToScreen(new Point3(0, len, 0)));
        if (!_view.IsTopView)
            dc.DrawLine(new Pen(Brushes.DodgerBlue, 1), _view.ToScreen(new Point3(0, 0, -len)), _view.ToScreen(new Point3(0, 0, len)));
        _ = o;
    }

    /// <summary>Turning simulation: stock left after the turning operations (drawing coordinates, both sides of the axis).</summary>
    private List<Path2> _turnedStock = [];

    private void OnToolpathsChanged(object? sender, EventArgs e)
    {
        try
        {
            _turnedStock = _session == null ? [] : TurningSimulation.Remaining(_session.Document, _session.Toolpaths);
        }
        catch (Exception)
        {
            _turnedStock = []; // display only; never disturbs generation
        }
    }

    private void RenderTurnedStock(DrawingContext dc, RgbColor c)
    {
        if (_turnedStock.Count == 0) return;
        var fill = new SolidColorBrush(Color.FromArgb(70, c.R, c.G, c.B));
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(200, c.R, c.G, c.B)), 1);
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.SetFillRule(FillRule.EvenOdd);
            foreach (var p in _turnedStock)
            {
                var pts = p.Flatten(_view.ToWorldLength(0.5));
                if (pts.Count < 3) continue;
                ctx.BeginFigure(_view.ToScreen(pts[0]), true);
                for (var i = 1; i < pts.Count; i++) ctx.LineTo(_view.ToScreen(pts[i]));
                ctx.EndFigure(true);
            }
        }
        dc.DrawGeometry(fill, pen, geo);
    }

    private void RenderStock(DrawingContext dc)
    {
        var doc = _session!.Document;
        // Turning: the stock and the machining origin of the part with the turning operations when it has its own (as
        // the toolpaths and the remaining stock take them), else those of the machining options.
        var turnedPart = doc.Parts.FirstOrDefault(p => p.Operations.OfType<TurningOp>().Any());
        var stock = turnedPart is { Stock.IsEmpty: false } ? turnedPart.Stock : doc.Machining.Stock;
        if (stock.IsEmpty) return;
        var a = stock.Min;
        var b = stock.Max;
        // Turning: the stock is given in lathe coordinates around the machining origin (Z along drawing X,
        // radius across); CamBam's passes start at its end (verified with lathe-test.cb).
        if (turnedPart != null && (turnedPart.MachiningOrigin.Point ?? doc.Machining.MachiningOrigin.Point) is { } o)
        {
            a += new Point3(o.X, o.Y, 0);
            b += new Point3(o.X, o.Y, 0);
        }
        var c = stock.Color;
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(160, c.R, c.G, c.B)), 1);
        Point3[] corners =
        [
            new(a.X, a.Y, a.Z), new(b.X, a.Y, a.Z), new(b.X, b.Y, a.Z), new(a.X, b.Y, a.Z),
            new(a.X, a.Y, b.Z), new(b.X, a.Y, b.Z), new(b.X, b.Y, b.Z), new(a.X, b.Y, b.Z),
        ];
        int[][] edges = [[0, 1], [1, 2], [2, 3], [3, 0], [4, 5], [5, 6], [6, 7], [7, 4], [0, 4], [1, 5], [2, 6], [3, 7]];
        foreach (var e in edges) dc.DrawLine(pen, _view.ToScreen(corners[e[0]]), _view.ToScreen(corners[e[1]]));
        if (_turnedStock.Count > 0 && _view.IsTopView)
        {
            // Turned: show the material that remains instead of the full stock box.
            RenderTurnedStock(dc, c);
            return;
        }
        if (_view.IsTopView)
        {
            var r = new Rect(_view.ToScreen(corners[3]), _view.ToScreen(corners[1])).Normalize();
            dc.FillRectangle(new SolidColorBrush(Color.FromArgb(28, c.R, c.G, c.B)), r);
        }
    }

    /// <summary>Lines of the numeric transform's preview, in drawing coordinates, or null.</summary>
    public IReadOnlyList<(Point3 From, Point3 To)>? TransformPreview { get; set; }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SurfaceEntity, SurfaceRaster> _surfaceRasters = [];

    /// <summary>The pictures of image objects, decoded once (with the data they were made from).</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageEntity, Tuple<string, Avalonia.Media.Imaging.Bitmap?>> _images = [];

    /// <summary>
    /// The picture of an image object where it lies (moved, turned, scaled), under its outline; seen edge-on it is only
    /// the outline.
    /// </summary>
    private void DrawImage(DrawingContext dc, ImageEntity image)
    {
        if (!_images.TryGetValue(image, out var cached) || !ReferenceEquals(cached.Item1, image.ImageData))
        {
            Avalonia.Media.Imaging.Bitmap? bitmap = null;
            try
            {
                if (image.ImageData.Length > 0) bitmap = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(Convert.FromBase64String(image.ImageData)));
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                bitmap = null;
            }
            cached = Tuple.Create(image.ImageData, bitmap);
            _images.AddOrUpdate(image, cached);
        }
        if (cached.Item2 is not { } picture) return;
        Point Screen(double x, double y) => _view.ToScreen(image.Transform.Transform(new Point3(x, y, 0)));
        var (w, h) = (image.Width, image.Height);
        var topLeft = Screen(0, h);
        var right = Screen(w, h) - topLeft;
        var down = Screen(0, 0) - topLeft;
        if (Math.Abs(right.X * down.Y - right.Y * down.X) < 1) return; // edge-on
        var (pw, ph) = (picture.PixelSize.Width, picture.PixelSize.Height);
        var m = new Matrix(right.X / pw, right.Y / pw, down.X / ph, down.Y / ph, topLeft.X, topLeft.Y);
        using (dc.PushTransform(m))
            dc.DrawImage(picture, new Rect(0, 0, pw, ph));
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Toolpath, ToolpathRaster> _toolpathRasters = [];

    private double RenderScaling =>TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    private readonly SurfaceShader _surfaceShader = new();

    /// <summary>The colour of a layer's objects at this moment: dimmed while something else is selected.</summary>
    private Color LayerColour(Layer layer, bool anySelected)
    {
        var c = layer.Color;
        var alpha = (byte)Math.Clamp(layer.Alpha * 255, 0, 255);
        if (anySelected && Settings.SelectFade) alpha = (byte)(alpha * 0.6);
        return Color.FromArgb(alpha, c.R, c.G, c.B);
    }

    /// <summary>The meshes of the visible layers with their colours, and which object each one is.</summary>
    private (List<ShadedMesh> Meshes, List<SurfaceEntity> Owners) ShadedSurfaces()
    {
        var session = _session!;
        var highlightIds = session.Inspected is MachineOp op ? op.PrimitiveIds.ToHashSet() : null;
        var anySelected = session.Selection.Count > 0;
        var meshes = new List<ShadedMesh>();
        var owners = new List<SurfaceEntity>();
        foreach (var layer in session.Document.Layers)
        {
            if (!layer.Visible) continue;
            var colour = LayerColour(layer, anySelected);
            foreach (var surface in layer.Entities.OfType<SurfaceEntity>())
            {
                if (surface.Hidden) continue;
                var selected = session.IsSelected(surface) || (highlightIds?.Contains(surface.Id) ?? false);
                meshes.Add(new ShadedMesh(surface.Vertices, surface.Faces, surface.Transform, selected ? Settings.SelectColor : colour));
                owners.Add(surface);
            }
        }
        return (meshes, owners);
    }

    /// <summary>All meshes as one picture, under everything else that is drawn from the drawing.</summary>
    private void RenderShadedSurfaces(DrawingContext dc)
    {
        var (meshes, _) = ShadedSurfaces();
        if (meshes.Count > 0) _surfaceShader.Draw(dc, meshes, _view, Bounds.Size, RenderScaling);
    }

    private void RenderEntities(DrawingContext dc)
    {
        var session = _session!;
        var selectPen = new Pen(new SolidColorBrush(Settings.SelectColor), 2);
        var highlightIds = session.Inspected is MachineOp op ? op.PrimitiveIds.ToHashSet() : null;
        var anySelected = session.Selection.Count > 0;
        var tol = FlattenTolerance;

        foreach (var layer in session.Document.Layers)
        {
            if (!layer.Visible) continue;
            var pen = new Pen(new SolidColorBrush(LayerColour(layer, anySelected)), Math.Max(layer.PenWidth, 1));
            foreach (var ent in layer.Entities)
            {
                if (ent.Hidden) continue;
                var selected = session.IsSelected(ent) || (highlightIds?.Contains(ent.Id) ?? false);
                if (layer.IsClamp) DrawClamp(dc, ent, LayerColour(layer, anySelected), layer.ClampHeight, tol);
                if (ent is ImageEntity image) DrawImage(dc, image);
                // A sketch of which only some outlines are selected (or machined by the operation shown): those stand out.
                if (selected && ent is SketchEntity sketch && ChosenOutlines(sketch) is { } chosen)
                {
                    DrawEntity(dc, ent, pen, tol);
                    DrawPaths(dc, chosen, selectPen, tol);
                    continue;
                }
                DrawEntity(dc, ent, selected ? selectPen : pen, tol);
            }
        }
    }

    /// <summary>
    /// The objects (or chosen sketch outlines and edges) of the operation shown in the properties, once more over the
    /// toolpaths: the toolpaths run along them (on a lathe profile right on top) and would hide which ones they are.
    /// </summary>
    private void RenderInspectedGeometry(DrawingContext dc)
    {
        var session = _session!;
        if (session.Inspected is not MachineOp op || op.PrimitiveIds.Count == 0) return;
        var ids = op.PrimitiveIds.ToHashSet();
        var selectPen = new Pen(new SolidColorBrush(Settings.SelectColor), 2);
        var tol = FlattenTolerance;
        foreach (var layer in session.Document.Layers)
        {
            if (!layer.Visible) continue;
            foreach (var ent in layer.Entities)
            {
                if (ent.Hidden || !ids.Contains(ent.Id) || ent is SurfaceEntity) continue;
                if (ent is SketchEntity sketch && ChosenOutlines(sketch) is { } chosen) DrawPaths(dc, chosen, selectPen, tol);
                else DrawEntity(dc, ent, selectPen, tol);
            }
        }
    }

    /// <summary>
    /// A clamp (a closed outline on a clamp layer) as a block up to the clamp height: filled lightly, its top drawn at
    /// that height and joined to the outline at the corners, so that its height shows in a 3D view.
    /// </summary>
    private void DrawClamp(DrawingContext dc, Entity ent, Color colour, double height, double tol)
    {
        var fill = new SolidColorBrush(Color.FromArgb((byte)(colour.A * 0.25), colour.R, colour.G, colour.B));
        var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(colour.A * 0.7), colour.R, colour.G, colour.B)), 1);
        foreach (var path in ent.ToPaths().Where(p => p.Closed && p.Count >= 2))
        {
            var bottom = Flatten3D(path, tol);
            var top = bottom.Select(p => p with { Z = height }).ToList();
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(_view.ToScreen(top[0]), true);
                for (var i = 1; i < top.Count; i++) ctx.LineTo(_view.ToScreen(top[i]));
                ctx.EndFigure(true);
            }
            dc.DrawGeometry(fill, pen, geo);
            // The edges up from the corners (a circle: two of them, on its sides).
            foreach (var v in path.Vertices)
                dc.DrawLine(pen, _view.ToScreen(v.Point), _view.ToScreen(v.Point with { Z = height }));
        }
    }

    /// <summary>
    /// The outlines of a sketch that stand out: its selected ones, or those the operation in the properties machines.
    /// Null when the whole sketch is meant.
    /// </summary>
    private List<Path2>? ChosenOutlines(SketchEntity sketch)
    {
        var session = _session!;
        if (session.IsSelected(sketch))
            return session.SelectedContours(sketch) is { } keys ? sketch.ChosenPaths(keys) : null;
        if (session.Inspected is MachineOp op && op.Contours.Any(c => c.Entity == sketch.Id))
            return op.PathsOf(sketch).ToList();
        return null;
    }

    private void DrawPaths(DrawingContext dc, IEnumerable<Path2> paths, IPen pen, double tol)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            foreach (var path in paths.Where(p => p.Count > 1))
            {
                var pts = Flatten3D(path, tol);
                ctx.BeginFigure(_view.ToScreen(pts[0]), false);
                for (var i = 1; i < pts.Count; i++) ctx.LineTo(_view.ToScreen(pts[i]));
                ctx.EndFigure(path.Closed);
            }
        }
        dc.DrawGeometry(null, pen, geo);
    }

    private void DrawEntity(DrawingContext dc, Entity ent, IPen pen, double tol)
    {
        if (ent is PointListEntity pl)
        {
            foreach (var p in pl.WorldPoints()) DrawCross(dc, _view.ToScreen(p), pen, 4);
            return;
        }
        if (ent is SurfaceEntity && Settings.ShadeSurfaces) return; // already there, from RenderShadedSurfaces
        if (ent is SurfaceEntity { IsLarge: true } surface && pen.Brush is ISolidColorBrush brush)
        {
            _surfaceRasters.GetOrCreateValue(surface).Draw(dc, surface, _view, Bounds.Size, RenderScaling, brush.Color);
            return;
        }
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            foreach (var path in ent.ToPaths())
            {
                if (path.Count == 0) continue;
                if (path.Count == 1)
                {
                    continue;
                }
                var pts = Flatten3D(path, tol);
                ctx.BeginFigure(_view.ToScreen(pts[0]), false);
                for (var i = 1; i < pts.Count; i++) ctx.LineTo(_view.ToScreen(pts[i]));
                ctx.EndFigure(path.Closed);
            }
        }
        dc.DrawGeometry(null, pen, geo);
    }

    /// <summary>Flattens a path keeping per-vertex Z (arcs interpolate Z linearly).</summary>
    private static List<Point3> Flatten3D(Path2 path, double tol)
    {
        var result = new List<Point3> { path.StartPoint };
        foreach (var s in path.Segments())
        {
            if (!s.IsArc)
            {
                result.Add(s.End);
                continue;
            }
            var arc = s.ToArc();
            var n = arc.SegmentCount(tol);
            for (var i = 1; i <= n; i++)
            {
                var t = (double)i / n;
                result.Add(arc.PointAt(t).ToPoint3(s.Start.Z + (s.End.Z - s.Start.Z) * t));
            }
        }
        if (path.Closed && result.Count > 1) result.RemoveAt(result.Count - 1);
        return result;
    }

    private static void DrawCross(DrawingContext dc, Point p, IPen pen, double r)
    {
        dc.DrawLine(pen, new Point(p.X - r, p.Y - r), new Point(p.X + r, p.Y + r));
        dc.DrawLine(pen, new Point(p.X - r, p.Y + r), new Point(p.X + r, p.Y - r));
    }

    private void RenderToolpaths(DrawingContext dc, bool cutWidthsPass)
    {
        var session = _session!;
        var doc = session.Document;
        if (cutWidthsPass && !(doc.ShowCutWidths && (Settings.CutWidthViews == CutWidthViews.EveryView || _view.IsNearTopView))) return;

        var a = (byte)Math.Clamp(Settings.Filter.Alpha * 255, 0, 255);
        var w = Settings.Filter.LineWidth;
        SolidColorBrush B(Color c) => new(Color.FromArgb(a, c.R, c.G, c.B));
        var cutPen = new Pen(B(Settings.ToolpathColor), w);
        var arcPen = new Pen(B(Settings.ToolpathArcColor), w);
        var rapidPen = new Pen(B(Settings.RapidColor), w, DashStyle.Dash);

        foreach (var (_, op, tp) in VisibleToolpaths())
        {
            if (cutWidthsPass)
            {
                DrawCutWidth(dc, tp, op.EffectiveToolDiameter(doc));
                continue;
            }

            if (tp.Moves.Count >= ToolpathRaster.LargeMoveCount)
            {
                static Color Faded(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);
                _toolpathRasters.GetOrCreateValue(tp).Draw(dc, tp, _view, Bounds.Size, RenderScaling, FlattenTolerance,
                    Faded(Settings.ToolpathColor, a), Faded(Settings.ToolpathArcColor, a), Faded(Settings.RapidColor, a), Settings.ShowRapids, w);
            }
            else
            {
                foreach (var (from, to, kind) in tp.DisplaySegments(FlattenTolerance))
                {
                    if (kind == MoveKind.Rapid)
                    {
                        if (Settings.ShowRapids) dc.DrawLine(rapidPen, _view.ToScreen(from), _view.ToScreen(to));
                    }
                    else
                    {
                        dc.DrawLine(kind == MoveKind.Feed ? cutPen : arcPen, _view.ToScreen(from), _view.ToScreen(to));
                    }
                }
            }
            if (op is DrillOp drill) DrawPeckDepths(dc, drill, tp, arcPen);
            if (Settings.ShowDirectionArrows) DrawStartArrow(dc, tp, cutPen);
        }
    }

    /// <summary>
    /// The area the tool sweeps, as a flat band at the depth of the path, in any view. The pen works in the horizontal plane
    /// (<see cref="ViewTransform.PlaneMatrix"/>), so that its round tip becomes the disc of the tool seen from the side. Of a
    /// plunge only the disc at the bottom is drawn: in a tilted view it would otherwise be a column reaching above the stock.
    /// Where a V-cutter rises into a corner the band narrows to the corner.
    /// </summary>
    private void DrawCutWidth(DrawingContext dc, Toolpath tp, double diameter)
    {
        if (_view.ToScreenLength(diameter) < 1) return;
        var plane = _view.PlaneMatrix();
        if (!plane.TryInvert(out var toPlane)) return;
        Point P(Point3 p) => _view.ToScreen(p).Transform(toPlane);

        var geo = new StreamGeometry();
        var narrowing = new StreamGeometry();
        bool AtCorner(Point3 p) => tp.SharpCorners.Count > 0 && tp.SharpCorners.Any(c => c.AlmostEquals(p.XY, 0.005));
        using (var corners = narrowing.Open())
        using (var ctx = geo.Open())
        {
            var open = false;
            void End()
            {
                if (open) ctx.EndFigure(false);
                open = false;
            }
            foreach (var (from, to, kind) in tp.DisplaySegments(FlattenTolerance))
            {
                if (kind == MoveKind.Rapid)
                {
                    End();
                    continue;
                }
                if (AtCorner(from) || AtCorner(to))
                {
                    End();
                    var way = to.XY - from.XY;
                    var r = diameter / 2;
                    if (AtCorner(from) || way.Length <= r) continue;
                    // From the disc at the foot along its two tangents to the corner.
                    var side = Math.Sqrt(way.LengthSquared - r * r);
                    var u = way.Normalized();
                    var foot = to.XY - u * (side * side / way.Length);
                    var across = u.Perp * (side * r / way.Length);
                    corners.BeginFigure(P((foot + across).ToPoint3(from.Z)), true);
                    corners.LineTo(P(to.XY.ToPoint3(from.Z)));
                    corners.LineTo(P((foot - across).ToPoint3(from.Z)));
                    corners.LineTo(P(from));
                    corners.EndFigure(true);
                    continue;
                }
                if (from.XY.AlmostEquals(to.XY, 1e-9))
                {
                    End();
                    if (to.Z > from.Z) continue;
                    ctx.BeginFigure(P(to), false);
                    ctx.LineTo(P(to));
                    open = true;
                    continue;
                }
                if (!open) ctx.BeginFigure(P(from), false);
                open = true;
                ctx.LineTo(P(to));
            }
            End();
        }
        var pen = new Pen(new SolidColorBrush(Settings.CutWidthColor), diameter, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (dc.PushTransform(plane))
        {
            dc.DrawGeometry(null, pen, geo);
            if (tp.SharpCorners.Count > 0) dc.DrawGeometry(pen.Brush, null, narrowing);
        }
    }

    private void DrawStartArrow(DrawingContext dc, Toolpath tp, IPen pen)
    {
        // Arrow at the first cutting move showing the cut direction.
        foreach (var (from, to, kind) in tp.DisplaySegments(FlattenTolerance))
        {
            if (kind == MoveKind.Rapid) continue;
            var a = _view.ToScreen(from);
            var b = _view.ToScreen(to);
            var d = b - a;
            var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (len < 1e-3) continue;
            var ux = d.X / len;
            var uy = d.Y / len;
            var tip = new Point(a.X + ux * 14, a.Y + uy * 14);
            dc.DrawLine(pen, a, tip);
            dc.DrawLine(pen, tip, new Point(tip.X - ux * 6 - uy * 4, tip.Y - uy * 6 + ux * 4));
            dc.DrawLine(pen, tip, new Point(tip.X - ux * 6 + uy * 4, tip.Y - uy * 6 - ux * 4));
            return;
        }
    }

    /// <summary>
    /// Point-taking tools: a cross cursor with a small filled square on the snapped point (the system cursor is hidden, see
    /// PointCursor), as CamBam shows in draw mode (issue 22). It jumps to the grid or object point the next click will
    /// take; an object snap also gets its own marker.
    /// </summary>
    private void RenderPointCursor(DrawingContext dc)
    {
        if (_pointCursor is not { } p || !_tool.PicksPoints) return;
        // The cross sits on the snapped point too, as in CamBam and AutoCAD: with snapping it moves in grid steps or jumps to
        // the object point, so that cross and square never stand apart (beside the mouse they looked unsteady).
        var c = _view.ToScreen(p);
        const double arm = 12;
        var dark = new Pen(new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), 3);
        var light = new Pen(Brushes.White, 1);
        foreach (var pen in new[] { dark, light })
        {
            dc.DrawLine(pen, new Point(c.X - arm, c.Y), new Point(c.X + arm, c.Y));
            dc.DrawLine(pen, new Point(c.X, c.Y - arm), new Point(c.X, c.Y + arm));
        }
        var s = _view.ToScreen(p);
        dc.DrawRectangle(Brushes.White, new Pen(Brushes.Black, 1), new Rect(s.X - 2.5, s.Y - 2.5, 5, 5));
    }

    private void RenderSnapMarker(DrawingContext dc)
    {
        if (_snapMarker is not { } m) return;
        var s = _view.ToScreen(m.Point);
        var pen = new Pen(Brushes.Yellow, 1.5);
        // Marker shapes as usual in CAD: square end point, triangle middle, circle centre, diamond quadrant, cross intersection.
        switch (m.Kind)
        {
            case SnapKinds.MidPoint:
                dc.DrawGeometry(null, pen, Polygon(new(s.X, s.Y - 6), new(s.X + 6, s.Y + 5), new(s.X - 6, s.Y + 5)));
                break;
            case SnapKinds.Center:
                dc.DrawEllipse(null, pen, s, 6, 6);
                dc.DrawLine(pen, new Point(s.X - 2, s.Y), new Point(s.X + 2, s.Y));
                dc.DrawLine(pen, new Point(s.X, s.Y - 2), new Point(s.X, s.Y + 2));
                break;
            case SnapKinds.Quadrant:
                dc.DrawGeometry(null, pen, Polygon(new(s.X, s.Y - 7), new(s.X + 7, s.Y), new(s.X, s.Y + 7), new(s.X - 7, s.Y)));
                break;
            case SnapKinds.Intersection:
                dc.DrawLine(pen, new Point(s.X - 6, s.Y - 6), new Point(s.X + 6, s.Y + 6));
                dc.DrawLine(pen, new Point(s.X - 6, s.Y + 6), new Point(s.X + 6, s.Y - 6));
                break;
            default:
                dc.DrawRectangle(null, pen, new Rect(s.X - 5, s.Y - 5, 10, 10));
                break;
        }
    }

    private static StreamGeometry Polygon(params Point[] points)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(points[0], false);
            foreach (var p in points.Skip(1)) ctx.LineTo(p);
            ctx.EndFigure(true);
        }
        return g;
    }
}

/// <summary>Display options of the drawing view (View menu toggles and colours).</summary>
/// <summary>
/// How the view is rotated (as CamBam's Rotation Mode): Alt + left drag; or hold the middle (LeftMiddle) or the right
/// button (LeftRight) and drag with the left one, the held button may then be released. MiddleDrag: the middle button
/// alone rotates, with Ctrl or Shift it pans. RightDrag: the right button alone rotates, a right click without moving
/// still opens the context menu.
/// </summary>
public enum RotationMode { AltLeft, LeftMiddle, LeftRight, MiddleDrag, RightDrag }

/// <summary>
/// The views the cut widths are drawn in: every one, or only (nearly) from above, where they do not hide the passes of a
/// deep contour (wished for in the cnc-aus-holz.at forum).
/// </summary>
public enum CutWidthViews { EveryView, TopViewOnly }

public sealed class ViewSettings
{
    public bool ShowGrid { get; set; } = true;
    public bool ShowAxis { get; set; } = true;
    /// <summary>The axis indicator in the lower left corner, showing the direction of view.</summary>
    public bool ShowAxisIndicator { get; set; } = true;
    public bool ShowToolpaths { get; set; } = true;
    public bool ShowRapids { get; set; } = true;
    public bool ShowStock { get; set; } = true;
    /// <summary>The dimensions placed in the drawing.</summary>
    public bool ShowDimensions { get; set; } = true;
    public bool ShowDirectionArrows { get; set; } = true;
    /// <summary>Meshes as shaded surfaces instead of wireframes.</summary>
    public bool ShadeSurfaces { get; set; } = true;
    public bool ToolpathVisibilitySelectedOnly { get; set; }
    public bool SnapToGrid { get; set; } = true;
    public bool SnapToObjects { get; set; }
    /// <summary>Which object points <see cref="SnapToObjects"/> catches.</summary>
    public SnapKinds ObjectSnapKinds { get; set; } = SnapKinds.All;
    /// <summary>Mouse buttons that rotate the view besides Alt + left drag (CamBam's Rotation Mode).</summary>
    public RotationMode RotationMode { get; set; } = RotationMode.AltLeft;
    /// <summary>In which views the cut widths are drawn, when the drawing shows them.</summary>
    public CutWidthViews CutWidthViews { get; set; } = CutWidthViews.EveryView;
    public bool SelectFade { get; set; } = true;
    /// <summary>Show nest copies while their Part is selected.</summary>
    public bool ShowNests { get; set; } = true;
    /// <summary>Regenerate the toolpath while a holding tab is dragged (instead of on the next Generate Toolpaths).</summary>
    public bool TabDragToolpathRefresh { get; set; }
    public ToolpathFilterSettings Filter { get; } = new();

    public double GridMinor { get; set; } = 1;
    public double GridMajor { get; set; } = 10;
    public Point2 GridMin { get; set; } = new(-100, -100);
    public Point2 GridMax { get; set; } = new(100, 100);

    public Color Background { get; set; } = Color.FromRgb(50, 50, 60);
    public Color GridMinorColor { get; set; } = Color.FromRgb(58, 58, 68);
    public Color GridMajorColor { get; set; } = Color.FromRgb(80, 80, 90);
    public Color SelectColor { get; set; } = Colors.Red;
    public Color ToolpathColor { get; set; } = Color.FromRgb(35, 85, 205);
    public Color ToolpathArcColor { get; set; } = Color.FromRgb(0, 220, 0);
    public Color RapidColor { get; set; } = Color.FromRgb(255, 69, 0);
    public Color CutWidthColor { get; set; } = Color.FromRgb(0, 139, 139);

    public void ApplyUnits(DrawingUnits units)
    {
        if (units == DrawingUnits.Inches)
        {
            GridMinor = 1.0 / 16;
            GridMajor = 1;
            GridMin = new(-4, -4);
            GridMax = new(4, 4);
        }
        else
        {
            GridMinor = 1;
            GridMajor = 10;
            GridMin = new(-100, -100);
            GridMax = new(100, 100);
        }
    }
}
