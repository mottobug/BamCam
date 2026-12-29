using BamCam.App.Views;

namespace BamCam.Tests;

/// <summary>Captions of the recorded tutorials as they are spoken.</summary>
public class DemoSpeechTests
{
    [Theory]
    [InlineData("Bis 6 mm tief, je Durchgang 2 mm", "de", "Bis 6 Millimeter tief, je Durchgang 2 Millimeter")]
    [InlineData("In the properties: a tool diameter of 6 mm", "en", "In the properties: a tool diameter of 6 millimeters")]
    [InlineData("in Zustellungen von 0,5 mm", "de", "in Zustellungen von 0,5 Millimeter")]
    [InlineData("Ein Maß kann ein anderes über seinen Namen nutzen: d1 / 4", "de", "Ein Maß kann ein anderes über seinen Namen nutzen: d 1 geteilt durch 4")]
    [InlineData("A dimension can use another by its name: d1 / 4", "en", "A dimension can use another by its name: d 1 divided by 4")]
    [InlineData("Das Gewinde M16x2: Steigung 2 mm", "de", "Das Gewinde M 16 mal 2: Steigung 2 Millimeter")]
    [InlineData("The thread M16x2", "en", "The thread M 16 by 2")]
    [InlineData("Abstand Mittelpunkt – linke Kante", "de", "Abstand Mittelpunkt , linke Kante")]
    [InlineData("Then \"Equal\", then both circles", "en", "Then Equal, then both circles")]
    [InlineData("Width * 2 + Edge", "en", "Width times 2 plus Edge")]
    [InlineData("Das mitgelieferte Plugin Boxes, wie alle Plugins", "de", "Das mitgelieferte Plaggin Boxes, wie alle Plaggins")]
    [InlineData("The boxes plugin", "en", "The boxes plugin")]
    public void Units_and_formulas_are_written_out(string caption, string language, string spoken) =>
        Assert.Equal(spoken, MainWindow.SpokenText(caption, language));

    /// <summary>The same names as docs/tutorials/speech/speak.py gives them.</summary>
    [Fact]
    public void A_sound_file_is_named_after_the_text_it_speaks()
    {
        Assert.Equal("81b82d6446490963.opus", MainWindow.SpeechFile("Eine Kante bekommt ihre Länge."));
        Assert.Equal(MainWindow.SpeechFile("Eine Kante bekommt ihre Länge."), MainWindow.SpeechFile(" Eine Kante bekommt ihre Länge. "));
        Assert.NotEqual(MainWindow.SpeechFile("Eine Kante bekommt ihre Länge."), MainWindow.SpeechFile("Eine Kante bekommt ihre Länge!"));
    }
}
