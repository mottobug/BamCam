using Avalonia.Controls;
using Avalonia.VisualTree;
using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.Core.Model;
using BamCam.IO.Cb;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>
/// CAM styles: their editor under the System tab and in windows, the settings of an operation taken into a style, new,
/// renamed and deleted styles and libraries (reported in the cnc-aus-holz.at forum).
/// </summary>
public partial class MainWindow
{
    /// <summary>The style shown in place of the properties, or null.</summary>
    private StyleEditorPanel? _stylePanel;

    /// <summary>The open style windows: one per style, opening it again brings it to the front.</summary>
    private readonly Dictionary<CamStyle, StyleEditorWindow> _styleWindows = [];

    /// <summary>Styles renamed since the start, so that a drawing brought back by Undo finds them.</summary>
    private readonly List<(string Library, string Old, string New)> _renamedStyles = [];

    private void SetupStylePane()
    {
        // Whatever is shown in the properties next takes the place of the style.
        Properties.ObjectShown += (_, _) => HideStyle();
        // The entry that is already chosen clicked again, after something else was shown.
        SystemTree.Tapped += (_, e) =>
        {
            var clicked = (e.Source as Avalonia.Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true);
            if (clicked == null || clicked != SystemTree.SelectedItem) return;
            if (clicked.Tag is CamStyle style ? _stylePanel?.Style != style : !ReferenceEquals(Properties.SelectedObject, clicked.Tag)) ShowSystemEntry();
        };
    }

    private StyleEditorHost StyleHost(CamStyleLibrary lib, CamStyle style) => new()
    {
        Changed = editor => OnStyleChanged(lib, editor),
        Rename = name => RenameStyle(lib, style, name),
        Tools = lathe => ToolSuggestions(StylePart(), lathe),
        FindTool = (number, lathe) => CamLibraries.FindTool(_session.Document, StylePart(), number, lathe),
    };

    /// <summary>The part whose tool library a style is edited with: that of the operation or part last chosen, else the active one.</summary>
    private Part? StylePart() => _session.Inspected switch
    {
        MachineOp op => PartOf(op),
        Part part => part,
        _ => _session.Document.Parts.FirstOrDefault(p => p.Name == _session.Document.ActivePartName),
    };

    /// <summary>Shows a style in place of the properties, for the kind of <paramref name="showFor"/> if given.</summary>
    private void ShowStyle(CamStyleLibrary lib, CamStyle style, MachineOp? showFor = null)
    {
        HideStyle();
        _stylePanel = new StyleEditorPanel(lib, style, !IsOwnLibrary(lib.SourcePath, "styles"), StyleHost(lib, style), showFor,
            () => _settings.PropertyView, compact: true);
        StylePane.Children.Add(_stylePanel);
        StylePane.IsVisible = true;
        Properties.IsVisible = false;
    }

    private void HideStyle()
    {
        if (_stylePanel is not { } panel) return;
        _stylePanel = null;
        panel.CommitName();
        StylePane.Children.Clear();
        StylePane.IsVisible = false;
        Properties.IsVisible = true;
    }

    private void EditStyle(CamStyleLibrary lib, CamStyle style)
    {
        if (_styleWindows.TryGetValue(style, out var open))
        {
            open.Activate();
            return;
        }
        var window = new StyleEditorWindow(lib, style, !IsOwnLibrary(lib.SourcePath, "styles"), StyleHost(lib, style));
        _styleWindows[style] = window;
        window.Closed += (_, _) => _styleWindows.Remove(style);
        window.Show(this);
    }

    /// <summary>Closes the windows of styles that go away, and the style shown in place of the properties.</summary>
    private void CloseStyleEditors(Func<CamStyle, bool> of)
    {
        foreach (var (_, window) in _styleWindows.Where(w => of(w.Key)).ToList()) window.Close();
        if (_stylePanel is { } panel && of(panel.Style)) ShowInspectedInProperties();
    }

    /// <summary>
    /// A style was changed in <paramref name="editor"/> (or by a command: null): its library is saved, the operations with
    /// Default values follow, and other editors show what they inherit from it.
    /// </summary>
    private void OnStyleChanged(CamStyleLibrary lib, StyleEditorPanel? editor)
    {
        SaveStyleLibrary(lib);
        foreach (var op in _session.Document.Parts.SelectMany(p => p.Operations)) LibraryFiles.ApplyStyle(_session.Document, op);
        // The names in the tree in place: building it again would take away the entry just clicked.
        foreach (var (_, item) in SystemNodes(SystemTree.Items))
            if (item.Tag is CamStyle s) item.Header = StyleHeader(s);
        if (_stylePanel is { } panel && panel != editor && panel.Library == lib) panel.Reload();
        foreach (var window in _styleWindows.Values.Where(w => w.Editor.Library == lib).ToList())
            if (window.Editor == editor) window.UpdateTitle();
            else window.Reload();
        _session.NotifyChanged();
    }

    private bool RenameStyle(CamStyleLibrary lib, CamStyle style, string name)
    {
        var old = style.Name;
        if (!StyleEditing.Rename(_session.Document, lib, style, name))
        {
            if (name.Length > 0) Log(F("A style '{0}' exists already.", name));
            return false;
        }
        _renamedStyles.Add((lib.Name, old, style.Name));
        return true;
    }

    /// <summary>A drawing brought back by Undo or Redo uses the styles renamed since by their new names.</summary>
    private CadDocument FollowRenamedStyles(CadDocument doc)
    {
        foreach (var (library, old, name) in _renamedStyles)
            if (CamLibraries.StyleLibraries.FirstOrDefault(l => l.Name.Equals(library, StringComparison.OrdinalIgnoreCase)) is { } lib && lib.Find(old) == null)
                StyleEditing.FollowRename(doc, lib, old, name);
        return doc;
    }

    /// <summary>A new style in the library, as a copy of <paramref name="template"/> when given (else inheriting the default).</summary>
    private async void NewStyle(CamStyleLibrary lib, CamStyle? template)
    {
        var suggestion = template != null ? template.Name + " " + T("(copy)") : T("New Style");
        var name = (await Dialogs.Prompt(this, T("New Style"), T("Name of the style:"), suggestion.Trim(), remember: false))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (lib.Find(name) != null)
        {
            Log(F("A style '{0}' exists already.", name));
            return;
        }
        var style = new CamStyle { Name = name, ParentStyle = template?.ParentStyle ?? "" };
        if (template != null)
            foreach (var (key, value) in template.Values) style.Values[key] = new System.Xml.Linq.XElement(value);
        lib.Styles.Add(style);
        SaveStyleLibrary(lib);
        BuildSystemTree(style);
        ShowStyle(lib, style);
    }

    private async void DeleteStyle(CamStyleLibrary lib, CamStyle style)
    {
        if (await Dialogs.Ask(this, T("Delete Style"), F("Delete style '{0}' from '{1}'?", style, lib.Name), withCancel: false) != true) return;
        CloseStyleEditors(s => s == style);
        // Styles inheriting from it inherit from its parent instead.
        foreach (var child in lib.Styles.Where(s => s.ParentStyle.Equals(style.Name, StringComparison.OrdinalIgnoreCase))) child.ParentStyle = style.ParentStyle;
        lib.Styles.Remove(style);
        OnStyleChanged(lib, null);
        BuildSystemTree();
    }

    /// <summary>Deletes the file of a style library of BamCam's own folder. One of CamBam with the same name is shown again.</summary>
    private async void DeleteStyleLibrary(CamStyleLibrary lib)
    {
        var doc = _session.Document;
        var used = CamLibraries.FindStyleLibrary(doc, null) == lib || doc.Parts.Any(p => CamLibraries.FindStyleLibrary(doc, p) == lib);
        var count = lib.Styles.Count(s => s.Name.Length > 0);
        var question = F("Delete the style library '{0}' with {1} styles? The file is deleted and cannot be restored.", lib.Name, count);
        if (used) question += "\n\n" + T("The open drawing uses this library.");
        if (await Dialogs.Ask(this, T("Delete Style Library"), question, withCancel: false) != true) return;
        CloseStyleEditors(lib.Styles.Contains);
        try
        {
            if (lib.SourcePath != null && File.Exists(lib.SourcePath)) File.Delete(lib.SourcePath);
        }
        catch (Exception ex)
        {
            Log(F("Could not delete style library '{0}': {1}", lib.Name, ex.Message));
            return;
        }
        ReloadLibraries();
        Log(F("Style library '{0}' deleted.", lib.Name));
    }

    /// <summary>Paste Format on a style: it takes the settings of the operation copied last.</summary>
    private void PasteFormatInto(CamStyleLibrary lib, CamStyle style)
    {
        if (_clipboardOp == null)
        {
            Log(T("Paste Format: first copy a machining operation (right-click ▸ Copy)."));
            return;
        }
        if (!IsOwnLibrary(lib.SourcePath, "styles"))
        {
            LogReadOnlyStyles(lib);
            return;
        }
        TakeIntoStyle(lib, style, _clipboardOp);
        BuildSystemTree(style);
        ShowStyle(lib, style, _clipboardOp);
    }

    private void TakeIntoStyle(CamStyleLibrary lib, CamStyle style, MachineOp op)
    {
        StyleEditing.TakeOperation(lib, style, op);
        OnStyleChanged(lib, null);
        Log(F("Style '{0}' ({1}) has the settings of {2} now.", style, lib.Name, op.Name));
    }

    private void LogReadOnlyStyles(CamStyleLibrary lib) =>
        Log($"{lib.Name}: {T("This library belongs to CamBam and is read-only. Right-click it in the System tab and choose Copy to BamCam to edit it.")}");

    /// <summary>
    /// Save As CAM Style on an operation: a new style, or one that exists, with its settings, in the library that goes
    /// with its part. Without one the default library is created.
    /// </summary>
    private async void SaveAsStyle(MachineOp op)
    {
        var doc = _session.Document;
        var lib = CamLibraries.FindStyleLibrary(doc, PartOf(op));
        if (lib != null && !IsOwnLibrary(lib.SourcePath, "styles"))
        {
            LogReadOnlyStyles(lib);
            return;
        }
        var name = (await Dialogs.Prompt(this, T("Save As CAM Style"), T("Name of the style:"), op.Style.Length > 0 ? op.Style : op.Name, remember: false))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (lib == null)
        {
            lib = new CamStyleLibrary { Name = CamLibraries.DefaultStyleLibraryName(doc), Styles = { new CamStyle { Name = "" } } };
            lib.SourcePath = Path.Combine(SystemLibrary.SystemFolder, "styles", lib.Name + ".xml");
            CamLibraries.StyleLibraries.Add(lib);
        }
        var style = lib.Find(name);
        if (style != null && await Dialogs.Ask(this, T("Save As CAM Style"),
                F("Style '{0}' exists already in '{1}'. Replace its values with those of {2}?", style, lib.Name, op.Name), withCancel: false) != true) return;
        if (style == null) lib.Styles.Add(style = new CamStyle { Name = name });
        TakeIntoStyle(lib, style, op);
        BuildSystemTree();
    }
}
