using Avalonia.Threading;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

public partial class MainWindow
{
    /// <summary>What only the browser version does at the start.</summary>
    internal void StartInBrowser()
    {
        Fonts.Changed += () =>
        {
            foreach (var text in _session.Document.AllEntities().OfType<TextEntity>()) text.InvalidateOutlines();
            View.Invalidate();
            if (_session.Toolpaths.Count > 0 && _session.Document.AllEntities().OfType<TextEntity>().Any())
                Log(T("The fonts of this computer are available for texts. Generate the toolpaths of texts again."));
        };
        Fonts.Missing += family => Dispatcher.UIThread.Post(() =>
            Log(F("Warning: the font '{0}' is not available in the browser, texts are shown and machined with another one. Tools > Use Fonts of This Computer reads the installed fonts (Chrome and Edge).", family)));
        var files = BrowserFiles.Instance;
        files.Message += Log;
        files.OpenDrawing = () => _session.Document.FilePath;
        files.Reopen = OpenPath;
        _session.DocumentReplaced += async (_, _) =>
        {
            files.Opened(_session.Document.FilePath);
            await FetchNcFiles(_session.Document);
        };
        // Allowed at an earlier visit: without asking.
        Opened += async (_, _) => await Fonts.ReadInstalled(ask: false);
    }

    /// <summary>G-code files an opened drawing uses lie beside it on the server.</summary>
    private static async Task FetchNcFiles(CadDocument doc)
    {
        if (!BrowserFiles.OnServer(doc.FilePath)) return;
        foreach (var op in doc.Parts.SelectMany(p => p.Operations).OfType<Core.Cam.NcFileOp>().ToList())
        {
            if (string.IsNullOrWhiteSpace(op.SourceFile.Value) || Core.Cam.ToolpathGenerator.ResolveNcPath(doc, op) != null) continue;
            var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(doc.FilePath)!, op.SourceFile.Value));
            if (BrowserFiles.OnServer(path)) await BrowserFiles.Instance.Fetch(path);
        }
    }

    private static bool CanOpen(string file) => File.Exists(file) || BrowserFiles.Instance.Server != null && BrowserFiles.OnServer(file);

    private static Task<bool> Fetched(string file) => BrowserFiles.OnServer(file) ? BrowserFiles.Instance.Fetch(file) : Task.FromResult(true);

    /// <summary>Whether the server has the drawing just saved. If not, it counts as changed.</summary>
    private async Task<bool> Stored(string path)
    {
        if (!BrowserFiles.OnServer(path)) return true;
        var doc = _session.Document;
        var sent = await BrowserFiles.Instance.Stored(path);
        if (sent == Sent.Done) Log(F("Saved {0}", path));
        if (sent is Sent.Done or Sent.Reloaded) return sent == Sent.Done;
        doc.IsModified = true;
        UpdateTitle();
        return sent == Sent.AnotherName && await SaveAs();
    }

    private async void UseInstalledFonts() =>
        Log(await Fonts.ReadInstalled(ask: true)
            ? T("The fonts of this computer are available for texts. Generate the toolpaths of texts again.")
            : T("This browser does not give access to the installed fonts, or it was not allowed."));

    /// <summary>The page is being left: sizes and positions are saved as when the window closes.</summary>
    public static void Leaving() => (Desktop.Current.Main as MainWindow)?.SaveSettings();
}
