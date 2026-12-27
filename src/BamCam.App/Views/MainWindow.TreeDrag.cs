using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using BamCam.Core.Cam;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>
/// Drag and drop in the drawing tree: drawing objects onto another layer (or onto an object of it), machining
/// operations onto a part (to its end) or onto another operation (before or after it, also in another part); with Ctrl
/// held (Option on a Mac) operations are copied there instead. Layers and parts onto another layer or part: before or
/// after it (issue 64).
/// </summary>
public partial class MainWindow
{
    private const string TreeDragFormat = "application/x-bamcam-tree";
    private Point? _treeDragStart;
    private TreeViewItem? _treeDragItem;
    private List<object> _treeDragTags = [];
    private TreeViewItem? _treeDropItem;
    private IBrush? _treeDropBackground;

    private void SetupTreeDragDrop()
    {
        DrawingTree.AddHandler(PointerPressedEvent, OnTreePointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        DrawingTree.AddHandler(PointerMovedEvent, OnTreePointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        DrawingTree.AddHandler(PointerReleasedEvent, OnTreePointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        DragDrop.SetAllowDrop(DrawingTree, true);
        DrawingTree.AddHandler(DragDrop.DragOverEvent, OnTreeDragOver);
        DrawingTree.AddHandler(DragDrop.DragLeaveEvent, (_, _) => MarkDropTarget(null));
        DrawingTree.AddHandler(DragDrop.DropEvent, OnTreeDrop);
    }

    private static TreeViewItem? ItemAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true);

    private void OnTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _treeDragStart = null;
        _treeClickedInSelection = null;
        if (!e.GetCurrentPoint(DrawingTree).Properties.IsLeftButtonPressed) return;
        if (ItemAt(e.Source) is not { Tag: Entity or MachineOp or Layer or Part } item) return;
        _treeDragStart = e.GetPosition(DrawingTree);
        _treeDragItem = item;
        // Ctrl+click on an object adds it to the objects selected in the drawing, as in the drawing itself. The tree may show
        // something else at that moment (the operation just created from them): those objects come back into it first,
        // else they would be lost and only the clicked one be selected.
        if (item.Tag is Entity && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && _session.Selection.Count > 0
            && !_session.Selection.All(SelectedTags().Contains))
        {
            _treeFocus = null;
            SyncTreeSelection();
        }
        // Pressed on one of several selected objects (not on the expander, without Ctrl or Shift): the selection stays,
        // so that all of them can be dragged; a click without dragging selects that one object on release.
        // Ctrl (Option on a Mac) pressed on a selected operation: the selection stays too, to copy it by dragging (a click
        // without dragging then takes it out of the selection, as a Ctrl+click does).
        var selected = SelectedTags().ToList();
        var plain = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Meta)) == 0;
        var copying = item.Tag is MachineOp && Copying(e.KeyModifiers) && (e.KeyModifiers & KeyModifiers.Shift) == 0;
        if (e.ClickCount == 1 && selected.Contains(item.Tag!) && (plain && selected.Count > 1 || copying)
            && (e.Source as Visual)?.FindAncestorOfType<Avalonia.Controls.Primitives.ToggleButton>(includeSelf: true) == null)
        {
            _treeClickedInSelection = item;
            _treeClickToggles = copying && (e.KeyModifiers & KeyModifiers.Control) != 0;
            e.Handled = true;
        }
    }

    // The selected item pressed without changing the selection (see OnTreePointerPressed), until released or dragged.
    private TreeViewItem? _treeClickedInSelection;
    private bool _treeClickToggles;

    /// <summary>Dragging copies operations with Ctrl held (Option on a Mac, where Ctrl+click is the right click).</summary>
    private static bool Copying(KeyModifiers modifiers) => (modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) != 0;

    private void OnTreePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _treeDragStart = null;
        if (_treeClickedInSelection is not { } item) return;
        _treeClickedInSelection = null;
        item.Focus();
        // A Ctrl+click without dragging: this one out of the selection.
        if (_treeClickToggles)
        {
            DrawingTree.SelectedItems.Remove(item);
            return;
        }
        // A click without dragging: as the tree does it, only this object.
        DrawingTree.SelectedItems.Clear();
        DrawingTree.SelectedItems.Add(item);
    }

    private async void OnTreePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_treeDragStart is not { } start || _treeDragItem is not { } item) return;
        if (!e.GetCurrentPoint(DrawingTree).Properties.IsLeftButtonPressed)
        {
            _treeDragStart = null;
            return;
        }
        var d = e.GetPosition(DrawingTree) - start;
        if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        _treeDragStart = null;
        _treeClickedInSelection = null;

        // The pressed object, or all selected objects of the same kind when it is part of the selection.
        var tags = SelectedTags().ToList();
        _treeDragTags = item.Tag switch
        {
            Entity when tags.Contains(item.Tag) => tags.OfType<Entity>().Cast<object>().ToList(),
            MachineOp when tags.Contains(item.Tag) => tags.OfType<MachineOp>().Cast<object>().ToList(),
            Layer when tags.Contains(item.Tag) => tags.OfType<Layer>().Cast<object>().ToList(),
            Part when tags.Contains(item.Tag) => tags.OfType<Part>().Cast<object>().ToList(),
            _ => [item.Tag!],
        };
#pragma warning disable CS0618 // DataObject: the drag only names its kind; the objects are kept here
        var data = new DataObject();
        data.Set(TreeDragFormat, item.Tag switch { Entity => "entities", Layer => "layers", Part => "parts", _ => "operations" });
        await DragDrop.DoDragDrop(e, data, item.Tag is MachineOp ? DragDropEffects.Move | DragDropEffects.Copy : DragDropEffects.Move);
#pragma warning restore CS0618
        MarkDropTarget(null);
        _treeDragTags = [];
    }

    /// <summary>
    /// Where the dragged objects would go, or null when they cannot be dropped there. Layers and parts: the index in the
    /// drawing's layers or parts (Layer and Part null).
    /// </summary>
    private (Layer? Layer, Part? Part, int Index)? DropTarget(DragEventArgs e)
    {
        if (_treeDragTags.Count == 0 || ItemAt(e.Source) is not { } item) return null;
        var doc = _session.Document;
        if (_treeDragTags[0] is Layer)
            return item.Tag is Layer target && !_treeDragTags.Contains(target)
                ? (null, null, doc.Layers.IndexOf(target) + (InLowerHalf(e, item) ? 1 : 0)) : null;
        if (_treeDragTags[0] is Part)
            return item.Tag is Part target && !_treeDragTags.Contains(target)
                ? (null, null, doc.Parts.IndexOf(target) + (InLowerHalf(e, item) ? 1 : 0)) : null;
        if (_treeDragTags[0] is Entity)
        {
            // On a layer: at its end. On an object: before or after it, in its layer.
            var target = item.Tag as Entity;
            var layer = item.Tag as Layer ?? (target == null || _treeDragTags.Contains(target) ? null : target.Layer);
            if (layer == null || layer.Locked) return null;
            return (layer, null, target == null ? layer.Entities.Count : layer.Entities.IndexOf(target) + (InLowerHalf(e, item) ? 1 : 0));
        }
        switch (item.Tag)
        {
            case Part part:
                return (null, part, part.Operations.Count);
            case MachineOp target when !_treeDragTags.Contains(target):
            {
                var part = doc.Parts.First(p => p.Operations.Contains(target));
                // Upper half of the row: before the operation, lower half: after it.
                var y = e.GetPosition(item).Y; // operation rows have no children: the item is one row
                var after = y > item.Bounds.Height / 2;
                return (null, part, part.Operations.IndexOf(target) + (after ? 1 : 0));
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// The pointer over the lower half of the row of an item: after it, else before it. Only the row itself counts, not
    /// the children shown below an expanded layer or part.
    /// </summary>
    private static bool InLowerHalf(DragEventArgs e, TreeViewItem item)
    {
        var row = item.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "PART_HeaderPresenter") as Control ?? item;
        return e.GetPosition(row).Y > row.Bounds.Height / 2;
    }

    private void OnTreeDragOver(object? sender, DragEventArgs e)
    {
        var target = DropTarget(e);
        e.DragEffects = target == null ? DragDropEffects.None
            : _treeDragTags[0] is MachineOp && Copying(e.KeyModifiers) ? DragDropEffects.Copy : DragDropEffects.Move;
        MarkDropTarget(target == null ? null : ItemAt(e.Source));
        e.Handled = true;
    }

    /// <summary>Highlights the row the objects would be dropped on.</summary>
    private void MarkDropTarget(TreeViewItem? item)
    {
        if (_treeDropItem == item) return;
        if (_treeDropItem != null) _treeDropItem.Background = _treeDropBackground;
        _treeDropItem = item;
        if (item == null) return;
        _treeDropBackground = item.Background;
        item.Background = new SolidColorBrush(Color.FromArgb(70, 0, 120, 215));
    }

    private void OnTreeDrop(object? sender, DragEventArgs e)
    {
        var target = DropTarget(e);
        MarkDropTarget(null);
        e.Handled = true;
        if (target is not { } t) return;
        var (layer, part, index) = t;
        var doc = _session.Document;
        if (_treeDragTags[0] is Layer)
        {
            var layers = _treeDragTags.OfType<Layer>().ToList();
            _session.Execute(T("Move layer"), () => doc.MoveLayers(layers, index));
            return;
        }
        if (_treeDragTags[0] is Part)
        {
            var parts = _treeDragTags.OfType<Part>().ToList();
            _session.Execute(T("Move part"), () => doc.MoveParts(parts, index));
            return;
        }
        if (layer != null)
        {
            var entities = _treeDragTags.OfType<Entity>().ToList();
            var others = entities.Count(x => x.Layer != layer);
            _session.Execute(others > 0 ? F("Move to layer {0}", layer.Name) : T("Change the order of the objects"),
                () => doc.MoveEntities(entities, layer, index));
            if (others > 0) Log(F("{0} object(s) moved to layer {1}.", others, layer.Name));
            return;
        }
        if (part == null) return;
        var ops = _treeDragTags.OfType<MachineOp>().ToList();
        if (Copying(e.KeyModifiers))
        {
            // Ctrl held at the drop: copies (reported in the cnc-aus-holz.at forum), in the order of the parts.
            var inOrder = doc.Parts.SelectMany(p => p.Operations).Where(ops.Contains).ToList();
            List<MachineOp> copies = [];
            _session.Execute(T("Copy MOP"), () => copies = doc.CopyOperations(inOrder, part, index));
            Log(F("{0} machining operation(s) copied into {1}.", copies.Count, part.Name));
            return;
        }
        _session.Execute(T("Move MOP"), () => doc.MoveOperations(ops, part, index));
    }
}
