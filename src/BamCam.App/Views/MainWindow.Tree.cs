using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BamCam.App.Drawing;
using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

public partial class MainWindow
{
    private bool _syncingTree;
    private readonly HashSet<string> _collapsed = [];
    private readonly Dictionary<object, TreeViewItem> _treeItems = new(ReferenceEqualityComparer.Instance);

    private static string NodeKey(object o) => o switch
    {
        Layer l => "L:" + l.Name,
        Part p => "P:" + p.Name,
        string s => "S:" + s,
        _ => o.GetType().Name,
    };

    /// <summary>Hidden layers and disabled parts and operations: light grey and in italics, so that they also stand out without the colour.</summary>
    private static readonly IBrush DimmedText = new SolidColorBrush(Color.FromRgb(150, 150, 150));

    private TreeViewItem Node(object tag, string text, IBrush? swatch = null, bool dimmed = false, bool bold = false, bool expandable = false)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        if (swatch != null)
            header.Children.Add(new Rectangle { Width = 10, Height = 10, Fill = swatch, Stroke = Brushes.Gray, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(new TextBlock
        {
            Text = text, Foreground = dimmed ? DimmedText : Brushes.Black,
            FontStyle = dimmed ? FontStyle.Italic : FontStyle.Normal,
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center,
        });
        var item = new TreeViewItem { Header = header, Tag = tag };
        if (expandable)
        {
            var key = NodeKey(tag);
            item.IsExpanded = !_collapsed.Contains(key);
            item.PropertyChanged += (_, e) =>
            {
                if (e.Property != TreeViewItem.IsExpandedProperty) return;
                if (item.IsExpanded) _collapsed.Remove(key);
                else _collapsed.Add(key);
            };
        }
        item.ContextMenu = ContextMenuFor(tag);
        _treeItems[tag] = item;
        return item;
    }

    private void RebuildTree()
    {
        _syncingTree = true;
        _treeItems.Clear();
        var doc = _session.Document;
        var root = Node(doc, doc.Name, bold: true, expandable: true);

        var layers = Node("Layers", T("Layers"), expandable: true);
        foreach (var layer in doc.Layers)
        {
            var active = layer.Name == doc.ActiveLayerName;
            var text = layer.Name + (active ? "  ◄" : "") + (layer.Locked ? "  " + T("(locked)") : "");
            var c = layer.Color;
            var ln = Node(layer, text, new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)), dimmed: !layer.Visible, expandable: true);
            // Large layers: avoid building thousands of nodes.
            foreach (var e in layer.Entities.Take(2000))
                ln.Items.Add(Node(e, F("{0} ({1})", T(e.TypeName), e.Id) + (e.Hidden ? "  " + T("(hidden)") : ""), dimmed: e.Hidden));
            if (layer.Entities.Count > 2000) ln.Items.Add(new TreeViewItem { Header = F("… {0} more", layer.Entities.Count - 2000) });
            layers.Items.Add(ln);
        }
        root.Items.Add(layers);

        var machining = Node(doc.Machining, T("Machining"), expandable: true);
        foreach (var part in doc.Parts)
        {
            var active = part.Name == doc.ActivePartName;
            var pn = Node(part, part.Name + (active ? "  ◄" : ""), dimmed: !part.Enabled, expandable: true);
            foreach (var op in part.Operations)
            {
                var hasPath = _session.Toolpaths.ContainsKey(op);
                pn.Items.Add(Node(op, op.Name + (op is UnsupportedOp ? $"  [{op.XmlName}]" : ""), dimmed: !op.Enabled || !part.Enabled, bold: hasPath));
            }
            machining.Items.Add(pn);
        }
        root.Items.Add(machining);

        DrawingTree.ItemsSource = null;
        DrawingTree.Items.Clear();
        DrawingTree.Items.Add(root);
        _syncingTree = false;
        SyncTreeSelection();
    }

    /// <summary>Operations with a toolpath are bold: brought up to date when toolpaths come or go, without building the tree again.</summary>
    private void ShowToolpathsInTree()
    {
        foreach (var (tag, item) in _treeItems)
            if (tag is MachineOp op && item.Header is StackPanel header)
                foreach (var text in header.Children.OfType<TextBlock>())
                    text.FontWeight = _session.Toolpaths.ContainsKey(op) ? FontWeight.SemiBold : FontWeight.Normal;
    }

    /// <summary>An operation just created: selected in the tree until the selection in the drawing changes (issue 26).</summary>
    private object? _treeFocus;

    /// <summary>Selects <paramref name="tag"/> in the drawing tree, scrolls to it and gives it the keyboard focus.</summary>
    private void ShowInTree(object tag)
    {
        _treeFocus = tag;
        SyncTreeSelection();
        if (_treeItems.TryGetValue(tag, out var item))
        {
            LeftTabs.SelectedIndex = 0;
            item.BringIntoView();
            item.Focus();
        }
    }

    private void SyncTreeSelection()
    {
        if (_syncingTree) return;
        _syncingTree = true;
        try
        {
            // A new operation is shown in the tree (as in CamBam, issue 26) while its objects stay selected in the drawing.
            var wanted = _treeFocus != null && ReferenceEquals(_session.Inspected, _treeFocus) ? [_treeFocus]
                : _session.Selection.Count > 0
                ? _session.Selection.Cast<object>().ToList()
                : _session.Inspected != null
                // Operations edited together stay selected with it (the tree is built again after each change).
                ? [_session.Inspected, .. ReferenceEquals(Properties.SelectedObject, _session.Inspected) ? Properties.OtherObjects : []]
                : [];
            DrawingTree.SelectedItems.Clear();
            foreach (var o in wanted)
                if (_treeItems.TryGetValue(o, out var item))
                {
                    DrawingTree.SelectedItems.Add(item);
                    if (wanted.Count == 1) item.BringIntoView();
                }
        }
        finally
        {
            _syncingTree = false;
        }
        View.Invalidate();
    }

    /// <summary>
    /// Enabled was changed in the properties of an operation or part: the other operations or parts selected with it in the
    /// drawing tree get the same state (the properties show only one of them).
    /// </summary>
    private void ApplyEnabledToTreeSelection(object? edited)
    {
        var tags = SelectedTags().ToList();
        if (edited == null || !tags.Contains(edited)) return;
        switch (edited)
        {
            case MachineOp op:
                foreach (var o in tags.OfType<MachineOp>()) o.Enabled = op.Enabled;
                break;
            case Part part:
                foreach (var p in tags.OfType<Part>()) p.Enabled = part.Enabled;
                break;
        }
    }

    /// <summary>
    /// The inspected object in the properties; an operation selected in the tree together with others is edited with
    /// them (their common values; reported in the cnc-aus-holz.at forum). So are several drawing objects selected
    /// together, e.g. the diameter of several circles (reported in the cnc-aus-holz.at forum).
    /// </summary>
    private void ShowInspectedInProperties()
    {
        View.SelectedInTree = _session.Inspected is MachineOp or Part && SelectedTags().Contains(_session.Inspected)
            ? SelectedTags().Where(t => t is MachineOp or Part).ToList() : [];
        if (_session.Inspected == null && _session.Selection.Count > 1)
        {
            Properties.SetSelectedObjects(_session.Selection.First(), _session.Selection.Skip(1));
            return;
        }
        var inspected = _session.Inspected ?? _session.Document;
        var tags = SelectedTags().ToList();
        var others = inspected is MachineOp op && tags.Contains(op) ? tags.OfType<MachineOp>().Where(o => o != op).Cast<object>().ToList() : [];
        Properties.SetSelectedObjects(inspected, others);
    }

    private IEnumerable<object> SelectedTags() =>
        DrawingTree.SelectedItems.OfType<TreeViewItem>().Select(i => i.Tag).Where(t => t != null)!;

    private void OnTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingTree) return;
        _syncingTree = true;
        try
        {
            var tags = SelectedTags().ToList();
            var entities = tags.OfType<Entity>().ToList();
            // Picking the objects of an operation: a layer stands for all its objects.
            if (_pickingOp != null && entities.Count == 0 && tags.OfType<Layer>().Any())
                entities = tags.OfType<Layer>().SelectMany(l => l.Entities).ToList();
            if (entities.Count > 0)
            {
                _session.Select(entities);
            }
            else if (tags.FirstOrDefault() is { } tag && tag is not string)
            {
                _session.ClearSelection();
                if (tag is Layer l) _session.Document.ActiveLayerName = l.Name;
                if (tag is Part p) _session.Document.ActivePartName = p.Name;
                if (tag is MachineOp op)
                {
                    var part = _session.Document.Parts.FirstOrDefault(x => x.Operations.Contains(op));
                    if (part != null) _session.Document.ActivePartName = part.Name;
                    _clipboardOp ??= null;
                }
                _session.Inspect(tag);
                // The same object inspected with others now selected with it (no change of the inspected object).
                ShowInspectedInProperties();
            }
        }
        finally
        {
            _syncingTree = false;
        }
        View.Invalidate();
    }

    private Layer? SelectedTreeLayer() => SelectedTags().OfType<Layer>().FirstOrDefault();

    private void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space when e.KeyModifiers == KeyModifiers.Control:
                foreach (var l in SelectedTags().OfType<Layer>()) l.Locked = !l.Locked;
                _session.NotifyChanged();
                e.Handled = true;
                break;
            case Key.Space:
                _session.Execute(T("Toggle"), () =>
                {
                    foreach (var t in SelectedTags())
                    {
                        if (t is Layer l) l.Visible = !l.Visible;
                        else if (t is Part p) p.Enabled = !p.Enabled;
                        else if (t is MachineOp op) op.Enabled = !op.Enabled;
                        // Objects too, as in CamBam (reported in the cnc-aus-holz.at forum).
                        else if (t is Entity entity) entity.Hidden = !entity.Hidden;
                    }
                });
                View.Invalidate();
                e.Handled = true;
                break;
            case Key.Delete:
                if (DeleteTreeItem()) e.Handled = true;
                break;
            case Key.F2:
                _ = RenameSelected();
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// A double-click on a drawing object edits it as a double-click in the drawing does (a sketch in the sketch mode,
    /// a text in its dialog, other objects by their points); a script object opens its script.
    /// </summary>
    private void OnTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        switch (SelectedTags().FirstOrDefault())
        {
            case ScriptEntity script:
                _ = EditScript(script);
                break;
            case Entity entity:
                EditInView(entity);
                View.Focus();
                break;
        }
    }

    private async Task EditTextEntity(TextEntity t)
    {
        var text = await Dialogs.EditText(this, T("Text"), t.Text);
        if (text == null) return;
        _session.Execute(T("Edit text"), () =>
        {
            t.Text = text;
            t.InvalidateOutlines();
        });
    }

    /// <summary>Deletes selected layers, parts or operations; returns false if no such item was selected.</summary>
    private bool DeleteTreeItem()
    {
        var tags = SelectedTags().ToList();
        if (!tags.Any(t => t is Layer or Part or MachineOp)) return false;
        var doc = _session.Document;
        _session.Execute(T("Delete"), () => doc.DeleteWithDimensions(() =>
        {
            foreach (var t in tags)
            {
                switch (t)
                {
                    case Layer l when doc.Layers.Count > 1:
                        doc.Layers.Remove(l);
                        if (doc.ActiveLayerName == l.Name) doc.ActiveLayerName = doc.Layers[0].Name;
                        break;
                    case Part p:
                        doc.Parts.Remove(p);
                        foreach (var op in p.Operations) _session.Toolpaths.Remove(op);
                        break;
                    case MachineOp op:
                        foreach (var p in doc.Parts) p.Operations.Remove(op);
                        _session.Toolpaths.Remove(op);
                        break;
                }
            }
        }));
        _session.Inspect(null);
        return true;
    }

    private async Task RenameSelected()
    {
        var tag = SelectedTags().FirstOrDefault() ?? _session.Inspected;
        string? current = tag switch
        {
            Layer l => l.Name,
            Part p => p.Name,
            MachineOp op => op.Name,
            CadDocument d => d.Name,
            _ => null,
        };
        if (current == null) return;
        var name = await Dialogs.Prompt(this, T("Rename"), T("New name:"), current);
        if (string.IsNullOrWhiteSpace(name) || name == current) return;
        var doc = _session.Document;
        _session.Execute(T("Rename"), () =>
        {
            switch (tag)
            {
                case Layer l:
                    if (doc.ActiveLayerName == l.Name) doc.ActiveLayerName = name;
                    l.Name = name;
                    break;
                case Part p:
                    if (doc.ActivePartName == p.Name) doc.ActivePartName = name;
                    p.Name = name;
                    break;
                case MachineOp op: op.Name = name; break;
                case CadDocument d: d.Name = name; break;
            }
        });
    }

    private ContextMenu? ContextMenuFor(object tag)
    {
        var doc = _session.Document;
        var menu = new ContextMenu();
        void Add(string header, Action a)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => a();
            menu.Items.Add(mi);
        }
        void Sep() => menu.Items.Add(new Separator());
        // Enable / Disable: with several parts or operations selected in the tree, this one among them, all of them get the
        // state this one gets. The selection is read when the menu opens (the menu is built with the tree).
        void ToggleEnabled<TItem>(TItem clicked, Func<bool> enabled, string enable1, string disable1, string enableN, string disableN, string undo)
            where TItem : class
        {
            var item = new MenuItem();
            List<TItem> Targets() => SelectedTags().OfType<TItem>().Contains(clicked) ? SelectedTags().OfType<TItem>().ToList() : [clicked];
            void Update()
            {
                var n = Targets().Count;
                item.Header = n > 1 ? F(enabled() ? disableN : enableN, n) : T(enabled() ? disable1 : enable1);
            }
            Update();
            menu.Opening += (_, _) => Update();
            item.Click += (_, _) =>
            {
                var targets = Targets();
                var value = !enabled();
                _session.Execute(undo, () =>
                {
                    foreach (var t in targets)
                        switch (t)
                        {
                            case Part p: p.Enabled = value; break;
                            case MachineOp o: o.Enabled = value; break;
                        }
                });
            };
            menu.Items.Add(item);
        }

        switch (tag)
        {
            case "Layers":
            case Layer:
                var layer = tag as Layer;
                Add(T("New Layer"), () =>
                {
                    var l = new Layer(doc.UniqueLayerName()) { Color = _settings.DefaultLayerColor };
                    _session.Execute(T("New layer"), () =>
                    {
                        doc.Layers.Add(l);
                        doc.ActiveLayerName = l.Name;
                    });
                });
                if (layer == null) break;
                Add(T("Set As Active Layer"), () => { doc.ActiveLayerName = layer.Name; _session.NotifyChanged(); });
                Sep();
                Add(layer.Visible ? T("Hide") : T("Show"), () => _session.Execute(T("Toggle layer"), () => layer.Visible = !layer.Visible));
                Add(T("Hide All But This"), () => _session.Execute(T("Hide layers"), () => { foreach (var l in doc.Layers) l.Visible = l == layer; }));
                Add(T("Show All"), () => _session.Execute(T("Show layers"), () => { foreach (var l in doc.Layers) l.Visible = true; }));
                Add(layer.Locked ? T("Unlock") : T("Lock"), () => _session.Execute(T("Lock layer"), () => layer.Locked = !layer.Locked));
                Sep();
                Add(T("Select All On Layer"), () => _session.Select(layer.Entities));
                Add(T("Clear"), () => _session.Execute(T("Clear layer"), () =>
                    doc.DeleteWithDimensions(() => { foreach (var e in layer.Entities.ToList()) doc.RemoveEntity(e); })));
                Add(T("Paste"), () => _ = Paste());
                Add(T("Rename"), () => _ = RenameSelected());
                Add(T("Delete"), () => { if (doc.Layers.Count > 1) _session.Execute(T("Delete layer"), () => doc.DeleteWithDimensions(() => doc.Layers.Remove(layer))); });
                break;

            case MachiningOptions:
                Add(T("Generate Toolpaths"), () => GenerateToolpaths());
                Add(T("Produce Gcode"), () => _ = ProduceGCode(PostScope.All));
                Add(T("Edit Gcode"), EditGCode);
                Add(T("Browse Gcode Folder"), BrowseGCodeFolder);
                Sep();
                Add(T("New Part"), NewPart);
                Add(T("Set Machining Origin"), () => View.SetTool(new PickPointTool(T("Select machining origin"),
                    p => _session.Execute(T("Set origin"), () => doc.Machining.MachiningOrigin = new OptionalPoint(p.ToPoint3())))));
                break;

            case Part part:
                Add(T("Generate Toolpaths"), () => GenerateToolpaths(new PostScope(part)));
                Add(T("Produce Gcode"), () => _ = ProduceGCode(new PostScope(part)));
                Sep();
                ToggleEnabled(part, () => part.Enabled, "Enable", "Disable", "Enable {0} Parts", "Disable {0} Parts", T("Toggle part"));
                Add(T("Set As Active Part"), () => { doc.ActivePartName = part.Name; _session.NotifyChanged(); });
                Add(T("Paste"), () => _ = Paste(part));
                Add(T("Rename"), () => _ = RenameSelected());
                Add(T("Delete"), () => _session.Execute(T("Delete part"), () => doc.Parts.Remove(part)));
                break;

            case MachineOp op:
                Add(T("Generate Toolpaths"), () => GenerateToolpaths(new PostScope(Operation: op)));
                Add(T("Produce Gcode"), () => _ = ProduceGCode(new PostScope(doc.Parts.FirstOrDefault(p => p.Operations.Contains(op)), op)));
                Sep();
                ToggleEnabled(op, () => op.Enabled, "Enable MOP", "Disable MOP", "Enable {0} MOPs", "Disable {0} MOPs", T("Toggle MOP"));
                Add(T("Select Drawing Objects"), () => PickOperationObjects(op));
                Add(T("Set Start Point"), () => PickStartPoint([op]));
                if (op is PlasmaOp plasma)
                {
                    // Start point per shape (issue 27): the toolpath is generated again after each click, to show the lead-in.
                    Add(T("Set Start Points of the Shapes"), () =>
                    {
                        _session.Inspect(plasma);
                        View.SetTool(new ShapeStartTool(plasma, () => GenerateToolpaths(new PostScope(Operation: plasma))));
                    });
                    Add(T("Clear Start Points of the Shapes"), () =>
                    {
                        _session.Execute(T("Clear start points"), () => plasma.ShapeStarts.Set(""));
                        GenerateToolpaths(new PostScope(Operation: plasma));
                    });
                }
                // The operations selected with it in the tree too; Paste puts them after the operation or into the part chosen then.
                Add(T("Copy"), () => _ = CopyOperations(SelectedTags().Contains(op) ? SelectedOperations()! : [op]));
                Add(T("Paste"), () => _ = Paste(op));
                Add(T("Paste Format"), () => { _session.Inspect(op); PasteFormat(); });
                Add(T("Save As CAM Style..."), () => SaveAsStyle(op));
                Add(T("Duplicate"), () =>
                {
                    var part = doc.Parts.First(p => p.Operations.Contains(op));
                    var clone = op.CloneOp();
                    clone.Name = UniqueOpName(op);
                    // A smaller tool chosen in the copy later makes it rest machining after this one.
                    _duplicatedTool.AddOrUpdate(clone, new System.Runtime.CompilerServices.StrongBox<double>(op.EffectiveToolDiameter(doc)));
                    _session.Execute(T("Duplicate MOP"), () => part.Operations.Insert(part.Operations.IndexOf(op) + 1, clone));
                    // On to the copy at once, so that its values are the ones edited next (as after inserting one).
                    _session.Inspect(clone);
                    ShowInTree(clone);
                });
                Add(T("Move Up"), () => MoveOp(op, -1));
                Add(T("Move Down"), () => MoveOp(op, 1));
                Add(T("Reset To Defaults"), () => _session.Execute(T("Reset MOP"), op.ResetToDefaults));
                Add(T("Toolpaths To Geometry"), () => ToolpathToGeometry(op));
                Sep();
                Add(T("Rename"), () => _ = RenameSelected());
                Add(T("Delete"), () => _session.Execute(T("Delete MOP"), () => { foreach (var p in doc.Parts) p.Operations.Remove(op); }));
                break;

            case Entity e:
                // Built when opened: the full object menu is large and the tree can hold thousands of objects.
                menu.Items.Add(new MenuItem { Header = "..." });
                menu.Opening += (_, _) =>
                {
                    var current = doc.FindEntity(e.Id) ?? e;
                    if (!_session.Selection.Contains(current)) _session.Select([current]);
                    menu.Items.Clear();
                    foreach (var i in ObjectMenuItems(current)) menu.Items.Add(i is "-" ? new Separator() : i);
                };
                break;

            default:
                return null;
        }
        return menu;
    }

    private void MoveOp(MachineOp op, int delta)
    {
        var part = _session.Document.Parts.First(p => p.Operations.Contains(op));
        var i = part.Operations.IndexOf(op);
        var j = Math.Clamp(i + delta, 0, part.Operations.Count - 1);
        if (i == j) return;
        _session.Execute(T("Move MOP"), () => part.Operations.Move(i, j));
    }

    private void ToolpathToGeometry(MachineOp op)
    {
        if (!_session.Toolpaths.TryGetValue(op, out var tp))
        {
            Log(T("Generate toolpaths first."));
            return;
        }
        var verts = new List<Vertex>();
        var created = new List<PolylineEntity>();
        Point3? pos = null;
        void Flush()
        {
            if (verts.Count > 1) created.Add(new PolylineEntity(new Path2(verts.ToList(), false)));
            verts.Clear();
        }
        foreach (var m in tp.Moves.Where(m => m.IsMotion))
        {
            if (m.Kind == MoveKind.Rapid)
            {
                Flush();
                pos = m.To;
                continue;
            }
            if (verts.Count == 0 && pos is { } p) verts.Add(new Vertex(p));
            if (m.IsArc && verts.Count > 0)
            {
                var from = verts[^1].Point;
                var a0 = (from.XY - m.Center).Angle;
                var a1 = (m.To.XY - m.Center).Angle;
                var sweep = m.Kind == MoveKind.ArcCCW ? Angles.Normalize(a1 - a0) : -Angles.Normalize(a0 - a1);
                if (Math.Abs(sweep) < 1e-9) sweep = m.Kind == MoveKind.ArcCCW ? Angles.TwoPi : -Angles.TwoPi;
                // Split into halves to keep bulges well-conditioned.
                var r = Point2.Distance(from.XY, m.Center);
                var mid = m.Center + Point2.FromAngle(a0 + sweep / 2, r);
                verts[^1] = verts[^1] with { Bulge = Math.Tan(sweep / 8) };
                verts.Add(new Vertex(mid.ToPoint3((from.Z + m.To.Z) / 2), Math.Tan(sweep / 8)));
            }
            verts.Add(new Vertex(m.To));
            pos = m.To;
        }
        Flush();
        _session.Execute(T("Toolpaths to geometry"), () => { foreach (var c in created) _session.Document.AddEntity(c); });
        Log(F("{0} polyline(s) created from {1}.", created.Count, op.Name));
    }

    /// <summary>The nodes of the system tree with a key that stays the same when the tree is built again.</summary>
    private static IEnumerable<(string Key, TreeViewItem Item)> SystemNodes(IEnumerable<object?> items, string path = "")
    {
        var index = 0;
        foreach (var item in items.OfType<TreeViewItem>())
        {
            var key = path + "/" + item.Tag switch
            {
                CamStyleLibrary l => l.Name,
                CamStyle s => s.Name,
                ToolLibrary l => l.Name,
                ToolDefinition t => t.Index.ToString(CultureInfo.InvariantCulture),
                PlasmaCutTable t => t.Name,
                PlasmaCutData d => d.Name,
                PostProcessorDefinition p => p.Name,
                _ => "#" + index.ToString(CultureInfo.InvariantCulture),
            };
            index++;
            yield return (key, item);
            foreach (var child in SystemNodes(item.Items, key)) yield return child;
        }
    }

    /// <summary>The system tree is being built: its selection is put back, not chosen by the user.</summary>
    private bool _buildingSystemTree;

    /// <summary>
    /// Builds the system tree again. Branches stay open or closed as they are, and the chosen entry stays chosen
    /// (reported in the cnc-aus-holz.at forum: Tools and Post Processors opened after every change).
    /// </summary>
    /// <param name="select">The entry to show and choose, e.g. a new style.</param>
    private void BuildSystemTree(object? select = null)
    {
        var expanded = new Dictionary<string, bool>();
        foreach (var (key, item) in SystemNodes(SystemTree.Items)) expanded[key] = item.IsExpanded;
        var selected = SystemTree.SelectedItem as TreeViewItem;
        var selectedKey = SystemNodes(SystemTree.Items).FirstOrDefault(n => n.Item == selected).Key;
        select ??= selected?.Tag;

        _buildingSystemTree = true;
        try
        {
            SystemTree.Items.Clear();
            FillSystemTree();
            var nodes = SystemNodes(SystemTree.Items).ToList();
            foreach (var (key, item) in nodes)
                if (expanded.TryGetValue(key, out var open)) item.IsExpanded = open;
            // The same entry, or after the libraries were read again the one of the same name.
            var chosen = nodes.FirstOrDefault(n => select != null && ReferenceEquals(n.Item.Tag, select));
            if (chosen.Item == null) chosen = nodes.FirstOrDefault(n => n.Key == selectedKey);
            if (chosen.Item is not { } node) return;
            if (!ReferenceEquals(select, selected?.Tag))
                for (var parent = node.Parent as TreeViewItem; parent != null; parent = parent.Parent as TreeViewItem) parent.IsExpanded = true;
            SystemTree.SelectedItem = node;
            Dispatcher.UIThread.Post(() => node.BringIntoView(), DispatcherPriority.Background);
        }
        finally
        {
            _buildingSystemTree = false;
        }
    }

    private static string StyleHeader(CamStyle s) => s.ToString() + (s.ParentStyle.Length > 0 ? $"  ← {s.ParentStyle}" : "");

    private void FillSystemTree()
    {
        SystemTree.Items.Add(new TreeViewItem { Header = T("Configuration"), Tag = _settings });
        var posts = new TreeViewItem { Header = T("Post Processors"), IsExpanded = true };
        foreach (var p in _system.Posts)
        {
            var src = _system.PostSources.GetValueOrDefault(p);
            var item = new TreeViewItem
            {
                Header = p.Name + (p.Name == _system.DefaultPostName ? "  ◄" : "") + (src == null ? "  " + T("(built-in)") : ""),
                Tag = p,
            };
            ToolTip.SetTip(item, src ?? T("Built into BamCam"));
            var menu = new ContextMenu();
            var setDefault = new MenuItem { Header = T("Set As Default") };
            setDefault.Click += (_, _) =>
            {
                _system.DefaultPostName = p.Name;
                _settings.DefaultPostProcessor = p.Name;
                SaveSettings();
                BuildSystemTree();
            };
            menu.Items.Add(setDefault);
            item.ContextMenu = menu;
            posts.Items.Add(item);
        }
        SystemTree.Items.Add(posts);

        var styles = new TreeViewItem { Header = T("CAM Styles"), IsExpanded = true };
        styles.ContextMenu = new ContextMenu { ItemsSource = new[] { Item("New Style Library...", NewStyleLibrary) } };
        foreach (var lib in CamLibraries.StyleLibraries)
        {
            var own = IsOwnLibrary(lib.SourcePath, "styles");
            var li = new TreeViewItem { Header = lib.Name + (own ? "" : "  " + T("(read-only)")), Tag = lib };
            ToolTip.SetTip(li, lib.SourcePath);
            li.ContextMenu = new ContextMenu
            {
                ItemsSource = own
                    ? new[] { Item("New Style...", () => NewStyle(lib, null)), Item("Delete Style Library...", () => DeleteStyleLibrary(lib)) }
                    : new[] { Item("Copy to BamCam (editable)", () => CopyLibrary(lib.SourcePath, "styles")) },
            };
            foreach (var s in lib.Styles)
            {
                var si = new TreeViewItem { Header = StyleHeader(s), Tag = s };
                si.DoubleTapped += (_, _) => EditStyle(lib, s);
                var items = new List<object> { Item(own ? "Edit Style..." : "Show Style...", () => EditStyle(lib, s)) };
                if (own)
                {
                    items.Add(Item("Paste Format", () => PasteFormatInto(lib, s)));
                    items.Add(Item("Duplicate Style...", () => NewStyle(lib, s)));
                    if (s.Name.Length > 0) items.Add(Item("Delete Style", () => DeleteStyle(lib, s)));
                }
                si.ContextMenu = new ContextMenu { ItemsSource = items };
                li.Items.Add(si);
            }
            styles.Items.Add(li);
        }
        SystemTree.Items.Add(styles);

        var tools = new TreeViewItem { Header = T("Tools"), IsExpanded = true };
        tools.ContextMenu = new ContextMenu { ItemsSource = new[] { Item("New Tool Library...", NewToolLibrary) } };
        foreach (var lib in CamLibraries.ToolLibraries)
        {
            var li = new TreeViewItem { Header = lib.Name + (IsOwnLibrary(lib) ? "" : "  " + T("(read-only)")), Tag = lib };
            ToolTip.SetTip(li, lib.SourcePath);
            li.ContextMenu = new ContextMenu
            {
                ItemsSource = IsOwnLibrary(lib)
                    ? new[] { Item("New Tool", () => NewTool(lib, null)) }
                    : new[] { Item("Copy to BamCam (editable)", () => CopyLibrary(lib.SourcePath, "tools")) },
            };
            foreach (var t in lib.Tools.OrderBy(t => t.Index))
            {
                var ti = new TreeViewItem { Header = t.ToString(), Tag = t };
                ti.DoubleTapped += (_, _) => EditTool(lib, t);
                ti.ContextMenu = new ContextMenu
                {
                    ItemsSource = IsOwnLibrary(lib)
                        ? new[] { Item("Edit Tool...", () => EditTool(lib, t)), Item("Duplicate Tool", () => NewTool(lib, t)), Item("Delete Tool", () => DeleteTool(lib, t)) }
                        : new[] { Item("Show Tool...", () => EditTool(lib, t)) },
                };
                li.Items.Add(ti);
            }
            tools.Items.Add(li);
        }
        SystemTree.Items.Add(tools);

        var plasma = new TreeViewItem { Header = T("Plasma Cut Data"), IsExpanded = false };
        plasma.ContextMenu = new ContextMenu { ItemsSource = new[] { Item("New Table...", () => NewCutTable(null)) } };
        foreach (var table in CamLibraries.PlasmaTables.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            var ti = new TreeViewItem { Header = $"{table.Name}  ({(table.Units == Core.Model.DrawingUnits.Inches ? "in" : "mm")})", Tag = table };
            ToolTip.SetTip(ti, table.SourcePath);
            var tableItems = new List<object> { Item("New Entry", () => NewCutData(table, null)), Item("Duplicate Table...", () => NewCutTable(table)) };
            if (!IsStartingTable(table))
            {
                tableItems.Add(Item("Rename Table...", () => RenameCutTable(table)));
                tableItems.Add(Item("Delete Table", () => DeleteCutTable(table)));
            }
            ti.ContextMenu = new ContextMenu { ItemsSource = tableItems };
            foreach (var entry in table.Entries)
            {
                ti.Items.Add(new TreeViewItem
                {
                    Header = entry.ToString(), Tag = entry,
                    ContextMenu = new ContextMenu
                    {
                        ItemsSource = new[] { Item("Duplicate Entry", () => NewCutData(table, entry)), Item("Delete Entry", () => DeleteCutData(table, entry)) },
                    },
                });
            }
            plasma.Items.Add(ti);
        }
        SystemTree.Items.Add(plasma);
    }

    private void OnSystemTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_buildingSystemTree) ShowSystemEntry();
    }

    /// <summary>The entry chosen in the system tree in the properties; a style with its own editor in their place.</summary>
    private void ShowSystemEntry()
    {
        var item = SystemTree.SelectedItem as TreeViewItem;
        var tag = item?.Tag;
        // An entry clicked at the edge of the tree, half of it hidden, is shown whole. Not one with entries below it: its
        // branch is as large as all of them, and the tree would jump.
        if (item is { ItemCount: 0 }) Dispatcher.UIThread.Post(() => item.BringIntoView(), DispatcherPriority.Background);
        if (tag is CamStyle style && CamLibraries.StyleLibraries.FirstOrDefault(l => l.Styles.Contains(style)) is { } library)
        {
            if (_stylePanel?.Style != style) ShowStyle(library, style);
        }
        else if (tag is PostProcessorDefinition or ToolDefinition or PlasmaCutData or AppSettings) Properties.SelectedObject = tag;
    }

    /// <summary>The next click in the drawing sets the start point of the operations.</summary>
    private void PickStartPoint(IReadOnlyList<MachineOp> ops) =>
        View.SetTool(new PickPointTool(T("Select start point"), p => _session.Execute(T("Set start point"), () =>
        {
            foreach (var op in ops) op.StartPoint.Set(new OptionalPoint(p.ToPoint3()));
        })));

    private ContextMenu ShowViewContextMenu(Point p)
    {
        // Like CamBam: right-clicking an object selects it (unless it is already part of the selection).
        // An object of the profile being edited: the profile stays the chosen operation, for its holding tabs (reported in
        // the cnc-aus-holz.at forum).
        var hits = View.HitTest(p);
        var profile = _session.Inspected as ProfileOp;
        var own = profile == null ? null : hits.FirstOrDefault(h => profile.PrimitiveIds.Contains(h.Id));
        var hit = own ?? hits.FirstOrDefault();
        if (hit != null && !_session.Selection.Contains(hit))
        {
            _session.Select([hit]);
            if (own != null) {
                _session.Inspect(profile);
                ShowInTree(profile!);
            }
            View.Invalidate();
        }
        var target = hit ?? (_session.Selection.Count == 1 ? _session.Selection.First() : null);

        var menu = new ContextMenu();
        void Add(object i) => menu.Items.Add(i is "-" ? new Separator() : i);
        if (_session.Selection.Count > 0)
            foreach (var i in ObjectMenuItems(target)) Add(i);
        else
        {
            Add(Item("Paste", () => _ = Paste()));
            Add(Item("Select All", () => { _session.SelectAll(); View.Invalidate(); }));
            Add("-");
            Add(Sub("Draw", DrawMenuItems()));
            Add(Sub("Machining", MachiningMenuItems()));
        }
        Add("-");
        Add(Sub("View", ViewMenuItems()));
        if (_session.Inspected is ProfileOp)
        {
            Add("-");
            var remove = new MenuItem { Header = T("Remove Tab"), IsEnabled = View.TabAt(p) != null };
            remove.Click += (_, _) => View.RemoveTabAt(p);
            Add(Sub("Holding Tabs",
                Item("Autocalc", View.AutocalcTabs),
                Item("Add Tab", () => View.AddTabAt(p)),
                remove));
        }
        menu.Open(View);
        return menu;
    }

    /// <summary>Hides or shows the selected objects, as one undo step. Hidden objects leave the selection.</summary>
    private void SetHidden(bool hidden)
    {
        var targets = _session.Selection.Where(e => e.Hidden != hidden).ToList();
        if (targets.Count == 0) return;
        _session.Execute(hidden ? T("Hide objects") : T("Show objects"), () => targets.ForEach(e => e.Hidden = hidden));
        if (hidden) _session.Select([]);
        Log(hidden ? F("{0} object(s) hidden. View > Show All Objects shows them again.", targets.Count)
            : F("{0} object(s) shown.", targets.Count));
        View.Invalidate();
    }

    /// <summary>Shows all hidden objects again (View menu), as one undo step.</summary>
    private void ShowAllObjects()
    {
        var hidden = _session.Document.AllEntities().Where(e => e.Hidden).ToList();
        if (hidden.Count == 0)
        {
            Log(T("No objects are hidden."));
            return;
        }
        _session.Execute(T("Show objects"), () => hidden.ForEach(e => e.Hidden = false));
        Log(F("{0} object(s) shown.", hidden.Count));
        View.Invalidate();
    }

    /// <summary>
    /// The context menu's Properties: the object in the properties, which are opened again when they were pushed (almost)
    /// out of sight, and whose heading lights up (reported in the cnc-aus-holz.at forum: it seemed to do nothing).
    /// </summary>
    private void ShowProperties(Entity target)
    {
        _session.Inspect(target);
        if (MainGrid.ColumnDefinitions[0].ActualWidth < 200) MainGrid.ColumnDefinitions[0].Width = new GridLength(310);
        if (Properties.Parent is Grid left && Properties.Bounds.Height < 150)
        {
            left.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
            left.RowDefinitions[2].Height = new GridLength(1.2, GridUnitType.Star);
        }
        Properties.Flash();
    }

    /// <summary>
    /// Context menu for selected drawing objects (drawing view and object tree): clipboard, point editing,
    /// properties and the complete Edit / Transform / Machining menus.
    /// </summary>
    private object[] ObjectMenuItems(Entity? target)
    {
        var items = new List<object>();
        if (target is PolylineEntity or LineEntity or PointListEntity or SplineEntity)
            items.Add(Item("Edit _Points...", () => EditPoints(target)));
        if (target != null)
        {
            items.Add(Item(target is TextEntity ? "Edit _Text..." : "Edit In _Drawing", () => EditInView(target)));
            items.Add(Item("P_roperties", () => ShowProperties(target)));
        }
        // Hidden objects are only reached in the tree: there they can be shown again.
        if (_session.Selection.Any(e => e.Hidden)) items.Add(Item("_Show", () => SetHidden(false)));
        if (_session.Selection.Any(e => !e.Hidden)) items.Add(Item("_Hide", () => SetHidden(true)));
        if (items.Count > 0) items.Add("-");
        items.AddRange(
        [
            Item("Cu_t", () => _ = CutSelection(), "Ctrl+X"),
            Item("_Copy", () => _ = CopySelection(), "Ctrl+C"),
            Item("_Paste", () => _ = Paste(), "Ctrl+V"),
            Item("_Delete", DeleteSelection, "Delete"),
            "-",
            Sub("_Edit", EditMenuItems()),
            Sub("_Transform", TransformMenuItems()),
            Sub("Convert To",
                Item("_Polyline", ConvertToPolyline, "Ctrl+P"),
                Item("_Region", ConvertToRegion, "Ctrl+I"),
                Item("_Dashed Line...", () => _ = ConvertToDashedLine())),
            "-",
            Sub("_Machining", MachiningMenuItems()),
            Item("Generate Toolpaths", () => GenerateToolpaths(), "Ctrl+T"),
        ]);
        return items.ToArray();
    }

    /// <summary>Operations made with Duplicate and the diameter of the tool of the one they were made from.</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<MachineOp, System.Runtime.CompilerServices.StrongBox<double>> _duplicatedTool = new();

    /// <summary>
    /// A smaller tool chosen in a duplicated pocket or profile: rest machining after the operation it was made from
    /// (its tool becomes Previous Tool Diameter, when that is not set yet).
    /// </summary>
    private void RestAfterDuplicate(MachineOp op)
    {
        // Any operation with a Previous Tool Diameter: the pocket and profile, and those of plugins (the trochoidal ones).
        var param = op.GetType().GetProperty("PreviousToolDiameter")?.GetValue(op) as Core.Cam.CamParam<double>;
        if (param == null || !_duplicatedTool.TryGetValue(op, out var from)) return;
        if (param.Value > 0)
        {
            _duplicatedTool.Remove(op);
            return;
        }
        var now = op.EffectiveToolDiameter(_session.Document);
        if (now <= 0 || now >= from.Value - 1e-9) return;
        param.Set(from.Value);
        _duplicatedTool.Remove(op);
        Log(F("{0}: Previous Tool Diameter set to {1} (the tool of the operation it was duplicated from): only what that tool left is cut. Set it to 0 to cut everything.",
            op.Name, from.Value.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture)));
    }
}
