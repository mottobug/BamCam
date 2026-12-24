using Avalonia.Platform.Storage;
using BamCam.App.Services;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

public partial class MainWindow
{
    private PrintWindow NewPrintWindow(bool export, PrintOptions options) =>
        new(export, options, o => PdfPrint.Prepare(_session.Document, _session.Toolpaths, o, SelectedIds()));

    private List<int> SelectedIds() => _session.Selection.Select(e => e.Id).ToList();

    /// <summary>Draw ▸ Dimension: places dimensions in the drawing.</summary>
    private void StartDimension()
    {
        View.Settings.ShowDimensions = true;
        View.SetTool(new Drawing.DimensionTool());
    }

    /// <summary>
    /// File ▸ Print (PDF opened in the PDF viewer, which prints) or File ▸ Export ▸ PDF (saved where the user chooses).
    /// </summary>
    private async void PrintPdf(bool export)
    {
        if (!_session.Document.AllEntities().Any())
        {
            Log(T("The drawing is empty."));
            return;
        }
        // Changed on a copy: Cancel leaves the options as they were; else they are kept for the next time.
        // A recording starts with the options as they come.
        var options = _demo != null ? new PrintOptions() : _settings.Print.Clone();
        options.What = PrintContent.Everything;
        if (!await NewPrintWindow(export, options).ShowFor(this)) return;
        _settings.Print = options;
        SaveSettings();
        string path;
        if (export)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = T("Export PDF"),
                SuggestedStartLocation = await DrawingFolder(),
                SuggestedFileName = _session.Document.Name + ".pdf",
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });
            if (file?.TryGetLocalPath() is not { } chosen) return;
            path = chosen;
        }
        else
        {
            var dir = _demo != null ? _demoOut : Path.Combine(Path.GetTempPath(), "BamCam");
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, string.Concat((_session.Document.Name is { Length: > 0 } n ? n : "BamCam").Split(Path.GetInvalidFileNameChars())) + ".pdf");
        }
        try
        {
            using (var job = PdfPrint.Prepare(_session.Document, _session.Toolpaths, options, SelectedIds()))
            {
                job.Save(path);
                Log(F("PDF written: {0} ({1} pages)", path, job.Pages));
                foreach (var note in PrintWindow.Notes(job)) Log(note);
            }
            if (!export && _demo == null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log(F("PDF could not be written: {0}", ex.Message));
        }
    }
}
