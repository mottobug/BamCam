using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>Turning operations show only what has an effect in them, and join the pieces of a contour.</summary>
[Collection(GlobalLibrariesCollection.Name)]
public class TurningParametersTests
{
    private static readonly TurningOp[] Kinds = [new LatheOp(), new LatheFacingOp(), new LatheGrooveOp(), new LatheThreadOp(), new LatheDrillOp()];

    [Fact]
    public void Values_of_milling_are_not_shown()
    {
        foreach (var op in Kinds)
        {
            foreach (var name in new[] { "WorkPlane", "RotaryIndex", "IndexAngle", "JoinShapes", "StartPoint", "MaxCrossoverDistance", "OptimisationMode", "SpindleRange", "ToolProfile" })
                Assert.Contains(name, op.HiddenParameters);
            // The diameter is the nose radius or the blade width where there is no tool library.
            foreach (var name in new[] { "ToolDiameter", "ToolNumber", "SpindleSpeed", "StockSurface", "ClearancePlane" })
                Assert.DoesNotContain(name, op.HiddenParameters);
            // Every name is one of a parameter.
            Assert.All(op.HiddenParameters, n => Assert.NotNull(op.FindParameter(n)));
        }
        Assert.DoesNotContain("RoughingFinishing", new LatheOp().HiddenParameters);
        Assert.Contains("RoughingFinishing", new LatheFacingOp().HiddenParameters);
        Assert.Contains("CutFeedrate", new LatheThreadOp().HiddenParameters);
        Assert.DoesNotContain("PlungeFeedrate", new LatheDrillOp().HiddenParameters);
        Assert.DoesNotContain("RotaryIndex", new ProfileOp().HiddenParameters);
    }

    [Fact]
    public void A_value_that_would_show_in_the_g_code_stays_visible()
    {
        var op = new LatheOp();
        op.RotaryIndex.Set(true);
        op.WorkPlane.Set(WorkPlane.XY);
        foreach (var name in new[] { "WorkPlane", "RotaryIndex", "IndexAngle" }) Assert.DoesNotContain(name, op.HiddenParameters);
    }

    [Fact]
    public void Hidden_parameters_really_have_no_effect()
    {
        foreach (var kind in Kinds)
        {
            string Path(Action<TurningOp>? change)
            {
                var doc = new CadDocument();
                doc.Machining.Stock.PMax = new Point3(3, 10, 0);
                doc.Machining.Stock.PMin = new Point3(-40, -10, 0);
                var line = doc.AddEntity(new PolylineEntity(Path2.FromPoints([new(-30, 8), new(-20, 8), new(-20, 5), new(0, 5)], false)));
                var op = (TurningOp)Activator.CreateInstance(kind.GetType())!;
                op.Name = "turn";
                op.PrimitiveIds.Add(line.Id);
                op.ToolDiameter.Set(0.8);
                op.StockSurface.Set(10);
                op.ClearancePlane.Set(12);
                change?.Invoke(op);
                doc.ActivePart.Operations.Add(op);
                var tp = ToolpathGenerator.Generate(doc, op);
                Assert.NotEmpty(tp.Moves);
                return string.Join("\n", tp.Moves);
            }
            var plain = Path(null);
            foreach (var name in kind.HiddenParameters)
                Assert.Equal(plain, Path(op =>
                {
                    var p = op.FindParameter(name)!;
                    p.State = ParamState.Value;
                    p.BoxedValue = p.BoxedValue switch
                    {
                        double d => d + 1.7,
                        int i => i + 1,
                        bool b => !b,
                        Enum e => Enum.GetValues(e.GetType()).Cast<object>().First(v => !v.Equals(e)),
                        OptionalPoint => new OptionalPoint(new Point3(-7, 3, 0)),
                        var other => other,
                    };
                }));
        }
    }

    [Fact]
    public void Pieces_of_a_contour_are_turned_as_one_whatever_their_direction()
    {
        List<Point2> points = [new(-40, 8), new(-20, 8), new(-20, 5), new(0, 5)];
        Toolpath Turn(params Path2[] pieces)
        {
            var doc = new CadDocument();
            var op = new LatheOp { Name = "turn" };
            foreach (var p in pieces) op.PrimitiveIds.Add(doc.AddEntity(new PolylineEntity(p)).Id);
            op.ToolDiameter.Set(0.8);
            op.StockSurface.Set(10);
            op.ClearancePlane.Set(12);
            doc.ActivePart.Operations.Add(op);
            return ToolpathGenerator.Generate(doc, op);
        }
        static double Travel(Toolpath tp) => tp.Moves.Zip(tp.Moves.Skip(1), (a, b) => Point3.Distance(a.To, b.To)).Sum();
        var whole = Turn(Path2.FromPoints(points, false));
        Path2 Piece(int from, int to) => Path2.FromPoints([points[from], points[to]], false);
        foreach (var single in new[] { Turn(Piece(0, 1), Piece(1, 2), Piece(2, 3)), Turn(Piece(3, 2), Piece(0, 1), Piece(1, 2)) })
        {
            Assert.Equal(whole.Moves.Count, single.Moves.Count);
            Assert.Equal(Travel(whole), Travel(single), 6);
        }
    }

    [Fact]
    public void Hidden_values_of_a_file_are_kept()
    {
        var doc = new CadDocument();
        var op = new LatheOp { Name = "turn" };
        op.LatheLeadInLength.Set(0.5);
        op.MaxCrossoverDistance.Set(0.3);
        doc.ActivePart.Operations.Add(op);
        using var stream = new MemoryStream();
        CbWriter.Save(doc, stream);
        var again = (LatheOp)CbReader.Parse(System.Text.Encoding.UTF8.GetString(stream.ToArray())).ActivePart.Operations.Single();
        Assert.Equal(0.5, again.LatheLeadInLength.Value);
        Assert.Equal(0.3, again.MaxCrossoverDistance.Value);
    }
}
