using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Browser;

[assembly: SupportedOSPlatform("browser")]

namespace BamCam.Browser;

internal static class Program
{
    private static Task Main(string[] args)
    {
        BrowserApp.Arguments = args;
        return AppBuilder.Configure<BrowserApp>().WithInterFont().StartBrowserAppAsync("out");
    }
}
