using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>The helix profile: a body of revolution from a profile in X (radius) and Y (height), with a ball nose tool.</summary>
public class HelixProfileTests
{
    private static readonly Point2 Centre = new(50, 40);

    /// <summary>
    /// A quarter circle of radius 20 round the origin as the profile: a bowl (from (0, −20) up to (20, 0)) or a dome
    /// (from (0, 20) down to (20, 0)); the profile's Y is the height, a 6 mm ball nose.
    /// </summary>
    private static (CadDocument Doc, HelixProfileOp Op, Path2 Profile) Setup(bool bowl, Action<HelixProfileOp>? set = null)
    {
        var doc = CadDocument.CreateNew();
        var profile = bowl
            ? new Path2([new Vertex(new Point3(0, -20, 0), Math.Tan(Math.PI / 8)), new Vertex(new Point3(20, 0, 0))], false)
            : new Path2([new Vertex(new Point3(0, 20, 0), -Math.Tan(Math.PI / 8)), new Vertex(new Point3(20, 0, 0))], false);
        var entity = doc.AddEntity(new PolylineEntity(profile));
        var op = new HelixProfileOp { Name = "helix" };
        op.PrimitiveIds.Add(entity.Id);
        op.ToolDiameter.Set(6);
        op.StockSurface.Set(bowl ? 0 : 20);
        op.TargetDepth.Set(-20);
        op.ClearancePlane.Set(25);
        op.Center.Set(Centre);
        op.ProfileHeight.Set(HelixProfileHeight.Drawing);
        op.StepOver.Set(0.1);
        set?.Invoke(op);
        doc.ActivePart.Operations.Add(op);
        return (doc, op, profile);
    }

    private static List<Point3> Cuts(Toolpath tp) => tp.Moves.Where(m => m.Kind == MoveKind.Feed).Select(m => m.To).ToList();

    [Theory]
    [InlineData(true, 17)]   // bowl: the ball centre 20 − 3 from the centre of the sphere
    [InlineData(false, 23)]  // dome: 20 + 3
    public void Finishing_keeps_the_ball_on_the_sphere(bool bowl, double centreDistance)
    {
        var (doc, op, _) = Setup(bowl);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp);
        Assert.True(cuts.Count > 1000);
        var checkedPoints = 0;
        foreach (var p in cuts)
        {
            var rho = Point2.Distance(p.XY, Centre);
            // In the bowl the ball rides on the rim beyond a radius of 17.
            if (bowl && rho > 16.9) continue;
            var ballCentre = new Point3(rho, 0, p.Z + 3);
            Assert.Equal(centreDistance, Math.Sqrt(ballCentre.X * ballCentre.X + ballCentre.Z * ballCentre.Z), 1);
            Assert.InRange(Math.Abs(Math.Sqrt(rho * rho + (p.Z + 3) * (p.Z + 3)) - centreDistance), 0, 0.02);
            checkedPoints++;
        }
        Assert.True(checkedPoints > 500);
        // Downhill: the bowl from its rim inwards, the dome from its top outwards.
        Assert.True(cuts[0].Z > cuts[^1].Z);
    }

    [Fact]
    public void The_turns_are_the_step_over_apart_along_the_surface()
    {
        var (doc, op, _) = Setup(bowl: false, o => o.StepOver.Set(0.1));
        var cuts = Cuts(ToolpathGenerator.Generate(doc, op));
        // Turns: the angle swept round the centre.
        double swept = 0;
        for (var i = 1; i < cuts.Count; i++)
        {
            var a0 = (cuts[i - 1].XY - Centre).Angle;
            var a1 = (cuts[i].XY - Centre).Angle;
            swept += Angles.Normalize(a1 - a0 + Math.PI) - Math.PI;
        }
        // The ball centre runs on a quarter circle of radius 23 from the top to radius 20: its length / 0.6, plus a
        // full turn at the outer end (at the axis there is nothing to turn round).
        var length = 23 * (Math.PI / 2 - Math.Acos(20.0 / 23));
        Assert.Equal(length / 0.6 + 1, swept / (2 * Math.PI), 1);
        Assert.True(swept > 0); // counter-clockwise
    }

    [Fact]
    public void Roughing_clears_level_by_level_and_keeps_the_clearance()
    {
        var (doc, op, profile) = Setup(bowl: true, o =>
        {
            o.RoughingFinishing.Set(RoughingFinishing.Roughing);
            o.RoughingClearance.Set(0.5);
            o.DepthIncrement.Set(5);
            o.StepOver.Set(0.4);
        });
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        var cuts = Cuts(tp);
        // The levels: every 5 down to the lowest the tool may go (−20 + 0.5 at the bottom of the bowl).
        var levels = cuts.Select(p => Math.Round(p.Z, 6)).Distinct().Where(z => cuts.Count(p => Math.Abs(p.Z - z) < 1e-6) > 20).OrderDescending().ToList();
        Assert.Equal([-5, -10, -15], levels);
        // The last level only at the centre, where the ball fits down to the bottom.
        Assert.Equal(-19.5, cuts.Min(p => p.Z), 3);
        // Nowhere closer to the bowl than the clearance.
        var pieces = new List<HelixProfileGenerator.Piece>();
        var flat = profile.Flatten(0.001);
        for (var i = 1; i < flat.Count; i++) pieces.Add(new HelixProfileGenerator.Piece(flat[i - 1], flat[i]));
        foreach (var p in cuts)
        {
            var rho = Point2.Distance(p.XY, Centre);
            if (rho > 20) continue;
            var lowest = HelixProfileGenerator.DropBall(pieces, rho, 3.5)!.Value - 3;
            Assert.True(p.Z >= lowest - 0.01, $"{p} below {lowest}");
        }
    }

    [Fact]
    public void Height_from_the_stock_surface_and_saved_in_drawings()
    {
        var (doc, op, _) = Setup(bowl: false, o =>
        {
            o.ProfileHeight.Set(HelixProfileHeight.StockSurface);
            o.StockSurface.Set(5);
        });
        var cuts = Cuts(ToolpathGenerator.Generate(doc, op));
        // The top of the dome at the stock surface: the first cut at the top.
        Assert.Equal(5, cuts.Max(p => p.Z), 3);

        var path = Path.Combine(Path.GetTempPath(), $"helix-{Guid.NewGuid():N}.cb");
        try
        {
            CbWriter.Save(doc, path);
            var again = CbReader.Load(path).Parts.SelectMany(p => p.Operations).OfType<HelixProfileOp>().Single();
            Assert.Equal(HelixProfileHeight.StockSurface, again.ProfileHeight.Value);
            Assert.Equal(Centre, again.Center.Value);
            Assert.Equal(ToolProfile.BallNose, again.ToolProfile.Value);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
