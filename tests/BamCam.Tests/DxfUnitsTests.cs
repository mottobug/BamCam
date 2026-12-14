using BamCam.Core.Model;
using BamCam.IO.Dxf;

namespace BamCam.Tests;

/// <summary>The units a DXF file gives in its header ($INSUNITS), reported in issue 58 (a drawing in inches read as mm).</summary>
public class DxfUnitsTests
{
    /// <summary>A DXF with a line from (0, 0) to (2, 1) and, when given, $INSUNITS.</summary>
    private static string[] Dxf(int? insUnits)
    {
        var lines = new List<string> { "0", "SECTION", "2", "HEADER" };
        if (insUnits is { } u) lines.AddRange(["9", "$INSUNITS", "70", u.ToString()]);
        lines.AddRange(["0", "ENDSEC", "0", "SECTION", "2", "ENTITIES",
            "0", "LINE", "8", "0", "10", "0", "20", "0", "30", "0", "11", "2", "21", "1", "31", "0",
            "0", "ENDSEC", "0", "EOF"]);
        return [.. lines];
    }

    private static (DrawingUnits Units, bool FromFile, double Width, double Height) Read(int? insUnits)
    {
        var reader = new DxfReader();
        var doc = reader.Read(Dxf(insUnits));
        var box = doc.AllEntities().Single().Bounds();
        return (doc.Units, reader.UnitsFromFile, Math.Round(box.Width, 9), Math.Round(box.Height, 9));
    }

    [Fact]
    public void Inches_and_millimetres_are_taken_as_they_are()
    {
        Assert.Equal((DrawingUnits.Inches, true, 2.0, 1.0), Read(1));
        Assert.Equal((DrawingUnits.Millimeters, true, 2.0, 1.0), Read(4));
    }

    [Fact]
    public void Other_units_are_scaled_into_inches_or_millimetres()
    {
        Assert.Equal((DrawingUnits.Inches, true, 24.0, 12.0), Read(2));          // feet
        Assert.Equal((DrawingUnits.Millimeters, true, 20.0, 10.0), Read(5));     // centimetres
        Assert.Equal((DrawingUnits.Millimeters, true, 2000.0, 1000.0), Read(6)); // metres
    }

    [Fact]
    public void Without_units_the_numbers_stay_and_the_file_gives_none()
    {
        Assert.False(Read(null).FromFile);
        Assert.False(Read(0).FromFile);
        Assert.Equal((2.0, 1.0), (Read(null).Width, Read(null).Height));
    }
}
