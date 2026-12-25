using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using BamCam.App.Views;

namespace BamCam.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Every window (main window and dialogs) is kept on screen when it opens.
        Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) => WindowFit.KeepOnScreen(w));

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            // Report errors instead of terminating: the drawing stays open and can be saved.
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                window.ReportError(e.Exception);
                e.Handled = true;
            };
            var args = desktop.Args ?? [];
            var shot = Array.IndexOf(args, "--screenshot");
            string? screenshotPath = null;
            if (shot >= 0 && shot + 1 < args.Length)
            {
                screenshotPath = args[shot + 1];
                args = args.Where((_, i) => i != shot && i != shot + 1).ToArray();
            }
            var generate = args.Contains("--generate");
            // Diagnostic options with a value: --inspect <part/MOP name>, --filter <index>[,<z level>],
            // --drag-tab <fromX,fromY,toX,toY> (drawing coordinates).
            var options = new Dictionary<string, string>();
            foreach (var name in new[] { "--inspect", "--filter", "--drag-tab", "--config", "--click", "--context", "--pick", "--window", "--tool", "--move", "--plugin-menu", "--image", "--run-script", "--render-benchmark", "--cancel-after", "--transform", "--view", "--set", "--answers", "--sim-view", "--sim-at", "--texts", "--rendering", "--demo", "--demo-lang", "--demo-out", "--grid", "--find" })
            {
                var i = Array.IndexOf(args, name);
                if (i < 0 || i + 1 >= args.Length) continue;
                options[name] = args[i + 1];
                args = args.Where((_, k) => k != i && k != i + 1).ToArray();
            }
            // "-psn_..." is passed by older macOS versions when started from Finder.
            var files = args.Where(a => !a.StartsWith("--") && !a.StartsWith("-psn_")).ToArray();
            if (files.Length > 0) window.OpenFileOnStartup(files[0]);
            // --demo <script> [--demo-lang de|en] [--demo-out <folder>]: records a tutorial (MainWindow.Demo.cs).
            if (options.TryGetValue("--demo", out var demo))
                window.RunDemoAndExit(demo, options.GetValueOrDefault("--demo-lang", "en"),
                    options.GetValueOrDefault("--demo-out", Path.ChangeExtension(demo, null) + "-" + options.GetValueOrDefault("--demo-lang", "en")));
            else if (screenshotPath != null) window.CaptureScreenshotAndExit(screenshotPath, generate, options);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
