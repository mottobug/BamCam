using BamCam.App.Controls;
using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.Core.Model;
using BamCam.IO.Cb;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>
/// Choosing tools and styles in the properties: drop-down lists of the style libraries, the styles and the tools of the
/// library that applies. A chosen tool counts at once, with a message (forum post 45150); a chosen style whose values
/// disagree with typed ones is asked about (issues 4 and 8, CNC-aus-Holz forum post 29).
/// </summary>
public partial class MainWindow
{
    /// <summary>Asked once per session whether to create the missing default tool library.</summary>
    private bool _defaultToolLibraryAsked;

    private void SetupToolAndStyleChoices()
    {
        // The stock of a turned part (one with turning operations; for the machining options any part) is a bar: its
        // diameter, length and face allowance instead of corner and sizes.
        Properties.PropertyShown = (target, property) =>
        {
            // A tool of a library: only the values that mean something for its kind (lathe or milling, turning or grooving).
            if (target is ToolDefinition tool) return tool.Shows(property);
            if (target is not Stock stock) return true;
            var doc = _session.Document;
            var part = doc.Parts.FirstOrDefault(p => ReferenceEquals(p.Stock, stock));
            IEnumerable<Part> parts = part != null ? [part] : doc.Parts;
            var turned = parts.SelectMany(p => p.Operations).OfType<TurningOp>().Any();
            return Stock.Shows(property, turned);
        };
        Properties.ViewSettings = () => _settings.PropertyView;
        Properties.ViewSettingsChanged += (_, _) => SaveSettings();
        Properties.AutoValue = (target, property) => target is MachineOp op ? op.AutoValue(_session.Document, property) : null;
        Properties.DynamicChoices = (target, property) =>
        {
            var doc = _session.Document;
            return (target, property) switch
            {
                (Part or MachiningOptions, nameof(Part.ToolLibrary)) => CamLibraries.ToolLibraryChoices(doc),
                (Part or MachiningOptions, nameof(Part.StyleLibrary)) => CamLibraries.StyleLibraryChoices(doc),
                (MachineOp op, nameof(MachineOp.Style)) => CamLibraries.StyleChoices(CamLibraries.FindStyleLibrary(doc, PartOf(op)),
                    T("(none: the style of the part)")),
                (Part part, nameof(Part.Style)) => CamLibraries.StyleChoices(CamLibraries.FindStyleLibrary(doc, part),
                    T("(none: the style of Machining)")),
                (MachiningOptions, nameof(MachiningOptions.Style)) => CamLibraries.StyleChoices(CamLibraries.FindStyleLibrary(doc, null),
                    T("(default style)")),
                // The roughing operations a 3D profile can take its rest from: the other Waterline Roughs (also trochoidal).
                (Profile3DOp op, nameof(Profile3DOp.RestFromOperation)) =>
                    [new("", T("(none: cut everything)")), .. doc.Parts.SelectMany(p => p.Operations).OfType<Profile3DOp>()
                        .Where(o => o != op && o.Profile3DMethod.Value == Profile3DMethod.WaterlineRough && o.Name.Length > 0)
                        .Select(o => o.Name).Distinct().Select(n => new KeyValuePair<string, string>(n, n))],
                // The faces the chosen font has (CNC-aus-Holz forum: Regular, Bold, Italic ...).
                (TextEntity t, nameof(TextEntity.FontStyle)) => TextOutlines.FaceChoices(t.Font, t.FontStyle),
                _ => null,
            };
        };
        Properties.DynamicSuggestions = (target, property) =>
        {
            if (property != nameof(MachineOp.ToolNumber)) return null;
            var (part, lathe) = target switch
            {
                MachineOp op => (PartOf(op), op is TurningOp),
                Part p => (p, false),
                MachiningOptions => ((Part?)null, false),
                _ => ((Part?)null, false),
            };
            if (target is not (MachineOp or Part or MachiningOptions)) return null;
            return ToolSuggestions(part, lathe);
        };
    }

    /// <summary>The tools of the libraries that apply to a part, to choose a tool number from.</summary>
    private List<KeyValuePair<object, string>>? ToolSuggestions(Part? part, bool lathe)
    {
        var tools = CamLibraries.AvailableTools(_session.Document, part, lathe);
        if (tools.Count == 0) return null;
        var multipleLibraries = tools.Select(t => t.Library).Distinct().Count() > 1;
        return tools.Select(t => new KeyValuePair<object, string>(t.Tool.Index,
            CamLibraries.ToolLabel(t.Tool) + (multipleLibraries ? $"  [{t.Library}]" : ""))).ToList();
    }

    private Part? PartOf(MachineOp op) => _session.Document.Parts.FirstOrDefault(p => p.Operations.Contains(op));

    /// <summary>The operations a part or the machining options pass their tool and style on to.</summary>
    private List<MachineOp> OperationsOf(object owner) => owner switch
    {
        Part part => [.. part.Operations],
        MachiningOptions => [.. _session.Document.Parts.SelectMany(p => p.Operations)],
        _ => [],
    };

    /// <summary>
    /// After a tool or style was chosen in the properties: the question where values of the style disagree with typed
    /// ones, and what the choice does not change. Then the styles are applied again.
    /// </summary>
    private async Task AskAboutToolAndStyle(string key, object target)
    {
        try
        {
            await AskAboutToolAndStyleCore(key, target);
        }
        catch (Exception ex)
        {
            // Started without waiting for it: an error would otherwise vanish.
            ReportError(ex);
        }
    }

    private async Task AskAboutToolAndStyleCore(string key, object target)
    {
        var doc = _session.Document;
        var changed = false;
        switch (target, key)
        {
            case (MachineOp op, nameof(MachineOp.ToolNumber)):
                await AskForMissingToolLibrary(PartOf(op));
                break;
            case (MachineOp op, nameof(MachineOp.Style)):
                List<MachineOp> chosen = [op, .. Properties.OtherObjects.OfType<MachineOp>()];
                var taken = await AskStyleConflicts(T("this operation"), chosen, withTool: true);
                changed |= taken == true;
                // The style just chosen brings its tool, unless the typed values were kept.
                if (taken != false) changed |= TakeStyleTools(chosen);
                break;
            case (Part or MachiningOptions, nameof(Part.ToolNumber)):
                await AskForMissingToolLibrary(target as Part);
                // Operations whose style sets a tool keep that one.
                ReportOtherTools(OperationsOf(target).Where(o => o.ToolNumber.State != ParamState.Value), target is Part chosenIn ? chosenIn.ToolNumber : doc.Machining.ToolNumber);
                break;
            case (Part or MachiningOptions, nameof(Part.Style)):
                // Operations without a style of their own (and, for the machining options, in parts without one) follow it.
                var following = OperationsOf(target).Where(o => string.IsNullOrEmpty(o.Style)
                    && (target is Part || string.IsNullOrEmpty(PartOf(o)?.Style))).ToList();
                changed |= await AskStyleConflicts(target is Part p ? F("the operations of {0}", p.Name) : T("the operations"), following) == true;
                foreach (var o in following.Where(o => StyleEditing.StyleToolDiffers(doc, o)))
                    Log(F("{0}: tool {1} typed in the operation stays; its style sets tool {2}.", o.Name, o.ToolNumber.Value, LibraryFiles.StyleToolNumber(doc, o)));
                break;
        }
        if (!changed) return;
        foreach (var op in doc.Parts.SelectMany(p => p.Operations))
        {
            LibraryFiles.ApplyStyle(doc, op);
            // The tool taken from a style can make a duplicated operation rest machining.
            RestAfterDuplicate(op);
        }
        _session.NotifyChanged();
        Properties.Refresh();
    }

    /// <summary>
    /// A tool was chosen in the operation (and those edited with it): a diameter and profile typed in before belonged to
    /// another tool and go back to Default, so that those of the chosen one count. A value typed afterwards stays. No
    /// question, only a message (wished for in the cnc-aus-holz.at forum); it is one undo step with the choice.
    /// </summary>
    private void TakeValuesOfChosenTool()
    {
        if (Properties.SelectedObject is not MachineOp first) return;
        foreach (var op in Properties.OtherObjects.OfType<MachineOp>().Prepend(first))
            if (CamLibraries.FollowToolNumber(_session.Document, op).Count > 0)
                Log(F("{0}: diameter and profile of tool {1} taken.", op.Name, op.ToolNumber.Value));
    }

    /// <summary>The tools of the style chosen for the operations, in place of those typed in before.</summary>
    private bool TakeStyleTools(List<MachineOp> ops)
    {
        var changed = false;
        foreach (var op in ops)
        {
            if (!StyleEditing.TakeStyleTool(_session.Document, op)) continue;
            changed = true;
            if (CamLibraries.DescribeOperationTool(_session.Document, op) is { } message) Log(message);
        }
        return changed;
    }

    /// <summary>The tool of a part or of the machining options was chosen: the operations that keep the tool of their style.</summary>
    private void ReportOtherTools(IEnumerable<MachineOp> ops, int chosen)
    {
        if (chosen <= 0) return;
        foreach (var op in ops)
            if (LibraryFiles.StyleToolNumber(_session.Document, op) is > 0 and var number && number != chosen)
                Log(F("{0}: keeps tool {1} of its style.", op.Name, number));
    }

    /// <summary>
    /// A style was chosen and operations have values typed in that it sets differently: take the style's or keep them?
    /// Null when there is nothing to ask. <paramref name="withTool"/>: the answer is for the tool too, which is then listed.
    /// </summary>
    private async Task<bool?> AskStyleConflicts(string who, List<MachineOp> ops, bool withTool = false)
    {
        var doc = _session.Document;
        var conflicts = ops.Select(o => (Op: o, Names: LibraryFiles.StyleConflicts(doc, o))).Where(c => c.Names.Count > 0).ToList();
        if (conflicts.Count == 0) return null;
        string Names(MachineOp op, List<string> names) =>
            string.Join(", ", (withTool && StyleEditing.StyleToolDiffers(doc, op) ? names.Append(nameof(MachineOp.ToolNumber)) : names).Select(n => T(PropertyGrid.Humanize(n))));
        var list = string.Join("\n", conflicts.Take(12).Select(c => $"• {c.Op.Name}: {Names(c.Op, c.Names)}"));
        if (conflicts.Count > 12) list += "\n" + F("… and {0} more operations", conflicts.Count - 12);
        var answer = await Dialogs.Choose(this, T("CAM Style"),
            F("The style sets these values differently from what is typed in {0}:\n{1}", who, list),
            T("Use the values of the style"), T("Keep the typed values"));
        if (answer != 0) return false;
        foreach (var (op, names) in conflicts) LibraryFiles.TakeStyleValues(doc, op, names);
        Log(F("Style values taken in {0} operation(s).", conflicts.Count));
        return true;
    }

    /// <summary>
    /// A tool number was chosen but no tool library can give it (as on a computer without CamBam): offer to create the
    /// default library, once per session.
    /// </summary>
    private async Task AskForMissingToolLibrary(Part? part)
    {
        var doc = _session.Document;
        if (_defaultToolLibraryAsked || CamLibraries.HasToolLibrary(doc, part)) return;
        _defaultToolLibraryAsked = true;
        var name = CamLibraries.DefaultToolLibraryName(doc);
        var answer = await Dialogs.Choose(this, T("Tool Library"),
            F("There is no tool library: tool numbers are looked up in {0}, which does not exist yet. Create it now? Its tools can then be added in the System tab.", name),
            F("Create {0}", name), T("Later"));
        if (answer != 0) return;
        var lib = new ToolLibrary { Name = name };
        var path = Path.Combine(SystemLibrary.SystemFolder, "tools", name + ".xml");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            LibraryFiles.SaveTools(lib, path);
        }
        catch (Exception ex)
        {
            Log(F("Could not save tool library '{0}': {1}", name, ex.Message));
            return;
        }
        lib.SourcePath = path;
        CamLibraries.ToolLibraries.Add(lib);
        BuildSystemTree();
        Log(F("Tool library {0} created ({1}). Add its tools in the System tab: right-click the library, New Tool.", name, path));
    }
}
