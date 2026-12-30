using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using BamCam.App.Drawing;
using BamCam.App.Services;
using BamCam.Core.Cad;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;
using BamCam.IO.Cb;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

public partial class MainWindow
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private List<Entity> Selected => _session.Selection.ToList();

    private bool RequireSelection(int min = 1)
    {
        if (_session.Selection.Count >= min) return true;
        Log(min == 1 ? T("Select drawing objects first.") : F("Select at least {0} drawing objects.", min));
        return false;
    }

    private void Undo()
    {
        // In the sketch mode: the steps of the sketch.
        if (View.Tool is Sketching.SketchTool sketch)
        {
            sketch.Undo();
            return;
        }
        if (!_session.CanUndo) return;
        _session.Undo();
        SetStatus(T("Undo"));
    }

    private void Redo()
    {
        if (View.Tool is Sketching.SketchTool sketch)
        {
            sketch.Redo();
            return;
        }
        if (!_session.CanRedo) return;
        _session.Redo();
        SetStatus(T("Redo"));
    }

    /// <summary>Replaces the selected entities with the results of an operation.</summary>
    private void ReplaceSelection(string description, Func<List<Entity>, IEnumerable<Entity>> op, bool removeSources = true)
    {
        if (!RequireSelection()) return;
        var sources = Selected;
        List<Entity> created = [];
        _session.Execute(description, () =>
        {
            var layer = sources[0].Layer ?? _session.Document.ActiveLayer;
            created = op(sources).ToList();
            if (removeSources)
                foreach (var s in sources) _session.Document.RemoveEntity(s);
            foreach (var c in created) _session.Document.AddEntity(c, layer);
        });
        _session.Select(created);
        Log(F("{0}: {1} object(s) created.", description, created.Count));
        WarnBrokenReferences(sources, removeSources);
    }

    private void WarnBrokenReferences(IEnumerable<Entity> removed, bool removedSources)
    {
        if (!removedSources) return;
        var ids = removed.Select(e => e.Id).ToHashSet();
        foreach (var op in _session.Document.Parts.SelectMany(p => p.Operations))
            if (op.PrimitiveIds.Any(ids.Contains))
                Log(F("Warning: '{0}' referenced objects that were replaced; reselect its drawing objects.", op.Name));
    }

    private void DeleteSelection()
    {
        if (FocusManager?.GetFocusedElement() is TreeView && DeleteTreeItem()) return;
        if (_session.Selection.Count == 0) return;
        var sel = Selected;
        _session.Execute(T("Delete"), () => _session.Document.DeleteWithDimensions(() =>
        {
            foreach (var e in sel) _session.Document.RemoveEntity(e);
        }));
        _session.ClearSelection();
    }

    private void Explode() => ReplaceSelection(T("Explode"), s => s.SelectMany(CadOps.Explode));

    /// <summary>Joins the selected objects whose ends meet; without a selection all that can be seen and edited.</summary>
    private async void Join()
    {
        var chosen = Selected;
        var tol = await Dialogs.PromptNumber(this, T("Join"), T("Join tolerance:"), 0.001);
        if (tol == null) return;
        var objects = chosen.Count > 0 ? chosen
            : _session.Document.Layers.Where(l => l is { Visible: true, Locked: false }).SelectMany(l => l.Entities).Where(e => !e.Hidden).ToList();
        if (JoinOutlines(objects, tol.Value, T("Join")) is { } joined)
            _session.Select([.. chosen.Where(e => e.Layer != null), .. joined.Created]);
        else Log(F("Join: no ends to join within {0}.", tol.Value.ToString("0.######", Inv)));
    }

    /// <summary>Joins what meets into outlines, as one undo step, and says what came of it; null when there was nothing.</summary>
    private OutlineJoin? JoinOutlines(IEnumerable<Entity> objects, double tolerance, string name)
    {
        var join = OutlineJoin.Find(objects, tolerance);
        if (join.Outlines > 0)
        {
            _session.Execute(T("Join"), () => join.Apply(_session.Document));
            Log(F("{0}: {1} objects joined into {2} outlines, {3} closed, {4} open.", name, join.Pieces, join.Outlines, join.Closed, join.Open));
        }
        if (join.Junctions > 0) Log(F("{0}: {1} place(s) where more than two ends meet were left apart.", name, join.Junctions));
        if (join.Doubled > 0) Log(F("{0}: {1} object(s) lying exactly on another one were left out.", name, join.Doubled));
        return join.Outlines > 0 ? join : null;
    }

    /// <summary>Splits the selected objects where they cross each other (or themselves) into separate polylines.</summary>
    private void BreakAtIntersections()
    {
        if (!RequireSelection()) return;
        var sources = Selected;
        var broken = CadOps.BreakAtIntersections(sources);
        if (broken.Count == 0)
        {
            Log(T("Break at intersections: the selected objects do not cross."));
            return;
        }
        var doc = _session.Document;
        _session.Execute(T("Break at intersections"), () =>
        {
            foreach (var (source, pieces) in broken)
            {
                var layer = source.Layer ?? doc.ActiveLayer;
                doc.RemoveEntity(source);
                foreach (var piece in pieces) doc.AddEntity(piece, layer);
            }
        });
        var replaced = broken.Select(b => b.Source).ToHashSet();
        _session.Select(sources.Where(s => !replaced.Contains(s)).Concat(broken.SelectMany(b => b.Pieces)).ToList());
        Log(F("Break at intersections: {0} object(s) split into {1} pieces.", broken.Count, broken.Sum(b => b.Pieces.Count)));
        // A closed shape crossed only once keeps its outline: it is just open at the crossing now.
        var opened = broken.Count(b => b.Pieces.Count == 1);
        if (opened > 0) Log(F("{0} closed shape(s) crossed only once: opened at the crossing (one open piece with the same outline).", opened));
        WarnBrokenReferences(replaced, true);
    }

    private async void Offset(bool open)
    {
        if (!RequireSelection()) return;
        var d = await Dialogs.PromptNumber(this, open ? T("Open Offset") : T("Offset"),
            open ? T("Offset distance:") : T("Offset distance (+ outside, - inside):"), 1);
        if (d == null) return;
        ReplaceSelection(open ? T("Open offset") : T("Offset"), s => CadOps.Offset(s, d.Value, open), removeSources: false);
    }

    private void BooleanOp(string kind)
    {
        if (!RequireSelection(kind == "Union" ? 1 : 2)) return;
        // Order matters for subtract/intersect: keep selection order as picked in the view/tree.
        ReplaceSelection(T(kind), s => kind switch
        {
            "Union" => CadOps.Union(s),
            "Subtract" => CadOps.Subtract(s),
            _ => CadOps.Intersect(s),
        });
    }

    /// <summary>The selected meshes, or null with a message when none is selected.</summary>
    private List<SurfaceEntity>? SelectedSurfaces()
    {
        var surfaces = Selected.OfType<SurfaceEntity>().ToList();
        if (surfaces.Count == 0) Log(T("Select one or more surfaces (meshes) first."));
        return surfaces.Count == 0 ? null : surfaces;
    }

    /// <summary>Outlines of the selected meshes seen from above, at one or several heights (Edit > Surface > Silhouette).</summary>
    private async Task SurfaceSilhouette()
    {
        if (SelectedSurfaces() is not { } surfaces) return;
        var interval = await Dialogs.PromptNumber(this, T("Silhouette"),
            T("Height interval (0 = one outline of the whole model, at its top):"), 0);
        if (interval is not { } step || step < 0) return;
        var tris = Core.Cam.MeshOutlines.Triangles(surfaces);
        var paths = await Task.Run(() => Core.Cam.MeshOutlines.Silhouette(tris, step));
        AddOutlines(T("Silhouette"), paths);
    }

    /// <summary>The selected meshes cut by planes across X, Y or Z (Edit > Surface > Plane Slice).</summary>
    private async Task SurfacePlaneSlice(int axis)
    {
        if (SelectedSurfaces() is not { } surfaces) return;
        var name = "XYZ"[axis];
        var title = F("Plane Slice {0}", name);
        var interval = await Dialogs.PromptNumber(this, title, F("Distance between the planes across {0}:", name), 5);
        if (interval is not { } step || step <= 0) return;
        var tris = Core.Cam.MeshOutlines.Triangles(surfaces);
        var paths = await Task.Run(() => Core.Cam.MeshOutlines.PlaneSlice(tris, axis, step));
        AddOutlines(title, paths);
    }

    /// <summary>The normals of the selected meshes turned round (Edit > Surface > Invert Faces).</summary>
    private void SurfaceInvertFaces()
    {
        if (SelectedSurfaces() is not { } surfaces) return;
        // New lists, not changed ones: undo steps share the lists of a mesh.
        _session.Execute(T("Invert Faces"), () =>
        {
            foreach (var s in surfaces) s.ShareMesh(s.Vertices, Core.Cam.MeshOutlines.InvertedFaces(s.Faces));
        });
        Log(F("{0}: {1} surface(s) turned round.", T("Invert Faces"), surfaces.Count));
        View.Invalidate();
    }

    /// <summary>The selected lines and texts laid onto the selected meshes from above (Edit > Surface > Project Lines to Surface).</summary>
    private async Task SurfaceProject()
    {
        var surfaces = Selected.OfType<SurfaceEntity>().ToList();
        var paths = Selected.Where(e => e is not SurfaceEntity).SelectMany(e => e.ToPaths()).Where(p => p.Count >= 2).ToList();
        if (surfaces.Count == 0 || paths.Count == 0)
        {
            Log(T("Select the lines or texts to project and one or more surfaces (meshes)."));
            return;
        }
        var title = T("Project Lines to Surface");
        var resolution = await Dialogs.PromptNumber(this, title, T("Projection resolution (distance between the points along the lines):"), 0.5);
        if (resolution is not { } step || step <= 0) return;
        var tris = Core.Cam.MeshOutlines.Triangles(surfaces);
        var projected = await Task.Run(() => Core.Cam.MeshOutlines.Project(paths, tris, step));
        AddOutlines(title, projected);
    }

    /// <summary>
    /// The parting lines of the selected bodies as 3D polylines (Edit > Surface > Parting Line): where their faces looking
    /// up meet those looking down; they can be changed before the parting surface is made from them.
    /// </summary>
    private async Task SurfacePartingLine()
    {
        if (SelectedSurfaces() is not { } surfaces) return;
        var tris = Core.Cam.MeshOutlines.Triangles(surfaces.Where(s => !s.PartingSurface));
        var lines = await Task.Run(() => Core.Cam.PartingSurfaces.Lines(tris));
        AddOutlines(T("Parting Line"), lines);
    }

    /// <summary>
    /// A parting surface around the selected closed parting lines, or around the parting line of the selected bodies
    /// (Edit > Surface > Parting Surface): from the line outwards at the height of its nearest point.
    /// </summary>
    private async Task SurfacePartingSurface()
    {
        var title = T("Parting Surface");
        var lines = Selected.Where(e => e is not SurfaceEntity).SelectMany(e => e.ToPaths()).Where(p => p.Closed && p.Count >= 3).ToList();
        var bodies = Selected.OfType<SurfaceEntity>().Where(s => !s.PartingSurface).ToList();
        if (lines.Count == 0 && bodies.Count == 0)
        {
            Log(T("Select closed parting lines (3D polylines) or the surfaces (meshes) of the part."));
            return;
        }
        var width = await Dialogs.PromptNumber(this, title, T("Width of the parting surface around the line (it ends in a rectangle, the mold block):"), 20);
        if (width is not { } w || w <= 0) return;
        if (lines.Count == 0)
        {
            var tris = Core.Cam.MeshOutlines.Triangles(bodies);
            lines = await Task.Run(() => Core.Cam.PartingSurfaces.Lines(tris));
            if (lines.Count == 0)
            {
                Log(F("{0}: nothing found.", title));
                return;
            }
        }
        var surfaces = await Task.Run(() => lines.Select(l => Core.Cam.PartingSurfaces.Build(l, w)).Where(s => s.Faces.Count > 0).ToList());
        if (surfaces.Count == 0)
        {
            Log(F("{0}: nothing found.", title));
            return;
        }
        _session.Execute(title, () =>
        {
            foreach (var s in surfaces) _session.Document.AddEntity(s, _session.Document.ActiveLayer);
        });
        _session.Select(surfaces.Cast<Entity>().ToList());
        Log(F("{0}: {1} surface(s) created. A 3D profile with Mold Half cuts the lower or upper half of the mold with it.", title, surfaces.Count));
        View.Invalidate();
    }

    /// <summary>Open borders and sharp edges of the selected meshes as 3D polylines (Edit > Surface > Edge Detect).</summary>
    private async Task SurfaceEdges()
    {
        if (SelectedSurfaces() is not { } surfaces) return;
        var angle = await Dialogs.PromptNumber(this, T("Edge Detect"),
            T("Edges where the faces meet at more than this angle (degrees), and open borders:"), 30);
        if (angle is not { } degrees) return;
        var tris = Core.Cam.MeshOutlines.Triangles(surfaces);
        var paths = await Task.Run(() => Core.Cam.MeshOutlines.Edges(tris, degrees));
        AddOutlines(T("Edge Detect"), paths);
    }

    /// <summary>The outlines of the selected drawing objects (not meshes), or null with a message.</summary>
    private List<Path2>? SelectedOutlines(bool closedOnly)
    {
        var all = Selected.Where(e => e is not SurfaceEntity).SelectMany(e => e.ToPaths()).Where(p => p.Count >= 2).ToList();
        var paths = all.Where(p => !closedOnly || p.Closed).ToList();
        // Open outlines left out say so, with where their ends are: a gap or a line lying twice in a sketch is otherwise
        // hard to find (an outline left out turns the holes inside it into bodies of their own).
        var open = closedOnly ? all.Where(p => !p.Closed).ToList() : [];
        if (open.Count > 0)
        {
            static string At(Point3 p) => $"({p.X.ToString("0.###", CultureInfo.CurrentCulture)}; {p.Y.ToString("0.###", CultureInfo.CurrentCulture)})";
            var ends = string.Join(", ", open.Take(4).Select(p => At(p.StartPoint) + " – " + At(p.EndPoint))) + (open.Count > 4 ? ", …" : "");
            Log(F("{0} open outline(s) left out: only closed outlines can be used here. Their ends: {1}. In a sketch, Check Sketch shows open ends and lines lying twice.", open.Count, ends));
        }
        if (paths.Count == 0 && open.Count == 0)
            Log(closedOnly ? T("Select one or more closed shapes (polylines, circles, rectangles, regions, text) first.")
                : T("Select one or more shapes first."));
        return paths.Count == 0 ? null : paths;
    }

    private static double _extrudeTopRadius, _extrudeBottomRadius;

    /// <summary>Draw > Surface > Extrude / Extrude Solid: walls (or a closed body) from the selected outlines.</summary>
    private async Task DrawExtrude(bool solid)
    {
        if (SelectedOutlines(closedOnly: solid) is not { } paths) return;
        var title = solid ? T("Extrude Solid") : T("Extrude");
        var height = await Dialogs.PromptNumber(this, title, T("Extrusion height (+ upwards, - downwards):"), 10);
        if (height is not { } h || Math.Abs(h) < 1e-9) return;
        var steps = 1;
        if (!solid)
        {
            var s = await Dialogs.PromptNumber(this, title, T("Extrusion steps (rows of triangles):"), 1);
            if (s is not { } stepCount) return;
            steps = Math.Clamp((int)Math.Round(stepCount), 1, 1000);
            AddSurface(title, Core.Cad.SurfaceBuilder.Extrude(paths, h, steps));
            return;
        }
        // Rounded edges at the top and the bottom (0 = sharp), as the last time.
        var top = await Dialogs.PromptNumber(this, title, T("Edge radius at the top (0 = sharp):"), _extrudeTopRadius);
        if (top is not { } topRadius || topRadius < 0) return;
        var bottom = await Dialogs.PromptNumber(this, title, T("Edge radius at the bottom (0 = sharp):"), _extrudeBottomRadius);
        if (bottom is not { } bottomRadius || bottomRadius < 0) return;
        (_extrudeTopRadius, _extrudeBottomRadius) = (topRadius, bottomRadius);
        var body = await Task.Run(() => Core.Cad.SurfaceBuilder.ExtrudeSolid(paths, h, topRadius, bottomRadius, out var error) is { } made
            ? (made, (string?)null) : (null, error));
        if (body.Item1 is not { } mesh)
        {
            Log(F("{0}: {1}", title, T(body.Item2 ?? "")));
            return;
        }
        AddSurface(title, mesh);
    }

    /// <summary>
    /// Draw > Surface > Revolve Solid: the selected closed outlines turned once round an axis, as a closed body (e.g. a
    /// turned part for 3D printing). In a drawing with turning operations the axis is the spindle axis (along X through
    /// the machining origin); otherwise two clicks give it.
    /// </summary>
    private void DrawRevolve()
    {
        if (SelectedOutlines(closedOnly: false) is not { } paths) return;
        var doc = _session.Document;
        void Make(Point2 at, Point2 direction)
        {
            if (direction.Length < 1e-9)
            {
                Log(T("Revolve Solid: the two points of the axis are the same."));
                return;
            }
            var mesh = Core.Cad.SurfaceBuilder.RevolveSolid(paths, at, direction, out var notes);
            foreach (var note in notes) Log(T(note));
            AddSurface(T("Revolve Solid"), mesh);
        }
        var turned = doc.Parts.SelectMany(p => p.Operations).OfType<TurningOp>().FirstOrDefault();
        if (turned != null)
        {
            var part = doc.Parts.First(p => p.Operations.Contains(turned));
            var origin = part.MachiningOrigin.Point?.XY ?? doc.Machining.MachiningOrigin.Point?.XY ?? Point2.Zero;
            Log(F("Revolve Solid: about the spindle axis (along X through {0}; {1}).", origin.X.ToString("0.###", CultureInfo.CurrentCulture), origin.Y.ToString("0.###", CultureInfo.CurrentCulture)));
            Make(origin, new Point2(1, 0));
            return;
        }
        // The axis by two points; the second click after the first tool has ended.
        View.SetTool(new PickPointTool(T("Revolve Solid: click the first point of the axis"), first =>
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                View.SetTool(new PickPointTool(T("Revolve Solid: click the second point of the axis"), second => Make(first, second - first))))));
    }

    /// <summary>Draw > Surface > Fill: the selected closed outlines as flat meshes.</summary>
    private void DrawFill()
    {
        if (SelectedOutlines(closedOnly: true) is not { } paths) return;
        AddSurface(T("Fill"), Core.Cad.SurfaceBuilder.Fill(paths));
    }

    /// <summary>A mesh on the active layer, as one undo step, selected afterwards.</summary>
    private void AddSurface(string description, SurfaceEntity mesh)
    {
        if (mesh.Faces.Count == 0)
        {
            Log(F("{0}: nothing found.", description));
            return;
        }
        _session.Execute(description, () => _session.Document.AddEntity(mesh, _session.Document.ActiveLayer));
        _session.Select([mesh]);
        Log(F("{0}: surface with {1} triangles created.", description, mesh.Faces.Count / 3));
        View.Invalidate();
    }

    /// <summary>Draw > Fill Region: the selected closed outlines filled with polylines in a pattern.</summary>
    private async Task DrawFillRegion()
    {
        if (SelectedOutlines(closedOnly: true) is not { } paths) return;
        var title = T("Fill Region");
        var margin = await Dialogs.PromptNumber(this, title, T("Margin (distance from the outlines):"), 0);
        if (margin is not { } m || m < 0) return;
        var step = await Dialogs.PromptNumber(this, title, T("Step over (distance between the lines):"), 1);
        if (step is not { } s || s <= 0) return;
        Core.Cam.RegionFillStyle[] styles =
        [
            Core.Cam.RegionFillStyle.InsideOffsets, Core.Cam.RegionFillStyle.OutsideOffsets, Core.Cam.RegionFillStyle.InsideOutsideOffsets,
            Core.Cam.RegionFillStyle.HorizontalHatch, Core.Cam.RegionFillStyle.VerticalHatch,
        ];
        var choice = await Dialogs.PromptChoice(this, title, T("Pattern:"),
            [T("Inside Offsets"), T("Outside Offsets"), T("Inside + Outside Offsets"), T("Horizontal Hatch"), T("Vertical Hatch")], 2);
        if (choice is not { } c) return;
        var lines = await Task.Run(() => Core.Cad.SurfaceBuilder.FillRegion(paths, m, s, styles[c]));
        AddOutlines(title, lines);
    }

    /// <summary>Polylines on the active layer, as one undo step, selected afterwards.</summary>
    private void AddOutlines(string description, List<Path2> paths)
    {
        if (paths.Count == 0)
        {
            Log(F("{0}: nothing found.", description));
            return;
        }
        List<Entity> created = [];
        _session.Execute(description, () =>
        {
            created = paths.Select(p => (Entity)new PolylineEntity(p)).ToList();
            foreach (var c in created) _session.Document.AddEntity(c, _session.Document.ActiveLayer);
        });
        _session.Select(created);
        Log(F("{0}: {1} object(s) created.", description, created.Count));
        View.Invalidate();
    }

    private void ConvertToPolyline() => ReplaceSelection(T("Convert to polyline"), s => s.SelectMany(CadOps.ToPolylines));

    private void ConvertToRegion() => ReplaceSelection(T("Convert to region"), s => CadOps.ToRegions(s));

    /// <summary>
    /// Edit ▸ Convert To ▸ Sketch: the selected objects become one sketch in their place (see
    /// <see cref="Core.Sketching.SketchConversion"/>); operations that used them use the sketch.
    /// </summary>
    private void ConvertToSketch()
    {
        if (!RequireSelection()) return;
        var sources = Selected.Where(e => e is not SketchEntity).ToList();
        var paths = sources.SelectMany(e => e.ToPaths()).ToList();
        if (Core.Sketching.SketchConversion.FromPaths(paths, out var z, out var error) is not { } sketch)
        {
            Log(error ?? "");
            return;
        }
        var entity = new SketchEntity();
        entity.SetSketch(sketch);
        if (Math.Abs(z) > 1e-12) entity.ApplyTransform(Matrix4.Translation(0, 0, z));
        var doc = _session.Document;
        var removed = sources.Select(e => e.Id).ToHashSet();
        var partly = doc.Parts.SelectMany(p => p.Operations)
            .Where(op => op.PrimitiveIds.Any(removed.Contains) && !removed.All(op.PrimitiveIds.Contains))
            .Select(op => op.Name).ToList();
        _session.Execute(T("Convert to sketch"), () =>
        {
            var layer = sources[0].Layer ?? doc.ActiveLayer;
            foreach (var s in sources) doc.RemoveEntity(s);
            doc.AddEntity(entity, layer);
            foreach (var op in doc.Parts.SelectMany(p => p.Operations))
            {
                var at = op.PrimitiveIds.FindIndex(removed.Contains);
                if (at < 0) continue;
                op.PrimitiveIds.RemoveAll(removed.Contains);
                op.Contours.RemoveAll(c => removed.Contains(c.Entity));
                op.PrimitiveIds.Insert(Math.Min(at, op.PrimitiveIds.Count), entity.Id);
            }
        });
        _session.Select(new List<Entity> { entity });
        Log(F("Converted {0} object(s) into a sketch ({1}); double-click it to add dimensions.", sources.Count, entity.Status));
        if (partly.Count > 0)
            Log(F("These operations used only some of the converted objects and now machine the whole sketch: {0}. A profile cuts outlines inside others (holes) on the other side.", string.Join(", ", partly)));
    }

    private void ReversePolylines()
    {
        var plines = Selected.OfType<PolylineEntity>().ToList();
        if (plines.Count == 0) { Log(T("Select polylines to reverse.")); return; }
        _session.Execute(T("Reverse"), () => plines.ForEach(CadOps.Reverse));
    }

    private void CleanPolylines()
    {
        var plines = Selected.OfType<PolylineEntity>().ToList();
        _session.Execute(T("Clean"), () => plines.ForEach(p => CadOps.Clean(p)));
    }

    /// <summary>Edit ▸ Transform ▸ Resize: the resize dialog (sizes, percentages, mm ⇄ inch), see <see cref="ResizeDialog"/>.</summary>
    private async void Resize()
    {
        if (!RequireSelection()) return;
        var sel = Selected;
        var b = CadOps.Bounds(sel);
        if (await ResizeDialog.Ask(this, b) is not { } r) return;
        var c = r.AboutOrigin ? new Point3(0, 0, 0) : b.Center;
        var m = Matrix4.Translation(-c.X, -c.Y, -c.Z) * Matrix4.Scale(r.X, r.Y, r.Z) * Matrix4.Translation(c.X, c.Y, c.Z);
        _session.Execute(T("Resize"), () => CadOps.Transform(sel, m));
        foreach (var t in sel.OfType<TextEntity>()) t.InvalidateOutlines();
        Log(F("Resized {0} object(s) by {1} x {2} x {3} %.", sel.Count, (r.X * 100).ToString("0.###", Inv), (r.Y * 100).ToString("0.###", Inv), (r.Z * 100).ToString("0.###", Inv)));
    }

    private async void ArrayCopy()
    {
        if (!RequireSelection()) return;
        var count = await Dialogs.PromptNumber(this, T("Array Copy"), T("Number of copies:"), 1);
        if (count is not { } n || n < 1) return;
        var off = await Dialogs.Prompt(this, T("Array Copy"), T("Offset X,Y[,Z]:"), "10,0");
        if (off == null) return;
        var o = off.Split(',').Select(v => double.TryParse(v, NumberStyles.Float, Inv, out var x) ? x : 0).ToArray();
        var dx = o.ElementAtOrDefault(0);
        var dy = o.ElementAtOrDefault(1);
        var dz = o.ElementAtOrDefault(2);
        var sel = Selected;
        _session.Execute(T("Array copy"), () =>
        {
            for (var i = 1; i <= (int)n; i++)
            foreach (var e in sel)
            {
                var c = e.CloneEntity();
                c.Id = 0;
                c.ApplyTransform(Matrix4.Translation(dx * i, dy * i, dz * i));
                _session.Document.AddEntity(c, e.Layer);
            }
        });
    }

    private async void PolarArrayCopy()
    {
        if (!RequireSelection()) return;
        var count = await Dialogs.PromptNumber(this, T("Polar Array Copy"), T("Number of copies:"), 5);
        if (count is not { } n || n < 1) return;
        var ang = await Dialogs.PromptNumber(this, T("Polar Array Copy"), T("Rotation per copy (degrees, around origin):"), 360 / (n + 1));
        if (ang == null) return;
        var sel = Selected;
        _session.Execute(T("Polar array copy"), () =>
        {
            for (var i = 1; i <= (int)n; i++)
            foreach (var e in sel)
            {
                var c = e.CloneEntity();
                c.Id = 0;
                c.ApplyTransform(Matrix4.RotationZ(Angles.ToRadians(ang.Value * i)));
                _session.Document.AddEntity(c, e.Layer);
            }
        });
    }

    private void CenterExtents()
    {
        if (!RequireSelection()) return;
        var sel = Selected;
        var c = CadOps.Bounds(sel).Center;
        _session.Execute(T("Center"), () => CadOps.Transform(sel, Matrix4.Translation(-c.X, -c.Y)));
    }

    private void ApplyTransformations()
    {
        var sel = _session.Selection.Count > 0 ? Selected : _session.Document.AllEntities().ToList();
        _session.Execute(T("Apply transformations"), () => CadOps.Transform(sel, Matrix4.Identity));
    }

    private void Nudge(Key key, bool major)
    {
        if (_session.Selection.Count == 0) return;
        var step = major ? View.Settings.GridMajor : View.Settings.GridMinor;
        var (dx, dy) = key switch
        {
            Key.Left => (-step, 0.0),
            Key.Right => (step, 0.0),
            Key.Up => (0.0, step),
            _ => (0.0, -step),
        };
        var sel = Selected;
        _session.Execute(T("Move"), () => CadOps.Transform(sel, Matrix4.Translation(dx, dy)));
    }

    private async void DividePoints()
    {
        if (!RequireSelection()) return;
        var n = await Dialogs.PromptNumber(this, T("Divide Geometry"), T("Number of points:"), 6);
        if (n is not { } count || count < 1) return;
        ReplaceSelection(T("Divide geometry"), s => [CadOps.Divide(s, (int)count)], removeSources: false);
    }

    private void CenterPoints() => ReplaceSelection(T("Centers"), s =>
    {
        var pl = new PointListEntity();
        pl.Points.AddRange(s.Select(e => e switch
        {
            CircleEntity c => c.Transform.Transform(c.Center),
            ArcEntity a => a.Transform.Transform(a.Center),
            _ => e.Bounds().Center,
        }));
        return [pl];
    }, removeSources: false);

    private async void DrawText()
    {
        var text = await Dialogs.EditText(this, T("Text"), "Text");
        if (string.IsNullOrEmpty(text)) return;
        var height = _session.Document.Units == DrawingUnits.Inches ? 0.5 : 10;
        View.SetTool(new TextTool(text, height));
        View.Focus();
    }

    private void ReportExtremas()
    {
        var b = CadOps.Bounds(_session.Selection.Count > 0 ? Selected : _session.Document.AllEntities());
        if (b.IsEmpty) { Log(T("Nothing to measure.")); return; }
        Log(F("Min: {0:0.####},{1:0.####},{2:0.####}  Max: {3:0.####},{4:0.####},{5:0.####}  Width {6:0.####}  Height {7:0.####}  Depth {8:0.####}",
            b.Min.X, b.Min.Y, b.Min.Z, b.Max.X, b.Max.Y, b.Max.Z, b.Width, b.Height, b.Depth));
    }

    /// <summary>Tools ▸ Mass Properties: of the selected objects; the plate thickness starts as the stock's.</summary>
    private async void ShowMassProperties()
    {
        if (_session.Selection.Count == 0)
        {
            Log(T("Select drawing objects first."));
            return;
        }
        var doc = _session.Document;
        var stock = doc.Machining.Stock;
        var thickness = stock.IsEmpty ? 0 : stock.Max.Z - stock.Min.Z;
        var window = new MassPropertiesWindow(Selected.ToList(), doc.Units, thickness, centre =>
        {
            var point = new PointListEntity();
            point.Points.Add(centre);
            _session.Execute(T("Insert centre of mass"), () => doc.AddEntity(point, doc.ActiveLayer));
            _session.Select([point]);
            View.Invalidate();
            Log(F("Centre of mass inserted at {0:0.####}, {1:0.####}, {2:0.####}.", centre.X, centre.Y, centre.Z));
        });
        await window.ShowDialog(this);
    }

    internal static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch
        {
            // Not all platforms support shell-opening folders.
        }
    }

    // ------------------------------------------------------------------ clipboard

    private const string ClipboardMarker = "BamCamClipboard";

    private string SerializeEntities(IEnumerable<Entity> entities)
    {
        var temp = new CadDocument { Name = ClipboardMarker, Units = _session.Document.Units };
        var layer = new Layer("Clipboard");
        temp.Layers.Add(layer);
        foreach (var e in entities)
        {
            var c = e.CloneEntity();
            c.Id = e.Id;
            temp.AddLoadedEntity(c, layer);
        }
        return CbWriter.ToString(temp);
    }

    /// <summary>
    /// Operations as a drawing with one part and no objects, for the clipboard (also into another drawing: the copies
    /// keep the ids of their objects).
    /// </summary>
    private string SerializeOperations(IEnumerable<MachineOp> ops)
    {
        var temp = new CadDocument { Name = ClipboardMarker, Units = _session.Document.Units };
        var part = new Part { Name = "Clipboard" };
        temp.Parts.Add(part);
        foreach (var op in ops) part.Operations.Add(op.CloneOp());
        return CbWriter.ToString(temp);
    }

    /// <summary>The operations selected in the drawing tree, in the order of the parts (null when none is).</summary>
    private List<MachineOp>? SelectedOperations()
    {
        var chosen = SelectedTags().OfType<MachineOp>().ToHashSet();
        return chosen.Count == 0 ? null : _session.Document.Parts.SelectMany(p => p.Operations).Where(chosen.Contains).ToList();
    }

    /// <summary>Copies operations (reported in the cnc-aus-holz.at forum): Edit ▸ Paste puts them into a part.</summary>
    private async Task CopyOperations(IReadOnlyList<MachineOp> ops)
    {
        var xml = SerializeOperations(ops);
        _internalClipboard = xml;
        // Paste Format takes its values from the first one.
        _clipboardOp = ops[0].CloneOp();
        if (Clipboard != null) await Clipboard.SetTextAsync(xml);
        Log(F("Copied {0} machining operation(s).", ops.Count));
    }

    /// <summary>
    /// Inserts copied operations: after the operation selected in the tree, at the end of the part selected there, or
    /// at the end of the active part.
    /// </summary>
    private void PasteOperations(IReadOnlyList<MachineOp> ops, object? into)
    {
        var doc = _session.Document;
        List<object> tags = into != null ? [into] : SelectedTags().ToList();
        Part part;
        int index;
        if (doc.Parts.SelectMany(p => p.Operations).Where(tags.Contains).LastOrDefault() is { } after)
        {
            part = doc.Parts.First(p => p.Operations.Contains(after));
            index = part.Operations.IndexOf(after) + 1;
        }
        else
        {
            part = tags.OfType<Part>().FirstOrDefault() ?? doc.ActivePart;
            index = part.Operations.Count;
        }
        List<MachineOp> copies = [];
        _session.Execute(T("Paste MOP"), () => copies = doc.CopyOperations(ops, part, index));
        foreach (var op in copies)
        {
            var missing = op.PrimitiveIds.Where(id => doc.FindEntity(id) == null).ToList();
            if (missing.Count > 0) Log(F("{0}: objects {1} do not exist in the drawing.", op.Name, string.Join(", ", missing)));
        }
        Log(F("{0} machining operation(s) pasted into {1}.", copies.Count, part.Name));
        _session.Inspect(copies[0]);
        ShowInTree(copies[0]);
    }

    private async Task CopySelection()
    {
        // Operations selected in the drawing tree (no drawing objects are selected then).
        if (_session.Selection.Count == 0 && SelectedOperations() is { } ops)
        {
            await CopyOperations(ops);
            return;
        }
        if (_session.Selection.Count == 0) return;
        var xml = SerializeEntities(_session.Selection);
        _internalClipboard = xml;
        if (Clipboard != null) await Clipboard.SetTextAsync(xml);
        Log(F("Copied {0} object(s).", _session.Selection.Count));
    }

    private string? _internalClipboard;
    private MachineOp? _clipboardOp;

    private async Task CutSelection()
    {
        await CopySelection();
        DeleteSelection();
    }

    /// <param name="into">For copied operations: the operation to put them after or the part to put them into (the one
    /// right-clicked); else what is selected in the tree.</param>
    private async Task Paste(object? into = null)
    {
        string? xml = null;
        if (Clipboard != null)
        {
            try { xml = await Clipboard.TryGetTextAsync(); } catch { /* ignore */ }
        }
        if (xml == null || !xml.Contains("<CADFile")) xml = _internalClipboard;
        if (xml == null) return;
        try
        {
            var temp = CbReader.Parse(xml);
            // Copied operations (and no objects): into a part.
            if (temp.Parts.SelectMany(p => p.Operations).ToList() is { Count: > 0 } ops && !temp.AllEntities().Any())
            {
                PasteOperations(ops, into);
                return;
            }
            var pasted = new List<Entity>();
            var target = SelectedTreeLayer() ?? _session.Document.ActiveLayer;
            _session.Execute(T("Paste"), () =>
            {
                foreach (var e in temp.AllEntities())
                {
                    e.Id = 0;
                    pasted.Add(_session.Document.AddEntity(e, target));
                }
            });
            _session.Select(pasted);
        }
        catch (Exception ex)
        {
            Log(F("Paste failed: {0}", ex.Message));
        }
    }

    private void PasteFormat()
    {
        // A style chosen in the System tab gets the settings, not the operation behind it.
        if (_stylePanel is { } shown)
        {
            PasteFormatInto(shown.Library, shown.Style);
            return;
        }
        if (_clipboardOp == null)
        {
            Log(T("Paste Format: first copy a machining operation (right-click ▸ Copy)."));
            return;
        }
        if (_session.Inspected is not MachineOp target)
        {
            Log(T("Paste Format: select the machining operation that gets the settings."));
            return;
        }
        if (target.GetType() != _clipboardOp.GetType())
        {
            Log(F("Paste Format: the copied operation ({0}) does not fit {1} ({2}). The settings only fit an operation of the same type.",
                T(_clipboardOp.DisplayType), target.Name, T(target.DisplayType)));
            return;
        }
        _session.Execute(T("Paste format"), () => target.PasteFormatFrom(_clipboardOp));
    }

    // ------------------------------------------------------------------ CAM

    /// <summary>
    /// A free name from the type of <paramref name="op"/> and a number: "Trochoidal Pocket" gives TrochoidalPocket1. A
    /// note in brackets is no part of it (the name goes into comments of the G-code, where brackets would nest).
    /// </summary>
    private string UniqueOpName(MachineOp op, IEnumerable<string>? taken = null)
    {
        var type = op.DisplayType.Split(" (")[0].Replace(" ", "").Replace("(", "").Replace(")", "");
        var all = _session.Document.Parts.SelectMany(p => p.Operations).Select(o => o.Name).Concat(taken ?? []).ToHashSet();
        for (var i = 1; ; i++)
            if (!all.Contains(type + i)) return type + i;
    }

    private void ApplyUnitDefaults(MachineOp op)
    {
        var doc = _session.Document;
        op.ToolDiameter.Value = doc.Machining.ToolDiameter > 0 ? doc.Machining.ToolDiameter : op.ToolDiameter.Value;
        if (doc.Machining.ToolNumber > 0) op.ToolNumber.Value = doc.Machining.ToolNumber;
        if (doc.Units != DrawingUnits.Inches) return;
        op.PlungeFeedrate.Value = 10;
        op.CutFeedrate.Value = 30;
        op.ClearancePlane.Value = 0.125;
        if (op is DepthOp d)
        {
            d.DepthIncrement.Value = 0.015;
            d.TargetDepth.Value = -0.04;
        }
    }

    private void CreateOp(MachineOp op)
    {
        var sel = Selected;
        if (op is Profile3DOp && !sel.Any(e => e is SurfaceEntity))
        {
            Log(T("Select surface (mesh) objects before inserting a 3D Profile operation. Import meshes with File > Open (.stl)."));
            return;
        }
        // Face milling without a selection faces the stock.
        if (op is DrillOp ? !sel.Any() : op is not FaceMillingOp && !sel.Any(e => e is not PointListEntity))
        {
            Log(F("Select drawing objects before inserting a {0} operation.", T(op.DisplayType)));
            return;
        }
        var doc = _session.Document;
        // A profile cuts inside where the objects are holes (inside other outlines of the drawing), else outside. Holes and
        // outlines selected together give two profiles: the holes first, while the part is still held by its outline.
        // Plasma likewise (its holes on their own are cut inside, with the lead moves in the hole).
        var groups = new List<(MachineOp Op, List<Entity> Objects, InsideOutside? Side)>();
        if (op is ProfileOp or PlasmaOp)
        {
            var (holes, rest) = ProfileSides.Split(doc, sel);
            if (holes.Count > 0 && rest.Count > 0)
            {
                groups.Add((op, holes, InsideOutside.Inside));
                groups.Add((op.CloneOp(), rest, InsideOutside.Outside));
            }
            // Outlines alone: a profile cuts outside; a plasma cut keeps Automatic (an island in them is cut as a hole).
            else groups.Add((op, sel.ToList(), holes.Count > 0 ? InsideOutside.Inside : op is ProfileOp ? InsideOutside.Outside : null));
        }
        else groups.Add((op, sel.ToList(), null));
        var taken = new HashSet<string>();
        foreach (var (o, objects, _) in groups)
        {
            o.Name = UniqueOpName(o, taken);
            taken.Add(o.Name);
            o.PrimitiveIds.AddRange(objects.Select(e => e.Id));
            // Sketches of which single outlines were clicked: only those.
            foreach (var e in objects)
                if (_session.SelectedContours(e) is { } keys && e is SketchEntity sketch)
                    o.Contours.AddRange(ContourRefs(sketch, keys));
        }
        var part = doc.ActivePart;
        _session.Execute(F("Insert {0}", T(op.DisplayType)), () =>
        {
            foreach (var (o, objects, side) in groups)
            {
                part.Operations.Add(o);
                if (CamLibraries.FindStyleLibrary(doc, part) == null) ApplyUnitDefaults(o);
                LibraryFiles.ApplyStyle(doc, o);
                if (o is IInchDefaults inchOp && doc.Units == DrawingUnits.Inches) inchOp.UseInchDefaults();
                var stockEmpty = (part.Stock.IsEmpty ? doc.Machining.Stock : part.Stock).IsEmpty;
                if (o is Profile3DOp p3 && stockEmpty)
                {
                    // Without stock: machine from the top of the selected meshes down to their lowest point.
                    var b = Core.Cad.CadOps.Bounds(objects.OfType<SurfaceEntity>());
                    p3.StockSurface.Set(Math.Round(b.Max.Z, 3));
                    p3.TargetDepth.Set(Math.Round(b.Min.Z, 3));
                }
                // Turning starts at the radius of the stock (and follows it when the stock changes), unless the style
                // gives a Stock Surface.
                if (o is TurningOp turning && !LibraryFiles.StyleSets(doc, o, "StockSurface"))
                {
                    var stock = part.Stock.IsEmpty ? doc.Machining.Stock : part.Stock;
                    if (!stock.IsEmpty) turning.StockSurface.Value = stock.SurfaceZ;
                    turning.StockSurface.State = ParamState.Auto;
                }
                if (o is DepthOp depth && (depth.TargetDepth.Value >= depth.StockSurface.Value && (stockEmpty || depth.TargetDepth.State != ParamState.Auto)))
                    depth.TargetDepth.Set(doc.Units == DrawingUnits.Inches ? -0.04 : -1);
                // The side found from the drawing, unless the style sets one.
                if (o is ProfileOp profile && side is { } s && profile.InsideOutside.Value != s && !LibraryFiles.StyleSets(doc, o, "InsideOutside"))
                    profile.InsideOutside.Set(s);
                if (o is PlasmaOp plasma && side is { } k && !LibraryFiles.StyleSets(doc, o, "KerfSide"))
                    plasma.KerfSide.Set(k == InsideOutside.Inside ? PlasmaKerfSide.Inside : PlasmaKerfSide.Outside);
            }
        });
        var first = groups[0].Op;
        _session.Inspect(first);
        ShowInTree(first);
        foreach (var (o, objects, _) in groups)
        {
            Log(F("{0} added to {1} ({2} object(s)). Set Target Depth and tool, then generate toolpaths.", o.Name, part.Name, objects.Count));
            if (o.Contours.Count > 0)
                Log(F("{0}: only the {1} chosen outline(s) of the sketch. Primitive IDs [...] changes them; a sketch selected in the drawing tree is machined whole.", o.Name,
                    objects.OfType<SketchEntity>().Where(s => o.Contours.Any(c => c.Entity == s.Id)).Sum(s => o.PathsOf(s).Count())));
        }
        if (groups.Count == 2)
            Log(F("{0} cuts the {1} hole(s) inside, {2} the outline(s) outside: the selection had both.", groups[0].Op.Name, groups[0].Objects.Count, groups[1].Op.Name));
        else if (groups[0].Side == InsideOutside.Inside && groups[0].Op is ProfileOp { InsideOutside.Value: InsideOutside.Inside } or PlasmaOp { KerfSide.Value: PlasmaKerfSide.Inside })
            Log(F("{0} cuts inside: the selected outlines lie inside others of the drawing.", groups[0].Op.Name));
    }

    private void NewPart()
    {
        var doc = _session.Document;
        var part = new Part { Name = doc.UniquePartName() };
        _session.Execute(T("New part"), () =>
        {
            doc.Parts.Add(part);
            doc.ActivePartName = part.Name;
        });
        _session.Inspect(part);
    }

    private IEnumerable<(Part Part, MachineOp Op)> OpsInScope(PostScope scope) =>
        _session.Document.Parts
            .Where(p => scope.Part == null || p == scope.Part)
            .Where(p => p.Enabled || scope.Part != null || scope.Operation != null)
            .SelectMany(p => p.Operations.Select(o => (p, o)))
            .Where(x => scope.Operation == null || x.o == scope.Operation)
            .Where(x => x.o.Enabled || scope.Operation != null);

    private bool _generating;

    private void GenerateToolpaths(PostScope? scope = null) => _ = GenerateToolpathsAsync(scope);

    /// <summary>
    /// Generates toolpaths on a worker thread, one operation at a time, so the window keeps repainting.
    /// Editing is disabled meanwhile because generators read the live document. From a moment on, a small window
    /// offers to cancel. Returns false when it was cancelled or another generation is running: the toolpaths are then
    /// not all there.
    /// </summary>
    private async Task<bool> GenerateToolpathsAsync(PostScope? scope = null)
    {
        if (_generating) return false;
        scope ??= PostScope.All;
        _generating = true;
        var content = (Control)Content!;
        content.IsEnabled = false;
        Cursor = new Cursor(StandardCursorType.Wait);
        using var cancel = new CancellationTokenSource();
        if (_diagnosticCancelAfter is { } delay) cancel.CancelAfter(delay);
        var running = GenerateCore(scope, cancel.Token);
        GenerateProgressWindow? progress = null;
        try
        {
            if (await Task.WhenAny(running, Task.Delay(1000)) != running)
            {
                progress = new GenerateProgressWindow(cancel.Cancel) { Message = StatusText.Text ?? "" };
                _generateProgress = progress;
                progress.Show(this);
            }
            return await running;
        }
        finally
        {
            _generateProgress = null;
            progress?.Finish();
            _generating = false;
            content.IsEnabled = true;
            Cursor = Cursor.Default;
            SetStatus(T("Ready"));
        }
    }

    private GenerateProgressWindow? _generateProgress;

    /// <summary>--cancel-after: cancels generating toolpaths after this time, as the button of the window does.</summary>
    private TimeSpan? _diagnosticCancelAfter;

    /// <summary>Returns false when cancelled. Operations finished before that keep their new toolpaths.</summary>
    private async Task<bool> GenerateCore(PostScope scope, CancellationToken cancel)
    {
        var sw = Stopwatch.StartNew();
        var count = 0;
        var ops = OpsInScope(scope).ToList();
        var cancelled = new TaskCompletionSource();
        using var registration = cancel.Register(() => cancelled.TrySetResult());
        foreach (var (_, op) in ops)
        {
            var status = F("Generating toolpaths: {0} ({1}/{2})…", op.Name, count + 1, ops.Count);
            SetStatus(status);
            if (_generateProgress != null) _generateProgress.Message = status;
#if BROWSER
            await Task.Delay(30, CancellationToken.None); // one thread: the page shows the status before it calculates, and takes a click on Cancel
#endif
            var doc = _session.Document;
            // Like CamBam, Default values are taken from the CAM style when toolpaths are generated
            // (the values cached in the drawing may come from another style library version).
            BamCam.IO.Cb.LibraryFiles.ApplyStyle(doc, op);
            var run = Task.Run(() => ToolpathGenerator.Generate(doc, op, cancel));
            // Not every calculation looks at the token: the window comes back at once, and the rest of it is dropped.
            await Task.WhenAny(run, cancelled.Task);
            if (cancel.IsCancellationRequested)
            {
                _ = run.ContinueWith(t => t.Exception, TaskScheduler.Default);
                Log(F("Toolpath generation cancelled. {0} operation(s) finished, {1} keeps its previous toolpath.", count, op.Name));
                UpdateNesting(_session.Document.Parts.Where(p => scope.Part == null || p == scope.Part));
                View.Invalidate();
                return false;
            }
            var tp = await run;
            _session.SetToolpath(op, tp);
            foreach (var w in tp.Warnings) Log(F("Warning: {0}", w));
            var len = 0.0;
            Point3? pos = null;
            foreach (var m in tp.Moves.Where(m => m.IsMotion))
            {
                if (pos is { } p) len += Toolpath.MoveLength(p, m);
                pos = m.To;
            }
            var t = PartTime.Clock(tp.EstimateSeconds(spindleSpeed: op.SpindleSpeed.Value));
            Log(F("{0}: {1} moves, length {2:0.#}, est. time {3}", op.Name, tp.Moves.Count, len, t));
            count++;
        }
        if (count == 0) Log(T("No enabled machining operations."));
        else Log(F("Toolpaths generated in {0} ms.", sw.ElapsedMilliseconds));
        UpdateNesting(_session.Document.Parts.Where(p => scope.Part == null || p == scope.Part));
        LogTimes(ops.Select(o => o.Op));
        View.Invalidate();
        return true;
    }

    /// <summary>The estimated times summed up: of each part when there are several (or it is nested), and of all together.</summary>
    private void LogTimes(IEnumerable<MachineOp> operations)
    {
        var parts = PartTime.Of(_session.Document, operations, _session.Toolpaths);
        if (parts.Sum(p => p.Operations * p.Copies) < 2) return;
        foreach (var p in parts.Where(p => parts.Count > 1 || p.Copies > 1))
            Log(p.Copies > 1
                ? F("Part {0}: {1} operation(s) x {2} copies, est. time {3}", p.Part.Name, p.Operations, p.Copies, PartTime.Clock(p.Seconds))
                : F("Part {0}: {1} operation(s), est. time {2}", p.Part.Name, p.Operations, PartTime.Clock(p.Seconds)));
        Log(F("Total est. time {0} (without tool changes)", PartTime.Clock(parts.Sum(p => p.Seconds))));
    }

    /// <summary>Re-lays out Grid / ISO Grid nest copies (spacing is measured between toolpaths).</summary>
    private void UpdateNesting(IEnumerable<Part> parts)
    {
        foreach (var part in parts)
            if (NestingLayout.Update(_session.Document, part, _session.Toolpaths))
                Log(F("{0}: {1} nest copies ({2}).", part.Name, part.NestingItems.Count, part.Nesting.NestMethod));
    }

    private ToolpathFilterWindow? _filterWindow;

    private void ShowToolpathFilter()
    {
        if (_filterWindow == null)
        {
            _filterWindow = new ToolpathFilterWindow(View);
            _filterWindow.Closed += (_, _) =>
            {
                // Closing the filter shows all toolpaths again.
                View.Settings.Filter.IndexEnabled = false;
                View.Settings.Filter.ZEnabled = false;
                View.Invalidate();
                _filterWindow = null;
            };
            _filterWindow.Show(this);
        }
        else
        {
            _filterWindow.Load();
            _filterWindow.Activate();
        }
    }

    /// <summary>
    /// The folder a save dialog starts in: that of <paramref name="path"/> when it has one that exists, else that of the
    /// drawing; null for a new drawing (the system's choice). Without it the dialog starts where the last file dialog
    /// was, which after opening a drawing from Recent Files is not the drawing's folder.
    /// </summary>
    private async Task<IStorageFolder?> DrawingFolder(string? path = null)
    {
        foreach (var file in new[] { path, _session.Document.FilePath })
        {
            if (string.IsNullOrWhiteSpace(file) || !Path.IsPathRooted(file)) continue;
            var dir = Path.GetDirectoryName(file);
            if (dir != null && Directory.Exists(dir)) return await StorageProvider.TryGetFolderFromPathAsync(dir);
        }
        return null;
    }

    private string ExpandOutFile(string pattern)
    {
        var doc = _session.Document;
        var name = pattern.Replace("{$cbfile.name}", doc.Name, StringComparison.OrdinalIgnoreCase);
        if (!Path.IsPathRooted(name) && doc.FilePath != null)
            name = Path.Combine(Path.GetDirectoryName(doc.FilePath)!, name);
        return name;
    }

    /// <summary>
    /// What Machining > Produce G-code and its toolbar button post: the whole drawing, or with G-code Follows Selection
    /// the part or operation selected in the drawing tree (issue 11).
    /// </summary>
    private PostScope MenuPostScope()
    {
        if (!_settings.GCodeFollowsSelection) return PostScope.All;
        return _session.Inspected switch
        {
            Core.Cam.MachineOp op when _session.Document.Parts.FirstOrDefault(p => p.Operations.Contains(op)) is { } part => new PostScope(part, op),
            Core.Cam.Part part => new PostScope(part),
            _ => PostScope.All,
        };
    }

    /// <summary>"whole drawing", "part Part1", "operation Pocket1": what a post covers, for the save dialog.</summary>
    private static string ScopeLabel(PostScope scope) =>
        scope.Operation != null ? F("operation {0}", scope.Operation.Name)
        : scope.Part != null ? F("part {0}", scope.Part.Name)
        : T("whole drawing");

    private async Task ProduceGCode(PostScope scope)
    {
        var doc = _session.Document;
        var ops = OpsInScope(scope).ToList();
        if (ops.Count == 0) { Log(T("Nothing to post: no enabled machining operations.")); return; }
        if ((ops.Any(o => !_session.Toolpaths.ContainsKey(o.Op)) || doc.Machining.RebuildToolpathBeforePost == RebuildToolpath.Always)
            && !await GenerateToolpathsAsync(scope)) return;

        var partName = scope.Part?.Name ?? ops[0].Part.Name;
        // An operation has no output file of its own: the one chosen for it last, while BamCam runs.
        var outFile = scope.Operation != null ? OperationOutFile(scope.Operation, partName)
            : scope.Part?.OutFile ?? doc.Machining.OutFile;
        string? path = string.IsNullOrWhiteSpace(outFile) ? null : ExpandOutFile(outFile);
        var showDialog = path == null || !Path.IsPathRooted(path) || _settings.OutFilePrompt == OutFilePrompt.Always;
        if (!showDialog && _settings.OutFilePrompt == OutFilePrompt.IfExists && File.Exists(path))
        {
            var answer = await Dialogs.Ask(this, T("Produce G-code"), F("{0}\nalready exists. Overwrite it?\n(No = choose another file)", path));
            if (answer == null) return;
            showDialog = answer == false;
        }
        if (showDialog)
        {
            var ext = _settings.DefaultGCodeExtension;
            var suggested = path != null && Path.IsPathRooted(path) ? Path.GetFileName(path)
                : scope.Operation != null ? GCodeFileName.Stem(doc.Name, partName, scope.Operation.Name) + ext
                : scope.Part != null ? GCodeFileName.Stem(doc.Name, scope.Part.Name) + ext : $"{doc.Name}{ext}";
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = T("Produce G-code") + " – " + ScopeLabel(scope),
                // The folder of the file written before, else that of the drawing (also when it was opened from Recent Files).
                SuggestedStartLocation = await DrawingFolder(path),
                SuggestedFileName = suggested,
                DefaultExtension = ext.TrimStart('.'),
                FileTypeChoices = [NcType, AllType],
            });
            if (file?.TryGetLocalPath() is not { } chosen) return;
            path = chosen;
            // Remembered, so that the next time it is written again without the dialog (as Out File Prompt says): the
            // whole drawing and a part in their Out File (saved with the drawing), an operation while BamCam runs.
            var dir = doc.FilePath != null ? Path.GetDirectoryName(doc.FilePath) : null;
            var rel = dir != null && Path.GetDirectoryName(path) == dir ? Path.GetFileName(path) : path;
            if (scope.Operation != null) _operationOutFiles.AddOrUpdate(scope.Operation, new(path, doc.Name, partName, scope.Operation.Name));
            else if (scope.Part is { } part) _session.Execute(T("Set output file"), () => part.OutFile = rel);
            else _session.Execute(T("Set output file"), () => doc.Machining.OutFile = rel);
        }

        var (post, result) = PostDrawing(scope);
        try
        {
            File.WriteAllText(path!, result.Text);
            _lastGCodePath = path;
            Log(F("G-code written to {0} ({1} lines, post processor '{2}').", path, result.LineCount, post.Name));
        }
        catch (Exception ex)
        {
            Log(F("Could not write {0}: {1}", path, ex.Message));
            return;
        }
        await RunPostBuild(post, path!, doc.Name);
    }

    /// <summary>Posts with the post processor of the drawing; the warnings go to the message window.</summary>
    private (PostProcessorDefinition Post, PostResult Result) PostDrawing(PostScope scope)
    {
        var doc = _session.Document;
        var post = _system.Resolve(doc.Machining.PostProcessor);
        // A file from another computer: G-code for the wrong machine must not go unnoticed.
        if (!string.IsNullOrWhiteSpace(doc.Machining.PostProcessor) && !post.Name.Equals(doc.Machining.PostProcessor, StringComparison.OrdinalIgnoreCase))
            Log(F("Post processor '{0}' of this drawing not found; using '{1}'.", doc.Machining.PostProcessor, post.Name));
        var result = GCodePoster.Post(doc, _session.Toolpaths, post, scope);
        foreach (var w in result.Warnings.Distinct()) Log(F("Post: {0}", w));
        return (post, result);
    }

    /// <summary>G-code for a plugin: as Produce G-code, but without a file and without the post-build command.</summary>
    private async Task<string?> PostGCodeText()
    {
        var doc = _session.Document;
        var ops = OpsInScope(PostScope.All).ToList();
        if (ops.Count == 0)
        {
            Log(T("Nothing to post: no enabled machining operations."));
            return null;
        }
        if ((ops.Any(o => !_session.Toolpaths.ContainsKey(o.Op)) || doc.Machining.RebuildToolpathBeforePost == RebuildToolpath.Always)
            && !await GenerateToolpathsAsync(PostScope.All)) return null;
        return PostDrawing(PostScope.All).Result.Text;
    }

    /// <summary>
    /// Runs the post processor's post-build command on the written G-code file (as CamBam does). A command is run only
    /// after the user allowed it once (a post processor file from elsewhere could start any program); it is started
    /// directly, without a shell, and its exit code and error output go to the message window.
    /// </summary>
    private async Task RunPostBuild(PostProcessorDefinition post, string outFile, string drawingName)
    {
        if (PostBuild.Prepare(post, outFile, drawingName) is not { } command) return;
        var shown = command.Program + " " + string.Join(" ", command.Arguments.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
        var key = PostBuild.ApprovalKey(post);
        if (!_settings.ApprovedPostBuildCommands.Contains(key))
        {
            var answer = await Dialogs.Ask(this, T("Post-Build Command"),
                F("The post processor '{0}' wants to run this program after writing the G-code:\n\n{1}\n\nOnly allow programs you know. Allow it (remembered for this command)?", post.Name, shown),
                withCancel: false);
            if (answer != true)
            {
                Log(F("Post-build command not run: {0}", shown));
                return;
            }
            _settings.ApprovedPostBuildCommands.Add(key);
            SaveSettings();
        }
        try
        {
            SetStatus(F("Running post-build command: {0}", Path.GetFileName(command.Program)));
            var result = await ProgramRunner.RunAsync(command.Program, command.Arguments,
                Path.GetDirectoryName(Path.GetFullPath(outFile)) ?? "", TimeSpan.FromSeconds(60));
            if (result.ExitCode is not { } exitCode)
            {
                Log(F("Post-build command still running after {0} s; BamCam does not wait for it any longer: {1}", 60, shown));
                return;
            }
            Log(exitCode == 0
                ? F("Post-build command finished: {0}", shown)
                : F("Post-build command failed (exit code {0}): {1}", exitCode, shown));
            foreach (var line in result.Output.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).Take(20)) Log("  " + line);
        }
        catch (Exception ex)
        {
            Log(F("Post-build command could not be run: {0} ({1})", shown, ex.Message));
        }
        finally
        {
            SetStatus(T("Ready"));
        }
    }

    private string? _lastGCodePath;

    /// <summary>The G-code file chosen for an operation posted on its own, while BamCam runs (an operation has no Out File).</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Core.Cam.MachineOp, ChosenFile> _operationOutFiles = new();

    /// <summary>A chosen file with the names at that time.</summary>
    private sealed record ChosenFile(string Path, string Drawing, string Part, string Operation);

    /// <summary>The file chosen before for the operation (or ""); a suggested name follows when it or its part was renamed (issue 67).</summary>
    private string OperationOutFile(Core.Cam.MachineOp op, string part) =>
        _operationOutFiles.TryGetValue(op, out var file)
            ? GCodeFileName.Follow(file.Path, GCodeFileName.Stem(file.Drawing, file.Part, file.Operation), GCodeFileName.Stem(file.Drawing, part, op.Name))
            : "";

    private void EditGCode()
    {
        var path = _lastGCodePath ?? (string.IsNullOrWhiteSpace(_session.Document.Machining.OutFile) ? null : ExpandOutFile(_session.Document.Machining.OutFile));
        if (path == null || !File.Exists(path))
        {
            Log(T("No G-code file yet. Use Produce Gcode first."));
            return;
        }
        if (!string.IsNullOrWhiteSpace(_settings.GCodeEditor))
        {
            try
            {
                Process.Start(new ProcessStartInfo(_settings.GCodeEditor, $"\"{path}\"") { UseShellExecute = true });
                return;
            }
            catch (Exception ex)
            {
                Log(F("Could not start G-code editor '{0}': {1}. Using the internal editor.", _settings.GCodeEditor, ex.Message));
            }
        }
        new GCodeWindow(path).Show(this);
    }

    private SimulationWindow? _simulationWindow;

    /// <summary>
    /// What the simulation shows for the selection in the drawing tree: the selected milling or turning operation, the
    /// enabled ones of the selected part, or (machining options, drawing, nothing) all enabled ones. Null when
    /// something else is selected (the simulation keeps what it shows).
    /// </summary>
    private (List<MachineOp> Ops, PostScope Scope)? SimulationScope()
    {
        var doc = _session.Document;
        static bool Milling(MachineOp o) => Core.Simulation.MillingSimulation.CanSimulate(o);
        return _session.Inspected switch
        {
            MachineOp op when Milling(op) => ([op], new PostScope(doc.Parts.FirstOrDefault(p => p.Operations.Contains(op)), op)),
            Part part => (part.Operations.Where(o => o.Enabled && Milling(o)).ToList(), new PostScope(part)),
            null or CadDocument or MachiningOptions =>
                (doc.Parts.Where(p => p.Enabled).SelectMany(p => p.Operations).Where(o => o.Enabled && Milling(o)).ToList(), PostScope.All),
            _ => null,
        };
    }

    /// <summary>
    /// Generates the missing toolpaths of the operations to simulate, and of the enabled ones before the first of them
    /// in its part, which the simulation cuts first (Previous operations as cut). False when cancelled.
    /// </summary>
    private async Task<bool> GenerateForSimulationAsync(List<MachineOp> ops, PostScope scope)
    {
        if (ops.Any(o => !_session.Toolpaths.ContainsKey(o)) && !await GenerateToolpathsAsync(scope)) return false;
        if (ops.Count == 0 || _session.Document.Parts.FirstOrDefault(p => p.Operations.Contains(ops[0])) is not { } part) return true;
        foreach (var op in part.Operations.TakeWhile(o => o != ops[0]).ToList())
            if (op.Enabled && Core.Simulation.MillingSimulation.IsMilling(op) && !_session.Toolpaths.ContainsKey(op)
                && !await GenerateToolpathsAsync(new PostScope(part, op)))
                return false;
        return true;
    }

    /// <summary>Opens the 3D simulation for the selection; generates missing toolpaths first.</summary>
    private async Task ShowSimulation()
    {
        var (ops, scope) = SimulationScope() ?? (_session.Document.Parts.SelectMany(p => p.Operations)
            .Where(o => o.Enabled && Core.Simulation.MillingSimulation.CanSimulate(o)).ToList(), PostScope.All);
        if (ops.Count == 0)
        {
            Log(T("There are no operations to simulate."));
            return;
        }
        if (!await GenerateForSimulationAsync(ops, scope)) return;
        if (_simulationWindow is { } open)
        {
            open.ShowOperations(ops);
            open.Activate();
            return;
        }
        var window = new SimulationWindow(_session.Document, _session.Toolpaths, AddSimulatedSurface);
        window.ShowOperations(ops);
        window.Closed += (_, _) => _simulationWindow = null;
        _simulationWindow = window;
        window.ShowFor(this);
    }

    /// <summary>The material of the simulation as a surface on a layer of its own, as one undo step.</summary>
    private void AddSimulatedSurface(SurfaceEntity surface)
    {
        var doc = _session.Document;
        _session.Execute(T("Add simulated surface"), () =>
        {
            var layer = new Layer(doc.UniqueLayerName(T("Simulation")));
            doc.Layers.Add(layer);
            doc.AddEntity(surface, layer);
        });
        Log(F("Simulated material added as a surface with {0} triangles on layer {1}.", surface.Faces.Count / 3, surface.Layer?.Name ?? ""));
        View.Invalidate();
    }

    /// <summary>Values as a plugin passes them to AskValues, for the --window values screenshot.</summary>
    private sealed class DiagnosticStar
    {
        [System.ComponentModel.Category("Star"), System.ComponentModel.Description("Number of points of the star.")]
        public int Points { get; set; } = 5;
        [System.ComponentModel.Category("Star"), System.ComponentModel.DisplayName("Outer Radius")] public double Outer { get; set; } = 50;
        [System.ComponentModel.Category("Star"), System.ComponentModel.DisplayName("Inner Radius")] public double Inner { get; set; } = 20;
        [System.ComponentModel.Category("Position")] public double Rotation { get; set; }
        [System.ComponentModel.Category("Position")] public bool Closed { get; set; } = true;
        [System.ComponentModel.Category("Position")] public DrawingUnits Units { get; set; }
    }

    private ValuesDialog DiagnosticValuesDialog()
    {
        var star = new DiagnosticStar();
        return new ValuesDialog("Star", star, () =>
        {
            var points = Enumerable.Range(0, 2 * Math.Max(star.Points, 2)).Select(i =>
                Point2.FromAngle(Math.PI / 2 + Angles.ToRadians(star.Rotation) + Math.PI * i / Math.Max(star.Points, 2), i % 2 == 0 ? star.Outer : star.Inner));
            return [Path2.FromPoints(points.ToList(), star.Closed)];
        });
    }

    /// <summary>Simulation window for the selection, for the --window simulation screenshot.</summary>
    private SimulationWindow SimulationForDiagnostics()
    {
        var window = new SimulationWindow(_session.Document, _session.Toolpaths, AddSimulatedSurface);
        if (SimulationScope() is { } s) window.ShowOperations(s.Ops);
        return window;
    }

    /// <summary>An open simulation follows the operation or part selected in the drawing tree.</summary>
    private async void FollowSelectionInSimulation()
    {
        if (_simulationWindow is not { } window || SimulationScope() is not { } s || s.Ops.Count == 0) return;
        if (!await GenerateForSimulationAsync(s.Ops, s.Scope)) return;
        if (_simulationWindow == window) window.ShowOperations(s.Ops);
    }
}
