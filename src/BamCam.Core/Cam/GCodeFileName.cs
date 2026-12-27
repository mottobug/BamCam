namespace BamCam.Core.Cam;

/// <summary>
/// The name suggested for a G-code file ("drawing.part.operation"), and how a remembered file with that name follows when
/// the part or the operation is renamed (issue 67). A name of the user's own choice is left alone.
/// </summary>
public static class GCodeFileName
{
    /// <summary>The suggested file name without extension: the names joined by dots, without characters files cannot have.</summary>
    public static string Stem(params string[] names) => string.Join(".", names.Select(Clean));

    private static string Clean(string name) =>
        string.Concat(name.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '_' : c));

    /// <summary>
    /// The file with the new name in the same folder and with the same extension, when it has the name suggested before;
    /// otherwise the file as it is.
    /// </summary>
    public static string Follow(string file, string oldStem, string newStem)
    {
        var start = file.LastIndexOfAny(['/', '\\']) + 1;
        var name = file[start..];
        if (!name.StartsWith(oldStem, StringComparison.Ordinal)) return file;
        var extension = name[oldStem.Length..];
        return extension.Length == 0 || extension[0] == '.' && extension.LastIndexOf('.') == 0
            ? file[..start] + newStem + extension : file;
    }
}
