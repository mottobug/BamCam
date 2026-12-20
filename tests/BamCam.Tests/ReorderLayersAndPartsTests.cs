using BamCam.Core.Cam;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Layers and parts put in another order by dragging them in the drawing tree (issue 64).</summary>
public class ReorderLayersAndPartsTests
{
    private static CadDocument Drawing()
    {
        var doc = CadDocument.CreateNew();
        foreach (var name in new[] { "B", "C", "D" }) doc.Layers.Add(new Layer(name));
        foreach (var name in new[] { "P2", "P3", "P4" }) doc.Parts.Add(new Part { Name = name });
        return doc;
    }

    private static string Order(IEnumerable<string> names) => string.Join(",", names);

    [Fact]
    public void A_layer_goes_before_or_after_another()
    {
        var doc = Drawing();
        var first = doc.Layers[0].Name;
        var d = doc.Layers.Single(l => l.Name == "D");
        // Before B (index of B), then after the first layer (its index + 1).
        doc.MoveLayers([d], doc.Layers.IndexOf(doc.Layers.Single(l => l.Name == "B")));
        Assert.Equal(Order([first, "D", "B", "C"]), Order(doc.Layers.Select(l => l.Name)));
        doc.MoveLayers([doc.Layers[0]], doc.Layers.IndexOf(doc.Layers.Single(l => l.Name == "C")) + 1);
        Assert.Equal(Order(["D", "B", "C", first]), Order(doc.Layers.Select(l => l.Name)));
    }

    [Fact]
    public void Several_parts_keep_their_order_and_it_is_saved()
    {
        var doc = Drawing();
        var first = doc.Parts[0].Name;
        // P4 and P2, selected in that order, to the end: in the order they had.
        doc.MoveParts([doc.Parts.Single(p => p.Name == "P4"), doc.Parts.Single(p => p.Name == "P2")], doc.Parts.Count);
        Assert.Equal(Order([first, "P3", "P2", "P4"]), Order(doc.Parts.Select(p => p.Name)));
        // To the start.
        doc.MoveParts([doc.Parts.Single(p => p.Name == "P4")], 0);
        Assert.Equal(Order(["P4", first, "P3", "P2"]), Order(doc.Parts.Select(p => p.Name)));

        var again = CbReader.Parse(CbWriter.ToString(doc));
        Assert.Equal(Order(doc.Parts.Select(p => p.Name)), Order(again.Parts.Select(p => p.Name)));
        Assert.Equal(Order(doc.Layers.Select(l => l.Name)), Order(again.Layers.Select(l => l.Name)));
    }
}
