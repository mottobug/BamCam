using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using Boxes;

namespace BamCam.Tests;

/// <summary>The boxes plugin: panels with finger joints, dividers, dogbones and the machining of them.</summary>
public class BoxesPluginTests
{
    private static double Material(List<BoxPanel> panels) => panels.Sum(p => p.Outline.Sum(o => Math.Abs(o.SignedArea())));

    [Theory]
    [InlineData(BoxKind.Closed)]
    [InlineData(BoxKind.Open)]
    [InlineData(BoxKind.Frame)]
    public void The_fingers_fill_every_edge_and_corner_exactly_once(BoxKind kind)
    {
        // Without clearance, overlength and dogbones the panels make up the walls of the box exactly: their area times
        // the thickness is the volume of the box minus its inside.
        var spec = new BoxSpec { Width = 120, Depth = 80, Height = 50, Thickness = 6, FingerWidth = 12, Kind = kind, Clearance = 0, Dogbones = false };
        var notes = new List<string>();
        var panels = BoxGeometry.Build(spec, notes);
        Assert.Empty(notes);
        Assert.Equal(kind switch { BoxKind.Closed => 6, BoxKind.Open => 5, _ => 4 }, panels.Count);
        Assert.All(panels, p => Assert.Single(p.Outline));
        var lids = kind switch { BoxKind.Closed => 2, BoxKind.Open => 1, _ => 0 };
        var volume = 120.0 * 80 * 50 - 108.0 * 68 * (50 - 6 * lids);
        Assert.Equal(volume, Material(panels) * 6, 3);
    }

    [Fact]
    public void Inside_sizes_add_the_thickness()
    {
        var spec = new BoxSpec { Width = 100, Depth = 60, Height = 40, Thickness = 5, Measure = BoxMeasure.Inside, Kind = BoxKind.Closed, Dogbones = false, Clearance = 0 };
        var panels = BoxGeometry.Build(spec, []);
        var bottom = panels.Single(p => p.Name == "Bottom").Outline.Single().Bounds();
        Assert.Equal(110, bottom.Width, 6);
        Assert.Equal(70, bottom.Height, 6);
        Assert.Equal(110.0 * 70 * 50 - 100.0 * 60 * 40, Material(panels) * 5, 3);
    }

    [Fact]
    public void Clearance_makes_every_finger_narrower()
    {
        var tight = new BoxSpec { Width = 120, Depth = 80, Height = 50, Thickness = 6, FingerWidth = 12, Kind = BoxKind.Closed, Clearance = 0, Dogbones = false };
        var loose = tight with { Clearance = 0.2 };
        Assert.True(Material(BoxGeometry.Build(loose, [])) < Material(BoxGeometry.Build(tight, [])) - 1);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(12)]
    public void Polygon_boxes_have_a_wall_per_side_and_a_bottom(int sides)
    {
        var spec = new BoxSpec { Sides = sides, Radius = 60, Height = 40, Thickness = 5, FingerWidth = 10, Kind = BoxKind.Closed };
        var notes = new List<string>();
        var panels = BoxGeometry.Build(spec, notes);
        Assert.Empty(notes);
        Assert.Equal(sides + 2, panels.Count);
        Assert.All(panels, p => Assert.True(p.Outline.Count >= 1 && p.Outline.All(o => o.Closed && Math.Abs(o.SignedArea()) > 1)));
        // The bottom is the polygon of the radius, within the fingers.
        var bottom = panels.Single(p => p.Name == "Bottom").Outline.Single().Bounds();
        Assert.True(bottom.Width <= 120 + 1e-6 && bottom.Width > 60);
    }

    [Fact]
    public void Dividers_have_tabs_through_slots_in_the_walls_and_the_bottom()
    {
        var spec = new BoxSpec { Width = 120, Depth = 80, Height = 50, Thickness = 6, Kind = BoxKind.Open, DividersX = 1, DividersY = 2, Dogbones = false, Clearance = 0 };
        var panels = BoxGeometry.Build(spec, []);
        Assert.Equal(5 + 3, panels.Count);
        // Height 50 - bottom 6 = 44: 3 parts, the middle one a tab. Front and back: a slot per Y divider; left and
        // right: one per X divider.
        Assert.Equal(2, panels.Single(p => p.Name == "Wall 1").Pockets.Count);
        Assert.Single(panels.Single(p => p.Name == "Wall 2").Pockets);
        Assert.Equal(2, panels.Single(p => p.Name == "Wall 3").Pockets.Count);
        Assert.Single(panels.Single(p => p.Name == "Wall 4").Pockets);
        Assert.NotEmpty(panels.Single(p => p.Name == "Bottom").Pockets);
        // A divider across X: the inside width plus a tab through each wall.
        var divider = panels.Single(p => p.Name == "Divider X1").Outline.Single().Bounds();
        Assert.Equal(108 + 12, divider.Width, 6);
        Assert.Equal(44 + 6, divider.Height, 6);
        // A slot in a wall is as wide as the material and as long as a tab, with full material above and below it, so
        // that the wall stays whole.
        var wall = panels.Single(p => p.Name == "Wall 2");
        var slot = wall.Pockets.Single().Bounds();
        var outline = wall.Outline.Single().Bounds();
        Assert.Equal(6, slot.Width, 6);
        Assert.Equal(44.0 / 3, slot.Height, 6);
        Assert.True(slot.Min.Y > outline.Min.Y + 6 + 1 && slot.Max.Y < outline.Max.Y - 1);
        // Every slot lies inside its panel, none touches another.
        foreach (var panel in panels.Where(p => p.Pockets.Count > 0))
        {
            var box = panel.Outline.Single().Bounds();
            Assert.All(panel.Pockets, p => Assert.True(box.ContainsXY(p.Bounds())));
            Assert.Equal(panel.Pockets.Count, Polygons.Union(panel.Pockets).Count);
        }
    }

    [Fact]
    public void Dogbones_cut_round_the_inside_corners()
    {
        var spec = new BoxSpec { Width = 120, Depth = 80, Height = 50, Thickness = 6, Kind = BoxKind.Open, Dogbones = false };
        var plain = Material(BoxGeometry.Build(spec, []));
        var withDogbones = Material(BoxGeometry.Build(spec with { Dogbones = true, DogboneDiameter = 3 }, []));
        Assert.True(withDogbones < plain - 1);
    }

    [Fact]
    public void The_box_object_and_its_operations_make_toolpaths()
    {
        ParametricEntities.Register("bamcam.box", () => new BoxEntity());
        var doc = CadDocument.CreateNew();
        var panels = doc.AddEntity(new BoxEntity { DividersX = 1, Part = BoxPart.Panels });
        var pockets = doc.AddEntity(new BoxEntity { DividersX = 1, Part = BoxPart.Pockets });
        Assert.True(panels.ToPaths().Count() >= 6);
        Assert.Equal(2 + 3, pockets.ToPaths().Count());
        var ops = BoxesPlugin.Machining("Box 1", (BoxEntity)panels, (BoxEntity)pockets, new NewBoxValues { DividersX = 1, ToolDiameter = 3 }, german: false);
        Assert.Equal(2, ops.Count);
        Assert.All(ops, op => Assert.True(((ProfileOp)op).CornerOvercut.Value));
        foreach (var op in ops) doc.ActivePart.Operations.Add(op);
        var toolpaths = ops.Select(op => ToolpathGenerator.Generate(doc, op)).ToList();
        foreach (var tp in toolpaths)
        {
            Assert.Empty(tp.Warnings);
            Assert.True(tp.Moves.Count > 10);
        }
        // Corner Overcut: the tool reaches every inside corner of the panels (its centre one radius from the corner).
        var centres = toolpaths[1].Moves.Where(m => m.IsMotion).Select(m => m.To.XY).ToList();
        var corners = 0;
        foreach (var outline in panels.ToPaths())
        {
            var p = BamCam.Core.Geometry.Polygons.EnsureOrientation(outline, ccw: true);
            var pts = p.Vertices.Select(v => v.XY).ToList();
            for (var i = 0; i < pts.Count; i++)
            {
                var u = (pts[i] - pts[(i - 1 + pts.Count) % pts.Count]).Normalized();
                var v = (pts[(i + 1) % pts.Count] - pts[i]).Normalized();
                if (u.X * v.Y - u.Y * v.X > -0.5) continue;
                Assert.InRange(centres.Min(c => Point2.Distance(c, pts[i])), 0, 1.5 + 0.01);
                corners++;
            }
        }
        Assert.True(corners > 40);
        Assert.Equal("", ((BoxEntity)panels).Note);
    }
}
