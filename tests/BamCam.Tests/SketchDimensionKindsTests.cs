using BamCam.Core.Geometry;
using BamCam.Core.Sketching;

namespace BamCam.Tests;

/// <summary>Arc length and ordinate dimensions in the sketch.</summary>
public class SketchDimensionKindsTests
{
    [Fact]
    public void An_arc_with_its_two_ends_gets_an_arc_length_that_drives_it()
    {
        var s = Sketch.CreateNew();
        // Quarter circle of radius 10 round the origin's neighbour.
        var arc = s.AddArc(new Point2(0, 0), new Point2(10, 0), new Point2(0, 10));
        var added = new List<int>
        {
            s.AddConstraint(ConstraintKind.Fix, [arc.Points[0]], [0, 0]).Id,
            s.AddConstraint(ConstraintKind.Fix, [arc.Points[1]], [10, 0]).Id,
        };
        Assert.Equal(SketchCommands.Fit.Partial, SketchCommands.FitOf(s, null, true, [arc.Id, arc.Points[1]]));
        Assert.Equal(SketchCommands.Fit.Complete, SketchCommands.FitOf(s, null, true, [arc.Id, arc.Points[1], arc.Points[2]]));
        var c = SketchCommands.AddDimension(s, [arc.Id, arc.Points[1], arc.Points[2]], null, out var error);
        Assert.Null(error);
        Assert.Equal(ConstraintKind.ArcLength, c!.Kind);
        Assert.Equal(5 * Math.PI, s.Measure(c), 9);
        // A half circle: the end goes round to the other side.
        c.Expression = (10 * Math.PI).ToString(System.Globalization.CultureInfo.InvariantCulture);
        added.Add(c.Id);
        var r = SketchCommands.Settle(s, added, out var settleError);
        Assert.Null(settleError);
        Assert.Equal(SketchStatus.FullyConstrained, r.Status);
        Assert.Equal(-10, s.P(arc.Points[2]).X, 6);
        Assert.Equal(0, s.P(arc.Points[2]).Y, 6);
    }

    [Fact]
    public void Ordinate_and_source_are_saved_only_when_set()
    {
        var s = Sketch.CreateNew();
        var line = s.AddLine(new(0, 0), new(30, 0));
        line.Source = "7:0:2";
        var plain = s.AddConstraint(ConstraintKind.HorizontalDistance, [Sketch.OriginId, line.Points[1]], [1], "30");
        var text = s.Serialize();
        Assert.DoesNotContain("Ordinate", text);
        plain.Ordinate = true;
        var back = Sketch.Deserialize(s.Serialize());
        Assert.True(back.Constraint(plain.Id)!.Ordinate);
        Assert.Equal("7:0:2", back.Geo(line.Id)!.Source);
    }
}
