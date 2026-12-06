// English / German texts of the plugin.
//
// The plugin's own texts (menu, prompts, messages) are chosen in code with L.T("English", "Deutsch").
// Labels, help texts and groups of the fields in the AskValues window and in the property grid come from the
// attributes below, which return the text of the active language. lang/de.json holds the same German texts keyed by
// the English ones, for every place where BamCam translates a plugin's English text itself (e.g. the object type).

using System.ComponentModel;

namespace Community.Hatch;

/// <summary>The user interface language of the plugin.</summary>
internal static class L
{
    /// <summary>True when BamCam runs in German (set in <see cref="HatchPlugin.Initialize"/>).</summary>
    public static bool De { get; set; }

    /// <summary>The text in the active language.</summary>
    public static string T(string english, string german) => De ? german : english;

    /// <summary>As <see cref="T"/> with string.Format placeholders ({0}, {1}, ...).</summary>
    public static string F(string english, string german, params object?[] args) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, T(english, german), args);
}

/// <summary>Label of a field in the active language.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class LocDisplayNameAttribute : DisplayNameAttribute
{
    private readonly string _german;
    public LocDisplayNameAttribute(string english, string german) : base(english) => _german = german;
    public override string DisplayName => L.De ? _german : DisplayNameValue;
}

/// <summary>Help text of a field, or text of an enum member, in the active language.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
internal sealed class LocDescriptionAttribute : DescriptionAttribute
{
    private readonly string _german;
    public LocDescriptionAttribute(string english, string german) : base(english) => _german = german;
    public override string Description => L.De ? _german : DescriptionValue;
}

/// <summary>Group of a field in the active language.</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class LocCategoryAttribute : CategoryAttribute
{
    private readonly string _german;
    public LocCategoryAttribute(string english, string german) : base(english) => _german = german;
    protected override string? GetLocalizedString(string value) => L.De ? _german : null;
}
