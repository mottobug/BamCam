using System.Xml.Linq;
using BamCam.Core.Cam;
using BamCam.Core.Model;

namespace BamCam.IO.Cb;

/// <summary>
/// Editing CAM styles from the drawing: an operation's settings into a style, a style renamed together with what refers
/// to it, the tool of a chosen style (wished for in the cnc-aus-holz.at forum).
/// </summary>
public static class StyleEditing
{
    /// <summary>
    /// Takes the settings of an operation into a style, so that an operation using the style works as this one does.
    /// Typed and automatic values go in as they are; values the operation has inherited (from another style, its part or
    /// the tool library) only where the style would not inherit the same. What belongs to the objects of the operation
    /// (start points, a clip area, a file) stays out. Values the style has for other kinds of operations stay.
    /// </summary>
    public static void TakeOperation(CamStyleLibrary lib, CamStyle style, MachineOp op)
    {
        var inherited = (MachineOp)Activator.CreateInstance(op.GetType())!;
        LibraryFiles.LoadInherited(lib, style, inherited);
        // The tool goes in as a whole: with its diameter and profile it is the same tool on a computer without the library.
        var withTool = op.ToolNumber.Value > 0;
        foreach (var (name, param, _) in op.Parameters())
        {
            if (BelongsToObjects(op, name, param)) continue;
            if (param.State != ParamState.Default)
            {
                style.Values[name] = CbParams.Write(name, param);
                continue;
            }
            var value = param.CloneParam();
            value.State = ParamState.Value;
            var toolValue = withTool && name switch
            {
                "ToolNumber" => true,
                "ToolDiameter" => op.ToolDiameter.Value > 0,
                "ToolProfile" => op.ToolProfile.Value != ToolProfile.Unspecified,
                _ => false,
            };
            // The nose radius or blade width of a lathe tool comes with the tool.
            if (op is TurningOp && (name is "ToolDiameter" or "ToolProfile"))
            {
                style.Values.Remove(name);
                continue;
            }
            var other = inherited.FindParameter(name)!.CloneParam();
            other.State = ParamState.Value;
            if (toolValue || !XNode.DeepEquals(CbParams.Write(name, value), CbParams.Write(name, other)))
                style.Values[name] = CbParams.Write(name, value);
            else
                style.Values.Remove(name);
        }
    }

    private static bool BelongsToObjects(MachineOp op, string name, ICamParam param) =>
        param.ValueType == typeof(OptionalPoint)
        || name is nameof(PlasmaOp.ShapeStarts) or "ClipAreaMin" or "ClipAreaMax" or "SourceFile" or "RestFromOperation"
        || op is TurningOp && name == nameof(MachineOp.WorkPlane); // set by the operation itself

    /// <summary>
    /// Renames a style: the styles inheriting from it and the operations, parts and machining options of the drawing that
    /// use it follow. False when the name is empty or taken.
    /// </summary>
    public static bool Rename(CadDocument? doc, CamStyleLibrary lib, CamStyle style, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || style.Name.Length == 0
            || lib.Styles.Any(s => s != style && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return false;
        var old = style.Name;
        if (name == old) return true;
        foreach (var child in lib.Styles.Where(s => s.ParentStyle.Equals(old, StringComparison.OrdinalIgnoreCase))) child.ParentStyle = name;
        style.Name = name;
        if (doc != null) FollowRename(doc, lib, old, name);
        return true;
    }

    /// <summary>
    /// The operations, parts and machining options of a drawing that used a style of <paramref name="lib"/> by its old
    /// name use the new one. Those meaning a style of the same name in another library keep it.
    /// </summary>
    public static void FollowRename(CadDocument doc, CamStyleLibrary lib, string old, string name)
    {
        bool Means(string? used, Part? part)
        {
            if (string.IsNullOrEmpty(used) || !used.Equals(old, StringComparison.OrdinalIgnoreCase)) return false;
            var chosen = CamLibraries.FindStyleLibrary(doc, part);
            if (chosen == lib) return true;
            // Not in the library that goes with the drawing: it was found in this one, unless another has it still.
            return CamLibraries.StyleLibraries.All(l => l == lib || l.Find(old) == null);
        }
        if (Means(doc.Machining.Style, null)) doc.Machining.Style = name;
        foreach (var part in doc.Parts)
        {
            if (Means(part.Style, part)) part.Style = name;
            foreach (var op in part.Operations.Where(o => Means(o.Style, part))) op.Style = name;
        }
    }

    /// <summary>Whether a tool number typed in the operation differs from the one its style sets.</summary>
    public static bool StyleToolDiffers(CadDocument doc, MachineOp op) =>
        op.ToolNumber is { State: ParamState.Value, Value: > 0 } && LibraryFiles.StyleToolNumber(doc, op) is > 0 and var number
        && number != op.ToolNumber.Value;

    /// <summary>
    /// A style was chosen for the operation: its tool is meant, so a tool number, diameter and profile typed in before go
    /// back to Default. A style without a tool changes nothing. True when the operation has another tool now.
    /// </summary>
    public static bool TakeStyleTool(CadDocument doc, MachineOp op)
    {
        if (LibraryFiles.StyleToolNumber(doc, op) <= 0
            && (LibraryFiles.StyleToolDiameter(doc, op) <= 0 || op.ToolNumber is { State: ParamState.Value, Value: > 0 })) return false;
        var before = (op.ToolNumber.Value, op.ToolDiameter.Value, op.ToolProfile.Value);
        op.ToolNumber.State = op.ToolDiameter.State = op.ToolProfile.State = ParamState.Default;
        LibraryFiles.ApplyStyle(doc, op);
        return before != (op.ToolNumber.Value, op.ToolDiameter.Value, op.ToolProfile.Value);
    }
}
