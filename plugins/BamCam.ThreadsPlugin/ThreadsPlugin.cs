// Thread data: a table of common threads (metric, Unified, Whitworth, BA, pipe) with tapping drill and clearance holes,
// which draws the holes and adds the operations. The idea of such a table comes from the TapMate plugin for CamBam
// (BaNoBi); this plugin was written for BamCam from its description and contains no code or data of it: the values
// come from the standards and the formulas of the thread forms (ThreadData.cs).

using BamCam.Plugins;

namespace Threads;

public sealed class ThreadsPlugin : IBamCamPlugin
{
    public void Initialize(IPluginHost host)
    {
        host.AddCommand(new PluginCommand
        {
            Header = host.Language == "de" ? "_Gewindedaten..." : "_Thread Data...",
            Menu = "Machining",
            Description = host.Language == "de"
                ? "Gewindetabelle (metrisch, UNC/UNF, Whitworth, BA, Rohrgewinde G): Kernloch und Durchgangsloch zeichnen, Bearbeitungen anlegen"
                : "Thread table (metric, UNC/UNF, Whitworth, BA, pipe G): draw tapping and clearance holes, add operations",
            // The language when it runs: it can change after the plugin was loaded.
            Execute = ctx => ThreadsWindow.Show(ctx, host.Language == "de"),
        });
    }
}
