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
        // Allowed at an earlier visit: without asking.
        Opened += async (_, _) => await Fonts.ReadInstalled(ask: false);
    }

    private async void UseInstalledFonts() =>
        Log(await Fonts.ReadInstalled(ask: true)
            ? T("The fonts of this computer are available for texts. Generate the toolpaths of texts again.")
            : T("This browser does not give access to the installed fonts, or it was not allowed."));

    /// <summary>The page is being left: sizes and positions are saved as when the window closes.</summary>
    public static void Leaving() => (Desktop.Current.Main as MainWindow)?.SaveSettings();
}
