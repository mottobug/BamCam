namespace BamCam.App;

/// <summary>What the page does for BamCam. Implemented by the browser project; on the desktop (to try things) by nothing.</summary>
public class BrowserHost
{
    public static BrowserHost Current { get; set; } = new();

    /// <summary>The address of the BamCam server the page came from; empty when it was an ordinary web server.</summary>
    public virtual string ServerAddress => "";

    /// <summary>BamCam was closed.</summary>
    public virtual void Closed() { }

    /// <summary>Hands a file to the user as a download.</summary>
    public virtual void Download(string name, byte[] data) { }

    /// <summary>Opens an address in a new tab.</summary>
    public virtual void OpenUrl(string url) { }

    /// <summary>Shows a file (a PDF) in a new tab.</summary>
    public virtual void OpenFile(string name, byte[] data) => Download(name, data);

    public virtual void SetTitle(string title) { }

    /// <summary>Files are on their way to the server: the page asks before it is left.</summary>
    public virtual void SetSending(bool sending) { }

    /// <summary>The browser opens a file dialog only within some seconds after a click or key.</summary>
    public virtual bool MayOpenDialog => true;

    /// <summary>Keeps a file for the next visit.</summary>
    public virtual void Keep(string path, byte[] data) { }

    public virtual void Forget(string path) { }

    /// <summary>The files kept at the last visit.</summary>
    public virtual IEnumerable<(string Path, byte[] Data)> Kept() => [];

    /// <summary>The fonts installed on the computer (family, style, name of the face), when the browser may read them.</summary>
    public virtual Task<IReadOnlyList<LocalFont>> Fonts(bool ask) => Task.FromResult<IReadOnlyList<LocalFont>>([]);

    /// <summary>The font file of a face.</summary>
    public virtual Task<byte[]?> FontData(LocalFont font) => Task.FromResult<byte[]?>(null);
}

/// <summary>There are no other programs: web addresses and files open in a new tab, anything else is refused.</summary>
public static class Process
{
    public static System.Diagnostics.Process? Start(ProcessStartInfo info)
    {
        if (info.FileName.StartsWith("http", StringComparison.OrdinalIgnoreCase)) BrowserHost.Current.OpenUrl(info.FileName);
        else if (File.Exists(info.FileName)) BrowserHost.Current.OpenFile(Path.GetFileName(info.FileName), File.ReadAllBytes(info.FileName));
        else throw new PlatformNotSupportedException(Core.Localization.Tr.T("The browser cannot start other programs."));
        return null;
    }
}

/// <summary>How BamCam was started; a page has no rendering options.</summary>
internal static class Program
{
    internal static string? RenderingChoice => null;
    internal static string? RenderingSource => null;
}

/// <summary>A face of an installed font.</summary>
public sealed record LocalFont(string Family, string Style, string PostScriptName);

/// <summary>What to open or start. That of .NET cannot even be created in the browser.</summary>
public sealed class ProcessStartInfo
{
    public ProcessStartInfo() { }

    public ProcessStartInfo(string fileName, string arguments = "") => (FileName, Arguments) = (fileName, arguments);

    public ProcessStartInfo(string fileName, IEnumerable<string> arguments) => (FileName, ArgumentList) = (fileName, arguments.ToList());

    public string FileName { get; set; } = "";
    public string Arguments { get; set; } = "";
    public List<string> ArgumentList { get; } = [];
    public string WorkingDirectory { get; set; } = "";
    public bool UseShellExecute { get; set; }
    public bool CreateNoWindow { get; set; }
    public bool RedirectStandardInput { get; set; }
    public bool RedirectStandardOutput { get; set; }
    public bool RedirectStandardError { get; set; }
    public System.Text.Encoding? StandardInputEncoding { get; set; }
}
