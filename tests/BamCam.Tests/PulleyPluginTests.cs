using BamCam.Core.Geometry;
using TimingPulley;

namespace BamCam.Tests;

/// <summary>The timing pulley: diameters from pitch and pitch line differential, and a closed outline of equal grooves.</summary>
public class PulleyPluginTests
{
    private static PulleyGeometry Geometry(BeltProfile profile, int teeth)
    {
        var p = PulleyProfile.For(profile);
        return new PulleyGeometry(teeth, p.Pitch, p.LineDifferential, 0, p.Depth, p.BottomWidth, p.FlankAngle, p.RootRadius, p.TipRadius);
    }

    public static TheoryData<BeltProfile, int> AllProfiles()
    {
        var data = new TheoryData<BeltProfile, int>();
        foreach (var profile in Enum.GetValues<BeltProfile>())
        foreach (var teeth in new[] { 12, 20, 60 })
            data.Add(profile, teeth);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllProfiles))]
    public void Every_profile_gives_a_closed_outline_of_equal_grooves(BeltProfile profile, int teeth)
    {
        var p = PulleyProfile.For(profile);
        var g = Geometry(profile, teeth);
        Assert.True(g.HasGrooves, g.Note);
        Assert.True(g.Note == "" || g.Note.StartsWith("Tip radius reduced"), g.Note);

        var path = g.Outline();
        Assert.True(path.Closed);
        Assert.True(path.SignedArea() > 0);
        var points = path.Flatten(0.0005);
        var outside = teeth * p.Pitch / Math.PI / 2 - p.LineDifferential;
        Assert.Equal(outside, points.Max(q => q.Length), 4);
        Assert.Equal(outside - p.Depth, points.Min(q => q.Length), 4);

        // Turned by one tooth it is the same outline; it does not cross itself.
        var turned = path.Transformed(Matrix4.RotationZ(2 * Math.PI / teeth));
        Assert.True(Polygons.Xor([path], [turned]).Sum(q => Math.Abs(q.SignedArea())) < 1e-4);
        var area = Math.Abs(path.SignedArea());
        Assert.True(Math.Abs(Polygons.Union([path]).Sum(q => q.SignedArea()) - area) < 2e-3 * area);
    }

    [Fact]
    public void An_MXL_groove_is_as_wide_as_the_belt_tooth_at_the_outside_circle()
    {
        // Without roundings: the flanks reach the outside circle 1.14 apart, the base of the MXL belt tooth.
        var p = PulleyProfile.For(BeltProfile.MXL);
        var g = new PulleyGeometry(40, p.Pitch, p.LineDifferential, 0, p.Depth, p.BottomWidth, p.FlankAngle, 0, 0);
        var path = g.Outline();
        var top = path.Vertices.Select(v => v.Point.XY).Where(q => Math.Abs(q.Length - g.OutsideRadius) < 1e-9 && q.X > 0 && Math.Abs(q.Y) < 0.8).ToList();
        Assert.Equal(2, top.Count);
        Assert.Equal(1.14, Point2.Distance(top[0], top[1]), 0.02);
    }

    [Fact]
    public void A_round_bottom_touches_the_root_circle_in_the_middle()
    {
        var g = Geometry(BeltProfile.HTD_5M, 20);
        var deepest = g.Outline().Flatten(0.0001).MinBy(q => q.Length);
        Assert.Equal(g.RootRadius, deepest.Length, 5);
        Assert.Equal(3.44, g.LargestToolDiameter, 9);
    }

    [Fact]
    public void Grooves_wider_than_the_pitch_leave_only_the_circle_with_a_note()
    {
        var g = new PulleyGeometry(20, 2, 0.254, 0, 0.76, 3, 30, 0.2, 0.1);
        Assert.False(g.HasGrooves);
        Assert.NotEqual("", g.Note);
        Assert.Equal(2, g.Outline().Count);
    }

    [Fact]
    public void Choosing_a_profile_sets_its_values_and_a_drawing_keeps_changed_ones()
    {
        var pulley = new PulleyEntity { Profile = BeltProfile.S3M, Teeth = 30 };
        Assert.Equal(3, pulley.Pitch);
        Assert.Equal(PulleyProfile.For(BeltProfile.S3M).Source, pulley.Source);
        pulley.Depth = 1.3;
        Assert.Equal("Changed from the values of the profile.", pulley.Source);

        var copy = new PulleyEntity();
        copy.LoadParameters(pulley.SaveParameters());
        Assert.Equal(BeltProfile.S3M, copy.Profile);
        Assert.Equal(1.3, copy.Depth);
        Assert.Equal(30, copy.Teeth);
        Assert.Equal(pulley.OutsideDiameter, copy.OutsideDiameter, 9);
    }

    [Fact]
    public void A_20_tooth_GT2_pulley_has_the_usual_diameters()
    {
        var pulley = new PulleyEntity();
        Assert.Equal(BeltProfile.GT2_2mm, pulley.Profile);
        Assert.Equal(12.732, pulley.PitchDiameter, 3);
        Assert.Equal(12.224, pulley.OutsideDiameter, 3);
        Assert.Equal(2, pulley.ToPaths().Count());
    }
}
