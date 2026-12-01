using BamCam.App.Services;
using BamCam.Core.Localization;

namespace BamCam.Tests;

/// <summary>Language files a plugin brings in a lang folder next to its DLL (issue 45).</summary>
public class PluginLanguageTests
{
    [Fact]
    public void The_lang_folders_of_loaded_plugins_are_found_and_read_as_language_files()
    {
        var root = Path.Combine(Path.GetTempPath(), "bamcam-plugin-lang-" + Guid.NewGuid().ToString("N"));
        try
        {
            PluginInfo Plugin(string folder, PluginState state, bool withLang)
            {
                var dir = Path.Combine(root, folder);
                Directory.CreateDirectory(dir);
                if (withLang)
                {
                    Directory.CreateDirectory(Path.Combine(dir, "lang"));
                    // As a plugin author writes it: comments and a trailing comma are allowed.
                    File.WriteAllText(Path.Combine(dir, "lang", "de.json"),
                        "// German texts of the plugin\n{\n  \"Slotter\": \"Seitennut\",\n  \"Cutter Thickness\": \"Fräserdicke\",\n}\n");
                }
                return new PluginInfo { Path = Path.Combine(dir, folder + ".dll"), Name = folder, Vendor = "Test", Version = "1.0", Hash = "", State = state };
            }

            var manager = new PluginManager();
            manager.Plugins.Add(Plugin("Loaded", PluginState.Loaded, withLang: true));
            manager.Plugins.Add(Plugin("Disabled", PluginState.Disabled, withLang: true));
            manager.Plugins.Add(Plugin("NoLang", PluginState.Loaded, withLang: false));

            var folders = manager.LanguageFolders();
            Assert.Equal([Path.Combine(root, "Loaded", "lang")], folders);

            // The file is a language file as BamCam's own.
            using var file = File.OpenRead(Path.Combine(folders[0], "de.json"));
            var entries = Tr.Parse(file);
            Assert.Equal("Seitennut", entries["Slotter"]);
            Assert.Equal("Fräserdicke", entries["Cutter Thickness"]);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
