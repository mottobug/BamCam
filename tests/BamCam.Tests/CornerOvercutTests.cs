using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Corner overcut of a profile (reported in the cnc-aus-holz.at forum: some pockets missed one corner).</summary>
public class CornerOvercutTests
{
    // The second and third lie off the grid the offsets are rounded to: their start fell beside the corner.
    [Theory]
    [InlineData(10, 10, 20, 15)]
    [InlineData(6.25511024, 0.27249918, 8.73860165, 16.13536712)]
    [InlineData(3.37908980, 4.47469850, 10.65192019, 10.19192886)]
    public void Every_inside_corner_is_reached(double x, double y, double w, double h)
    {
        Point2[] corners = [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)];
        foreach (var direction in Enum.GetValues<MillingDirection>())
            for (var first = 0; first < 4; first++)
                foreach (var reversed in new[] { false, true })
                {
                    var points = corners.Skip(first).Concat(corners.Take(first)).ToList();
                    if (reversed) points.Reverse();
                    var doc = CadDocument.CreateNew();
                    var shape = doc.AddEntity(new PolylineEntity(Path2.FromPoints(points, true)));
                    var op = new ProfileOp { Name = "inside" };
                    op.PrimitiveIds.Add(shape.Id);
                    op.InsideOutside.Set(InsideOutside.Inside);
                    op.MillingDirection.Set(direction);
                    op.ToolDiameter.Set(3);
                    op.TargetDepth.Set(-5);
                    op.DepthIncrement.Set(5);
                    op.CornerOvercut.Set(true);
                    doc.ActivePart.Operations.Add(op);

                    var cuts = ToolpathGenerator.Generate(doc, op).DisplaySegments()
                        .Where(s => s.Item3 != MoveKind.Rapid && s.Item2.Z < -4.9).ToList();
                    Assert.All(corners, c => Assert.Equal(1.5, cuts.Min(s => Path2.DistanceToSegment(c, s.Item1.XY, s.Item2.XY)), 0.01));
                }
    }
}
