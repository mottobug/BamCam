using BamCam.App.Controls;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>
/// Copying machining operations between parts and changing values of several at once (reported in the cnc-aus-holz.at
/// forum).
/// </summary>
public class OperationCopyAndMultiEditTests
{
    private static (CadDocument Doc, PocketOp Rough, ProfileOp Contour) Drawing()
    {
        var doc = CadDocument.CreateNew();
        var square = doc.AddEntity(RectEntity.FromCorners(new(0, 0), new(40, 30)));
        var rough = new PocketOp { Name = "Roughing" };
        rough.PrimitiveIds.Add(square.Id);
        rough.TargetDepth.Set(-1);
        rough.StepOver.Set(0.5);
        var contour = new ProfileOp { Name = "Contour" };
        contour.PrimitiveIds.Add(square.Id);
        contour.TargetDepth.Set(-2);
        contour.LeadInMove.Set(new LeadMove(LeadMoveType.Tangent, TangentRadius: 3));
        doc.ActivePart.Operations.Add(rough);
        doc.ActivePart.Operations.Add(contour);
        doc.Parts.Add(new Part { Name = "Part2" });
        return (doc, rough, contour);
    }

    [Fact]
    public void Copies_keep_their_objects_and_values_and_get_a_free_name()
    {
        var (doc, rough, contour) = Drawing();
        var target = doc.Parts[1];
        var copies = doc.CopyOperations([rough, contour], target, 0);
        Assert.Equal(["Roughing (2)", "Contour (2)"], copies.Select(c => c.Name));
        Assert.Equal(copies, target.Operations);
        Assert.Equal(rough.PrimitiveIds, copies[0].PrimitiveIds);
        Assert.Equal(-1, ((PocketOp)copies[0]).TargetDepth.Value);
        // Copies, not the same objects: changing one leaves the other.
        ((PocketOp)copies[0]).TargetDepth.Set(-5);
        copies[0].PrimitiveIds.Clear();
        Assert.Equal(-1, rough.TargetDepth.Value);
        Assert.Single(rough.PrimitiveIds);
        // Once more: the next free number.
        Assert.Equal("Roughing (3)", doc.CopyOperations([rough], target, 99).Single().Name);
    }

    [Fact]
    public void Copied_operations_go_through_the_clipboard_as_a_drawing_without_objects()
    {
        // As Edit ▸ Copy puts them on the clipboard, also for pasting into another drawing.
        var (doc, rough, contour) = Drawing();
        var temp = new CadDocument { Name = "BamCamClipboard", Units = doc.Units };
        var part = new Part { Name = "Clipboard" };
        temp.Parts.Add(part);
        part.Operations.Add(rough.CloneOp());
        part.Operations.Add(contour.CloneOp());
        var again = CbReader.Parse(CbWriter.ToString(temp));
        Assert.Empty(again.AllEntities());
        var ops = again.Parts.SelectMany(p => p.Operations).ToList();
        Assert.Equal(["Roughing", "Contour"], ops.Select(o => o.Name));
        Assert.Equal(rough.PrimitiveIds, ops[0].PrimitiveIds);
        Assert.Equal(contour.LeadInMove.Value, ((ProfileOp)ops[1]).LeadInMove.Value);
    }

    [Fact]
    public void A_value_typed_for_several_operations_goes_to_all_of_them()
    {
        var (_, rough, contour) = Drawing();
        var rest = (PocketOp)rough.CloneOp();
        rest.Name = "Rest";
        var grid = new PropertyGrid();
        grid.SetSelectedObjects(rough, [rest, contour]);
        // Target Depth: all three have it.
        Assert.True(grid.SetForDiagnostics("TargetDepth", "-10"));
        Assert.All(new DepthOp[] { rough, rest, contour }, o => Assert.Equal(-10, o.TargetDepth.Value));
        // Region Fill Style: a profile has none, so it is not shown for the three.
        Assert.False(grid.SetForDiagnostics("RegionFillStyle", "OutsideOffsets"));
        // The name stays each operation's own.
        Assert.False(grid.SetForDiagnostics("Name", "Same"));
    }

    [Fact]
    public void A_diameter_typed_for_several_circles_goes_to_all_of_them()
    {
        var doc = CadDocument.CreateNew();
        var a = (CircleEntity)doc.AddEntity(new CircleEntity { Center = new Point3(0, 0, 0), Diameter = 5 });
        var b = (CircleEntity)doc.AddEntity(new CircleEntity { Center = new Point3(20, 0, 0), Diameter = 8 });
        var c = (CircleEntity)doc.AddEntity(new CircleEntity { Center = new Point3(40, 0, 0), Diameter = 5 });
        var grid = new PropertyGrid();
        grid.SetSelectedObjects(a, [b, c]);
        Assert.True(grid.SetForDiagnostics("Diameter", "6.5"));
        Assert.All(new[] { a, b, c }, o => Assert.Equal(6.5, o.Diameter));
        // The centres stay where they were; the IDs stay each object's own.
        Assert.Equal([0.0, 20, 40], new[] { a, b, c }.Select(o => o.Center.X));
        Assert.False(grid.SetForDiagnostics("Id", "99"));
        Assert.True(grid.SetForDiagnostics("Tag", "holes"));
        Assert.All(new[] { a, b, c }, o => Assert.Equal("holes", o.Tag));

        // With a line among them only what all of them have: no diameter.
        var line = doc.AddEntity(new LineEntity());
        grid.SetSelectedObjects(a, [b, line]);
        Assert.False(grid.SetForDiagnostics("Diameter", "3"));
        Assert.True(grid.SetForDiagnostics("Tag", "mixed"));
        Assert.Equal("mixed", line.Tag);
    }

    [Fact]
    public void A_member_of_a_lead_move_changes_only_that_member_in_the_others()
    {
        var (_, _, contour) = Drawing();
        var other = (ProfileOp)contour.CloneOp();
        other.LeadInMove.Set(new LeadMove(LeadMoveType.Spiral, SpiralAngle: 5));
        var grid = new PropertyGrid();
        grid.SetSelectedObjects(contour, [other]);
        Assert.True(grid.SetForDiagnostics("LeadInMove.LeadMoveFeedrate", "200"));
        Assert.Equal(new LeadMove(LeadMoveType.Tangent, TangentRadius: 3, LeadMoveFeedrate: 200), contour.LeadInMove.Value);
        Assert.Equal(new LeadMove(LeadMoveType.Spiral, SpiralAngle: 5, LeadMoveFeedrate: 200), other.LeadInMove.Value);
    }
}
