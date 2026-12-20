using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Simulation;

namespace BamCam.Tests;

/// <summary>
/// Turning a contour in the front face (issue 63): a semicircular O-ring groove in the face of a part with a bore,
/// roughed with passes across the face that step into the part along Z, then one pass along the contour.
/// </summary>
[Collection(GlobalLibrariesCollection.Name)]
public sealed class FaceTurningTests : IDisposable
{
    private readonly List<ToolLibrary> _tools = [.. CamLibraries.ToolLibraries];
    private readonly ToolLibrary _lib = new() { Name = "BamCam-Lathe-mm" };

    public FaceTurningTests()
    {
        CamLibraries.ToolLibraries.Clear();
        CamLibraries.ToolLibraries.Add(_lib);
    }

    public void Dispose()
    {
        CamLibraries.ToolLibraries.Clear();
        CamLibraries.ToolLibraries.AddRange(_tools);
    }

    private const double Nose = 0.4;

    /// <summary>
    /// The face at lathe Z 0 from radius 5 (the bore) out to radius 20, with a groove of radius 2 round radius 12
    /// (2 deep); the axis along drawing X through the origin, the radius as drawing Y. Stock: radius 20, 1 in front.
    /// </summary>
    private static (CadDocument Doc, LatheOp Op) Groove(RoughingFinishing mode = RoughingFinishing.Roughing,
        LatheCutDirection direction = LatheCutDirection.RightHand, bool vee = false)
    {
        var doc = new CadDocument();
        // The half circle from radius 10 to 14 bulges towards -Z (into the part): clockwise, bulge -1. Vee: a 90° V
        // groove instead, 2 deep at radius 12.
        var profile = vee
            ? Path2.FromPoints([new(0, 5), new(0, 10), new(-2, 12), new(0, 14), new(0, 20)], false)
            : new Path2([new Vertex(new Point3(0, 5, 0)), new Vertex(new Point3(0, 10, 0), -1), new Vertex(new Point3(0, 14, 0)),
                new Vertex(new Point3(0, 20, 0))], false);
        var entity = new PolylineEntity(profile);
        doc.AddEntity(entity);
        doc.Machining.Stock = new Stock { PMin = new Point3(-30, -20, -20), PMax = new Point3(1, 20, 20) };
        var op = new LatheOp { Name = "face" };
        op.PrimitiveIds.Add(entity.Id);
        op.TurningDirection.Set(TurningDirection.Face);
        op.LatheCutDirection.Set(direction);
        op.ToolDiameter.Set(2 * Nose);
        op.StockSurface.Set(20);
        op.ClearancePlane.Set(22);
        op.RoughingFinishing.Set(mode);
        op.RoughingClearance.Set(0);
        op.DepthIncrement.Set(0.5);
        doc.ActivePart.Operations.Add(op);
        return (doc, op);
    }

    [Fact]
    public void The_groove_is_roughed_across_the_face_and_finished_along_it()
    {
        var (doc, op) = Groove();
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var feeds = tp.Moves.Where(m => m.IsMotion && m.Kind != MoveKind.Rapid).Select(m => m.To).ToList();
        // Passes across the face (along drawing Y = radius) at a fixed Z, from the outside of the stock inwards.
        var pos = tp.StartPosition;
        var across = 0;
        foreach (var m in tp.Moves.Where(m => m.IsMotion))
        {
            if (m.Kind != MoveKind.Rapid && pos is { } p && Math.Abs(p.X - m.To.X) < 1e-9 && p.Y - m.To.Y > 5) across++;
            pos = m.To;
        }
        Assert.True(across >= 2, $"{across} passes across the face");
        // Never into the bore, never further out than just beyond the stock.
        Assert.All(feeds, p => Assert.InRange(p.Y, 5 - 2 * Nose - 1e-6, 20 + 2 * Nose + 1e-6));
        // Down to the bottom of the groove (the virtual tip 2 below the face, in the middle of the arc of the contour
        // pass), in front of the face elsewhere.
        var path = tp.DisplaySegments(0.005).Where(s => s.Kind != MoveKind.Rapid).Select(s => s.To).ToList();
        Assert.Equal(-2, path.Min(p => p.X), 2);
        Assert.All(path.Where(p => p.Y < 9 || p.Y > 15), p => Assert.True(p.X >= -1e-6, $"{p}"));
        // The contour pass follows the groove with an arc.
        Assert.Contains(tp.Moves, m => m.IsArc);
    }

    [Fact]
    public void The_simulation_cuts_the_groove_and_leaves_the_part()
    {
        var (doc, op) = Groove();
        var paths = new Dictionary<MachineOp, Toolpath> { [op] = ToolpathGenerator.Generate(doc, op) };
        var remaining = TurningSimulation.Remaining(doc, paths);
        bool Material(double z, double radius) => remaining.Any(p => p.Contains(new Point2(z, radius), 1e-6));
        // In front of the face and in the groove: cut.
        Assert.False(Material(0.5, 8));
        Assert.False(Material(0.5, 18));
        Assert.False(Material(-1.5, 12));
        Assert.False(Material(-0.5, 10.6));
        // The part behind the face and beside the groove stays.
        Assert.True(Material(-0.1, 8));
        Assert.True(Material(-0.1, 17));
        Assert.True(Material(-2.2, 12));
        Assert.True(Material(-1, 9.6));
    }

    [Fact]
    public void Left_hand_cuts_outwards_and_the_insert_is_checked()
    {
        var (doc, op) = Groove(RoughingFinishing.Finishing, LatheCutDirection.LeftHand);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var feeds = tp.Moves.Where(m => m.IsMotion && m.Kind != MoveKind.Rapid).Select(m => m.To).ToList();
        // The contour from the bore outwards.
        Assert.True(feeds.First().Y < feeds.Last().Y);

        // A 90° V groove: a V35 insert pointing at the face (approach angle 72.5 from the radial feed) follows both
        // flanks; a holder at 93° leans its insert into one flank, and BamCam says so.
        var (doc2, op2) = Groove(RoughingFinishing.Finishing, vee: true);
        _lib.Tools.Add(new ToolDefinition { Index = 7, Name = "V35", Diameter = 2 * Nose, ToolProfile = ToolProfile.Lathe, InsertShape = InsertShape.V35, ApproachAngle = 72.5, CuttingEdgeLength = 6 });
        _lib.Tools.Add(new ToolDefinition { Index = 8, Name = "C80", Diameter = 2 * Nose, ToolProfile = ToolProfile.Lathe, InsertShape = InsertShape.C80, ApproachAngle = 93, CuttingEdgeLength = 6 });
        op2.ToolDiameter.State = ParamState.Default;
        op2.ToolNumber.Set(7);
        var neutral = ToolpathGenerator.Generate(doc2, op2);
        Assert.Empty(neutral.Warnings);
        op2.ToolNumber.Set(8);
        Assert.NotEmpty(ToolpathGenerator.Generate(doc2, op2).Warnings);
    }

    [Fact]
    public void A_machining_origin_elsewhere_moves_the_toolpath_with_it()
    {
        // The stock of a turned part counts from the machining origin: the part drawn 50 further along X with the
        // origin there gives the same toolpath, 50 further along.
        var (doc, op) = Groove();
        var (moved, movedOp) = Groove();
        var profile = moved.AllEntities().OfType<PolylineEntity>().Single();
        profile.ApplyTransform(Matrix4.Translation(50, 0, 0));
        moved.Machining.MachiningOrigin = new OptionalPoint(new Point3(50, 0, 0));
        var a = ToolpathGenerator.Generate(doc, op).Moves.Where(m => m.IsMotion).Select(m => m.To).ToList();
        var b = ToolpathGenerator.Generate(moved, movedOp).Moves.Where(m => m.IsMotion).Select(m => m.To).ToList();
        Assert.Equal(a.Count, b.Count);
        for (var i = 0; i < a.Count; i++)
        {
            Assert.Equal(a[i].X + 50, b[i].X, 6);
            Assert.Equal(a[i].Y, b[i].Y, 6);
        }
    }

    [Fact]
    public void The_remaining_stock_takes_stock_and_origin_of_the_part()
    {
        // Stock and machining origin only on the part (the machining options without stock), the part drawn 50 along.
        var (doc, op) = Groove();
        doc.ActivePart.Stock = doc.Machining.Stock;
        doc.Machining.Stock = new Stock();
        doc.ActivePart.MachiningOrigin = new OptionalPoint(new Point3(50, 0, 0));
        doc.AllEntities().OfType<PolylineEntity>().Single().ApplyTransform(Matrix4.Translation(50, 0, 0));
        var remaining = TurningSimulation.Remaining(doc, new Dictionary<MachineOp, Toolpath> { [op] = ToolpathGenerator.Generate(doc, op) });
        Assert.NotEmpty(remaining);
        bool Material(double x, double y) => remaining.Any(p => p.Contains(new Point2(x, y), 1e-6));
        // Around the drawing's X 50: the groove cut, the part behind the face left, the stock end at X 50 - 30.
        Assert.False(Material(50.5, 8));
        Assert.False(Material(48.5, 12));
        Assert.True(Material(49.9, 8));
        Assert.True(Material(25, 17));
        Assert.False(Material(19, 17));
    }

    [Fact]
    public void A_move_shown_partway_has_cut_part_of_its_material()
    {
        // While playing, the simulation shows a move as far as it has come: halfway, about half of its material is gone.
        var (doc, op) = Groove();
        var tp = ToolpathGenerator.Generate(doc, op);
        var frame = TurningSimulation.FrameOf(doc, [(op, tp)])!;
        var moves = TurningSimulation.Moves(doc, frame, [(op, tp)]);
        var section = new List<Path2> { frame.Section };
        static double Area(List<Path2> s) => s.Sum(p => Math.Abs(p.SignedArea()));
        var pass = moves.First(m => m.Move.Kind == MoveKind.Feed && m.Removed.Count > 0 && Area(TurningSimulation.Cut(section, m)) < Area(section) - 1);
        var full = Area(section) - Area(TurningSimulation.Cut(section, pass));
        var half = TurningSimulation.Partway(doc, frame, section, pass, 0.5);
        Assert.NotNull(half);
        var halfCut = Area(section) - Area(half.Value.Section);
        Assert.InRange(halfCut, 0.3 * full, 0.7 * full);
        // The tip halfway along the move, between its start and its end; the material itself unchanged.
        Assert.InRange(half.Value.Tip.Y, Math.Min(pass.Path[0].Y, pass.Path[^1].Y) - 1e-6, Math.Max(pass.Path[0].Y, pass.Path[^1].Y) + 1e-6);
        Assert.Equal(Area([frame.Section]), Area(section), 9);
        // At its end it is the move done.
        Assert.Equal(full, Area(section) - Area(TurningSimulation.Partway(doc, frame, section, pass, 1)!.Value.Section), 3);
    }

    [Fact]
    public void The_direction_is_saved_with_the_drawing()
    {
        var (doc, _) = Groove();
        var again = BamCam.IO.Cb.CbReader.Parse(BamCam.IO.Cb.CbWriter.ToString(doc));
        var op = Assert.IsType<LatheOp>(again.Parts.SelectMany(p => p.Operations).Single());
        Assert.Equal(TurningDirection.Face, op.TurningDirection.Value);
    }

    [Fact]
    public void Face_turning_inside_a_bore_is_refused()
    {
        var (doc, op) = Groove();
        op.TurningSide.Set(TurningSide.Internal);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Single(tp.Warnings);
        Assert.DoesNotContain(tp.Moves, m => m.IsMotion && m.Kind != MoveKind.Rapid);
    }
}
