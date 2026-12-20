namespace BamCam.Core.Cam;

/// <summary>
/// The ISO 5608 designation of an external turning holder, e.g. SDJCR or PCLNR 2525M12: 1st letter the clamping,
/// 2nd the insert shape, 3rd the holder style (its approach angle κr), 4th the clearance angle of the insert, 5th the
/// hand (R, L or N). BamCam reads the insert shape and the approach angle from it.
/// </summary>
public static class ToolHolder
{
    /// <summary>Insert shape by the 2nd letter.</summary>
    private static readonly Dictionary<char, InsertShape> Shapes = new()
    {
        ['C'] = InsertShape.C80, ['D'] = InsertShape.D55, ['K'] = InsertShape.K55, ['R'] = InsertShape.Round,
        ['S'] = InsertShape.S90, ['T'] = InsertShape.T60, ['V'] = InsertShape.V35, ['W'] = InsertShape.W80,
    };

    /// <summary>Approach angle κr in degrees by the 3rd letter (the holder style).</summary>
    private static readonly Dictionary<char, double> Styles = new()
    {
        ['A'] = 90, ['B'] = 75, ['C'] = 90, ['D'] = 45, ['E'] = 60, ['F'] = 90, ['G'] = 90, ['H'] = 107.5, ['J'] = 93,
        ['K'] = 75, ['L'] = 95, ['M'] = 50, ['N'] = 63, ['P'] = 117.5, ['Q'] = 107.5, ['R'] = 75, ['S'] = 45, ['T'] = 60,
        ['U'] = 93, ['V'] = 72.5, ['W'] = 60, ['Y'] = 85,
    };

    /// <summary>What a designation says: the insert shape and the approach angle (null where the letter is unknown or missing), and the hand.</summary>
    public readonly record struct Reading(InsertShape? Shape, double? Approach, char? Hand, char ShapeLetter, char StyleLetter);

    /// <summary>Reads a designation (its first word, any case); null when it is too short to say anything.</summary>
    public static Reading? Read(string? designation)
    {
        var code = (designation ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToUpperInvariant() ?? "";
        if (code.Length < 3) return null;
        var shape = Shapes.TryGetValue(code[1], out var s) ? s : (InsertShape?)null;
        var approach = Styles.TryGetValue(code[2], out var a) ? a : (double?)null;
        char? hand = code.Length >= 5 && code[4] is 'R' or 'L' or 'N' ? code[4] : null;
        return new Reading(shape, approach, hand, code[1], code[2]);
    }

    /// <summary>
    /// Sets the insert shape and the approach angle of a tool from its <see cref="ToolDefinition.Holder"/>; false when the
    /// designation gives neither.
    /// </summary>
    public static bool Apply(ToolDefinition tool)
    {
        if (Read(tool.Holder) is not { } r || r.Shape == null && r.Approach == null) return false;
        if (r.Shape is { } shape) tool.InsertShape = shape;
        if (r.Approach is { } approach) tool.ApproachAngle = approach;
        if (tool.LatheToolType == LatheToolType.None) tool.LatheToolType = LatheToolType.Turning;
        if (tool.ToolProfile is ToolProfile.Unspecified or ToolProfile.EndMill) tool.ToolProfile = ToolProfile.Lathe;
        return true;
    }
}
