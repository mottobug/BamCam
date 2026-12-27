using System.Xml.Linq;
using BamCam.Plugins;

namespace BamCam.App.Services;

/// <summary>The plugins that come with BamCam. The browser version contains them, as it can load no files from beside it.</summary>
internal static class BuiltInPlugins
{
    private static readonly (string Name, Type Type)[] Known =
    [
        ("BamCam.CentreLinesPlugin", typeof(CentreLines.CentreLinesPlugin)),
        ("BamCam.SquirclePlugin", typeof(Squircle.SquirclePlugin)),
        ("BamCam.GearPlugin", typeof(InvoluteGear.GearPlugin)),
        ("BamCam.MatmillPlugin", typeof(MatmillPlugin.Plugin)),
        ("BamCam.GCodeViewerPlugin", typeof(GCodeViewerPlugin.ViewerPlugin)),
        ("BamCam.BoxesPlugin", typeof(Boxes.BoxesPlugin)),
        ("BamCam.ThreadsPlugin", typeof(Threads.ThreadsPlugin)),
        ("BamCam.PulleyPlugin", typeof(TimingPulley.PulleyPlugin)),
    ];

    public static IEnumerable<PluginInfo> All()
    {
        foreach (var (name, type) in Known)
        {
            // Name, vendor and version are those of the plugin's project.
            using var stream = typeof(BuiltInPlugins).Assembly.GetManifestResourceStream("plugins/" + name + ".csproj")!;
            var project = XDocument.Load(stream);
            string Value(string element) => project.Descendants(element).FirstOrDefault()?.Value ?? "?";
            yield return new PluginInfo
            {
                Path = Path.Combine(AppContext.BaseDirectory, "plugins", name, name + ".dll"),
                Name = Value("Product"), Vendor = Value("Company"), Version = Value("Version"), Hash = "",
                State = PluginState.Disabled, Bundled = true, BuiltIn = type,
            };
        }
    }
}
