// English / German texts of the plugin: chosen in code with L.T("English", "Deutsch"). lang/de.json holds the same
// German texts keyed by the English ones, for the places where BamCam translates a plugin's English text itself.

namespace GeoffRoy.InlayPath;

/// <summary>The user interface language of the plugin.</summary>
internal static class L
{
    /// <summary>True when BamCam runs in German (set in <see cref="InlayPlugin.Initialize"/>).</summary>
    public static bool De { get; set; }

    /// <summary>The text in the active language.</summary>
    public static string T(string english, string german) => De ? german : english;

    /// <summary>As <see cref="T"/> with string.Format placeholders ({0}, {1}, ...).</summary>
    public static string F(string english, string german, params object?[] args) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, T(english, german), args);
}
