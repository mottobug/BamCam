using BamCam.Core.Cam;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Order of the objects within a layer and depths of a drill with pecks (asked for in the cnc-aus-holz.at forum).</summary>
public class ForumOrderAndPecksTests
{
    private static string Order(Layer layer) => string.Join(",", layer.Entities.Select(e => e.Tag));

    [Fact]
    public void Objects_are_put_in_order_within_a_layer_and_come_back_to_their_place()
    {
        var doc = CadDocument.CreateNew();
        var layer = doc.ActiveLayer;
        var other = new Layer("Other");
        doc.Layers.Add(other);
        var e = new[] { "A", "B", "C", "D" }.Select(n => (Entity)doc.AddEntity(new CircleEntity { Diameter = 5, Tag = n })).ToList();
        doc.MoveEntities([e[3]], layer, 1);
        Assert.Equal("A,D,B,C", Order(layer));
        // Several, chosen in any order, keep their order: A and B behind C.
        doc.MoveEntities([e[1], e[0]], layer, 4);
        Assert.Equal("D,C,A,B", Order(layer));
        doc.MoveEntities([e[2]], other, 0);
        doc.MoveEntities([e[2]], layer, 1);
        Assert.Equal("D,C,A,B", Order(layer));
        Assert.All(layer.Entities, x => Assert.Same(layer, x.Layer));
        // Dropped on its own place: nothing changes. The order is kept by undo and saving.
        doc.MoveEntities([e[2]], layer, 1);
        Assert.Equal("D,C,A,B", Order(layer));
        var meshes = new CbMeshStore();
        Assert.Equal("D,C,A,B", Order(CbReader.FromSnapshot(CbWriter.ToSnapshot(doc, meshes), meshes).Layers[0]));
    }

    [Theory]
    [InlineData(1, 3, -10, "-2,-5,-8,-10")]
    [InlineData(0, 5, -10, "-5,-10")]
    [InlineData(1, 0, -10, "")]
    [InlineData(1, 50, -10, "-10")]
    public void A_drill_with_pecks_stops_at(double retract, double peck, double bottom, string depths) =>
        Assert.Equal(depths, string.Join(",", new DrillCycle(retract, peck, 0).PeckDepths(bottom).Select(z => Math.Round(z, 6))));

    [Fact]
    public void Use_lead_ins_is_kept_but_not_shown()
    {
        var prop = typeof(HoldingTabSettings).GetProperty(nameof(HoldingTabSettings.UseLeadIns))!;
        Assert.Contains(prop.GetCustomAttributes(false), a => a is System.ComponentModel.BrowsableAttribute { Browsable: false });
        Assert.True((new HoldingTabSettings(UseLeadIns: true) with { Width = 5 }).UseLeadIns);
    }
}
