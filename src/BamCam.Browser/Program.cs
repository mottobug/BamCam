using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Browser;
using BamCam.App;

[assembly: SupportedOSPlatform("browser")]

namespace BamCam.Browser;

internal static partial class Program
{
    private static async Task Main(string[] args)
    {
        await JSHost.ImportAsync("page", "../page.js");
        BrowserHost.Current = new Page();
        App.App.Arguments = args;
        await AppBuilder.Configure<App.App>().WithInterFont().With(Fonts.Options).StartBrowserAppAsync("out");
    }

    /// <summary>Called by the page when it is left or hidden.</summary>
    [JSExport]
    internal static void Leaving()
    {
        App.Views.MainWindow.Leaving();
        BrowserFiles.Instance.Check();
    }
}

/// <summary>The page (page.js) for BamCam.</summary>
internal sealed partial class Page : BrowserHost
{
    public override string ServerAddress => JsServerAddress();
    public override void Closed() => JsClosed();
    public override void Download(string name, byte[] data) => JsDownload(name, data);
    public override void OpenUrl(string url) => JsOpenUrl(url);
    public override void OpenFile(string name, byte[] data) => JsOpenFile(name, data);
    public override void SetTitle(string title) => JsSetTitle(title);
    public override void SetSending(bool sending) => JsSetSending(sending);
    public override bool MayOpenDialog => JsMayOpenDialog();
    public override void Keep(string path, byte[] data) => JsKeep(path, data);
    public override void Forget(string path) => JsForget(path);
    public override IEnumerable<(string Path, byte[] Data)> Kept() => JsKeptPaths().Select(p => (p, JsKeptData(p)));

    public override async Task<IReadOnlyList<LocalFont>> Fonts(bool ask)
    {
        var lines = await JsFonts(ask);
        return lines.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).Where(f => f.Length == 3)
            .Select(f => new LocalFont(f[0], f[1], f[2])).ToList();
    }

    public override async Task<byte[]?> FontData(LocalFont font)
    {
        var length = await JsLoadFont(font.PostScriptName);
        return length > 0 ? JsTakeFont(font.PostScriptName) : null;
    }

    [JSImport("serverAddress", "page")] private static partial string JsServerAddress();
    [JSImport("closed", "page")] private static partial void JsClosed();
    [JSImport("download", "page")] private static partial void JsDownload(string name, byte[] data);
    [JSImport("openUrl", "page")] private static partial void JsOpenUrl(string url);
    [JSImport("openFile", "page")] private static partial void JsOpenFile(string name, byte[] data);
    [JSImport("setTitle", "page")] private static partial void JsSetTitle(string title);
    [JSImport("setSending", "page")] private static partial void JsSetSending(bool sending);
    [JSImport("mayOpenDialog", "page")] private static partial bool JsMayOpenDialog();
    [JSImport("keep", "page")] private static partial void JsKeep(string path, byte[] data);
    [JSImport("forget", "page")] private static partial void JsForget(string path);
    [JSImport("keptPaths", "page")] private static partial string[] JsKeptPaths();
    [JSImport("keptData", "page")] private static partial byte[] JsKeptData(string path);
    [JSImport("fonts", "page")] private static partial Task<string> JsFonts(bool ask);
    [JSImport("loadFont", "page")] private static partial Task<int> JsLoadFont(string name);
    [JSImport("takeFont", "page")] private static partial byte[] JsTakeFont(string name);
}
