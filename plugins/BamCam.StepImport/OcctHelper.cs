using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;

namespace BamCam.StepImport;

/// <summary>
/// The helper program bamcam-occt in the folder "occt" next to the plugin. Before it runs, every file of that folder is
/// compared with the SHA-256 the build put into the plugin: BamCam approves only the plugin DLL, so a changed helper
/// must not run in its name.
/// </summary>
internal static class OcctHelper
{
    /// <summary>For development and tests only: a helper elsewhere, run without the check.</summary>
    public const string OverrideVariable = "BAMCAM_OCCT";

    public static string Locate(bool german)
    {
        if (Environment.GetEnvironmentVariable(OverrideVariable) is { Length: > 0 } custom && File.Exists(custom)) return custom;
        var folder = Path.Combine(Path.GetDirectoryName(typeof(OcctHelper).Assembly.Location) ?? "", "occt");
        var helper = Path.Combine(folder, OperatingSystem.IsWindows() ? "bamcam-occt.exe" : "bamcam-occt");
        if (!File.Exists(helper))
            throw new InvalidOperationException(german
                ? "Das Hilfsprogramm für STEP/IGES fehlt. Bitte das Plugin-ZIP für dieses System installieren (win-x64, linux-x64, linux-arm64, osx-x64 oder osx-arm64)."
                : "The helper program for STEP/IGES is missing. Please install the plugin ZIP for this system (win-x64, linux-x64, linux-arm64, osx-x64 or osx-arm64).");
        Verify(folder, german);
        if (!OperatingSystem.IsWindows())
        {
            // A ZIP may lose the executable flag on the way.
            var mode = File.GetUnixFileMode(helper);
            const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            if ((mode & UnixFileMode.UserExecute) == 0) File.SetUnixFileMode(helper, mode | execute);
        }
        return helper;
    }

    /// <summary>The files of the helper as the build listed them: "&lt;sha256&gt;  &lt;path below occt&gt;" per line.</summary>
    internal static IReadOnlyList<(string Hash, string File)> Manifest()
    {
        using var stream = typeof(OcctHelper).Assembly.GetManifestResourceStream("occt-files.sha256");
        if (stream == null) return [];
        using var reader = new StreamReader(stream);
        var result = new List<(string, string)>();
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split("  ", 2);
            if (parts.Length == 2 && parts[0].Length == 64) result.Add((parts[0].Trim(), parts[1].Trim()));
        }
        return result;
    }

    private static void Verify(string folder, bool german)
    {
        var manifest = Manifest();
        string? problem = null;
        if (manifest.Count == 0) problem = german ? "keine Prüfsummen im Plugin" : "no checksums in the plugin";
        foreach (var (hash, file) in manifest)
        {
            var path = Path.GetFullPath(Path.Combine(folder, file));
            if (!path.StartsWith(Path.GetFullPath(folder), StringComparison.Ordinal) || !File.Exists(path))
            {
                problem = file;
                break;
            }
            using var stream = File.OpenRead(path);
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(stream)), hash, StringComparison.OrdinalIgnoreCase))
            {
                problem = file;
                break;
            }
        }
        if (problem != null)
            throw new InvalidOperationException(german
                ? $"Das Hilfsprogramm für STEP/IGES ist nicht das, das zum Plugin gehört ({problem}); es wird nicht gestartet. Bitte das Plugin neu installieren."
                : $"The helper program for STEP/IGES is not the one that belongs to the plugin ({problem}); it is not started. Please install the plugin again.");
    }

    /// <summary>Runs the helper and returns what it wrote; its error text as an exception when it fails.</summary>
    public static string Run(string helper, IEnumerable<string> arguments, bool german)
    {
        var start = new ProcessStartInfo(helper)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(helper) ?? "",
        };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("bamcam-occt");
        // Both streams at once, or a full one would stop the helper.
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            var text = error.Result.Trim();
            throw new InvalidOperationException((german ? "STEP/IGES: " : "STEP/IGES: ") +
                (text.Length > 0 ? text : (german ? $"Das Hilfsprogramm endete mit Code {process.ExitCode}." : $"The helper program ended with code {process.ExitCode}.")));
        }
        return output;
    }
}
