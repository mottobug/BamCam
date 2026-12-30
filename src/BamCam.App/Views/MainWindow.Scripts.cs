using System.Diagnostics;
using BamCam.App.Services;
using BamCam.Core.Model;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

public partial class MainWindow
{
    /// <summary>Connects script objects to the compiler and to the user's approvals (called once at start).</summary>
    private void InitScripts()
    {
        ScriptEntity.Runner = ScriptRunner.Run;
        // Image objects (photo engraving) read their pictures with the image library of the application.
        ImageEntity.Decoder = Services.ImageImport.DecodeGray;
        ScriptEntity.IsAllowed = hash => _settings.ApprovedScripts.Contains(hash) || _triedScripts.Contains(hash);
    }

    /// <summary>Script texts run while editing (allowed for this session only; the final one is saved).</summary>
    private readonly HashSet<string> _triedScripts = [];

    /// <summary>The texts of the script objects shown in the properties, before the value being edited changed.</summary>
    private Dictionary<ScriptEntity, string> _scriptsBeforeEdit = [];

    /// <summary>The drawing objects edited in the properties: the inspected one, or several selected together.</summary>
    private List<Entity> EditedEntities() =>
        Properties.SelectedObject is Entity first ? [first, .. Properties.OtherObjects.OfType<Entity>()] : [];

    public static Dictionary<ScriptEntity, string> ScriptTexts(IEnumerable<Entity> entities) =>
        entities.OfType<ScriptEntity>().ToDictionary(s => s, s => s.Script);

    /// <summary>
    /// The scripts whose text was changed by an edit: only those count as written by the user. A script object of which
    /// something else was edited stays as it was, also refused.
    /// </summary>
    public static List<string> TypedScripts(IEnumerable<Entity> edited, IReadOnlyDictionary<ScriptEntity, string> before) =>
        edited.OfType<ScriptEntity>().Where(s => before.TryGetValue(s, out var text) && text != s.Script).Select(s => s.Script).ToList();

    /// <summary>Remembers that the user allows this script text (written or confirmed by the user).</summary>
    private void AllowScript(string script)
    {
        var hash = ScriptEntity.Hash(script);
        if (_settings.ApprovedScripts.Contains(hash)) return;
        _settings.ApprovedScripts.Add(hash);
        SaveSettings();
    }

    /// <summary>Help ▸ User Guide (F1): the user guide on GitHub in the browser.</summary>
    private void OpenUserGuide() => OpenInBrowser("https://github.com/mottobug/BamCam/blob/main/docs/user-guide.md");

    /// <summary>
    /// Help ▸ Video Tutorials: the tutorials on the website, in the language of BamCam (German or English, which the
    /// tutorials are recorded in).
    /// </summary>
    private void OpenVideoTutorials() =>
        OpenInBrowser("https://mottobug.github.io/BamCam/?lang=" + (Core.Localization.Tr.Language.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? "de" : "en") + "#tutorials");

    private void OpenInBrowser(string url)
    {
        try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); }
        catch (Exception ex) { Log(F("Could not open {0}: {1}", url, ex.Message)); }
    }

    /// <summary>
    /// After opening a drawing: scripts not allowed yet are asked about once; until then their saved outlines show.
    /// </summary>
    private async Task AskForScripts(CadDocument doc)
    {
        var pending = doc.AllEntities().OfType<ScriptEntity>().Where(s => !ScriptEntity.IsAllowed(ScriptEntity.Hash(s.Script))).ToList();
        if (pending.Count == 0 || _screenshotMode) return;
        var answer = await Dialogs.Ask(this, T("Script Objects"),
            F("This drawing contains {0} script object(s) with C# code. Scripts can do anything a program can do on this computer.\n\nRun them? (No = show the outlines saved in the drawing.)", pending.Count),
            withCancel: false);
        if (answer != true)
        {
            Log(F("{0} script object(s) not run: the saved outlines are shown.", pending.Count));
            return;
        }
        foreach (var s in pending) AllowScript(s.Script);
        foreach (var s in pending) s.Invalidate();
        ReportScriptErrors(pending);
        _session.NotifyChanged();
    }

    /// <summary>
    /// F5 (as in CamBam): runs the scripts of the selected script objects again (all of the drawing when none is
    /// selected). Scripts not allowed yet are asked about first, as after opening a drawing.
    /// </summary>
    private async void RunSelectedScripts()
    {
        var doc = _session.Document;
        var scripts = _session.Selection.OfType<ScriptEntity>().ToList();
        if (scripts.Count == 0) scripts = doc.AllEntities().OfType<ScriptEntity>().ToList();
        if (scripts.Count == 0) return;
        if (scripts.Any(s => !ScriptEntity.IsAllowed(ScriptEntity.Hash(s.Script)))) await AskForScripts(doc);
        var allowed = scripts.Where(s => ScriptEntity.IsAllowed(ScriptEntity.Hash(s.Script))).ToList();
        foreach (var s in allowed) s.Invalidate();
        ReportScriptErrors(allowed);
        _session.NotifyChanged();
        Log(F("{0} script object(s) run.", allowed.Count));
    }

    private void ReportScriptErrors(IEnumerable<ScriptEntity> scripts)
    {
        foreach (var s in scripts)
            if (!s.IsComputed) Log(F("Script object {0}: {1}", s.Id, T(s.Status)));
    }

    /// <summary>Draw ▸ Script Object: a new script object with an example script, then the editor.</summary>
    private async void NewScriptObject()
    {
        var script = new ScriptEntity();
        AllowScript(script.Script);
        _session.Execute(T("Insert script object"), () => _session.Document.AddEntity(script));
        _session.Select([script]);
        await EditScript(script);
        View.ZoomToFit();
    }

    /// <summary>Edit ▸ Edit Script for the selected script object.</summary>
    private async void EditSelectedScript()
    {
        if (Selected.Count != 1 || Selected[0] is not ScriptEntity script)
        {
            Log(T("Select one script object."));
            return;
        }
        await EditScript(script);
    }

    private async Task EditScript(ScriptEntity script)
    {
        var original = script.Script;
        // Run shows the result in the drawing at once (without an undo step); OK makes it one step, Cancel undoes it.
        (int? Outlines, string? Error) Try(string text)
        {
            _triedScripts.Add(ScriptEntity.Hash(text)); // written by the user
            script.Script = text;
            script.Invalidate();
            View.Invalidate();
            return script.IsComputed ? (script.ToPaths().Count(), null) : (null, script.Status);
        }
        var editor = new ScriptEditorWindow(original, Try);
        await editor.ShowDialog(this);
        script.Script = original;
        script.Invalidate();
        var text = editor.Result;
        if (text == null || text == original)
        {
            View.Invalidate();
            return;
        }
        AllowScript(text);
        _session.Execute(T("Edit script"), () =>
        {
            script.Script = text;
            script.Invalidate();
        });
        Log(script.IsComputed ? F("Script object {0}: {1} outlines.", script.Id, script.ToPaths().Count()) : F("Script object {0}: {1}", script.Id, T(script.Status)));
        _session.Inspect(script);
    }
}
