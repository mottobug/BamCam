using BamCam.Core.Cam;

namespace BamCam.Tests;

/// <summary>The ISO designation of a turning holder sets insert shape and approach angle.</summary>
public class ToolHolderTests
{
    [Theory]
    [InlineData("SDJCR", InsertShape.D55, 93, 'R')]
    [InlineData("svjbl 2020K16", InsertShape.V35, 93, 'L')]
    [InlineData("PCLNR 2525M12", InsertShape.C80, 95, 'R')]
    [InlineData("SVHBR", InsertShape.V35, 107.5, 'R')]
    [InlineData("SSSCR", InsertShape.S90, 45, 'R')]
    [InlineData("PWLNR", InsertShape.W80, 95, 'R')]
    [InlineData("SVVBN", InsertShape.V35, 72.5, 'N')]
    public void A_designation_gives_shape_angle_and_hand(string code, InsertShape shape, double approach, char hand)
    {
        var r = Assert.NotNull(ToolHolder.Read(code));
        Assert.Equal(shape, r.Shape);
        Assert.Equal(approach, r.Approach);
        Assert.Equal(hand, r.Hand);
    }

    [Fact]
    public void Each_kind_of_tool_shows_only_its_values()
    {
        var mill = new ToolDefinition { ToolProfile = ToolProfile.EndMill };
        Assert.True(mill.Shows(nameof(ToolDefinition.Flutes)));
        Assert.False(mill.Shows(nameof(ToolDefinition.ApproachAngle)));
        Assert.False(mill.Shows(nameof(ToolDefinition.VeeAngle)));
        Assert.True(new ToolDefinition { ToolProfile = ToolProfile.VCutter }.Shows(nameof(ToolDefinition.VeeAngle)));

        var turning = new ToolDefinition { ToolProfile = ToolProfile.Lathe, LatheToolType = LatheToolType.Turning };
        Assert.False(turning.Shows(nameof(ToolDefinition.Flutes)));
        Assert.False(turning.Shows(nameof(ToolDefinition.HelixAngle)));
        Assert.True(turning.Shows(nameof(ToolDefinition.Holder)));
        Assert.True(turning.Shows(nameof(ToolDefinition.ApproachAngle)));
        Assert.False(turning.Shows(nameof(ToolDefinition.CornerRadius)));
        Assert.True(turning.Shows(nameof(ToolDefinition.Diameter)));

        var grooving = new ToolDefinition { ToolProfile = ToolProfile.Lathe, LatheToolType = LatheToolType.Grooving };
        Assert.True(grooving.Shows(nameof(ToolDefinition.CornerRadius)));
        Assert.False(grooving.Shows(nameof(ToolDefinition.InsertShape)));
        var drill = new ToolDefinition { ToolProfile = ToolProfile.Lathe, LatheToolType = LatheToolType.Drilling };
        Assert.False(drill.Shows(nameof(ToolDefinition.TipOrientation)));
        Assert.True(drill.Shows(nameof(ToolDefinition.LatheSide)));
    }

    [Fact]
    public void Applied_it_sets_the_tool_and_unknown_letters_change_nothing()
    {
        var tool = new ToolDefinition { Holder = "SDJCR" };
        Assert.True(ToolHolder.Apply(tool));
        Assert.Equal(InsertShape.D55, tool.InsertShape);
        Assert.Equal(93, tool.ApproachAngle);
        Assert.Equal(LatheToolType.Turning, tool.LatheToolType);
        Assert.Equal(ToolProfile.Lathe, tool.ToolProfile);

        // Too short, or letters that mean nothing: the values stay.
        tool.ApproachAngle = 91;
        tool.Holder = "SD";
        Assert.False(ToolHolder.Apply(tool));
        tool.Holder = "XZZ";
        Assert.False(ToolHolder.Apply(tool));
        Assert.Equal(91, tool.ApproachAngle);
        Assert.Equal(InsertShape.D55, tool.InsertShape);
    }
}
