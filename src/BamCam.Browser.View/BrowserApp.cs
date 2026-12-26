using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using BamCam.App.Services;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.Browser;

/// <summary>BamCam as a single view (browser), or in one window (to try the same view on the desktop).</summary>
public sealed class BrowserApp : Application
{
    /// <summary>Set by the host: language, and options such as --open=Pocket.cb --generate --benchmark.</summary>
    public static string[] Arguments { get; set; } = [];

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentTheme { DensityStyle = DensityStyle.Compact });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Tr.SetLanguage(Option("lang"));
        TextEntity.OutlineProvider = TextOutlines.Build;
        var view = new BrowserView();
        if (ApplicationLifetime is ISingleViewApplicationLifetime single) single.MainView = view;
        else if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new Avalonia.Controls.Window { Title = "BamCam (browser view)", Width = 1200, Height = 800, Content = view };
        base.OnFrameworkInitializationCompleted();
    }

    internal static string? Option(string name) =>
        Arguments.FirstOrDefault(a => a.StartsWith($"--{name}=", StringComparison.Ordinal))?[(name.Length + 3)..];

    internal static bool Has(string name) => Arguments.Contains($"--{name}");
}
