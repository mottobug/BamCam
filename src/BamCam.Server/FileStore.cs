using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;

namespace BamCam.Server;

public sealed record StoredFile(string Name, long Size, DateTime Modified);
public sealed record Listing(IReadOnlyList<string> Folders, IReadOnlyList<StoredFile> Files);

public enum WriteResult { Done, Conflict }

/// <summary>A path that leaves the folder, or that not every system can store.</summary>
public sealed class BadPathException(string message) : Exception(message);

/// <summary>
/// The folder with the drawings: ordinary files, which other programs (a network share, Syncthing) may change as well.
/// Therefore nothing about them is remembered: a file is compared by its content each time.
/// What a file contained before it was overwritten is kept in <c>.bamcam/versions</c>.
/// </summary>
public sealed class FileStore
{
    /// <summary>The folder for what BamCam keeps itself. Names with a leading dot are never listed or opened.</summary>
    private const string OwnFolder = ".bamcam";

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private readonly string _root;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    public FileStore(string root, int versions = 20)
    {
        _root = Path.GetFullPath(root);
        Versions = versions;
        Directory.CreateDirectory(_root);
        // Left by a transfer that broke off.
        if (Directory.Exists(TempFolder)) Directory.Delete(TempFolder, recursive: true);
    }

    /// <summary>Throws when nothing can be stored in the folder: better at the start than at the first drawing.</summary>
    public static void CheckWritable(string root)
    {
        var own = Path.Combine(Path.GetFullPath(root), OwnFolder);
        Directory.CreateDirectory(own);
        var probe = Path.Combine(own, $"check-{Guid.NewGuid():N}");
        File.WriteAllBytes(probe, []);
        File.Delete(probe);
    }

    /// <summary>How many earlier contents of a file are kept.</summary>
    public int Versions { get; }

    private string TempFolder => Path.Combine(_root, OwnFolder, "tmp");

    /// <summary>
    /// The file or folder of a path of the page ("Parts/Plate.cb"; empty: the folder itself). Only plain names that every
    /// system can store, nothing hidden, and no links: those could lead out of the folder.
    /// </summary>
    private string Resolve(string? path, bool folder = false)
    {
        if (string.IsNullOrEmpty(path)) return folder ? _root : throw new BadPathException("No file name.");
        var full = _root;
        foreach (var name in path.Split('/'))
        {
            if (!ValidName(name)) throw new BadPathException($"Not a valid name: '{name}'");
            full = Path.Combine(full, name);
            FileSystemInfo info = Directory.Exists(full) ? new DirectoryInfo(full) : new FileInfo(full);
            if (info.LinkTarget != null) throw new BadPathException($"'{name}' is a link.");
        }
        return full;
    }

    public static bool ValidName(string name) =>
        name.Length is > 0 and <= 200 && name[0] is not ('.' or ' ') && name[^1] is not ('.' or ' ')
        && !name.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c))
        && !Reserved.Contains(name.Split('.')[0].TrimEnd());

    /// <summary>Null when there is no such folder.</summary>
    public Listing? List(string? folder)
    {
        var dir = new DirectoryInfo(Resolve(folder, folder: true));
        if (!dir.Exists) return null;
        var shown = dir.EnumerateFileSystemInfos().Where(i => ValidName(i.Name) && i.LinkTarget == null).ToList();
        return new Listing(
            shown.OfType<DirectoryInfo>().Select(d => d.Name).Order(StringComparer.OrdinalIgnoreCase).ToList(),
            shown.OfType<FileInfo>().Select(f => new StoredFile(f.Name, f.Length, f.LastWriteTimeUtc)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>Content and its tag; null when there is no such file.</summary>
    public async Task<(byte[] Data, string Tag)?> Read(string path, CancellationToken cancel = default)
    {
        var full = Resolve(path);
        var gate = Gate(full);
        await gate.WaitAsync(cancel);
        try
        {
            if (!File.Exists(full)) return null;
            var data = await File.ReadAllBytesAsync(full, cancel);
            return (data, TagOf(SHA256.HashData(data)));
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Writes a file. <paramref name="basis"/> is the tag of the content the new one was made from: when the file has
    /// another one by now, somebody else changed it, and nothing is written. Null: there must be no such file yet;
    /// "*": overwrite whatever is there.
    /// </summary>
    public async Task<(WriteResult Result, string Tag)> Write(string path, Stream content, string? basis, CancellationToken cancel = default)
    {
        var full = Resolve(path);
        if (Directory.Exists(full)) throw new BadPathException("There is a folder of this name.");
        Directory.CreateDirectory(TempFolder);
        var temp = Path.Combine(TempFolder, Guid.NewGuid().ToString("N"));
        try
        {
            // Completely received before the file is touched.
            await using (var file = File.Create(temp)) await content.CopyToAsync(file, cancel);
            var tag = await TagOfFile(temp, cancel);
            var gate = Gate(full);
            await gate.WaitAsync(cancel);
            try
            {
                var existing = File.Exists(full) ? await TagOfFile(full, cancel) : null;
                // The same content again (an answer that got lost): done already.
                if (existing == tag) return (WriteResult.Done, tag);
                if (basis != "*" && basis != existing) return (WriteResult.Conflict, existing ?? "");
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                if (existing != null) KeepVersion(full);
                File.Move(temp, full, overwrite: true);
                return (WriteResult.Done, tag);
            }
            finally { gate.Release(); }
        }
        finally { File.Delete(temp); }
    }

    /// <summary>False when there is a file or folder of this name.</summary>
    public bool CreateFolder(string path)
    {
        var full = Resolve(path);
        if (File.Exists(full) || Directory.Exists(full)) return false;
        Directory.CreateDirectory(full);
        return true;
    }

    private void KeepVersion(string full)
    {
        if (Versions <= 0) return;
        var folder = Path.Combine(_root, OwnFolder, "versions", Path.GetRelativePath(_root, full));
        Directory.CreateDirectory(folder);
        var name = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture) + Path.GetExtension(full);
        File.Copy(full, Path.Combine(folder, name), overwrite: true);
        foreach (var old in new DirectoryInfo(folder).GetFiles().OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(Versions)) old.Delete();
    }

    private SemaphoreSlim Gate(string full) => _locks.GetOrAdd(full, _ => new SemaphoreSlim(1, 1));

    private static string TagOf(byte[] hash) => Convert.ToHexStringLower(hash.AsSpan(0, 16));

    private static async Task<string> TagOfFile(string file, CancellationToken cancel)
    {
        await using var stream = File.OpenRead(file);
        return TagOf(await SHA256.HashDataAsync(stream, cancel));
    }
}
