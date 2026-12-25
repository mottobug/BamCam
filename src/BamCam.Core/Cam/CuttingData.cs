using System.Text.Json;
using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>
/// Material entry of the speeds and feeds calculator: cutting speed in m/min and the chip load per tooth as a
/// fraction of the tool diameter (fz = <see cref="ChipLoadFactor"/> × D, a common rule for end mills).
/// For turning the cutting speed of a carbide insert in m/min and the roughing feed in mm per turn (0 = not known).
/// </summary>
public sealed record CuttingMaterial(string Name, double CuttingSpeed, double ChipLoadFactor, double TurningSpeed = 0, double TurningFeed = 0)
{
    public override string ToString() => Name;
}

/// <summary>Result of <see cref="CuttingData.Calculate"/>; feeds in drawing units per minute.</summary>
public sealed record CuttingResult(double SpindleSpeed, double CutFeedrate, double PlungeFeedrate, double ChipLoad, double CuttingSpeed);

/// <summary>Starting values for turning: cutting speed in m/min, feeds in drawing units per turn (0 = none of its own).</summary>
public readonly record struct TurningStart(double CuttingSpeed, double Feed, double PlungeFeed);

/// <summary>Result of <see cref="CuttingData.Turning"/>; feeds in drawing units per minute, the cutting speed in m/min.</summary>
public readonly record struct TurningResult(double SpindleSpeed, double CutFeedrate, double PlungeFeedrate, double CuttingSpeed);

/// <summary>Speeds and feeds: spindle speed from the cutting speed, feed from the chip load per tooth.</summary>
public static class CuttingData
{
    /// <summary>Starting values for carbide end mills on hobby and small CNC machines.</summary>
    public static IReadOnlyList<CuttingMaterial> BuiltIn { get; } =
    [
        new("Softwood", 400, 0.020, 300, 0.2),
        new("Hardwood", 300, 0.015, 250, 0.15),
        new("Plywood", 350, 0.016, 250, 0.15),
        new("MDF", 350, 0.018, 250, 0.15),
        new("Foam / Tooling Board", 400, 0.025, 300, 0.3),
        new("Acrylic (PMMA)", 250, 0.012, 200, 0.1),
        new("Plastics (POM, PE, PA)", 300, 0.015, 250, 0.2),
        new("Aluminium", 250, 0.008, 250, 0.2),
        new("Brass", 150, 0.006, 180, 0.15),
        new("Copper", 150, 0.006, 180, 0.15),
        new("Steel", 100, 0.005, 150, 0.2),
        new("Stainless Steel", 60, 0.004, 100, 0.15),
    ];

    /// <summary>
    /// The built-in table, extended (or overridden by name) by a JSON file
    /// <c>[{"Name": "...", "CuttingSpeed": 300, "ChipLoadFactor": 0.01}, ...]</c> when it exists.
    /// </summary>
    public static List<CuttingMaterial> Load(string? userFile)
    {
        var list = BuiltIn.ToList();
        if (userFile == null || !File.Exists(userFile)) return list;
        var own = JsonSerializer.Deserialize<List<CuttingMaterial>>(File.ReadAllText(userFile),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) ?? [];
        foreach (var m in own.Where(m => !string.IsNullOrWhiteSpace(m.Name) && m.CuttingSpeed > 0 && m.ChipLoadFactor > 0))
        {
            var i = list.FindIndex(x => string.Equals(x.Name, m.Name, StringComparison.OrdinalIgnoreCase));
            // A file without turning values keeps the built-in ones.
            if (i >= 0) list[i] = m with
            {
                TurningSpeed = m.TurningSpeed > 0 ? m.TurningSpeed : list[i].TurningSpeed,
                TurningFeed = m.TurningFeed > 0 ? m.TurningFeed : list[i].TurningFeed,
            };
            else list.Add(m);
        }
        return list;
    }

    /// <summary>Millimetres per drawing unit.</summary>
    public static double MillimetresPerUnit(DrawingUnits units) => units switch
    {
        DrawingUnits.Inches => 25.4,
        DrawingUnits.Centimeters => 10,
        DrawingUnits.Meters => 1000,
        DrawingUnits.Thousandths => 0.0254,
        _ => 1,
    };

    /// <summary>High speed steel cuts at about this part of the speed of carbide.</summary>
    public const double HighSpeedSteel = 0.25;

    /// <summary>
    /// Starting values for a turning operation: cutting speed in m/min, and feeds in drawing units per turn from the material
    /// and the tool (<paramref name="toolDiameter"/>: twice the nose radius, the blade width or the drill). Roughing at
    /// most half the nose radius, finishing half of the feed and at most a quarter of it.
    /// </summary>
    public static TurningStart ForTurning(CuttingMaterial material, TurningOp op, double toolDiameter, bool highSpeedSteel, DrawingUnits units)
    {
        var mm = MillimetresPerUnit(units);
        var tool = Math.Max(0, toolDiameter * mm);
        var speed = (material.TurningSpeed > 0 ? material.TurningSpeed : material.CuttingSpeed) * (highSpeedSteel ? HighSpeedSteel : 1);
        var most = material.TurningFeed > 0 ? material.TurningFeed : 0.15;
        double Limited(double feed, double limit) => limit > 0 ? Math.Min(feed, limit) : feed;
        var (feed, plunge) = op switch
        {
            LatheGrooveOp => (Limited(most * 0.4, tool * 0.04), Limited(most * 0.3, tool * 0.03)),
            LatheDrillOp => (Limited(most, tool * 0.015), 0.0),
            LatheThreadOp => (0.0, 0.0),
            _ when op.RoughingFinishing.Value == RoughingFinishing.Finishing => (Limited(most / 2, tool / 8), 0.0),
            _ => (Limited(most, tool / 4), 0.0),
        };
        // Grooves and drills run hotter, threads are too fast to follow otherwise.
        if (op is LatheGrooveOp or LatheDrillOp) speed *= 0.7;
        else if (op is LatheThreadOp) speed *= 0.5;
        var digits = mm > 1 ? 5 : 3;
        return new TurningStart(Math.Round(speed), Math.Round(feed / mm, digits), Math.Round(plunge / mm, digits));
    }

    /// <summary>
    /// Spindle speed for turning at <paramref name="diameter"/> (the workpiece, of a drill its own), at most
    /// <paramref name="maxRpm"/> (0 = no limit), and the feeds per minute there from those per turn.
    /// </summary>
    public static TurningResult Turning(double diameter, double cuttingSpeed, double feed, double plungeFeed, DrawingUnits units, double maxRpm = 0)
    {
        if (diameter <= 0) throw new ArgumentException("The diameter must be greater than 0.");
        var mm = MillimetresPerUnit(units);
        var rpm = cuttingSpeed * 1000 / (Math.PI * diameter * mm);
        if (maxRpm > 0) rpm = Math.Min(rpm, maxRpm);
        rpm = Math.Max(1, Math.Round(rpm));
        return new TurningResult(rpm, Math.Round(feed * rpm, 1), Math.Round((plungeFeed > 0 ? plungeFeed : feed) * rpm, 1), Math.PI * diameter * mm * rpm / 1000);
    }

    /// <summary>
    /// Spindle speed n = vc·1000 / (π·D), limited to <paramref name="minRpm"/> … <paramref name="maxRpm"/>
    /// (0 = no limit); feed = n · flutes · fz; plunge = feed · <paramref name="plungeFactor"/>.
    /// <paramref name="diameter"/>, <paramref name="chipLoad"/> and the resulting feeds are in drawing units.
    /// </summary>
    public static CuttingResult Calculate(double diameter, int flutes, double cuttingSpeed, double chipLoad,
        DrawingUnits units, double minRpm = 0, double maxRpm = 0, double plungeFactor = 0.3)
    {
        if (diameter <= 0) throw new ArgumentException("The tool diameter must be greater than 0.");
        var mm = MillimetresPerUnit(units);
        var rpm = cuttingSpeed * 1000 / (Math.PI * diameter * mm);
        if (maxRpm > 0) rpm = Math.Min(rpm, maxRpm);
        if (minRpm > 0) rpm = Math.Max(rpm, minRpm);
        rpm = Math.Round(rpm);
        var feed = rpm * Math.Max(flutes, 1) * chipLoad;
        return new CuttingResult(rpm, Math.Round(feed, 1), Math.Round(feed * Math.Clamp(plungeFactor, 0, 1), 1), chipLoad,
            Math.PI * diameter * mm * rpm / 1000);
    }
}
