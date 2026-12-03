using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Clamps as obstacles: rapid moves go over them, cuts into them are reported.</summary>
public class ClampsTests
{
    /// <summary>
    /// Two squares at X 0..10 and 40..50, a clamp between them at X 20..30 (top Z 15), and an outside profile of the
    /// squares with a 4 mm tool; clearance plane 3 over the stock surface 0.
    /// </summary>
    private static (CadDocument Doc, ProfileOp Op, Layer Clamps) Setup(params Point2[][] squares)
    {
        var doc = CadDocument.CreateNew();
        var ids = new List<int>();
        foreach (var s in squares) ids.Add(doc.AddEntity(new PolylineEntity(Path2.FromPoints(s, true))).Id);
        var clamps = new Layer("Clamps") { IsClamp = true, ClampHeight = 15 };
        doc.Layers.Add(clamps);
        doc.AddEntity(new PolylineEntity(Path2.FromPoints([new(20, -10), new(30, -10), new(30, 20), new(20, 20)], true)), clamps);
        var op = new ProfileOp { Name = "profile" };
        op.PrimitiveIds.AddRange(ids);
        op.ToolDiameter.Set(4);
        op.TargetDepth.Set(-2);
        op.DepthIncrement.Set(2);
        op.ClearancePlane.Set(3);
        op.OptimisationMode.Set(OptimisationMode.None);
        doc.ActivePart.Operations.Add(op);
        return (doc, op, clamps);
    }

    private static Point2[] Square(double x, double y) => [new(x, y), new(x + 10, y), new(x + 10, y + 10), new(x, y + 10)];

    [Fact]
    public void A_rapid_move_over_a_clamp_goes_up_above_it()
    {
        var (doc, op, _) = Setup(Square(0, 0), Square(40, 0));
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        // Every rapid move across the clamp (X 20..30, grown by the tool radius and 1) is at its top plus the clearance.
        Point3? pos = null;
        var crossings = 0;
        foreach (var m in tp.Moves.Where(m => m.IsMotion))
        {
            if (m.Kind == MoveKind.Rapid && pos is { } p && Math.Min(p.X, m.To.X) < 17 && Math.Max(p.X, m.To.X) > 33)
            {
                Assert.Equal(18, m.To.Z, 9);
                Assert.Equal(18, p.Z, 9);
                crossings++;
            }
            pos = m.To;
        }
        Assert.True(crossings > 0);
    }

    [Fact]
    public void Without_clamps_the_rapid_moves_stay_at_the_clearance_plane()
    {
        var (doc, op, clamps) = Setup(Square(0, 0), Square(40, 0));
        clamps.IsClamp = false;
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.True(tp.Moves.Where(m => m.IsMotion).Max(m => m.To.Z) <= 3 + 1e-9);
    }

    [Fact]
    public void A_cut_into_a_clamp_is_reported()
    {
        // A square reaching into the clamp.
        var (doc, op, _) = Setup(Square(15, 0));
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Contains(tp.Warnings, w => w.Contains("Clamps"));
    }

    [Fact]
    public void The_move_from_one_operation_to_the_next_goes_over_the_clamp_in_the_gcode()
    {
        var (doc, first, _) = Setup(Square(0, 0));
        var second = (ProfileOp)first.CloneOp();
        second.PrimitiveIds.Clear();
        second.PrimitiveIds.Add(doc.AddEntity(new PolylineEntity(Path2.FromPoints(Square(40, 0), true))).Id);
        doc.ActivePart.Operations.Add(second);
        var toolpaths = new Dictionary<MachineOp, Toolpath> { [first] = ToolpathGenerator.Generate(doc, first), [second] = ToolpathGenerator.Generate(doc, second) };
        var gcode = GCodePoster.Post(doc, toolpaths, new PostProcessorDefinition()).Text.Replace("\r\n", "\n").Split('\n');
        // Somewhere the tool goes up to 18 before it moves from the first square across to the second.
        var up = Array.FindIndex(gcode, l => l.StartsWith("G0") && l.Contains("Z18"));
        Assert.True(up >= 0, string.Join("\n", gcode));
        var across = Array.FindIndex(gcode, up, l => l.StartsWith("G0") && (l.Contains("X4") || l.Contains("X5")));
        Assert.True(across > up);
    }

    [Fact]
    public void Clamp_layers_are_saved_with_their_height()
    {
        var (doc, _, _) = Setup(Square(0, 0));
        var again = CbReader.Parse(CbWriter.ToXml(doc).ToString());
        var layer = again.Layers.Single(l => l.Name == "Clamps");
        Assert.True(layer.IsClamp);
        Assert.Equal(15, layer.ClampHeight);
        Assert.False(again.Layers.Single(l => l.Name != "Clamps").IsClamp);
    }
}
