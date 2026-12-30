using BamCam.App.Views;
using BamCam.Core.Model;

namespace BamCam.Tests;

/// <summary>Which scripts an edit in the properties allows to run.</summary>
public class ScriptApprovalTests
{
    [Fact]
    public void Editing_another_property_does_not_allow_a_script()
    {
        var one = new ScriptEntity { Script = "// refused 1" };
        var two = new ScriptEntity { Script = "// refused 2" };
        Entity[] edited = [one, two, new CircleEntity()];
        var before = MainWindow.ScriptTexts(edited);

        one.Tag = "a note";
        two.Layer = new Layer("Other");

        Assert.Empty(MainWindow.TypedScripts(edited, before));
    }

    [Fact]
    public void Only_the_script_that_was_typed_is_allowed()
    {
        var typed = new ScriptEntity { Script = "// old" };
        var other = new ScriptEntity { Script = "// refused" };
        Entity[] edited = [typed, other];
        var before = MainWindow.ScriptTexts(edited);

        typed.Script = "// new";

        Assert.Equal(["// new"], MainWindow.TypedScripts(edited, before));
    }

    [Fact]
    public void Without_the_text_from_before_nothing_is_allowed() =>
        Assert.Empty(MainWindow.TypedScripts([new ScriptEntity { Script = "// unknown" }], new Dictionary<ScriptEntity, string>()));
}
