using System.Reflection;
using BamCam.App.Drawing;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

public partial class MainWindow
{
    /// <summary>Opens the points table for a polyline, line or point list ("Points [...]" in the property grid).</summary>
    private async void EditPoints(object target, PropertyInfo? property = null)
    {
        if (target is MachineOp op)
        {
            PickOperationObjects(op, property);
            return;
        }
        if (target is not Entity entity) return;
        List<Vertex>? vertices = entity switch
        {
            PolylineEntity p => p.Points.ToList(),
            LineEntity l => l.Points.Select(pt => new Vertex(pt)).ToList(),
            PointListEntity pl => pl.Points.Select(pt => new Vertex(pt)).ToList(),
            SplineEntity s => s.ControlPoints.Select(pt => new Vertex(pt)).ToList(),
            _ => null,
        };
        var label = F("{0} ({1})", T(entity.TypeName), entity.Id);
        if (vertices == null)
        {
            Log(F("{0} has no editable point list. Use double-click to edit it in the drawing.", label));
            return;
        }
        var editor = new PointsEditorWindow(F("Points - {0}", label), vertices, withBulge: entity is PolylineEntity,
            closed: entity is PolylineEntity poly ? poly.Closed : null);
        var result = await editor.ShowFor(this);
        if (result is not { } r) return;
        _session.Execute(T("Edit points"), () =>
        {
            switch (entity)
            {
                case PolylineEntity p:
                    p.Points.Clear();
                    p.Points.AddRange(r.Points);
                    p.Closed = r.Closed;
                    break;
                case LineEntity l:
                    l.Points.Clear();
                    l.Points.AddRange(r.Points.Select(v => v.Point));
                    break;
                case PointListEntity pl:
                    pl.Points.Clear();
                    pl.Points.AddRange(r.Points.Select(v => v.Point));
                    break;
                case SplineEntity s:
                    s.SetControlPoints(r.Points.Select(v => v.Point));
                    break;
            }
        });
        // Undo snapshots replace the document; re-inspect the (possibly new) entity with the same id.
        if (_session.Document.FindEntity(entity.Id) is { } updated) _session.Select([updated]);
        Log(F("{0}: {1} points.", label, r.Points.Count));
    }

    /// <summary>Interactive edit mode for one object (same as double-click).</summary>
    private void EditInView(Entity entity)
    {
        if (entity is TextEntity t) _ = EditTextEntity(t);
        // Dragging works in the XY plane: arcs turned out of it keep their values and a matrix.
        else if (!entity.Transform.KeepsArcs && (entity is CircleEntity or ArcEntity or RectEntity || entity is PolylineEntity { LocalPath.HasArcs: true }))
            Log(T("This object is turned out of the XY plane or scaled unevenly, so its points cannot be dragged. Change its values in the properties, turn it back, or convert it to a polyline."));
        else if (entity is SketchEntity sketch) StartSketch(sketch);
        else if (entity is DashedLineEntity dashed) _ = ConvertToDashedLine(dashed);
        else if (entity is ParametricEntity p && _plugins.EntityEditors.TryGetValue(p.GetType(), out var editor)) _ = RunEntityEditor(editor, p);
        else View.SetTool(new EditPointsTool(entity));
    }

    /// <summary>A plugin's own editor of its object (e.g. a window with the parameters).</summary>
    private async Task RunEntityEditor(Func<Plugins.ICommandContext, ParametricEntity, Task> editor, ParametricEntity entity)
    {
        try
        {
            await editor(new CommandContext(this), entity);
        }
        catch (Exception ex)
        {
            Log(F("Editing {0} failed: {1}", entity.TypeName, (ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message));
        }
        View.Invalidate();
    }

    /// <summary>Operation whose drawing objects are being re-selected (keeps it in the property grid meanwhile).</summary>
    private MachineOp? _pickingOp;

    /// <summary>
    /// Interactive selection of the drawing objects of an operation (Primitive IDs [...] or Select Drawing Objects):
    /// the current objects are selected, the user changes the selection, Enter applies, Esc cancels.
    /// </summary>
    private void PickOperationObjects(MachineOp op, PropertyInfo? listProperty = null)
    {
        var doc = _session.Document;
        // Primitive IDs, or another id list of the operation (e.g. Boundary Shapes of a 3D profile).
        var list = listProperty?.GetValue(op) as List<int> ?? op.PrimitiveIds;
        if (!doc.Parts.Any(p => p.Operations.Contains(op)))
        {
            Log(T("Drawing objects can only be chosen for machining operations of the drawing."));
            return;
        }
        // Operations edited together with it in the properties get the same objects.
        var together = ReferenceEquals(Properties.SelectedObject, op) ? Properties.OtherObjects.OfType<MachineOp>().ToList() : [];
        var missing = list.Where(id => doc.FindEntity(id) == null).ToList();
        if (missing.Count > 0) Log(F("{0}: objects {1} do not exist and will be removed when applying.", op.Name, string.Join(", ", missing)));
        _pickingOp = op;
        _session.Select(list.Select(doc.FindEntity).OfType<Entity>());
        // Sketches of which the operation machines single outlines: those are selected.
        var ofObjects = ReferenceEquals(list, op.PrimitiveIds);
        if (ofObjects)
            foreach (var sketch in list.Select(doc.FindEntity).OfType<SketchEntity>())
            {
                var refs = op.Contours.Where(c => c.Entity == sketch.Id).ToList();
                if (refs.Count == 0) continue;
                var wanted = refs.Where(c => !c.Edge).Select(c => c.Geometry).ToHashSet();
                _session.SetContours(sketch, sketch.Contours().Where(c => c.Geometry.Overlaps(wanted)).Select(c => c.Key)
                    .Concat(refs.Where(c => c.Edge).Select(c => c.Key)));
            }
        _session.Inspect(op);
        View.SetTool(new PickObjectsTool(op.Name,
            selection =>
            {
                _pickingOp = null;
                // Keep the order of objects that stay, append new ones by id.
                var chosen = selection.Select(e => e.Id).ToHashSet();
                var ids = list.Where(chosen.Contains).Concat(chosen.Except(list).Order()).ToList();
                var contours = selection.OfType<SketchEntity>()
                    .SelectMany(s => _session.SelectedContours(s) is { } keys ? ContourRefs(s, keys) : []).ToList();
                _session.Execute(T("Set MOP objects"), () =>
                {
                    foreach (var o in together.Prepend(op))
                    {
                        var l = ReferenceEquals(o, op) ? list : listProperty?.GetValue(o) as List<int> ?? o.PrimitiveIds;
                        l.Clear();
                        l.AddRange(ids);
                        if (!ofObjects) continue;
                        o.Contours.Clear();
                        o.Contours.AddRange(contours);
                    }
                });
                _session.ClearSelection();
                _session.Inspect(op);
                if (together.Count > 0)
                {
                    Properties.SetSelectedObjects(op, together);
                    SyncTreeSelection();
                }
                foreach (var o in together.Prepend(op)) Log(F("{0}: {1} drawing object(s).", o.Name, ids.Count));
            },
            () =>
            {
                _pickingOp = null;
                _session.ClearSelection();
                _session.Inspect(op);
            }));
        View.Focus();
    }

    /// <summary>The chosen outlines and edges of a sketch (keys of <see cref="SketchEntity.ChosenPaths"/>) as an operation keeps them.</summary>
    private static IEnumerable<ContourRef> ContourRefs(SketchEntity sketch, IEnumerable<int> keys) =>
        ContourRef.ForKeys(sketch, keys);

    /// <summary>After editing Primitive IDs as text: report ids that are not in the drawing.</summary>
    private void CheckPrimitiveIds(MachineOp op)
    {
        var missing = op.PrimitiveIds.Where(id => _session.Document.FindEntity(id) == null).ToList();
        if (missing.Count > 0) Log(F("{0}: objects {1} do not exist in the drawing.", op.Name, string.Join(", ", missing)));
    }
}