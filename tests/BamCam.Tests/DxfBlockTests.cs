using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.IO.Dxf;

namespace BamCam.Tests;

/// <summary>Blocks of a DXF file with a base point (reported in the cnc-aus-holz.at forum: circles from Rhino moved aside).</summary>
public class DxfBlockTests
{
    /// <summary>A block with base point (100, 50) and a circle at (105, 55), put in at (x, y).</summary>
    private static Point3 Circle(double x, double y, params string[] insert)
    {
        string[] lines =
        [
            "0", "SECTION", "2", "BLOCKS",
            "0", "BLOCK", "8", "0", "2", "Hole", "70", "0", "10", "100", "20", "50", "30", "0",
            "0", "CIRCLE", "8", "0", "10", "105", "20", "55", "30", "0", "40", "2",
            "0", "ENDBLK", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES",
            "0", "INSERT", "8", "0", "2", "Hole", "10", $"{x}", "20", $"{y}", "30", "0", .. insert,
            "0", "ENDSEC", "0", "EOF",
        ];
        return Assert.IsType<CircleEntity>(new DxfReader().Read(lines).AllEntities().Single()).Center;
    }

    private static void Same(Point3 expected, Point3 actual)
    {
        Assert.Equal(expected.X, actual.X, 1e-9);
        Assert.Equal(expected.Y, actual.Y, 1e-9);
        Assert.Equal(expected.Z, actual.Z, 1e-9);
    }

    [Fact]
    public void The_base_point_goes_to_the_insertion_point()
    {
        Same(new Point3(105, 55, 0), Circle(100, 50));
        Same(new Point3(5, 5, 0), Circle(0, 0));
    }

    [Fact]
    public void Scale_and_rotation_are_about_the_base_point() =>
        Same(new Point3(0, 30, 0), Circle(10, 20, "41", "2", "42", "2", "50", "90"));
}
