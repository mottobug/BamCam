using System.Xml.Linq;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Settings of an operation into a CAM style, and styles renamed (reported in the cnc-aus-holz.at forum).</summary>
[Collection(GlobalLibrariesCollection.Name)]
public sealed class StyleEditingTests : IDisposable
{
    private readonly List<CamStyleLibrary> _styles = [.. CamLibraries.StyleLibraries];
    private readonly List<ToolLibrary> _tools = [.. CamLibraries.ToolLibraries];

    public StyleEditingTests()
    {
        CamLibraries.StyleLibraries.Clear();
        CamLibraries.ToolLibraries.Clear();
    }

    public void Dispose()
    {
        CamLibraries.StyleLibraries.Clear();
        CamLibraries.StyleLibraries.AddRange(_styles);
        CamLibraries.ToolLibraries.Clear();
        CamLibraries.ToolLibraries.AddRange(_tools);
    }

    private static XElement Value(string name, string value) => new(name, new XAttribute("state", "Value"), value);

    private static CamStyleLibrary Library(string name = "Standard-mm")
    {
        var lib = new CamStyleLibrary { Name = name };
        var root = new CamStyle { Name = "" };
        root.Values["CutFeedrate"] = Value("CutFeedrate", "800");
        lib.Styles.Add(root);
        CamLibraries.StyleLibraries.Add(lib);
        return lib;
    }

    private static T Add<T>(CadDocument doc, T op) where T : MachineOp
    {
        doc.ActivePart.Operations.Add(op);
        LibraryFiles.ApplyStyle(doc, op);
        return op;
    }

    [Fact]
    public void A_new_operation_with_the_style_works_as_the_one_it_was_taken_from()
    {
        var lib = Library();
        var tools = new ToolLibrary { Name = "Default-mm" };
        tools.Tools.Add(new ToolDefinition { Index = 8, Diameter = 8, ToolProfile = ToolProfile.BullNose });
        CamLibraries.ToolLibraries.Add(tools);
        var doc = new CadDocument();
        var tried = Add(doc, new PocketOp { Name = "Pocket1" });
        tried.ToolNumber.Set(8);
        tried.DepthIncrement.Set(0.4);
        tried.CutFeedrate.Set(1200);
        tried.StartPoint.Set(new OptionalPoint(new Point3(1, 2, 0)));
        LibraryFiles.ApplyStyle(doc, tried);

        var style = new CamStyle { Name = "neu8mm" };
        lib.Styles.Add(style);
        StyleEditing.TakeOperation(lib, style, tried.CloneOp());

        Assert.False(style.Values.ContainsKey("StartPoint")); // belongs to the shape
        Assert.False(style.Values.ContainsKey("PlungeFeedrate")); // as inherited: not frozen in the style
        // Also on a computer without the tool library.
        CamLibraries.ToolLibraries.Clear();
        var next = Add(doc, new PocketOp { Name = "Pocket2", Style = "neu8mm" });
        Assert.Equal(8, next.ToolNumber.Value);
        Assert.Equal(8, next.EffectiveToolDiameter(doc));
        Assert.Equal(ToolProfile.BullNose, next.ToolProfile.Value);
        Assert.Equal(0.4, next.DepthIncrement.Value, 9);
        Assert.Equal(1200, next.CutFeedrate.Value, 9);
        Assert.Equal(ParamState.Default, next.CutFeedrate.State);
    }

    [Fact]
    public void Values_inherited_from_another_style_or_the_part_are_taken_too()
    {
        var lib = Library();
        var alu = new CamStyle { Name = "Alu" };
        alu.Values["CutFeedrate"] = Value("CutFeedrate", "500");
        var target = new CamStyle { Name = "New" };
        target.Values["PeckDistance"] = Value("PeckDistance", "2"); // of drilling: stays
        target.Values["DepthIncrement"] = Value("DepthIncrement", "9"); // replaced
        lib.Styles.AddRange([alu, target]);
        var doc = new CadDocument();
        doc.ActivePart.ToolNumber = 5;
        doc.ActivePart.ToolDiameter = 3;
        var op = Add(doc, new ProfileOp { Style = "Alu" });

        StyleEditing.TakeOperation(lib, target, op);

        doc.ActivePart.ToolNumber = 0;
        doc.ActivePart.ToolDiameter = 0;
        var next = Add(doc, new ProfileOp { Style = "New" });
        Assert.Equal(500, next.CutFeedrate.Value, 9);
        Assert.Equal(5, next.ToolNumber.Value);
        Assert.Equal(3, next.EffectiveToolDiameter(doc));
        Assert.Equal(op.DepthIncrement.Value, next.DepthIncrement.Value, 9);
        Assert.True(target.Values.ContainsKey("PeckDistance"));
    }

    [Fact]
    public void Every_kind_of_operation_can_be_taken_and_shown()
    {
        var lib = Library();
        var doc = new CadDocument();
        var kinds = typeof(MachineOp).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(MachineOp)) && !t.IsAbstract).ToList();
        Assert.True(kinds.Count > 10);
        foreach (var kind in kinds)
        {
            var op = Add(doc, (MachineOp)Activator.CreateInstance(kind)!);
            op.CutFeedrate.Set(321);
            var style = new CamStyle { Name = kind.Name };
            lib.Styles.Add(style);
            StyleEditing.TakeOperation(lib, style, op);
            Assert.DoesNotContain("StartPoint", style.Values.Keys);
            var shown = (MachineOp)Activator.CreateInstance(kind)!;
            LibraryFiles.LoadStyle(lib, style, shown);
            Assert.Equal(321, shown.CutFeedrate.Value, 9);
        }
    }

    [Fact]
    public void Renaming_a_style_takes_along_what_uses_it()
    {
        var lib = Library();
        var other = Library("Other");
        var style = new CamStyle { Name = "neu8mmtasche" };
        lib.Styles.AddRange([style, new CamStyle { Name = "child", ParentStyle = "neu8mmtasche" }, new CamStyle { Name = "taken" }]);
        other.Styles.Add(new CamStyle { Name = "neu8mmtasche" });
        var doc = new CadDocument();
        doc.Machining.Style = "neu8mmtasche";
        doc.ActivePart.Style = "neu8mmtasche";
        var op = Add(doc, new PocketOp { Style = "neu8mmtasche" });
        var elsewhere = new Part { Name = "P2", StyleLibrary = "Other", Style = "neu8mmtasche" };
        doc.Parts.Add(elsewhere);

        Assert.False(StyleEditing.Rename(doc, lib, style, "Taken"));
        Assert.False(StyleEditing.Rename(doc, lib, style, " "));
        Assert.True(StyleEditing.Rename(doc, lib, style, "neu8mmpocket"));

        Assert.Equal("neu8mmpocket", lib.Find("child")!.ParentStyle);
        Assert.Equal("neu8mmpocket", doc.Machining.Style);
        Assert.Equal("neu8mmpocket", doc.ActivePart.Style);
        Assert.Equal("neu8mmpocket", op.Style);
        Assert.Equal("neu8mmtasche", elsewhere.Style); // the style of the other library
    }

    [Fact]
    public void A_chosen_style_brings_its_tool_and_one_without_a_tool_keeps_the_typed_one()
    {
        var lib = Library();
        var with = new CamStyle { Name = "With" };
        with.Values["ToolNumber"] = Value("ToolNumber", "8");
        with.Values["ToolDiameter"] = Value("ToolDiameter", "8");
        lib.Styles.AddRange([with, new CamStyle { Name = "Without" }]);
        var doc = new CadDocument();
        var op = Add(doc, new PocketOp { Style = "Without" });
        op.ToolNumber.Set(6);
        op.ToolDiameter.Set(6);

        Assert.False(StyleEditing.TakeStyleTool(doc, op));
        Assert.Equal(6, op.EffectiveToolDiameter(doc));

        op.Style = "With";
        Assert.True(StyleEditing.StyleToolDiffers(doc, op));
        Assert.True(StyleEditing.TakeStyleTool(doc, op));
        Assert.Equal(8, op.ToolNumber.Value);
        Assert.Equal(8, op.EffectiveToolDiameter(doc));
        Assert.Equal(ParamState.Default, op.ToolNumber.State);
    }
}
