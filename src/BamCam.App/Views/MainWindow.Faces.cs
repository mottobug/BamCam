using BamCam.App.Drawing;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

// Edit > Surface > Find Outlines and Turn Face Up: a body that lies as it should only after the import.
public partial class MainWindow
{
    /// <summary>A millimetre in the units of the drawing.</summary>
    private double Millimetre => _session.Document.Units == DrawingUnits.Inches ? 1 / 25.4 : 1;

    /// <summary>
    /// The outlines of the flat faces looking up, at their heights, on a layer of their own: of the selected meshes, or
    /// without a selection of all that can be seen.
    /// </summary>
    private async Task FindOutlines(IReadOnlyList<SurfaceEntity>? bodies = null)
    {
        var title = T("Find Outlines");
        bodies ??= Selected.OfType<SurfaceEntity>().ToList();
        if (bodies.Count == 0)
            bodies = _session.Document.Layers.Where(l => l is { Visible: true, Locked: false }).SelectMany(l => l.Entities).OfType<SurfaceEntity>().Where(s => !s.Hidden).ToList();
        if (bodies.Count == 0)
        {
            Log(T("Select one or more surfaces (meshes) first."));
            return;
        }
        var unit = Millimetre;
        var document = _session.Document;
        var meshes = bodies.Select(b => MeshOutlines.Triangles([b])).ToList();
        var outlines = await Task.Run(() => meshes.SelectMany(m => new FlatFaces(m, unit).OutlinesUp()).ToList());
        if (_session.Document != document) return;
        if (outlines.Count == 0)
        {
            Log(F("{0}: no flat face looks straight up.", title));
            return;
        }
        // Outlines found before (or by the import) stay on their layer, so that they can be hidden or deleted as a whole.
        Layer? layer = null;
        _session.Execute(title, () =>
        {
            for (var n = 1; layer == null; n++)
            {
                var name = T("Outlines") + (n == 1 ? "" : " " + n);
                layer = document.Layers.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (layer == null) document.Layers.Add(layer = new Layer(name) { Color = new RgbColor(0, 170, 255) });
                else if (layer.EntityCount > 0 || !layer.Visible || layer.Locked) layer = null;
            }
            foreach (var o in outlines) document.AddEntity(o, layer);
        });
        _session.Select(outlines);
        var heights = outlines.Select(o => Math.Round(o.Bounds().Max.Z, 3)).Distinct().OrderDescending().ToList();
        Log(F("{0}: {1} outline(s) on the layer {2}, at Z {3}.", title, outlines.Count, layer!.Name,
            string.Join("; ", heights.Take(12).Select(z => z.ToString("0.###", Inv))) + (heights.Count > 12 ? "; …" : "")));
        View.Invalidate();
    }

    /// <summary>A click on a flat face turns its body so that the face looks up; then, if wanted, the outlines are found.</summary>
    private void TurnFaceUp() => View.SetTool(new TurnFaceUpTool(Millimetre, (body, normal) => _ = TurnFaceUp(body, normal)));

    private async Task TurnFaceUp(SurfaceEntity body, Point3 normal)
    {
        // With the body selected all that is selected turns with it (an assembly, its drawn outlines).
        var objects = Selected.Contains(body) ? Selected : [body];
        if (normal.Z > 1 - 1e-12) Log(T("Turn Face Up: the face looks up already."));
        else
        {
            _session.Execute(T("Turn Face Up"), () => FlatFaces.TurnUp(objects, normal));
            _session.Select(objects);
            View.Invalidate();
            Log(F("Turn Face Up: {0} object(s) turned.", objects.Count));
        }
        var bodies = objects.OfType<SurfaceEntity>().ToList();
        if (await Dialogs.Choose(this, T("Turn Face Up"), T("Also find the outlines of the flat faces that look up now?"), T("Yes"), T("No")) == 0)
            await FindOutlines(bodies);
    }
}
