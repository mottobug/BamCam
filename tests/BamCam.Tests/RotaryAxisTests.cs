using System.Globalization;
using System.Text.RegularExpressions;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;
using BamCam.Core.Simulation;
using BamCam.IO.Cb;

namespace BamCam.Tests;

/// <summary>A rotary (4th) axis (issue 54): wrapping toolpaths round it, and index angles of operations.</summary>
public class RotaryAxisTests
{
    /// <summary>
    /// An outside profile of a 50 × 20 rectangle at the origin with a 4 mm tool, its surface drawn at Z 10 (the radius,
    /// the axis at Z 0), 2 deep.
    /// </summary>
    private static (CadDocument Doc, ProfileOp Op) Setup()
    {
        var doc = CadDocument.CreateNew();
        var rect = doc.AddEntity(RectEntity.FromCorners(new Point2(0, 0), new Point2(50, 20), 0));
        var op = new ProfileOp { Name = "profile" };
        op.PrimitiveIds.Add(rect.Id);
        op.ToolDiameter.Set(4);
        op.StockSurface.Set(10);
        op.TargetDepth.Set(8);
        op.DepthIncrement.Set(2);
        op.ClearancePlane.Set(13);
        doc.ActivePart.Operations.Add(op);
        return (doc, op);
    }

    private static string[] Post(CadDocument doc, params MachineOp[] ops)
    {
        var toolpaths = ops.ToDictionary(o => o, o => ToolpathGenerator.Generate(doc, o));
        return GCodePoster.Post(doc, toolpaths, new PostProcessorDefinition()).Text.Split("\r\n");
    }

    private static List<double> Values(IEnumerable<string> lines, char register) =>
        lines.SelectMany(l => Regex.Matches(l, register + @"(-?\d+(?:\.\d+)?)").Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))).ToList();

    private static bool IsMotion(string l) => Regex.IsMatch(l, @"^(N\d+ )?G[0-3]\b");

    [Fact]
    public void Wrapping_turns_X_into_A_true_to_size_and_Z_into_the_radius()
    {
        var (doc, op) = Setup();
        doc.ActivePart.Rotary.Wrap = true;
        var lines = Post(doc, op);
        var motion = lines.Where(IsMotion).ToList();
        Assert.NotEmpty(motion);
        // No X any more, and no arcs (round the axis they are no arcs): the corners come as lines.
        Assert.DoesNotContain(motion, l => Regex.IsMatch(l, @"\bX-?\d"));
        Assert.DoesNotContain(motion, l => Regex.IsMatch(l, @"\bG0?[23]\b"));
        // The stock diameter 20 (surface 10 above the axis): one turn is 20π long. The path runs 2 beside the rectangle.
        var a = Values(motion, 'A');
        Assert.Equal(-2 * 360 / (Math.PI * 20), a.Min(), 3);
        Assert.Equal(52 * 360 / (Math.PI * 20), a.Max(), 3);
        // Y stays, Z is the distance from the axis (here the same, the axis at Z 0).
        Assert.Equal(-2, Values(motion, 'Y').Min(), 3);
        Assert.Contains(8.0, Values(motion, 'Z'));
    }

    [Fact]
    public void The_axis_height_and_a_wrap_diameter_change_the_numbers()
    {
        var (doc, op) = Setup();
        var r = doc.ActivePart.Rotary;
        r.Wrap = true;
        r.AxisZ = -5; // the axis 5 below the drawing's Z 0: Z 8 is 13 from it
        r.Diameter = 100;
        r.StartAngle = 10;
        var motion = Post(doc, op).Where(IsMotion).ToList();
        Assert.Contains(13.0, Values(motion, 'Z'));
        Assert.Equal(10 + 52 * 360 / (Math.PI * 100), Values(motion, 'A').Max(), 3);
    }

    [Fact]
    public void A_range_stretches_the_extent_of_the_toolpaths_onto_the_angles()
    {
        var (doc, op) = Setup();
        var r = doc.ActivePart.Rotary;
        r.Wrap = true;
        r.Mapping = WrapMapping.Range;
        r.EndAngle = 180;
        var a = Values(Post(doc, op).Where(IsMotion), 'A');
        Assert.Equal(0, a.Min(), 3);
        Assert.Equal(180, a.Max(), 3);
        r.Reverse = true;
        a = Values(Post(doc, op).Where(IsMotion), 'A');
        Assert.Equal(-180, a.Min(), 3);
    }

    [Fact]
    public void Y_can_be_wrapped_onto_another_letter()
    {
        var (doc, op) = Setup();
        var r = doc.ActivePart.Rotary;
        r.Wrap = true;
        r.WrappedAxis = WrappedAxis.Y;
        r.Letter = RotaryLetter.B;
        var motion = Post(doc, op).Where(IsMotion).ToList();
        Assert.DoesNotContain(motion, l => Regex.IsMatch(l, @"\bY-?\d"));
        Assert.Equal(22 * 360 / (Math.PI * 20), Values(motion, 'B').Max(), 3);
        Assert.Equal(52, Values(motion, 'X').Max(), 3);
    }

    [Fact]
    public void An_index_angle_turns_the_axis_up_at_the_clearance_plane_before_the_operation()
    {
        var (doc, op) = Setup();
        var second = (ProfileOp)op.CloneOp();
        second.Name = "other side";
        second.RotaryIndex.Set(true);
        second.IndexAngle.Set(90);
        doc.ActivePart.Operations.Add(second);
        var lines = Post(doc, op, second).ToList();
        var turn = lines.FindIndex(l => Regex.IsMatch(l, @"^(N\d+ )?G0 A90\b"));
        Assert.True(turn > 0, string.Join("\n", lines));
        // Up first (Z 13 is the clearance plane), the first operation before it has no A.
        var lastZ = Values(lines.Take(turn).Where(IsMotion).Where(l => l.Contains('Z')), 'Z').Last();
        Assert.Equal(13, lastZ, 6);
        Assert.Empty(Values(lines.Take(turn), 'A'));
        // The X, Y and Z of the operation itself stay as they are.
        Assert.Contains(lines.Skip(turn), l => Regex.IsMatch(l, @"\bX-?\d"));
    }

    [Fact]
    public void The_rotary_settings_are_saved_with_the_part()
    {
        var (doc, op) = Setup();
        var r = doc.ActivePart.Rotary;
        r.Wrap = true;
        r.WrappedAxis = WrappedAxis.Y;
        r.Letter = RotaryLetter.B;
        r.AxisZ = -12.5;
        r.Mapping = WrapMapping.Range;
        r.Diameter = 30;
        r.From = 1;
        r.To = 2;
        r.StartAngle = 3;
        r.EndAngle = 4;
        r.Reverse = true;
        op.RotaryIndex.Set(true);
        op.IndexAngle.Set(45);
        using var stream = new MemoryStream();
        CbWriter.Save(doc, stream);
        stream.Position = 0;
        var back = CbReader.Load(stream);
        var b = back.Parts[0].Rotary;
        Assert.Equal((true, WrappedAxis.Y, RotaryLetter.B, -12.5, WrapMapping.Range, 30.0, 1.0, 2.0, 3.0, 4.0, true),
            (b.Wrap, b.WrappedAxis, b.Letter, b.AxisZ, b.Mapping, b.Diameter, b.From, b.To, b.StartAngle, b.EndAngle, b.Reverse));
        var backOp = back.Parts[0].Operations[0];
        Assert.True(backOp.RotaryIndex.Value);
        Assert.Equal(45, backOp.IndexAngle.Value);

        // Nothing set: no element in the file.
        var (plain, _) = Setup();
        using var s2 = new MemoryStream();
        CbWriter.Save(plain, s2);
        Assert.DoesNotContain("BamCamRotary", System.Text.Encoding.UTF8.GetString(s2.ToArray()));
    }

    /// <summary>The radius of the simulated cylinder at the part angle θ (degrees) and the position along the axis.</summary>
    private static double RadiusAt(HeightField f, double theta, double along)
    {
        var r = RotarySimulation.RadiusOf(f);
        var t = ((theta % 360) + 360) % 360;
        var i = Math.Clamp((int)(Angles.ToRadians(t) * r / f.Cell), 0, f.Nx - 1);
        var j = Math.Clamp((int)((along - f.Y0) / f.Cell), 0, f.Ny - 1);
        return f[i, j];
    }

    private static HeightField Simulate(CadDocument doc, params MachineOp[] ops)
    {
        var toolpaths = ops.ToDictionary(o => o, o => ToolpathGenerator.Generate(doc, o));
        var jobs = ops.Select(o => (o, toolpaths[o])).ToList();
        var field = RotarySimulation.Create(doc, jobs, toolpaths, 0.2);
        foreach (var m in RotarySimulation.Moves(doc, field, jobs, toolpaths, 0.05)) MillingSimulation.Cut(field, m);
        return field;
    }

    [Fact]
    public void The_simulation_cuts_a_wrapped_toolpath_round_the_cylinder()
    {
        var (doc, op) = Setup();
        doc.ActivePart.Rotary.Wrap = true;
        var f = Simulate(doc, op);
        // One turn round the stock (surface 10 above the axis), from the axis up.
        Assert.Equal(10, f.Top, 6);
        Assert.Equal(2 * Math.PI * 10, f.Nx * f.Cell, 6);
        // The path 2 beside the rectangle's lower edge, at X 25 of the drawing: the part turned to A, the cut at −A.
        var a = 25 * 360 / (Math.PI * 20);
        Assert.Equal(8, RadiusAt(f, -a, -2), 1);
        // Inside the rectangle nothing is cut.
        Assert.Equal(10, RadiusAt(f, -a, 10), 6);
    }

    [Fact]
    public void An_index_angle_turns_the_part_under_the_upright_tool()
    {
        // A flat 4 deep on a shaft of radius 20 (axis along Y at the origin), milled with the part turned to 90°.
        var doc = CadDocument.CreateNew();
        doc.ActivePart.Stock = new Stock { PMin = new Point3(-20, 0, -20), PMax = new Point3(20, 20, 20) };
        var rect = doc.AddEntity(RectEntity.FromCorners(new Point2(-12, -10), new Point2(12, 30), 0));
        var face = new FaceMillingOp { Name = "flat" };
        face.PrimitiveIds.Add(rect.Id);
        face.ToolDiameter.Set(6);
        face.StockSurface.Set(20);
        face.TargetDepth.Set(16);
        face.DepthIncrement.Set(4);
        face.ClearancePlane.Set(25);
        face.RotaryIndex.Set(true);
        face.IndexAngle.Set(90);
        doc.ActivePart.Operations.Add(face);
        Assert.True(RotarySimulation.IsRotary(doc.ActivePart));
        var f = Simulate(doc, face);
        // On top of the machine (φ = 0) lies the part angle θ = φ − A = −90°: there the flat, 16 from the axis.
        Assert.Equal(16, Outer(f, -90, 10), 1);
        // 20° beside it the flat is farther from the axis (16 / cos 20°), opposite it nothing is cut.
        Assert.Equal(16 / Math.Cos(Angles.ToRadians(20)), Outer(f, -70, 10), 1);
        Assert.Equal(20, Outer(f, 90, 10), 6);
        Assert.Equal(20, Outer(f, 0, 10), 6);
    }

    /// <summary>Whether the point of the part at the angle θ (degrees), this far from the axis and along it is material.</summary>
    private static bool Material(HeightField f, double theta, double r, double along)
    {
        var t = Angles.ToRadians(theta);
        return RotarySimulation.Inside(f, 0, r * Math.Sin(t), along, r * Math.Cos(t), skip: -2, slack: 1e-6);
    }

    /// <summary>The outermost material on the ray at the angle θ (degrees), from the surface of the stock inwards.</summary>
    private static double Outer(HeightField f, double theta, double along)
    {
        for (var r = f.Top; r > 0; r -= 0.01)
            if (Material(f, theta, r, along)) return r;
        return 0;
    }

    /// <summary>
    /// A slot 6 wide and 10 deep across a shaft of radius 20 (axis along Y at the origin), pocketed with the part at 0°:
    /// its walls stand upright at X ±3, its floor at Z 10.
    /// </summary>
    private static (CadDocument Doc, HeightField Field) IndexedSlot()
    {
        var doc = CadDocument.CreateNew();
        doc.ActivePart.Stock = new Stock { PMin = new Point3(-20, 0, -20), PMax = new Point3(20, 20, 20) };
        var rect = doc.AddEntity(RectEntity.FromCorners(new Point2(-3, 5), new Point2(3, 15), 0));
        var pocket = new PocketOp { Name = "slot" };
        pocket.PrimitiveIds.Add(rect.Id);
        pocket.ToolDiameter.Set(3);
        pocket.StockSurface.Set(20);
        pocket.TargetDepth.Set(10);
        pocket.DepthIncrement.Set(2.5);
        pocket.ClearancePlane.Set(25);
        pocket.RotaryIndex.Set(true);
        pocket.IndexAngle.Set(0);
        doc.ActivePart.Operations.Add(pocket);
        return (doc, Simulate(doc, pocket));
    }

    [Fact]
    public void An_indexed_slot_keeps_its_upright_walls()
    {
        // Reported in issue 54: the walls were shown running out from the axis (a V) instead of upright.
        var (_, f) = IndexedSlot();
        // In the slot: empty, also near the floor and near the walls, where the rays from the axis run into the wall.
        Assert.False(Material(f, 0, 15, 10));
        foreach (var side in new[] { 1.0, -1.0 })
        {
            var t = Math.Atan2(side * 2.6, 11) * 180 / Math.PI;
            Assert.False(Material(f, t, Math.Sqrt(2.6 * 2.6 + 11 * 11), 10), $"{side}: corner at the floor not cut");
            // Beside the slot, outside its wall at X ±3.4 high up: still material, on a ray that crosses the slot lower down.
            t = Math.Atan2(side * 3.4, 18) * 180 / Math.PI;
            Assert.True(Material(f, t, Math.Sqrt(3.4 * 3.4 + 18 * 18), 10), $"{side}: wall lost");
        }
        // Under the floor and beyond the slot along the axis: material.
        Assert.True(Material(f, 0, 9.6, 10));
        Assert.True(Material(f, 0, 19.9, 2));
    }

    [Fact]
    public void The_surface_of_an_indexed_slot_has_its_walls_upright()
    {
        var (doc, f) = IndexedSlot();
        var mesh = RotarySimulation.ToSurface(f, doc, doc.ActivePart, 0, 2000);
        Assert.Equal(0, mesh.Faces.Count % 3);
        var centres = Enumerable.Range(0, mesh.Faces.Count / 3).Select(k =>
        {
            var (a, b, c) = (mesh.Vertices[mesh.Faces[3 * k]], mesh.Vertices[mesh.Faces[3 * k + 1]], mesh.Vertices[mesh.Faces[3 * k + 2]]);
            return new Point3((a.X + b.X + c.X) / 3, (a.Y + b.Y + c.Y) / 3, (a.Z + b.Z + c.Z) / 3);
        }).ToList();
        // Nothing in the slot (between the walls, above the floor), away from its edges.
        Assert.DoesNotContain(centres, c => Math.Abs(c.X) < 2.6 && c.Z > 10.4 && c.Z < 19.5 && c.Y > 6 && c.Y < 14);
        // The walls: upright surfaces close to X ±3, high up in the slot; and the floor.
        foreach (var side in new[] { 3.0, -3.0 })
            Assert.Contains(centres, c => Math.Abs(c.X - side) < 0.3 && c.Z > 15 && c.Z < 19 && c.Y > 6 && c.Y < 14);
        Assert.Contains(centres, c => Math.Abs(c.X) < 2 && Math.Abs(c.Z - 10) < 0.2 && c.Y > 6 && c.Y < 14);
        Assert.All(mesh.Vertices, v => Assert.True(Math.Sqrt(v.X * v.X + v.Z * v.Z) <= 20 + 0.5));
    }

    [Fact]
    public void The_simulated_workpiece_is_a_closed_mesh_round_the_axis()
    {
        var (doc, op) = Setup();
        doc.ActivePart.Rotary.Wrap = true;
        var f = Simulate(doc, op);
        var mesh = RotarySimulation.ToSurface(f, doc, doc.ActivePart, 0, 64);
        Assert.Equal(0, mesh.Faces.Count % 3);
        // Every edge is used by two triangles: no holes.
        var edges = new Dictionary<(int, int), int>();
        for (var k = 0; k < mesh.Faces.Count; k += 3)
            for (var e = 0; e < 3; e++)
            {
                var (p, q) = (mesh.Faces[k + e], mesh.Faces[k + (e + 1) % 3]);
                var key = (Math.Min(p, q), Math.Max(p, q));
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
        Assert.All(edges.Values, c => Assert.Equal(2, c));
        Assert.All(mesh.Vertices, v => Assert.True(Math.Sqrt(v.X * v.X + v.Z * v.Z) <= 10 + 1e-6));
    }

    [Fact]
    public void Most_but_not_all_of_a_turn_gives_a_hint_to_stretch_it()
    {
        // As in the example of issue 54: the drawing is the whole surface, but shorter than a turn of the stock.
        var (doc, op) = Setup();
        doc.ActivePart.Rotary.Wrap = true;
        doc.ActivePart.Rotary.Diameter = 19; // 54 long (with the tool) of 59.7: about 325°
        var toolpaths = new Dictionary<MachineOp, Toolpath> { [op] = ToolpathGenerator.Generate(doc, op) };
        var hint = Assert.Single(GCodePoster.Post(doc, toolpaths, new PostProcessorDefinition()).Warnings);
        Assert.Contains("326°", hint);
        // A part of the cylinder (diameter 30: about 206°) is meant so.
        doc.ActivePart.Rotary.Diameter = 30;
        Assert.Empty(GCodePoster.Post(doc, toolpaths, new PostProcessorDefinition()).Warnings);
        // Stretched onto the angles: no hint.
        doc.ActivePart.Rotary.Diameter = 19;
        doc.ActivePart.Rotary.Mapping = WrapMapping.Range;
        Assert.Empty(GCodePoster.Post(doc, toolpaths, new PostProcessorDefinition()).Warnings);
    }

    [Fact]
    public void Wrapping_without_a_diameter_says_so()
    {
        var (doc, op) = Setup();
        op.StockSurface.Set(0);
        doc.ActivePart.Rotary.Wrap = true;
        doc.ActivePart.Rotary.AxisZ = 0;
        var toolpaths = new Dictionary<MachineOp, Toolpath> { [op] = ToolpathGenerator.Generate(doc, op) };
        var result = GCodePoster.Post(doc, toolpaths, new PostProcessorDefinition());
        Assert.Contains(result.Warnings, w => w.Contains("wrap diameter"));
    }
}
