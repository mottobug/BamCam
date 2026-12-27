using System.Globalization;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Drawing;

// CAM overlays of the drawing view: holding tabs (with dragging), nest copies and the toolpath view filter.
public sealed partial class DrawingView
{
    private HoldingTab? _dragTab;
    private Path2? _dragTabShape;
    private ProfileOp? _dragTabOp;
    private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);
    /// <summary>
    /// No system cursor while a tool takes points (issue 22): the view draws its own cross with the snapped point, so that
    /// both come in the same frame. A system cursor is shown at once, a drawn square a frame or two later, and lags behind it.
    /// </summary>
    private static readonly Cursor PointCursor = new(StandardCursorType.None);

    /// <summary>
    /// Drilling with pecks: a ring as wide as the drill at each depth it stops at, as in CamBam (asked for in the
    /// cnc-aus-holz.at forum). Rings that would fall on one another, as in the view from above, are drawn once.
    /// </summary>
    private void DrawPeckDepths(DrawingContext dc, DrillOp op, Toolpath tp, IPen pen)
    {
        var radius = op.EffectiveToolDiameter(_session!.Document) / 2;
        if (radius <= 0 || _view.ToScreenLength(radius) < 1) return;
        const int sides = 32;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
            foreach (var m in tp.Moves)
            {
                if (m.Kind != MoveKind.DrillCycle || m.Text != null) continue;
                Point? last = null;
                foreach (var z in m.Cycle.PeckDepths(m.To.Z))
                {
                    if (z > op.StockSurface.Value - 1e-9) continue; // still above the material
                    var centre = _view.ToScreen(m.To with { Z = z });
                    if (last is { } l && Distance(l, centre) < 2) continue;
                    last = centre;
                    for (var i = 0; i < sides; i++)
                    {
                        var a = 2 * Math.PI * i / sides;
                        var p = _view.ToScreen(new Point3(m.To.X + radius * Math.Cos(a), m.To.Y + radius * Math.Sin(a), z));
                        if (i == 0) ctx.BeginFigure(p, false);
                        else ctx.LineTo(p);
                    }
                    ctx.EndFigure(true);
                }
            }
        dc.DrawGeometry(null, pen, geo);
    }

    // ----------------------------------------------------------------- holding tabs

    private ProfileOp? InspectedProfile => _session?.Inspected as ProfileOp;

    private Toolpath? ToolpathOf(MachineOp op) => _session!.Toolpaths.GetValueOrDefault(op);

    private List<TabMarker> TabMarkers(ProfileOp op) => HoldingTabTools.Markers(_session!.Document, op, ToolpathOf(op));

    /// <summary>The tab of the inspected profile under a screen point, if any.</summary>
    public TabMarker? TabAt(Point screen)
    {
        if (InspectedProfile is not { } op) return null;
        var w = _view.ToWorld(screen);
        var slack = _view.ToWorldLength(3);
        foreach (var m in TabMarkers(op))
            if (m with { Length = m.Length + slack, Breadth = m.Breadth + slack } is var grown && grown.Contains(w))
                return m;
        return null;
    }

    private bool BeginTabDrag(Point screen)
    {
        if (_tool is not SelectTool || InspectedProfile is not { } op || TabAt(screen) is not { } marker) return false;
        var key = (marker.Tab.ParentEntityID, marker.Tab.Outline, marker.Tab.ParametricPoint);
        var shape = HoldingTabTools.SourceShapes(_session!.Document, op).FirstOrDefault(s => s.Id == key.ParentEntityID && s.Outline == key.Outline).Path;
        if (shape == null) return false;
        _session.BeginEdit();
        HoldingTabTools.MakeManual(op, ToolpathOf(op));
        _dragTab = op.Tabs.FirstOrDefault(t => t.ParentEntityID == key.ParentEntityID && t.Outline == key.Outline && Math.Abs(t.ParametricPoint - key.ParametricPoint) < 1e-9);
        if (_dragTab == null) return false;
        _dragTabShape = shape;
        _dragTabOp = op;
        return true;
    }

    private void DragTab(Point screen)
    {
        if (_dragTab == null || _dragTabShape == null) return;
        HoldingTabTools.MoveTab(_dragTab, _dragTabShape, _view.ToWorld(screen));
        if (Settings.TabDragToolpathRefresh) RegenerateTabs(_dragTabOp!, notify: false);
        InvalidateVisual();
    }

    private void EndTabDrag()
    {
        var op = _dragTabOp;
        _dragTab = null;
        _dragTabShape = null;
        _dragTabOp = null;
        if (op == null) return;
        if (Settings.TabDragToolpathRefresh) RegenerateTabs(op, notify: false);
        _session!.NotifyChanged();
        _session.Log(F("{0}: holding tab moved (Tab Method = Manual).", op.Name));
    }

    /// <summary>Diagnostics: drags the tab under <paramref name="from"/> to <paramref name="to"/> (drawing coordinates).</summary>
    public bool SimulateTabDrag(Point2 from, Point2 to)
    {
        if (!BeginTabDrag(_view.ToScreen(from))) return false;
        DragTab(_view.ToScreen(Point2.Lerp(from, to, 0.5)));
        DragTab(_view.ToScreen(to));
        EndTabDrag();
        return true;
    }

    private void RegenerateTabs(ProfileOp op, bool notify)
    {
        if (_session == null) return;
        if (notify || _session.Toolpaths.ContainsKey(op))
            _session.SetToolpath(op, ToolpathGenerator.Generate(_session.Document, op));
    }

    /// <summary>Holding Tabs ▸ Autocalc: automatic tabs, rebuilt now.</summary>
    public void AutocalcTabs()
    {
        if (InspectedProfile is not { } op) return;
        _session!.Execute(T("Autocalc tabs"), () =>
        {
            op.Tabs.Clear();
            var s = op.HoldingTabs.Value;
            op.HoldingTabs.Set(s with { TabMethod = s.TabMethod is TabMethod.AutomaticInner or TabMethod.AutomaticOuter ? s.TabMethod : TabMethod.Automatic });
        });
        RegenerateTabs(op, notify: true);
        _session.Log(F("{0}: {1} holding tab(s) calculated.", op.Name, ToolpathOf(op)?.TabPlacements.Count ?? 0));
    }

    /// <summary>Holding Tabs ▸ Add Tab at the source shape point nearest to <paramref name="screen"/>.</summary>
    public void AddTabAt(Point screen)
    {
        if (InspectedProfile is not { } op) return;
        var w = _view.ToWorld(screen);
        if (HoldingTabTools.NearestShape(_session!.Document, op, w) is not { } shape)
        {
            _session.Log(F("{0}: no closed shape to put a tab on.", op.Name));
            return;
        }
        _session.Execute(T("Add tab"), () =>
        {
            HoldingTabTools.MakeManual(op, ToolpathOf(op));
            op.Tabs.Add(HoldingTabTools.CreateTab(shape.Id, shape.Outline, shape.Path, w));
        });
        if (Settings.TabDragToolpathRefresh) RegenerateTabs(op, notify: false);
        InvalidateVisual();
    }

    /// <summary>Holding Tabs ▸ Remove Tab under <paramref name="screen"/>. Returns false if there is none.</summary>
    public bool RemoveTabAt(Point screen)
    {
        if (InspectedProfile is not { } op || TabAt(screen) is not { } marker) return false;
        var key = (marker.Tab.ParentEntityID, marker.Tab.ParametricPoint);
        _session!.Execute(T("Remove tab"), () =>
        {
            HoldingTabTools.MakeManual(op, ToolpathOf(op));
            op.Tabs.RemoveAll(t => t.ParentEntityID == key.ParentEntityID && Math.Abs(t.ParametricPoint - key.ParametricPoint) < 1e-9);
        });
        if (Settings.TabDragToolpathRefresh) RegenerateTabs(op, notify: false);
        InvalidateVisual();
        return true;
    }

    private void RenderTabs(DrawingContext dc)
    {
        if (InspectedProfile is not { } op) return;
        var fill = new SolidColorBrush(Color.FromArgb(70, 255, 215, 0));
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(255, 215, 0)), 1.5);
        var dragPen = new Pen(Brushes.White, 2);
        var bad = new Pen(Brushes.Red, 2);
        var z = op.TargetDepth.Value;
        foreach (var m in TabMarkers(op))
        {
            var corners = m.Corners();
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(_view.ToScreen(corners[0].ToPoint3(z)), true);
                for (var i = 1; i < 4; i++) ctx.LineTo(_view.ToScreen(corners[i].ToPoint3(z)));
                ctx.EndFigure(true);
            }
            dc.DrawGeometry(fill, ReferenceEquals(m.Tab, _dragTab) ? dragPen : pen, geo);
            if (m.Pending) DrawCross(dc, _view.ToScreen(m.Center.ToPoint3(z)), bad, Math.Max(5, _view.ToScreenLength(m.Breadth / 2)));
        }
    }

    private void UpdateHoverCursor(Point screen)
    {
        var over = _tool is SelectTool && InspectedProfile != null && TabAt(screen) != null;
        Cursor = over || _dragTab != null ? MoveCursor : _spaceHeld ? new Cursor(StandardCursorType.Hand)
            : _tool.PicksPoints ? PointCursor : Cursor.Default;
    }

    // ----------------------------------------------------------------- nesting

    private void RenderNests(DrawingContext dc)
    {
        if (!Settings.ShowNests || _session?.Inspected is not Part part) return;
        if (part.Nesting.NestMethod == NestMethod.None || part.NestingItems.Count == 0) return;
        var doc = _session.Document;
        var outline = new Pen(new SolidColorBrush(Color.FromArgb(200, 230, 230, 230)), 1, new DashStyle([4, 3], 0));
        var extentPen = new Pen(new SolidColorBrush(Color.FromArgb(140, 255, 120, 120)), 1, new DashStyle([2, 3], 0));
        var marker = new SolidColorBrush(Colors.Red);
        var extents = NestingLayout.PartExtents(doc, part, _session.Toolpaths);
        var entities = part.Operations.Where(o => o.Enabled).SelectMany(o => o.PrimitiveIds).Distinct()
            .Select(doc.FindEntity).OfType<Entity>().ToList();
        var tol = FlattenTolerance;
        var index = 0;
        foreach (var m in NestingLayout.CopyTransforms(part))
        {
            index++;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                foreach (var path in entities.Where(e => e is not SurfaceEntity { IsLarge: true }).SelectMany(e => e.ToPaths()))
                {
                    if (path.Count < 2) continue;
                    var pts = path.Transformed(m).Flatten(tol);
                    ctx.BeginFigure(_view.ToScreen(pts[0]), false);
                    for (var i = 1; i < pts.Count; i++) ctx.LineTo(_view.ToScreen(pts[i]));
                    ctx.EndFigure(path.Closed);
                }
                foreach (var (from, to, kind) in part.Operations.Where(o => o.Enabled).Select(ToolpathOf).OfType<Toolpath>()
                             .SelectMany(tp => tp.DisplaySegments(tol)))
                {
                    if (kind == MoveKind.Rapid) continue;
                    ctx.BeginFigure(_view.ToScreen(m.Transform(from.XY)), false);
                    ctx.LineTo(_view.ToScreen(m.Transform(to.XY)));
                    ctx.EndFigure(false);
                }
            }
            dc.DrawGeometry(null, outline, geo);
            if (extents.IsEmpty) continue;
            var corners = new[] { extents.Min.XY, new Point2(extents.Max.X, extents.Min.Y), extents.Max.XY, new Point2(extents.Min.X, extents.Max.Y) }
                .Select(c => _view.ToScreen(m.Transform(c))).ToArray();
            for (var i = 0; i < 4; i++) dc.DrawLine(extentPen, corners[i], corners[(i + 1) % 4]);
            // Red triangle at the copy's base corner, with its machining order number.
            var b = corners[0];
            var tri = new StreamGeometry();
            using (var ctx = tri.Open())
            {
                ctx.BeginFigure(b, true);
                ctx.LineTo(new Point(b.X + 12, b.Y));
                ctx.LineTo(new Point(b.X, b.Y - 12));
                ctx.EndFigure(true);
            }
            dc.DrawGeometry(marker, null, tri);
            var text = new FormattedText(index.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, Typeface.Default, 11, Brushes.White);
            dc.DrawText(text, new Point(b.X + 3, b.Y - 26));
        }
    }

    // ----------------------------------------------------------------- machining origin

    /// <summary>
    /// The machining origins (the point that becomes X0 Y0 in the G-code), of the drawing and of parts that have their
    /// own, as the usual datum symbol: a circle with two filled quarters and a cross; a part's with its name.
    /// </summary>
    private void RenderMachiningOrigins(DrawingContext dc)
    {
        var doc = _session!.Document;
        var origins = new List<(Point2 At, string? Label)>();
        if (doc.Machining.MachiningOrigin.Point is { } o) origins.Add((o.XY, null));
        foreach (var part in doc.Parts)
            if (part.MachiningOrigin.Point is { } p && !origins.Any(x => x.At.AlmostEquals(p.XY) && x.Label == null))
                origins.Add((p.XY, part.Name));
        if (origins.Count == 0) return;
        var colour = Color.FromRgb(255, 170, 0);
        var brush = new SolidColorBrush(colour);
        var pen = new Pen(brush, 1.5);
        const double r = 7;
        foreach (var (at, label) in origins)
        {
            var c = _view.ToScreen(at);
            dc.DrawEllipse(null, pen, c, r, r);
            // The quarters to the upper right and lower left.
            foreach (var (from, to) in new[] { (0.0, -Math.PI / 2), (Math.PI, Math.PI / 2) })
            {
                var quarter = new StreamGeometry();
                using (var ctx = quarter.Open())
                {
                    ctx.BeginFigure(c, true);
                    ctx.LineTo(new Point(c.X + r * Math.Cos(from), c.Y + r * Math.Sin(from)));
                    ctx.ArcTo(new Point(c.X + r * Math.Cos(to), c.Y + r * Math.Sin(to)), new Size(r, r), 0, false, SweepDirection.CounterClockwise);
                    ctx.EndFigure(true);
                }
                dc.DrawGeometry(brush, null, quarter);
            }
            dc.DrawLine(pen, new Point(c.X - 2 * r, c.Y), new Point(c.X + 2 * r, c.Y));
            dc.DrawLine(pen, new Point(c.X, c.Y - 2 * r), new Point(c.X, c.Y + 2 * r));
            if (label != null)
                dc.DrawText(new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 11, brush),
                    new Point(c.X + r + 3, c.Y + 3));
        }
    }

    // ----------------------------------------------------------------- toolpath view filter

    /// <summary>
    /// Operations and parts selected in the tree together with the inspected one: "selected only" shows the toolpaths of
    /// all of them (reported in the cnc-aus-holz.at forum: only the first one's were shown).
    /// </summary>
    public IReadOnlyCollection<object> SelectedInTree { get; set; } = [];

    private IEnumerable<(Part Part, MachineOp Op, Toolpath Tp)> VisibleToolpaths()
    {
        bool Selected(object item) => ReferenceEquals(_session!.Inspected, item) || SelectedInTree.Any(s => ReferenceEquals(s, item));
        var session = _session!;
        foreach (var part in session.Document.Parts)
        {
            if (!part.Enabled) continue;
            foreach (var op in part.Operations)
            {
                if (!op.Enabled || !session.Toolpaths.TryGetValue(op, out var tp)) continue;
                if (Settings.ToolpathVisibilitySelectedOnly && !Selected(op) && !Selected(part)) continue;
                yield return (part, op, tp);
            }
        }
    }

    /// <summary>All visible toolpath paths in execution order, with the distinct Z levels (top first).</summary>
    public (List<ToolpathPath> Paths, List<double> ZLevels) FilterPaths()
    {
        if (_session == null) return ([], []);
        var paths = VisibleToolpaths().SelectMany(t => t.Tp.Paths(FlattenTolerance)).ToList();
        var levels = new List<double>();
        foreach (var z in paths.Select(p => p.Z).OrderByDescending(z => z))
            if (levels.Count == 0 || Math.Abs(levels[^1] - z) > 1e-6) levels.Add(z);
        return (paths, levels);
    }

    private static int LevelIndex(List<double> levels, double z)
    {
        for (var i = 0; i < levels.Count; i++)
            if (Math.Abs(levels[i] - z) <= 1e-6) return i + 1;
        return levels.Count;
    }

    private void RenderFilteredToolpaths(DrawingContext dc)
    {
        var f = Settings.Filter;
        var (paths, levels) = FilterPaths();
        var a = (byte)Math.Clamp(f.Alpha * 255, 0, 255);
        Pen P(Color c, IDashStyle? dash = null) => new(new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B)), f.LineWidth, dash);
        var cutPen = P(Settings.ToolpathColor);
        var arcPen = P(Settings.ToolpathArcColor);
        var rapidPen = P(Settings.RapidColor, DashStyle.Dash);
        var donePen = P(f.CutColor);
        var highlightPen = P(f.HighlightColor);
        highlightPen.Thickness = f.LineWidth + 1;

        var n = Math.Clamp(f.Index, 1, Math.Max(1, paths.Count));
        var zn = Math.Clamp(f.ZIndex, 1, Math.Max(1, levels.Count));
        for (var idx = 0; idx < paths.Count; idx++)
        {
            var path = paths[idx];
            var number = idx + 1;
            var look = f.LookOf(number, LevelIndex(levels, path.Z), n, zn);
            if (look == ToolpathFilterLook.Hidden) continue;
            // null = normal colours
            IPen? pen = look == ToolpathFilterLook.Cut ? donePen : look == ToolpathFilterLook.Current ? highlightPen : null;
            foreach (var (from, to, kind) in path.Segments)
            {
                if (kind == MoveKind.Rapid)
                {
                    if (Settings.ShowRapids) dc.DrawLine(rapidPen, _view.ToScreen(from), _view.ToScreen(to));
                    continue;
                }
                dc.DrawLine(pen ?? (kind == MoveKind.Feed ? cutPen : arcPen), _view.ToScreen(from), _view.ToScreen(to));
            }
        }
    }
}

/// <summary>Settings of the Toolpath View Filter window (Ctrl+F).</summary>
public sealed class ToolpathFilterSettings
{
    public bool IndexEnabled { get; set; }
    /// <summary>1-based path number in execution order.</summary>
    public int Index { get; set; } = 1;
    public bool ZEnabled { get; set; }
    /// <summary>1-based Z level, counted from the top.</summary>
    public int ZIndex { get; set; } = 1;
    public bool ShowCut { get; set; } = true;
    public Color CutColor { get; set; } = Color.FromRgb(90, 170, 255);
    public bool Highlight { get; set; } = true;
    public Color HighlightColor { get; set; } = Colors.Yellow;
    public double LineWidth { get; set; } = 1;
    public double Alpha { get; set; } = 1;

    public bool Active => IndexEnabled || ZEnabled;

    /// <summary>
    /// How a path appears when path <paramref name="index"/> and Z level <paramref name="zLevel"/> (both 1-based) are
    /// chosen: what comes before them is already cut, what comes after them is not shown yet.
    /// </summary>
    public ToolpathFilterLook LookOf(int number, int level, int index, int zLevel)
    {
        var current = Highlight ? ToolpathFilterLook.Current : ToolpathFilterLook.Normal;
        var cut = ShowCut ? ToolpathFilterLook.Cut : ToolpathFilterLook.Hidden;
        if (IndexEnabled)
        {
            if (number > index || (ZEnabled && level > zLevel)) return ToolpathFilterLook.Hidden;
            return number < index ? cut : current;
        }
        if (!ZEnabled) return ToolpathFilterLook.Normal;
        return level > zLevel ? ToolpathFilterLook.Hidden : level < zLevel ? cut : current;
    }
}

/// <summary>Appearance of a toolpath in the Toolpath View Filter.</summary>
public enum ToolpathFilterLook { Hidden, Normal, Cut, Current }
