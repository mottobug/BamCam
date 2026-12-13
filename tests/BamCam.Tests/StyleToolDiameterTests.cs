using System.Xml.Linq;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>
/// The tool diameter of a style chosen in the part or the operation: also from a style library not named after the units
/// or the material (none was found, so the style was ignored), and also with a tool number of the part or the machining
/// options that is not in the tool library (it gave 0).
/// </summary>
[Collection(GlobalLibrariesCollection.Name)]
public sealed class StyleToolDiameterTests : IDisposable
{
    private readonly List<CamStyleLibrary> _styles = [.. CamLibraries.StyleLibraries];
    private readonly List<ToolLibrary> _tools = [.. CamLibraries.ToolLibraries];

    public StyleToolDiameterTests()
    {
        CamLibraries.StyleLibraries.Clear();
        CamLibraries.ToolLibraries.Clear();
        var lib = new CamStyleLibrary { Name = "Styles" };
        lib.Styles.Add(new CamStyle { Name = "" });
        var s = new CamStyle { Name = "Six" };
        s.Values["ToolDiameter"] = new XElement("ToolDiameter", new XAttribute("state", "Value"), 6);
        lib.Styles.Add(s);
        var withNumber = new CamStyle { Name = "SixNo3" };
        withNumber.Values["ToolNumber"] = new XElement("ToolNumber", new XAttribute("state", "Value"), 3);
        withNumber.Values["ToolDiameter"] = new XElement("ToolDiameter", new XAttribute("state", "Value"), 6);
        lib.Styles.Add(withNumber);
        CamLibraries.StyleLibraries.Add(lib);
        var tools = new ToolLibrary { Name = "Mine" };
        tools.Tools.Add(new ToolDefinition { Index = 5, Diameter = 12 });
        CamLibraries.ToolLibraries.Add(tools);
    }

    public void Dispose()
    {
        CamLibraries.StyleLibraries.Clear();
        CamLibraries.StyleLibraries.AddRange(_styles);
        CamLibraries.ToolLibraries.Clear();
        CamLibraries.ToolLibraries.AddRange(_tools);
    }

    [Theory]
    [InlineData("Six", "part", 0, 0, 6)]
    [InlineData("Six", "op", 0, 0, 6)]
    [InlineData("Six", "part", 1, 0, 6)]
    [InlineData("Six", "part", 0, 1, 6)]
    [InlineData("Six", "op", 1, 0, 6)]
    [InlineData("SixNo3", "part", 0, 0, 6)]
    [InlineData("SixNo3", "op", 1, 0, 6)]
    // A number of the machining options that is in the tool library: its tool.
    [InlineData("Six", "part", 5, 0, 12)]
    public void The_style_gives_its_tool_diameter(string style, string where, int machiningNumber, int partNumber, double expected)
    {
        var doc = CadDocument.CreateNew();
        doc.Machining.ToolLibrary = "Mine";
        doc.Machining.ToolNumber = machiningNumber;
        doc.ActivePart.ToolNumber = partNumber;
        var shape = doc.AddEntity(new PolylineEntity(Path2.FromPoints([new(0, 0), new(40, 0), new(40, 40), new(0, 40)], closed: true)));
        var op = new ProfileOp { Name = "cut" };
        op.PrimitiveIds.Add(shape.Id);
        if (where == "part") doc.ActivePart.Style = style; else op.Style = style;
        doc.ActivePart.Operations.Add(op);
        LibraryFiles.ApplyStyle(doc, op);
        Assert.Equal(expected, op.EffectiveToolDiameter(doc), 9);
    }
}
