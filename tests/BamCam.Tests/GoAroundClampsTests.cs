using BamCam.Core.Simulation;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Profiles led round the clamps (reported in the cnc-aus-holz.at forum: a frame was cut through inside).</summary>
public class GoAroundClampsTests
{
    private static Path2 Box(double x, double y, double w, double h) =>
        Path2.FromPoints([new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)], true);

    /// <summary>A frame 100 x 140 with an opening 60 x 100, held by a clamp over each side at Y 60..75, and one standing apart.</summary>
    private static (CadDocument Doc, ProfileOp Outside, ProfileOp Inside, Layer Clamps) Frame(bool around = true, bool chooseClamps = false)
    {
        var doc = CadDocument.CreateNew();
        var outer = doc.AddEntity(new PolylineEntity(Box(0, 0, 100, 140)));
        var inner = doc.AddEntity(new PolylineEntity(Box(20, 20, 60, 100)));
        var clamps = new Layer("Clamps") { IsClamp = true, ClampHeight = 15 };
        doc.Layers.Add(clamps);
        var held = new[] { Box(-10, 60, 40, 15), Box(70, 60, 40, 15), Box(200, 0, 20, 20), Box(45, 60, 10, 10) }
            .Select(b => doc.AddEntity(new PolylineEntity(b), clamps)).ToList();
        ProfileOp Op(string name, InsideOutside side, Entity shape)
        {
            var op = new ProfileOp { Name = name };
            op.PrimitiveIds.Add(shape.Id);
            if (chooseClamps) op.PrimitiveIds.AddRange(held.Take(2).Select(h => h.Id));
            op.InsideOutside.Set(side);
            op.ToolDiameter.Set(4);
            op.TargetDepth.Set(-5);
            op.DepthIncrement.Set(5);
            if (around) op.GoAroundClamps.Set(true);
            doc.ActivePart.Operations.Add(op);
            return op;
        }
        return (doc, Op("outside", InsideOutside.Outside, outer), Op("inside", InsideOutside.Inside, inner), clamps);
    }

    /// <summary>The cuts at the target depth, in short steps.</summary>
    private static List<Point2> Cut(Toolpath tp) =>
        tp.DisplaySegments().Where(s => s.Item3 == MoveKind.Feed && s.Item1.Z < -4.9 && s.Item2.Z < -4.9)
            .SelectMany(s => Enumerable.Range(0, 21).Select(i => s.Item1.XY + (s.Item2.XY - s.Item1.XY) * (i / 20.0))).ToList();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Inside_a_frame_stays_whole(bool chooseClamps)
    {
        var (doc, _, inside, _) = Frame(chooseClamps: chooseClamps);
        var tp = ToolpathGenerator.Generate(doc, inside);
        Assert.Empty(tp.Warnings);
        var cut = Cut(tp);
        // Never beyond the opening (its wall less the tool radius), never nearer to a clamp than radius and room.
        Assert.All(cut, p => Assert.True(p.X > 22 - 0.01 && p.X < 78 + 0.01 && p.Y > 22 - 0.01 && p.Y < 118 + 0.01, $"{p}"));
        Assert.All(cut.Where(p => p.Y is > 60 and < 75), p => Assert.True(p.X > 33 - 0.02 && p.X < 67 + 0.02, $"{p}"));
        Assert.Contains(cut, p => Math.Abs(p.X - 33) < 0.05);
        // The clamp in the middle of the opening is not in the way and gets no path of its own.
        Assert.DoesNotContain(cut, p => p.X is > 40 and < 60 && p.Y is > 50 and < 80);
    }

    [Fact]
    public void Outside_the_path_goes_out_round_the_clamps()
    {
        var (doc, outside, _, _) = Frame();
        var tp = ToolpathGenerator.Generate(doc, outside);
        Assert.Empty(tp.Warnings);
        var cut = Cut(tp);
        Assert.Equal(-13, cut.Min(p => p.X), 1);
        // The clamp standing apart gets no path.
        Assert.Equal(113, cut.Max(p => p.X), 1);
        Assert.All(cut, p => Assert.False(p.X is > -1.9 and < 101.9 && p.Y is > -1.9 and < 141.9, $"{p}"));
    }

    [Fact]
    public void Switched_off_or_without_clamps_in_the_way_nothing_changes()
    {
        var (doc, outside, _, clamps) = Frame(around: false);
        Assert.Contains(ToolpathGenerator.Generate(doc, outside).Warnings, w => w.Contains("Clamps"));
        clamps.IsClamp = false;
        var plain = ToolpathGenerator.Generate(doc, outside).Moves.Select(m => (m.Kind, m.To)).ToList();
        outside.GoAroundClamps.Set(true);
        Assert.Equal(plain, ToolpathGenerator.Generate(doc, outside).Moves.Select(m => (m.Kind, m.To)));
        // Clamps lower than the cut are not in the way.
        clamps.IsClamp = true;
        clamps.ClampHeight = -6;
        Assert.Equal(plain, ToolpathGenerator.Generate(doc, outside).Moves.Where(m => m.Kind != MoveKind.Rapid || true).Select(m => (m.Kind, m.To)));
    }

    [Theory]
    [InlineData(MillingDirection.Conventional)]
    [InlineData(MillingDirection.Climb)]
    public void Direction_width_overcut_and_side_profile_keep_clear_of_the_clamps(MillingDirection direction)
    {
        foreach (var kind in new[] { "width", "overcut", "slope", "tabs" })
        {
            var (doc, outside, inside, _) = Frame();
            foreach (var op in new[] { outside, inside })
            {
                op.MillingDirection.Set(direction);
                op.ToolDiameter.Set(8);
                if (kind == "width") op.CutWidth.Set(14);
                if (kind == "overcut") op.CornerOvercut.Set(true);
                if (kind == "slope") op.SideProfile.Set(new SideProfile { Method = SideProfileMethod.Slope, Value = 20 });
                if (kind == "tabs") op.HoldingTabs.Set(new HoldingTabSettings { TabMethod = TabMethod.Automatic });
                var tp = ToolpathGenerator.Generate(doc, op);
                Assert.True(tp.Warnings.Count == 0, $"{kind} {op.Name}: {string.Join("; ", tp.Warnings)}");
                Assert.NotEmpty(tp.Moves);
                if (op == inside) Assert.All(Cut(tp), p => Assert.True(p.X is > 22 and < 78, $"{kind} {p}"));
            }
        }
        // The way round is travelled in the direction of the plain profile.
        double Area(bool around)
        {
            var (doc, outside, _, clamps) = Frame(around);
            clamps.IsClamp = around;
            outside.MillingDirection.Set(direction);
            var c = Cut(ToolpathGenerator.Generate(doc, outside));
            return c.Zip(c.Skip(1)).Sum(s => s.First.X * s.Second.Y - s.Second.X * s.First.Y);
        }
        Assert.Equal(Math.Sign(Area(false)), Math.Sign(Area(true)));
    }

    [Fact]
    public void An_outline_under_a_clamp_is_left_out_and_reported()
    {
        var (doc, _, inside, clamps) = Frame();
        doc.AddEntity(new PolylineEntity(Box(-20, -20, 200, 200)), clamps);
        var tp = ToolpathGenerator.Generate(doc, inside);
        Assert.Empty(tp.Moves);
        Assert.Contains(tp.Warnings, w => w.Contains("under the clamps") || w.Contains("Spannmitteln"));
    }

    [Fact]
    public void The_setting_is_kept_in_the_drawing()
    {
        var (doc, _, _, _) = Frame();
        var again = CbReader.Parse(CbWriter.ToString(doc));
        Assert.All(again.ActivePart.Operations.OfType<ProfileOp>(), o => Assert.True(o.GoAroundClamps.Value));
    }

    /// <summary>The material under a clamp is not to be cut now: the simulation does not show it as rest material.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_simulation_expects_no_cut_under_the_clamps(bool chooseClamps)
    {
        var (doc, outside, inside, _) = Frame(chooseClamps: chooseClamps);
        foreach (var op in new[] { outside, inside })
        {
            var job = new List<(MachineOp Op, Toolpath Toolpath)> { (op, ToolpathGenerator.Generate(doc, op)) };
            var field = MillingSimulation.Create(doc, job);
            MillingSimulation.SetTargets(field, doc, [op]);
            Assert.Contains(field.Target, t => !float.IsNaN(t));
            foreach (var move in MillingSimulation.Moves(doc, job, field.Cell / 2)) MillingSimulation.Cut(field, move);
            Assert.Equal(0, field.CompareWithTarget(Math.Max(0.02, field.Cell / 2)).Left);
        }
    }

    /// <summary>Full red on a lit face ran over 255 in the simulation and showed nearly black.</summary>
    [Fact]
    public void A_colour_brighter_than_255_stays_at_255() =>
        Assert.Equal(unchecked((int)0xFFFFE700), BamCam.App.Controls.SimulationView.Argb(268, 231, -3));

    /// <summary>What stays under the clamps is cut by the same operations after moving them.</summary>
    [Fact]
    public void Two_clampings_together_cut_the_whole_frame_free()
    {
        var (doc, outside, inside, clamps) = Frame();
        HeightField? field = null;
        foreach (var shift in new[] { 0.0, -30 })
        {
            BamCam.Core.Cad.CadOps.Transform(clamps.Entities.ToList(), Matrix4.Translation(0, shift, 0));
            var jobs = new[] { inside, outside }.Select(o => ((MachineOp)o, ToolpathGenerator.Generate(doc, o))).ToList();
            Assert.All(jobs, j => Assert.Empty(j.Item2.Warnings));
            field ??= MillingSimulation.Create(doc, jobs);
            foreach (var move in MillingSimulation.Moves(doc, jobs, field.Cell / 2)) MillingSimulation.Cut(field, move);
        }
        // The whole outlines as the target now, without going round.
        outside.GoAroundClamps.Set(false);
        inside.GoAroundClamps.Set(false);
        MillingSimulation.SetTargets(field!, doc, [outside, inside]);
        var tolerance = Math.Max(0.02, field!.Cell / 2);
        var result = field.CompareWithTarget(tolerance);
        // As the plain profile in one go: only the inner corners the round tool does not get into.
        var plain = new[] { inside, outside }.Select(o => ((MachineOp)o, ToolpathGenerator.Generate(doc, o))).ToList();
        field.Reset();
        foreach (var move in MillingSimulation.Moves(doc, plain, field.Cell / 2)) MillingSimulation.Cut(field, move);
        Assert.Equal(field.CompareWithTarget(tolerance), result);
        Assert.InRange(result.Left, 0, 4);
    }

    /// <summary>The simulation shows the clamps: on the stock, or beside it from its underside up.</summary>
    [Fact]
    public void The_simulation_shows_the_clamps_on_and_beside_the_stock()
    {
        var (doc, outside, _, clamps) = Frame();
        doc.Machining.Stock.PMin = new Point3(-30, -20, -5);
        doc.Machining.Stock.PMax = new Point3(130, 160, 0);
        var field = MillingSimulation.Create(doc, [(outside, ToolpathGenerator.Generate(doc, outside))]);
        var blocks = MillingSimulation.ClampBlocks(doc, field, [outside]);
        Assert.Equal(4, blocks.Count);
        Assert.All(blocks, b => Assert.Equal((15.0, clamps), (b.Top, b.Layer)));
        Assert.All(blocks, b => Assert.Equal(b.Outline.Min(p => p.X) > 190 ? -5 : 0, b.Bottom, 6));
        clamps.IsClamp = false;
        Assert.Empty(MillingSimulation.ClampBlocks(doc, field, [outside]));
    }
}
