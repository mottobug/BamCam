using BamCam.App.Drawing;
using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Toolpath visibility "selected only" with several operations selected (reported in the cnc-aus-holz.at forum).</summary>
public class SelectedToolpathsTests
{
    [Fact]
    public void Toolpaths_of_all_selected_operations_are_shown()
    {
        var doc = CadDocument.CreateNew();
        var ops = new List<MachineOp>();
        for (var i = 0; i < 3; i++)
        {
            var op = new ProfileOp { Name = $"Op{i}" };
            op.PrimitiveIds.Add(doc.AddEntity(new CircleEntity { Center = new(i * 50, 0, 0), Diameter = 20 }).Id);
            op.ToolDiameter.Set(4);
            op.TargetDepth.Set(-1);
            doc.ActivePart.Operations.Add(op);
            ops.Add(op);
        }
        var session = new DocumentSession(doc);
        foreach (var op in ops) session.Toolpaths[op] = ToolpathGenerator.Generate(doc, op);
        var view = new DrawingView { Session = session };
        var all = view.FilterPaths().Paths.Count;
        Assert.True(all >= 3);
        view.Settings.ToolpathVisibilitySelectedOnly = true;
        session.Inspect(ops[0]);
        Assert.Equal(all / 3, view.FilterPaths().Paths.Count);
        view.SelectedInTree = [ops[0], ops[2]];
        Assert.Equal(all / 3 * 2, view.FilterPaths().Paths.Count);
        view.SelectedInTree = [doc.ActivePart];
        Assert.Equal(all, view.FilterPaths().Paths.Count);
    }
}
