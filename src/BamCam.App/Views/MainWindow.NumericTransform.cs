using Avalonia;
using Avalonia.Controls;
using BamCam.Core.Cad;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

public partial class MainWindow
{
    private NumericTransformWindow? _numericTransform;

    /// <summary>
    /// Edit ▸ Transform ▸ Numeric: a window that stays open beside the drawing. It opens where it was last, and again at the
    /// next start when it was open at the end (reported in the cnc-aus-holz.at forum).
    /// </summary>
    /// <param name="restore">At the start of BamCam: the main window keeps the keyboard.</param>
    private void ShowNumericTransform(bool restore = false)
    {
        if (_numericTransform is { } open)
        {
            open.Activate();
            return;
        }
        var window = CreateNumericTransformWindow();
        if (_settings is { NumericTransformX: { } x, NumericTransformY: { } y })
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = new PixelPoint(x, y);
        }
        window.ShowActivated = !restore;
        var withBamCam = false;
        window.Closing += (_, e) =>
        {
            (_settings.NumericTransformX, _settings.NumericTransformY) = (window.Position.X, window.Position.Y);
            // Closed together with BamCam: it stays marked as open.
            withBamCam = e.CloseReason != WindowCloseReason.WindowClosing;
        };
        window.Closed += (_, _) =>
        {
            _numericTransform = null;
            if (withBamCam) return; // saved when the main window has closed
            _settings.NumericTransformOpen = false;
            SaveSettings();
        };
        _numericTransform = window;
        _settings.NumericTransformOpen = true;
        window.Show(this);
    }

    private NumericTransformWindow CreateNumericTransformWindow() => new(
        () => CadOps.Bounds(Selected),
        () => _session.Selection.Count,
        ApplyNumericTransform,
        lines =>
        {
            View.TransformPreview = lines;
            View.Invalidate();
        });

    /// <summary>
    /// Applies a matrix to the selection, or to copies of it (each transformed once more than the one before; the last one
    /// is selected then, so that Apply goes on from it), as one undo step. Circles and arcs turned out of the XY plane
    /// keep their values and get the matrix beside them (<see cref="Entity.Transform"/>).
    /// </summary>
    private void ApplyNumericTransform(Matrix4 m, int copies)
    {
        if (_generating) return;
        var targets = Selected.ToList();
        if (targets.Count == 0) return;

        var created = new List<Entity>();
        _session.Execute(T("Transform"), () =>
        {
            var step = m;
            for (var i = 0; i < copies; i++, step *= m)
            {
                created.Clear();
                foreach (var e in targets)
                {
                    var clone = e.CloneEntity();
                    clone.Id = 0;
                    _session.Document.AddEntity(clone, e.Layer);
                    clone.ApplyTransform(step);
                    created.Add(clone);
                }
            }
            if (copies == 0) CadOps.Transform(targets, m);
        });
        if (copies > 0) _session.Select(created);
        Log(F("Transform applied to {0} object(s).", targets.Count));
        View.Invalidate();
    }
}
