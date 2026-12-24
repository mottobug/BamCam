using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Simulation;

namespace BamCam.Tests;

/// <summary>Machining time of single moves, used by the estimate and by playing the simulation in real time.</summary>
public class MachiningTimeTests
{
    [Fact]
    public void A_line_takes_its_length_at_its_feed_and_a_rapid_the_rapid_rate()
    {
        Assert.Equal(10, Toolpath.MoveSeconds(new Point3(0, 0, 0), Move.Line(new Point3(100, 0, 0), 600)), 9);
        Assert.Equal(60, Toolpath.MoveSeconds(new Point3(0, 0, 0), Move.Rapid(new Point3(Toolpath.DefaultRapidRate, 0, 0))), 9);
        // A half circle of radius 10 at 600/min: 10π mm.
        var arc = Move.Arc(new Point3(20, 0, 0), new Point2(10, 0), clockwise: true, 600);
        Assert.Equal(10 * Math.PI / 600 * 60, Toolpath.MoveSeconds(new Point3(0, 0, 0), arc), 9);
        Assert.Equal(0, Toolpath.MoveSeconds(null, Move.Line(new Point3(100, 0, 0), 600)));
    }

    [Fact]
    public void A_drilling_cycle_counts_the_depth_at_the_feed_and_the_rapids_with_its_pecks()
    {
        // From 5 above the hole: down to the retract height 2, 12 deep to -10 at 120/min, back out.
        var drill = Move.Drill(new Point3(0, 0, -10), 120, new DrillCycle(2, 0, 0));
        Assert.Equal(12.0 / 120 * 60 + (2 * 3 + 12) / Toolpath.DefaultRapidRate * 60, Toolpath.MoveSeconds(new Point3(0, 0, 5), drill), 9);
        // Pecks of 4: three times out and back in, and a dwell of a second.
        var pecking = Move.Drill(new Point3(0, 0, -10), 120, new DrillCycle(2, 4, 1));
        Assert.Equal(12.0 / 120 * 60 + (2 * 3 + 3 * 12) / Toolpath.DefaultRapidRate * 60 + 1, Toolpath.MoveSeconds(new Point3(0, 0, 5), pecking), 9);
    }

    [Theory]
    [InlineData(0.2, 0.92, 2, 0, 22)] // 0.2·√n reaches 0.92 at n = 22 (21.16)
    [InlineData(0.2, 0.92, 2, 1, 23)]
    [InlineData(0.25, 1, 1, 0, 4)]
    [InlineData(0.3, 1, 1, 2, 6)]
    public void Threading_passes_are_counted_as_the_post_processor_writes_them(double first, double depth, double degression, int spring, int passes) =>
        Assert.Equal(passes, Toolpath.ThreadPasses(new ThreadCycle(1.5, -1, first, depth, degression, 30, spring)));

    [Fact]
    public void A_threading_cycle_takes_each_pass_at_pitch_times_spindle_speed()
    {
        // 30 long, pitch 1.5 at 500 rpm: 750/min, 2.4 s a pass; 4 passes; rapids back and in and out.
        var thread = Move.ThreadCut(new Point3(-30, 9, 0), new ThreadCycle(1.5, -1, 0.25, 1, 1, 30, 0));
        var seconds = Toolpath.MoveSeconds(new Point3(0, 10, 0), thread, spindleSpeed: 500);
        Assert.Equal(4 * (2.4 + (30 + 2 * 2) / Toolpath.DefaultRapidRate * 60), seconds, 9);
        Assert.Equal(0, Toolpath.MoveSeconds(new Point3(0, 10, 0), thread)); // no spindle speed known
    }

    [Fact]
    public void The_simulated_moves_add_up_to_the_estimate()
    {
        var doc = new CadDocument();
        var op = new ProfileOp();
        doc.ActivePart.Operations.Add(op);
        var tp = new Toolpath { StartPosition = new Point3(0, 0, 10) };
        tp.Moves.Add(Move.Rapid(new Point3(10, 10, 10)));
        tp.Moves.Add(Move.Line(new Point3(10, 10, -2), 200));
        tp.Moves.Add(Move.Note("a comment takes no time"));
        tp.Moves.Add(Move.Line(new Point3(60, 10, -2), 1000));
        tp.Moves.Add(Move.Arc(new Point3(60, 30, -2), new Point2(60, 20), clockwise: false, 1000));
        tp.Moves.Add(Move.Drill(new Point3(30, 30, -8), 150, new DrillCycle(2, 3, 0.5)));
        tp.Moves.Add(Move.Rapid(new Point3(0, 0, 10)));
        var moves = MillingSimulation.Moves(doc, [(op, tp)], 0.01);
        Assert.Equal(6, moves.Count);
        Assert.All(moves, m => Assert.True(m.Seconds > 0));
        Assert.Equal(tp.EstimateSeconds(), moves.Sum(m => m.Seconds), 9);
    }

    [Fact]
    public void Times_are_summed_up_for_each_part_and_its_copies()
    {
        var doc = BamCam.Core.Model.CadDocument.CreateNew();
        doc.Parts.Clear();
        var paths = new Dictionary<MachineOp, Toolpath>();
        foreach (var name in new[] { "Top", "Bottom", "Empty" })
        {
            var part = new Part { Name = name };
            doc.Parts.Add(part);
            if (name == "Empty") continue;
            for (var i = 1; i <= 2; i++)
            {
                var op = new EngraveOp();
                part.Operations.Add(op);
                var path = new Toolpath { StartPosition = new Point3(0, 0, 0) };
                path.Moves.Add(Move.Line(new Point3(100 * i, 0, 0), 600)); // 10 and 20 s
                paths[op] = path;
            }
        }
        doc.Parts[1].Nesting.NestMethod = NestMethod.Manual;
        for (var i = 0; i < 3; i++) doc.Parts[1].NestingItems.Add(new NestingItem());

        var times = PartTime.Of(doc, paths.Keys, paths);
        Assert.Equal([("Top", 2, 1, 30.0), ("Bottom", 2, 3, 90.0)], times.Select(t => (t.Part.Name, t.Operations, t.Copies, Math.Round(t.Seconds, 6))));
        var one = Assert.Single(PartTime.Of(doc, [doc.Parts[0].Operations[1]], paths));
        Assert.Equal(20, one.Seconds, 6);
        Assert.Equal("25:01:05", PartTime.Clock(25 * 3600 + 65.9));
    }
}
