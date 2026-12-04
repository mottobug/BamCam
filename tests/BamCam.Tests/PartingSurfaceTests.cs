using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Molds with a parting line that is not flat (issue 50): parting line, parting surface and mold halves.</summary>
public class PartingSurfaceTests
{
    private const double R = 10;
    private const double Tilt = 0.3;

    /// <summary>A sphere of radius 10 sheared upwards to the right (z + 0.3 x): its widest outline is tilted, z = 0.3 x.</summary>
    private static SurfaceEntity TiltedBody(int rings = 48, int segments = 96)
    {
        var s = new SurfaceEntity();
        Point3 At(double polar, double az)
        {
            var x = R * Math.Sin(polar) * Math.Cos(az);
            return new Point3(x, R * Math.Sin(polar) * Math.Sin(az), R * Math.Cos(polar) + Tilt * x);
        }
        s.Vertices.Add(At(0, 0));
        for (var i = 1; i < rings; i++)
        for (var j = 0; j < segments; j++)
            s.Vertices.Add(At(Math.PI * i / rings, 2 * Math.PI * j / segments));
        s.Vertices.Add(At(Math.PI, 0));
        var bottom = s.Vertices.Count - 1;
        int V(int ring, int seg) => 1 + (ring - 1) * segments + (seg % segments);
        for (var j = 0; j < segments; j++) s.Faces.AddRange([0, V(1, j), V(1, j + 1)]);
        for (var i = 1; i < rings - 1; i++)
        for (var j = 0; j < segments; j++)
        {
            s.Faces.AddRange([V(i, j), V(i + 1, j), V(i + 1, j + 1)]);
            s.Faces.AddRange([V(i, j), V(i + 1, j + 1), V(i, j + 1)]);
        }
        for (var j = 0; j < segments; j++) s.Faces.AddRange([V(rings - 1, j), bottom, V(rings - 1, j + 1)]);
        return s;
    }

    [Fact]
    public void The_parting_line_is_the_widest_outline_at_its_own_heights()
    {
        var lines = PartingSurfaces.Lines(MeshOutlines.Triangles([TiltedBody()]));
        var line = Assert.Single(lines);
        Assert.True(line.Closed);
        foreach (var v in line.Vertices)
        {
            Assert.Equal(R, v.XY.Length, 0);
            Assert.True(Math.Abs(v.Point.Z - Tilt * v.Point.X) < 0.5, $"{v.Point}");
        }
        Assert.True(line.Vertices.Max(v => v.Point.Z) - line.Vertices.Min(v => v.Point.Z) > 5);
    }

    [Fact]
    public void The_parting_surface_continues_the_line_outwards_at_its_height()
    {
        var line = PartingSurfaces.Lines(MeshOutlines.Triangles([TiltedBody()]))[0];
        var surface = PartingSurfaces.Build(line, 8);
        Assert.True(surface.PartingSurface);
        var tris = MeshOutlines.Triangles([surface]);
        Assert.NotEmpty(tris);
        Assert.All(tris, t => Assert.True(t.Normal.Z > 0, "faces look up"));
        var b = surface.Bounds();
        Assert.Equal(-18, b.Min.X, 0);
        Assert.Equal(18, b.Max.X, 0);
        // Straight out from the line: at (15, 0) the height of the line at (10, 0), at (-15, 0) that at (-10, 0).
        var mesh = new Mesh(tris, 2);
        Assert.Equal(Tilt * 10, mesh.DropCutter(15, 0, 0, CutterShape.Flat)!.Value, 0);
        Assert.Equal(-Tilt * 10, mesh.DropCutter(-15, 0, 0, CutterShape.Flat)!.Value, 0);
        // The corners of the block too.
        Assert.NotNull(mesh.DropCutter(17.5, 17.5, 0, CutterShape.Flat));
        Assert.NotNull(mesh.DropCutter(-17.5, -17.5, 0, CutterShape.Flat));
        // Nothing inside the line.
        Assert.Null(mesh.DropCutter(0, 0, 0, CutterShape.Flat));
    }

    [Fact]
    public void A_parting_surface_is_kept_in_the_file()
    {
        var s = new SurfaceEntity { PartingSurface = true };
        Assert.Contains(s.Extensions, x => x.Name.LocalName == SurfaceEntity.PartingSurfaceElement);
        Assert.True(((SurfaceEntity)s.CloneEntity()).PartingSurface);
        s.PartingSurface = false;
        Assert.Empty(s.Extensions);
    }

    private static (CadDocument Doc, Profile3DOp Op) Mold(MoldHalf half)
    {
        var doc = CadDocument.CreateNew();
        var body = TiltedBody();
        doc.AddEntity(body);
        var surface = PartingSurfaces.Build(PartingSurfaces.Lines(MeshOutlines.Triangles([body]))[0], 8);
        doc.AddEntity(surface);
        var op = new Profile3DOp { Name = "Half" };
        op.PrimitiveIds.AddRange([body.Id, surface.Id]);
        op.MoldHalf.Set(half);
        op.Profile3DMethod.Set(Profile3DMethod.Horizontal);
        op.RoughingFinishing.Set(RoughingFinishing.Finishing);
        op.ToolProfile.Set(ToolProfile.BallNose);
        op.ToolDiameter.Set(4);
        op.StepOver.Set(0.25);
        op.StockSurface.Set(20);
        op.TargetDepth.Set(-20);
        op.DepthIncrement.Set(40);
        op.ClearancePlane.Set(25);
        op.BoundaryMethod.Set(BoundaryMethod.BoundingBox);
        doc.ActivePart.Operations.Add(op);
        return (doc, op);
    }

    /// <summary>The height of the tool tip of the cutting moves nearest to (x, y).</summary>
    private static double TipAt(Toolpath tp, double x, double y) =>
        tp.Moves.Where(m => m.Kind != MoveKind.Rapid).MinBy(m => Point2.Distance(m.To.XY, new Point2(x, y))).To.Z;

    [Fact]
    public void The_lower_half_is_the_underside_of_the_body_in_the_parting_surface()
    {
        var (doc, op) = Mold(MoldHalf.Lower);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        // The middle: the ball reaches the bottom of the body (z = -10), a cavity, not the top (z = 10).
        Assert.Equal(-R, TipAt(tp, 0, 0), 0);
        // Around the body: the parting surface, high on the right, low on the left.
        Assert.Equal(Tilt * 10, TipAt(tp, 16, 0), 0);
        Assert.Equal(-Tilt * 10, TipAt(tp, -16, 0), 0);
    }

    [Fact]
    public void The_upper_half_is_the_top_side_turned_over()
    {
        var (doc, op) = Mold(MoldHalf.Upper);
        Assert.True(op.TurnedOver);
        var tp = ToolpathGenerator.Generate(doc, op);
        Assert.Empty(tp.Warnings);
        // Turned over about X with Z 0 staying 0: the top of the body (z = 10) is the bottom of the cavity.
        Assert.Equal(-R, TipAt(tp, 0, 0), 0);
        // The parting surface turned over: x stays, z changes sign.
        Assert.Equal(-Tilt * 10, TipAt(tp, 16, 0), 0);
        Assert.Equal(Tilt * 10, TipAt(tp, -16, 0), 0);
    }
}
