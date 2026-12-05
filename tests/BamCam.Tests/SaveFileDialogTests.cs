using BamCam.App.Views;

namespace BamCam.Tests;

/// <summary>The save dialog for plugins (ICommandContext.AskSaveFile).</summary>
public class SaveFileDialogTests
{
    [Theory]
    [InlineData(new[] { "*.txt" }, "txt")]
    [InlineData(new[] { "*.nc", "*.tap" }, "nc")]
    [InlineData(new[] { "*", "*.dxf" }, "dxf")]
    [InlineData(new[] { "*.*" }, null)]
    [InlineData(new string[0], null)]
    public void The_extension_added_to_a_name_without_one_comes_from_the_first_pattern_with_one(string[] patterns, string? expected)
    {
        Assert.Equal(expected, Dialogs.ExtensionOf(patterns));
    }
}
