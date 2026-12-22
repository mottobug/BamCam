using System.ComponentModel;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

public partial class MainWindow
{
    /// <summary>The values asked for before converting; the names and texts are those of <see cref="DashedLineEntity"/>.</summary>
    private sealed class DashValues
    {
        [Category("Dashed Line"), DisplayName("Line Style"),
         Description("Dashes, dots or both. Dots are short dashes, a tenth of the Dash Length. Continuous shows the lines it was made of.")]
        public DashedLineStyle Style { get; set; }

        [Category("Dashed Line"), DisplayName("Dash Length"),
         Description("Length of a dash in drawing units; a long dash is twice as long, a dot a tenth.")]
        public double DashLength { get; set; }

        [Category("Dashed Line"), DisplayName("Gap"),
         Description("Length of the gaps in drawing units, measured along the line. A tool of some width makes them shorter by its diameter.")]
        public double Gap { get; set; }

        [Category("Dashed Line"), DisplayName("Fit To Length"),
         Description("Stretches or shortens dashes and gaps a little, so that an open line begins and ends with a whole dash and a closed one meets evenly. Off: the lengths are exact and the last dash is cut off.")]
        public bool FitToLength { get; set; } = true;
    }

    /// <summary>The values used last, by the units of the drawing.</summary>
    private readonly Dictionary<DrawingUnits, DashValues> _dashValues = [];

    /// <summary>
    /// Edit ▸ Convert To ▸ Dashed Line: each selected object becomes a dashed line in its place, with its id, so that
    /// operations using it go on with the dashes. Dashed lines get new values (also by a double-click on one).
    /// </summary>
    private async Task ConvertToDashedLine(DashedLineEntity? only = null)
    {
        if (only == null && !RequireSelection()) return;
        var ids = (only != null ? [only] : Selected.ToList()).Where(e => DashedLineEntity.LinesOf(e).Count > 0).Select(e => e.Id).ToList();
        var doc = _session.Document;
        if (ids.Count == 0)
        {
            Log(T("Nothing to dash: select lines, polylines, rectangles, circles, arcs or other outlines."));
            return;
        }
        if (!_dashValues.TryGetValue(doc.Units, out var values))
            _dashValues[doc.Units] = values = doc.Units == DrawingUnits.Inches
                ? new DashValues { DashLength = 0.2, Gap = 0.1 } : new DashValues { DashLength = 5, Gap = 2.5 };
        if (ids.Select(doc.FindEntity).OfType<DashedLineEntity>().FirstOrDefault() is { } edited)
            (values.Style, values.DashLength, values.Gap, values.FitToLength) = (edited.Style, edited.DashLength, edited.Gap, edited.FitToLength);

        var lines = ids.Select(id => doc.FindEntity(id)!).SelectMany(DashedLineEntity.LinesOf).ToList();
        List<Path2> Dashes() => DashedLineEntity.Dashes(lines, values.Style, values.DashLength, values.Gap, values.FitToLength);
        if (!await new ValuesDialog(T("Dashed Line"), values, Dashes).ShowFor(this) || _session.Document != doc) return;
        if (values.Style != DashedLineStyle.Continuous)
        {
            if (values is not { DashLength: > 0, Gap: > 0 })
            {
                Log(T("Dash Length and Gap must be greater than 0."));
                return;
            }
            if (DashedLineEntity.PieceCount(lines, values.Style, values.DashLength, values.Gap) > DashedLineEntity.MaxPieces)
            {
                Log(F("These lengths give more than {0} pieces: make Dash Length or Gap larger.", DashedLineEntity.MaxPieces));
                return;
            }
        }

        var created = new List<Entity>();
        _session.Execute(T("Convert to dashed line"), () =>
        {
            foreach (var source in ids.Select(doc.FindEntity).OfType<Entity>().ToList())
            {
                if (DashedLineEntity.From(source, values.Style, values.DashLength, values.Gap, values.FitToLength) is not { } dashed) continue;
                var layer = source.Layer;
                dashed.Id = source.Id;
                dashed.Hidden = source.Hidden;
                doc.RemoveEntity(source);
                doc.AddEntity(dashed, layer);
                // Single outlines of a sketch chosen for an operation: there is no sketch any more.
                foreach (var op in doc.Parts.SelectMany(p => p.Operations)) op.Contours.RemoveAll(c => c.Entity == dashed.Id);
                created.Add(dashed);
            }
        });
        _session.Select(created);
        Log(F("Dashed line: {0} object(s), {1} pieces.", created.Count, created.Sum(e => e.ToPaths().Count())));
    }
}
