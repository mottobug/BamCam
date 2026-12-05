// STEP/IGES import: File ▸ Open reads .step/.stp and .iges/.igs files. The geometry is read by the helper program
// bamcam-occt (Open CASCADE), which runs as a process of its own: a file it cannot handle does not take BamCam down.
// Each body becomes a mesh (for 3D profiles and the simulation) on the layer "Bodies"; the planar faces that look up
// (the tops and the floors of pockets) become closed outlines at their height on the layer "Outlines", for 2D work.

using BamCam.Core.Model;
using BamCam.Plugins;

namespace BamCam.StepImport;

public sealed class StepImportPlugin : IBamCamPlugin
{
    public void Initialize(IPluginHost host)
    {
        var german = host.Language == "de";
        // Parts are added to the open drawing, also with File ▸ Open: several files one after the other end up together.
        host.AddImporter(new FileFormat(german ? "STEP (3D-CAD)" : "STEP (3D CAD)", ".step", ".stp") { AddsToDrawing = true }, path => OcctImport.Read(path, german));
        host.AddImporter(new FileFormat(german ? "IGES (3D-CAD)" : "IGES (3D CAD)", ".iges", ".igs") { AddsToDrawing = true }, path => OcctImport.Read(path, german));
    }
}

/// <summary>Runs the helper program on a file and turns its output into a drawing.</summary>
internal static class OcctImport
{
    /// <summary>Largest distance between the meshes and the exact surfaces, in mm.</summary>
    private const double LinearDeflection = 0.02;

    /// <summary>Largest angle between neighbouring triangles of a curved face, in radians.</summary>
    private const double AngularDeflection = 0.3;

    public static CadDocument Read(string path, bool german)
    {
        var helper = OcctHelper.Locate(german);
        var result = OcctHelper.Run(helper, ["read", path,
            LinearDeflection.ToString(System.Globalization.CultureInfo.InvariantCulture),
            AngularDeflection.ToString(System.Globalization.CultureInfo.InvariantCulture)], german);
        using var reader = new StringReader(result);
        var doc = OcctOutput.Parse(reader, german ? "Körper" : "Bodies", german ? "Umrisse" : "Outlines");
        doc.Name = Path.GetFileNameWithoutExtension(path);
        if (!doc.AllEntities().Any())
            throw new InvalidOperationException(german ? "Die Datei enthält keine Körper oder Flächen, die BamCam lesen kann."
                : "The file holds no bodies or faces BamCam can read.");
        return doc;
    }
}
