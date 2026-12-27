using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using BamCam.App.Views;

namespace BamCam.App;

/// <summary>BamCam on a page, or, to try the same on the desktop, in one window.</summary>
public partial class App : Application
{
    /// <summary>Set by the host, e.g. --lang=de --open=Pocket.cb (an example).</summary>
    public static string[] Arguments { get; set; } = [];

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Prepare();
        if (ApplicationLifetime is ISingleViewApplicationLifetime single) single.MainView = Desktop.Current;
        else if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new Avalonia.Controls.Window { Title = "BamCam (browser view)", Width = 1200, Height = 800, Content = Desktop.Current };

        var window = new MainWindow();
        // Report errors instead of terminating: the drawing stays open and can be saved.
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Console.Error.WriteLine(e.Exception);
            window.ReportError(e.Exception);
            e.Handled = true;
        };
        window.StartInBrowser();
        window.Show();
        if (Option("open") is { } open) window.OpenFileOnStartup(Path.Combine(MainWindow.ExamplesFolder, Path.GetFileName(open)));
        BrowserFiles.Instance.Watch();
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The folders BamCam expects: its own (examples, languages of the plugins), the user's, and what was kept.</summary>
    private static void Prepare()
    {
        var root = Option("root") ?? "/";
        BrowserFiles.Folder = Path.Combine(root, "files");
        BrowserFiles.ServerRoot = Path.Combine(root, "server");
        BrowserFiles.Instance.Connect(BrowserHost.Current.ServerAddress);
        var system = Path.Combine(root, "bamcam");
        Environment.SetEnvironmentVariable("BAMCAM_SYSTEM", system);
        Environment.SetEnvironmentVariable("BAMCAM_IGNORE_CAMBAM", "1");
        Directory.CreateDirectory(system);
        Directory.CreateDirectory(BrowserFiles.Folder);
        foreach (var (path, data) in BrowserHost.Current.Kept())
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
        }
        var own = typeof(App).Assembly;
        foreach (var name in own.GetManifestResourceNames().Where(n => n.StartsWith("examples/", StringComparison.Ordinal) || n.StartsWith("plugins/", StringComparison.Ordinal) && !n.EndsWith(".csproj", StringComparison.Ordinal)))
        {
            var path = Path.Combine(AppContext.BaseDirectory, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var from = own.GetManifestResourceStream(name)!;
            using var to = File.Create(path);
            from.CopyTo(to);
        }
        Fonts.Setup();
        // A language in the address goes before the one in the settings.
        if (Option("lang") is { } language)
        {
            var settings = Services.AppSettings.Load(Services.AppSettings.DefaultPath, out _);
            settings.Language = language;
            settings.Save(Services.AppSettings.DefaultPath);
        }
    }

    internal static string? Option(string name) =>
        Arguments.FirstOrDefault(a => a.StartsWith($"--{name}=", StringComparison.Ordinal))?[(name.Length + 3)..];
}
