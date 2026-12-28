using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BamCam.App.Drawing;
using BamCam.App.Services;
using BamCam.Core.Model;
using BamCam.IO.Cb;
using BamCam.IO.Dxf;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

public partial class MainWindow : Window
{
    private readonly DocumentSession _session;
    private readonly SystemLibrary _system = new();
    private bool _closingConfirmed;

    public MainWindow()
    {
        InitializeComponent();
        TextEntity.OutlineProvider = TextOutlines.Build;
        LoadSettings();

        var meshes = new CbMeshStore();
        _session = new DocumentSession(NewDocument())
        {
            Snapshot = doc => CbWriter.ToSnapshot(doc, meshes),
            Restore = text => FollowRenamedStyles(CbReader.FromSnapshot(text, meshes)),
            HistoryCleared = meshes.Clear,
        };
        View.Session = _session;

        _session.Message += (_, m) => Log(m);
        _session.ToolpathsChanged += (_, _) => ShowToolpathsInTree();
        _session.Changed += (_, _) => OnDocumentChanged();
        _session.DocumentReplaced += (_, _) => OnDocumentReplaced();
        _session.SelectionChanged += (_, _) =>
        {
            _treeFocus = null; // a new selection in the drawing shows in the tree again
            SyncTreeSelection();
            // Objects picked in the drawing tree count for the objects of an operation as well: the prompt says how many.
            if (View.Tool is Drawing.PickObjectsTool pick) View.SetPrompt(pick.Prompt);
            _numericTransform?.SelectionChanged();
        };
        _session.InspectedChanged += (_, _) =>
        {
            // While the objects of an operation are re-selected the operation stays in the property grid.
            if (_pickingOp != null && _session.Inspected != _pickingOp)
            {
                _session.Inspect(_pickingOp);
                return;
            }
            ShowInspectedInProperties();
            if (_session.Inspected != null) FollowSelectionInSimulation();
        };

        View.CursorMoved += (_, p) => CoordText.Text = $"X: {p.X:0.###}  Y: {p.Y:0.###}";
        View.PromptChanged += (_, text) =>
        {
            PromptText.Text = text;
            PromptBar.IsVisible = !string.IsNullOrEmpty(text);
        };
        View.Message += (_, text) => Log(text);
        View.ContextMenuRequested += (_, p) => _ = ShowViewContextMenu(p);
        View.EntityDoubleClicked += (_, ent) => EditInView(ent);
        Properties.CollectionEditRequested += (_, e) => EditPoints(e.Target, e.Property);
        Properties.BrowseRequested += (_, e) =>
        {
            if (e.Target is Core.Cam.MachineOp op && e.Property.Name == nameof(op.StartPoint))
                PickStartPoint([op, .. Properties.OtherObjects.OfType<Core.Cam.MachineOp>()]);
            else if (e.Target is Core.Cam.PlasmaOp plasma) ShowCutData(plasma);
        };

        SetupToolAndStyleChoices();
        // The active layer or part renamed in the properties stays the active one.
        object? activeEdited = null;
        Properties.ValueChanging += (_, _) =>
        {
            activeEdited = _session.Document.IsActive(Properties.SelectedObject) ? Properties.SelectedObject : null;
            // Configuration edits are not part of the drawing's undo history.
            if (Properties.SelectedObject is not (AppSettings or Core.Cam.ToolDefinition or Core.Cam.PlasmaCutData or Core.Post.PostProcessorDefinition)) _session.BeginEdit();
        };
        Properties.ValueChanged += (_, key) =>
        {
            if (activeEdited != null && activeEdited == Properties.SelectedObject) _session.Document.SetActive(activeEdited);
            if (Properties.SelectedObject is AppSettings) OnSettingsEditedInGrid();
            else if (Properties.SelectedObject is Core.Cam.ToolDefinition tool)
            {
                // A holder typed in sets the insert shape and the approach angle shown with it.
                if (OnToolEdited(tool, key)) Properties.Refresh();
            }
            else if (Properties.SelectedObject is Core.Cam.PlasmaCutData cutData) OnCutDataEdited(cutData);
            else if (Properties.SelectedObject is Core.Post.PostProcessorDefinition post) OnPostEdited(post, key);
            else
            {
                if (key == nameof(Core.Cam.MachineOp.ToolNumber)) TakeValuesOfChosenTool();
                // Enabled of an operation or part: the same for the others selected with it in the tree (one undo step).
                if (key == nameof(Core.Cam.MachineOp.Enabled)) ApplyEnabledToTreeSelection(Properties.SelectedObject);
                var toolEdit = key is nameof(Core.Cam.MachineOp.ToolNumber) or nameof(Core.Cam.MachineOp.ToolDiameter) && Properties.SelectedObject is Core.Cam.MachineOp;
                OnPropertyEdited(quietTool: toolEdit);
                // The number of an operation: which tool it is; a diameter typed against its tool: that it counts.
                if ((key == nameof(Core.Cam.MachineOp.ToolNumber)
                        || key == nameof(Core.Cam.MachineOp.ToolDiameter) && Properties.SelectedObject is Core.Cam.MachineOp { ToolDiameter.State: Core.Cam.ParamState.Value })
                    && Properties.SelectedObject is Core.Cam.MachineOp withTool
                    && Core.Cam.CamLibraries.DescribeOperationTool(_session.Document, withTool) is { } toolMessage)
                    Log(toolMessage);
            }
            if (key is nameof(Core.Cam.Part.ToolNumber) or nameof(Core.Cam.Part.ToolLibrary) or nameof(Core.Cam.Part.ToolDiameter) or nameof(Core.Cam.Part.ToolProfile)
                && Properties.SelectedObject is Core.Cam.Part or Core.Cam.MachiningOptions)
                Log(Core.Cam.CamLibraries.DescribeTool(_session.Document, Properties.SelectedObject as Core.Cam.Part));
            // A chosen style whose values disagree with typed ones: ask. A chosen tool counts without a question.
            if (key is nameof(Core.Cam.MachineOp.ToolNumber) or nameof(Core.Cam.MachineOp.Style)
                && Properties.SelectedObject is Core.Cam.MachineOp or Core.Cam.Part or Core.Cam.MachiningOptions)
                _ = AskAboutToolAndStyle(key, Properties.SelectedObject);
            if (key == nameof(Core.Cam.MachineOp.PrimitiveIds) && Properties.SelectedObject is Core.Cam.MachineOp op) CheckPrimitiveIds(op);
        };

        DrawingTree.SelectionChanged += OnTreeSelectionChanged;
        SetupTreeDragDrop();
        DrawingTree.KeyDown += OnTreeKeyDown;
        DrawingTree.DoubleTapped += OnTreeDoubleTapped;
        SystemTree.SelectionChanged += OnSystemTreeSelectionChanged;
        SetupStylePane();

        BuildMenu();
        BuildToolbar();
        View.ToolChanged += (_, _) => RefreshToolButtons();
        InitScripts();

        _system.Reload();
        _system.DefaultPostName = _settings.DefaultPostProcessor;
        foreach (var m in _pendingLogs.Concat(_system.LoadMessages)) Log(m);
        if (_system.Posts.All(p => !p.Name.Equals(_settings.DefaultPostProcessor, StringComparison.OrdinalIgnoreCase)))
            Log(F("Default post processor '{0}' not found; using '{1}'.", _settings.DefaultPostProcessor, _system.Resolve(null).Name));
        BuildSystemTree();
        ApplyLanguage();
        Core.Localization.Tr.Changed += OnLanguageChanged;
        Closed += (_, _) => Core.Localization.Tr.Changed -= OnLanguageChanged;

        // The prompt line and the sketch bar lie over the top of the drawing: zooming to fit leaves their height free.
        OverlayBars.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Visual.BoundsProperty) View.TopInset = OverlayBars.Bounds.Height;
        };
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        // ? shows the keyboard shortcuts (a character: on every keyboard layout where it is).
        AddHandler(TextInputEvent, (_, e) =>
        {
            if (e.Text != "?" || FocusManager?.GetFocusedElement() is TextBox) return;
            ToggleShortcuts();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnWindowKeyUp, RoutingStrategies.Tunnel);
        Deactivated += (_, _) =>
        {
            View.SpaceReleased();
            View.AltGrHeld = false;
        };
        AddHandler(DragDrop.DropEvent, OnDrop);
        DragDrop.SetAllowDrop(this, true);
        // macOS hands a double-clicked drawing to the running app as an event, not on the command line.
        if (Avalonia.Application.Current?.TryGetFeature(typeof(Avalonia.Controls.ApplicationLifetimes.IActivatableLifetime))
            is Avalonia.Controls.ApplicationLifetimes.IActivatableLifetime activatable)
            activatable.Activated += async (_, e) =>
            {
                if (e is not Avalonia.Controls.ApplicationLifetimes.FileActivatedEventArgs files ||
                    files.Files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
                await _pluginsReady.Task;
                if (AddsToDrawing(path) || await ConfirmDiscard()) OpenPath(path);
            };
        Closing += OnClosing;
        Closed += (_, _) => SaveSettings();

        OnDocumentReplaced();
        Log(T("BamCam ready. Draw or open a drawing (.cb / .dxf / .svg)."));
        if (OperatingSystem.IsLinux() && Program.RenderingChoice is { } rendering)
            Log(Program.RenderingSource == "settings"
                ? F("Rendering: {0} (Tools > Options > Linux Rendering).", rendering)
                : F("Rendering: {0} (from {1}).", rendering, Program.RenderingSource));
        // Plugins after the window is shown: new plugins are confirmed in a dialog.
        Opened += async (_, _) =>
        {
            if (_settings.NumericTransformOpen && !_screenshotMode) ShowNumericTransform(restore: true);
            try { await LoadPluginsAsync(); }
            finally { _pluginsReady.TrySetResult(); }
            await StartupUpdateCheck();
            await LinuxRenderingNote();
        };
    }

    // ------------------------------------------------------------------ messages / status

    /// <summary>
    /// Done when the questions about new plugins are answered and the plugins loaded. A drawing given at start waits for it
    /// (operations of a plugin not loaded yet would be read as unknown ones and stay so), as does a recording.
    /// </summary>
    private readonly TaskCompletionSource _pluginsReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void Log(string message)
    {
        Messages.Text += (Messages.Text?.Length > 0 ? "\n" : "") + message;
        Messages.CaretIndex = Messages.Text?.Length ?? 0;
    }

    private void SetStatus(string text) => StatusText.Text = text;

    /// <summary>Logs an unexpected error with its stack trace (message window and crash.log in the system folder).</summary>
    public void ReportError(Exception ex)
    {
        Log(F("Internal error: {0} (details in crash.log)", ex.Message));
        try
        {
            Directory.CreateDirectory(SystemLibrary.SystemFolder);
            File.AppendAllText(Path.Combine(SystemLibrary.SystemFolder, "crash.log"), $"{DateTime.Now:u}\n{ex}\n\n");
        }
        catch
        {
            // Logging must never throw.
        }
        if (_screenshotMode) Log(ex.ToString());
    }

    private void UpdateTitle()
    {
        var doc = _session.Document;
        var name = doc.FilePath != null ? Path.GetFileName(doc.FilePath) : doc.Name;
        Title = $"BamCam - {name}{(doc.IsModified ? " *" : "")}";
        UnitsText.Text = T(doc.Units.ToString());
        SnapText.Text = string.Join(" ", new[] { View.Settings.SnapToGrid ? T("Grid") : "", View.Settings.SnapToObjects ? T("Points") : "" }.Where(s => s.Length > 0));
    }

    private void OnDocumentChanged()
    {
        RebuildTree();
        Properties.Refresh();
        UpdateTitle();
    }

    private void OnDocumentReplaced()
    {
        _settings.ApplyGrid(View.Settings, _session.Document.Units);
        View.Settings.ShowRapids = _session.Document.ShowRapids;
        View.Settings.ShowStock = _session.Document.ShowStock;
        View.Settings.ToolpathVisibilitySelectedOnly = _session.Document.ToolpathVisibility == ToolpathVisibility.SelectedOnly;
        RebuildTree();
        ShowInspectedInProperties();
        UpdateTitle();
        Dispatcher.UIThread.Post(() => View.ZoomToFit(), DispatcherPriority.Background);
    }

    /// <param name="quietTool">The tool of an operation was edited: its own message says what the tool values are.</param>
    private void OnPropertyEdited(bool quietTool = false)
    {
        // The drawing objects edited: the inspected one, or several selected together.
        var editedEntities = Properties.SelectedObject is Entity first ? Properties.OtherObjects.OfType<Entity>().Prepend(first).ToList() : [];
        foreach (var entity in editedEntities)
        {
            if (entity is TextEntity t) t.InvalidateOutlines();
            if (entity is ScriptEntity edited) AllowScript(edited.Script); // typed by the user in the properties
            if (entity is ParametricEntity parametric) parametric.Invalidate();
        }
        // The operations edited together with it too.
        var editedOps = _session.Inspected is Core.Cam.MachineOp inspectedOp
            ? Properties.OtherObjects.OfType<Core.Cam.MachineOp>().Prepend(inspectedOp).ToList() : [];
        foreach (var op in editedOps)
        {
            var changed = LibraryFiles.ApplyStyle(_session.Document, op);
            if (quietTool) changed.RemoveAll(n => n is "ToolNumber" or "ToolDiameter" or "ToolProfile");
            if (changed.Count > 0) Log(F("{0}: style values updated ({1}).", op.Name, string.Join(", ", changed)));
            // A smaller tool after Duplicate, typed in or from a style (reported in the cnc-aus-holz.at forum): after the
            // style is applied, so that its tool counts.
            RestAfterDuplicate(op);
        }
        if (_session.Inspected is CadDocument)
            OnDocumentReplacedSettingsOnly();
        // Tool and style of a part or of the machining options are inherited by the operations.
        if (_session.Inspected is Core.Cam.Part inherited) ApplyInheritedValues(inherited.Operations);
        if (_session.Inspected is Core.Cam.MachiningOptions) ApplyInheritedValues(_session.Document.Parts.SelectMany(p => p.Operations));
        if (_session.Inspected is Core.Cam.Part part) UpdateNesting([part]);
        _session.NotifyChanged();
    }

    private void ApplyInheritedValues(IEnumerable<Core.Cam.MachineOp> operations)
    {
        foreach (var op in operations)
        {
            var changed = LibraryFiles.ApplyStyle(_session.Document, op);
            if (changed.Count > 0) Log(F("{0}: style values updated ({1}).", op.Name, string.Join(", ", changed)));
        }
    }

    private void OnDocumentReplacedSettingsOnly()
    {
        var doc = _session.Document;
        _settings.ApplyGrid(View.Settings, doc.Units);
        View.Settings.ShowRapids = doc.ShowRapids;
        View.Settings.ShowStock = doc.ShowStock;
        View.Settings.ToolpathVisibilitySelectedOnly = doc.ToolpathVisibility == ToolpathVisibility.SelectedOnly;
        View.Invalidate();
    }

    // ------------------------------------------------------------------ files

    private static FilePickerFileType CbType => new(T("BamCam / CamBam drawing")) { Patterns = ["*.cb"] };
    private static FilePickerFileType DxfType => new(T("DXF drawing")) { Patterns = ["*.dxf"] };
    private static FilePickerFileType SvgType => new(T("SVG drawing")) { Patterns = ["*.svg"] };
    private static readonly FilePickerFileType NcType = new("G-code") { Patterns = ["*.nc", "*.tap", "*.gcode", "*.ngc", "*.cnc"] };
    private static FilePickerFileType AllType => new(T("All files")) { Patterns = ["*"] };

    /// <summary>Opens a drawing given on the command line or by a double click, once the plugins are loaded.</summary>
    public void OpenFileOnStartup(string path) => Dispatcher.UIThread.Post(async () =>
    {
        await _pluginsReady.Task;
        OpenPath(path);
    });

    /// <summary>Diagnostics: renders the window to a PNG after start-up and exits.</summary>
    public void CaptureScreenshotAndExit(string path, bool generate, IReadOnlyDictionary<string, string>? options = null)
    {
        options ??= new Dictionary<string, string>();
        _screenshotMode = true;
        // The grid reaches far beyond the drawing and makes a picture restless: off unless --grid on.
        View.Settings.ShowGrid = options.GetValueOrDefault("--grid") == "on";
        Opened += async (_, _) =>
        {
            await Task.Delay(1200);
            if (options.TryGetValue("--cancel-after", out var cancelAfter))
                _diagnosticCancelAfter = TimeSpan.FromMilliseconds(double.Parse(cancelAfter, CultureInfo.InvariantCulture));
            if (generate)
            {
                View.Settings.ToolpathVisibilitySelectedOnly = false;
                await GenerateToolpathsAsync();
                _session.ClearSelection();
                View.ZoomToFit();
                await Task.Delay(400);
            }
            if (options.TryGetValue("--inspect", out var name))
            {
                var doc = _session.Document;
                object? target = name == "Machining" ? doc.Machining : doc.Parts.FirstOrDefault(p => p.Name == name)
                                 ?? (object?)doc.Parts.SelectMany(p => p.Operations).FirstOrDefault(o => o.Name == name);
                if (target == null) Log($"--inspect: '{name}' not found.");
                _session.Inspect(target);
                if (target is Core.Cam.Part)
                {
                    // Include the nest copies in the view.
                    View.ZoomToFit();
                    var box = Core.Cam.NestingLayout.PartExtents(doc, (Core.Cam.Part)target, _session.Toolpaths);
                    foreach (var m in Core.Cam.NestingLayout.CopyTransforms((Core.Cam.Part)target))
                    {
                        var a = m.Transform(box.Min.XY);
                        var b = m.Transform(box.Max.XY);
                        box = box.Union(Core.Geometry.BoundingBox.FromCorners(a, b));
                    }
                    View.View.Fit(box, View.Bounds.Size);
                }
            }
            if (options.ContainsKey("--config"))
            {
                LeftTabs.SelectedIndex = 1;
                Properties.SelectedObject = _settings;
            }
            if (options.TryGetValue("--context", out var ctx))
            {
                // Right-click at a drawing coordinate "x,y": logs the context menu entries.
                var v = ctx.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                var menu = ShowViewContextMenu(View.WorldToScreen(new(v[0], v[1])));
                static string Dump(ItemsControl m, string indent) => string.Join("\n", m.Items.Select(i => i is MenuItem mi
                    ? indent + mi.Header + (mi.Items.Count > 0 ? "\n" + Dump(mi, indent + "  ") : "")
                    : indent + "----"));
                var dump = $"--context: {_session.Selection.Count} selected\n{Dump(menu, "  ")}";
                Log(dump);
                File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bamcam-context.txt"), dump);
            }
            // --tool line|polyline|circle|rectangle: starts a drawing tool (toolbar highlight).
            // --tool sketch: the first sketch of the drawing in the sketch mode; sketch-line, sketch-rectangle,
            // sketch-circle, sketch-arc: a new sketch with that drawing mode.
            if (options.TryGetValue("--tool", out var sketchTool) && sketchTool.StartsWith("sketch"))
            {
                // sketch:2 = the second sketch of the drawing.
                var number = sketchTool.StartsWith("sketch:") && int.TryParse(sketchTool[7..], out var n) ? n : 1;
                if ((sketchTool == "sketch" || sketchTool.StartsWith("sketch:"))
                    && _session.Document.AllEntities().OfType<SketchEntity>().Skip(number - 1).FirstOrDefault() is { } existing)
                {
                    StartSketch(existing);
                    // Fitted once the sketch bar takes its room, with space for the dimensions round the outline.
                    await Task.Delay(300);
                    View.ZoomToFit();
                    View.ZoomBy(0.8);
                }
                else NewSketch();
                if (View.Tool is Sketching.SketchTool st && sketchTool.Split('-') is [_, var mode])
                    st.SetMode(Enum.Parse<Sketching.SketchMode>(mode, ignoreCase: true));
            }
            else if (options.TryGetValue("--tool", out var toolName))
            {
                // Its clicks are on faces seen from the side.
                if (toolName == "faceup" && options.TryGetValue("--view", out var toolView))
                {
                    View.SetStandardView(toolView);
                    View.ZoomToFit();
                }
                View.SetTool(toolName switch
                {
                    "line" => new PolylineTool(linesOnly: true),
                    "circle" => new CircleTool(),
                    "dimension" => new DimensionTool(),
                    "faceup" => new TurnFaceUpTool(Millimetre, (body, normal) => _ = TurnFaceUp(body, normal)),
                    "rectangle" => new RectangleTool(),
                    "textpath" => new TextOnPathTool(_session.Document.AllEntities().OfType<TextEntity>().First(),
                        _session.Document.AllEntities().First(e => e is not TextEntity)),
                    _ => new PolylineTool(),
                });
            }
            // --answers 0,1: the buttons pressed in the questions that follow (logged instead of shown).
            if (options.TryGetValue("--answers", out var answers))
            {
                Dialogs.DiagnosticAnswers = new Queue<int>(answers.Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)));
                Dialogs.DiagnosticLog = Log;
            }
            // --pick <MOP name>: re-select its drawing objects (the clicks below change the selection), then Enter.
            var pickOp = options.TryGetValue("--pick", out var pickName)
                ? _session.Document.Parts.SelectMany(p => p.Operations).FirstOrDefault(o => o.Name == pickName)
                : null;
            if (pickOp != null) PickOperationObjects(pickOp);
            if (options.TryGetValue("--click", out var clicks))
            {
                // One or more drawing coordinates "x,y;x,y", optionally prefixed with "ctrl:".
                if (options.TryGetValue("--texts", out var texts)) Dialogs.DiagnosticTexts = new Queue<string>(texts.Split('|'));
                foreach (var c in clicks.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    // "key:D": a key for the tool (e.g. a sketch command) between the clicks.
                    if (c.StartsWith("key:"))
                    {
                        View.ForwardKeyToTool(Enum.Parse<Key>(c[4..], ignoreCase: true), KeyModifiers.None);
                        await Task.Delay(150);
                        continue;
                    }
                    var ctrl = c.StartsWith("ctrl:");
                    var v = c.Replace("ctrl:", "").Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    try
                    {
                        View.SimulateClick(new(v[0], v[1]), ctrl ? KeyModifiers.Control : KeyModifiers.None);
                    }
                    catch (Exception ex)
                    {
                        ReportError(ex);
                    }
                }
            }
            if (options.TryGetValue("--move", out var move))
            {
                var v = move.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                View.SimulateMove(new(v[0], v[1]));
            }
            if (pickOp != null)
            {
                View.ForwardKeyToTool(Key.Enter, KeyModifiers.None);
                Log($"--pick: {pickOp.Name} = {string.Join(", ", pickOp.PrimitiveIds)}");
            }
            if (options.TryGetValue("--drag-tab", out var drag))
            {
                var v = drag.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                var moved = View.SimulateTabDrag(new(v[0], v[1]), new(v[2], v[3]));
                Log(moved ? "--drag-tab: tab moved." : "--drag-tab: no tab at the start point.");
            }
            if (options.TryGetValue("--filter", out var filter))
            {
                var v = filter.Split(',');
                var f = View.Settings.Filter;
                f.IndexEnabled = v[0].Length > 0 && v[0] != "-";
                if (f.IndexEnabled) f.Index = int.Parse(v[0], CultureInfo.InvariantCulture);
                f.ZEnabled = v.Length > 1;
                if (f.ZEnabled) f.ZIndex = int.Parse(v[1], CultureInfo.InvariantCulture);
                ShowToolpathFilter();
            }
            // --set Key=value;Key=value: sets values of the inspected object as the properties would (tool and style
            // questions included) and logs the windows that are open afterwards.
            if (options.TryGetValue("--set", out var assignments))
            {
                var inspected = Properties.SelectedObject;
                foreach (var a in assignments.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var (k, v) = (a[..a.IndexOf('=')], a[(a.IndexOf('=') + 1)..]);
                    Log($"--set {k}={v}: {(Properties.SetForDiagnostics(k, v) ? "set" : "not found")}");
                    await Task.Delay(500);
                    Log("--set: open windows: " + string.Join(" | ", OwnedWindows.Select(w => w.Title)));
                    if (inspected is Core.Cam.MachineOp mop)
                        Log($"--set: {mop.Name} style '{mop.Style}', tool {mop.ToolNumber.Value} [{mop.ToolNumber.State}], diameter {mop.ToolDiameter.Value} [{mop.ToolDiameter.State}] " +
                            $"(effective {mop.EffectiveToolDiameter(_session.Document)}), profile {mop.ToolProfile.Value} [{mop.ToolProfile.State}], cut feed {mop.CutFeedrate.Value} [{mop.CutFeedrate.State}]");
                }
            }
            // --plugin-menu 1: opens the menu of the first plugin toolbar button with several commands and logs its entries.
            if (options.ContainsKey("--plugin-menu"))
            {
                if (_pluginMenuButtons.FirstOrDefault() is { Button: { } pluginButton } entry)
                {
                    var menu = ShowPluginMenu(pluginButton, entry.Commands);
                    await Task.Delay(300);
                    Log($"--plugin-menu: open={menu.IsOpen}, items: {string.Join(" | ", menu.Items.OfType<MenuItem>().Select(i => i.Header))}");
                }
                else Log("--plugin-menu: no plugin button with a menu");
            }
            // --view XY|XZ|YZ|ISO: looks from this direction, with the whole drawing in the picture.
            if (options.TryGetValue("--view", out var standardView))
            {
                View.SetStandardView(standardView);
                View.ZoomToFit();
                await Task.Delay(300);
            }
            // --run-script <file>: runs a script of the Scripts menu as the menu does (without asking), then undoes it once.
            if (options.TryGetValue("--run-script", out var scriptFile))
            {
                var before = _session.Document.AllEntities().Count();
                var error = await RunScriptText(File.ReadAllText(scriptFile), Path.GetFileNameWithoutExtension(scriptFile));
                var after = _session.Document.AllEntities().Count();
                _session.Undo();
                Log($"--run-script: error={error ?? "none"}, objects {before} -> {after}, after one undo {_session.Document.AllEntities().Count()}");
                Log("--run-script: menu " + string.Join(" | ", _scriptMenu!.Items.OfType<MenuItem>().Select(i => i.Header)));
            }
            // --render-benchmark <count>: repaints with a changed view, as when panning; logs the time per repaint.
            if (options.TryGetValue("--render-benchmark", out var repaints))
            {
                var size = new Avalonia.PixelSize((int)View.Bounds.Width, (int)View.Bounds.Height);
                using var target = new Avalonia.Media.Imaging.RenderTargetBitmap(size);
                var times = new List<long>();
                for (var i = 0; i < int.Parse(repaints, CultureInfo.InvariantCulture); i++)
                {
                    View.View.Pan += new Avalonia.Point(1, 0);
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    target.Render(View);
                    times.Add(watch.ElapsedMilliseconds);
                }
                Log($"--render-benchmark: {string.Join(", ", times)} ms");
            }
            // --window plugins|speeds: also opens that window and saves it as <name>-<window>.png.
            Window? extra = null;
            if (options.TryGetValue("--window", out var which))
            {
                extra = which switch
                {
                    "plugins" => new PluginManagerWindow(_plugins, _settings.Plugins),
                    "speeds" => (Window?)NewTurningSpeedsWindow()?.Window ?? NewSpeedsFeedsWindow().Window,
                    // The properties in full height, with --find "words" searched for.
                    "properties" => new Window
                    {
                        Title = "Properties", Width = 330, Height = 900,
                        Content = new Controls.PropertyGrid
                        {
                            ViewSettings = () => _settings.PropertyView, SelectedObject = Properties.SelectedObject,
                            SearchText = options.GetValueOrDefault("--find", ""),
                        },
                    },
                    "simulation" => SimulationForDiagnostics(),
                    "color" => ColorDialog.Preview(Core.Model.RgbColor.DefaultLayer),
                    "language" => new LanguageEditorWindow(Path.Combine(Services.SystemLibrary.SystemFolder, "lang"), Core.Localization.Tr.Language, Core.Localization.Tr.Language),
                    "style" when Core.Cam.CamLibraries.StyleLibraries.FirstOrDefault() is { } styleLib && styleLib.Styles.Count > 0 =>
                        new StyleEditorWindow(styleLib, styleLib.Styles[0], true, new StyleEditorHost()),
                    "trace" when options.TryGetValue("--image", out var image) =>
                        new ImageImportDialog(T("Trace Outlines"), _traceOptions, Services.ImageImport.LoadGray(image), Path.GetFileName(image)),
                    "script" => new ScriptEditorWindow(Core.Model.ScriptEntity.DefaultScript.Replace("Add(Circle(0, 0, 40));", "Add(Circle(0, 0, ));"),
                        t => (null, Core.Model.ScriptEntity.Runner!(t).Error)),
                    // A new CAM style, shown for the kind of operation inspected.
                    "style" => new StyleEditorWindow(new Core.Cam.CamStyleLibrary { Name = "Standard", Styles = { new Core.Cam.CamStyle { Name = "New" } } }, new Core.Cam.CamStyle { Name = "New" },
                        readOnly: false, new StyleEditorHost(), _session.Inspected as Core.Cam.MachineOp),
                    "transform" => CreateNumericTransformWindow(),
                    "print" => NewPrintWindow(export: false, new PrintOptions { AutomaticDimensions = true }),
                    "resize" => ResizeDialog.Preview(Core.Cad.CadOps.Bounds(_session.Document.AllEntities())),
                    "scriptfile" => new ScriptEditorWindow("var a = 1 +;\nAdd(Circel(0, 0, 1));\nLog(Document.Name);\n", null, new ScriptFileActions((_, _) => Task.FromResult<string?>(null), _ => { })),
                    "values" => DiagnosticValuesDialog(),
                    _ => null,
                };
                extra?.Show(this);
                // plugin:<text>: runs the plugin command whose menu text contains it; edit: double-clicks the first
                // object of the drawing. The window that opens (a plugin's own) is saved.
                if (which.StartsWith("plugin:") || which == "edit")
                {
                    var before = OwnedWindows.ToList();
                    if (which == "edit")
                    {
                        if (_session.Document.AllEntities().FirstOrDefault() is { } first) EditInView(first);
                    }
                    else if (_plugins.Commands.FirstOrDefault(c => c.Command.Header.Replace("_", "").Contains(which[7..], StringComparison.OrdinalIgnoreCase)) is { } command)
                        _ = RunPluginCommand(command);
                    await Task.Delay(1000);
                    extra = OwnedWindows.Except(before).LastOrDefault();
                    Log($"--window {which}: {(extra == null ? "no window" : extra.Title)}");
                    which = which.Replace(':', '-');
                }
                if (extra is SimulationWindow simulation)
                {
                    // --sim-at 80: for a picture, after 80 % of the moves.
                    if (options.TryGetValue("--sim-at", out var simAt))
                    {
                        await Task.Delay(1000);
                        await simulation.ShowAtAsync(double.Parse(simAt, CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        await Task.Delay(6000); // simulation runs on a worker thread
                        await simulation.ExerciseAsync();
                    }
                    // --sim-view below: then from below (the underside cut by back face operations).
                    if (options.TryGetValue("--sim-view", out var simView) && simView == "below")
                    {
                        await simulation.ViewFromBelowAsync();
                        await Task.Delay(1000);
                    }
                }
                // --transform sx,sy,sz,rx,ry,rz,mx,my,mz: enters these values for all objects and applies them, as a user would.
                if (extra is NumericTransformWindow numeric && options.TryGetValue("--transform", out var transformValues))
                {
                    _session.Select(_session.Document.AllEntities().ToList());
                    numeric.SelectionChanged();
                    numeric.SetValues(transformValues.Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray());
                    // A tenth number: that many copies.
                    if (transformValues.Split(',') is { Length: > 9 } withCopies) numeric.SetCopies(int.Parse(withCopies[9], CultureInfo.InvariantCulture));
                    await Task.Delay(200);
                    var before = Core.Cad.CadOps.Bounds(Selected);
                    numeric.Apply();
                    var box = Core.Cad.CadOps.Bounds(_session.Document.AllEntities());
                    Log($"--transform: X {before.Min.X:0.###}..{before.Max.X:0.###} Y {before.Min.Y:0.###}..{before.Max.Y:0.###} Z {before.Min.Z:0.###}..{before.Max.Z:0.###} -> X {box.Min.X:0.###}..{box.Max.X:0.###} Y {box.Min.Y:0.###}..{box.Max.Y:0.###} Z {box.Min.Z:0.###}..{box.Max.Z:0.###}");
                    _session.Undo();
                    var undone = Core.Cad.CadOps.Bounds(_session.Document.AllEntities());
                    Log($"--transform: after undo Z {undone.Min.Z:0.###}..{undone.Max.Z:0.###}");
                    View.ZoomToFit();
                }
                if (extra is ScriptEditorWindow scriptEditor)
                {
                    await Task.Delay(300);
                    if (which == "scriptfile") await scriptEditor.Check();
                    else scriptEditor.Run();
                }
            }
            if (options.Count > 0)
            {
                View.Invalidate();
                await Task.Delay(400);
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                var size = new Avalonia.PixelSize((int)Bounds.Width, (int)Bounds.Height);
                using var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(size);
                bmp.Render(this);
                bmp.Save(path);
                // In the sketch mode: the sketch and its messages beside the picture.
                if (View.Tool is Sketching.SketchTool activeSketch)
                    File.WriteAllText(path + ".sketch.json", activeSketch.Entity.Data + "\n\n" + Messages.Text);
                if (_filterWindow is { } fw)
                {
                    using var fbmp = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize((int)fw.Bounds.Width, (int)fw.Bounds.Height));
                    fbmp.Render(fw);
                    fbmp.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFileNameWithoutExtension(path) + "-filter.png"));
                }
                if (extra != null)
                {
                    using var ebmp = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize((int)extra.Bounds.Width, (int)extra.Bounds.Height));
                    ebmp.Render(extra);
                    ebmp.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFileNameWithoutExtension(path) + $"-{which}.png"));
                    extra.Close();
                }
                File.WriteAllText(Path.ChangeExtension(path, ".log"), Messages.Text);
            }
            catch (Exception ex)
            {
                // Diagnostic mode must never leave a window open: report in crash.log and quit.
                ReportError(ex);
                Environment.ExitCode = 1;
            }
            finally
            {
                _closingConfirmed = true; // diagnostic edits are never saved
                Close();
            }
        };
    }

    private async Task<bool> ConfirmDiscard()
    {
        // A sketch being edited is kept first (as Finish), so that the question includes it and the next drawing
        // does not show it any more.
        if (View.Tool is Sketching.SketchTool) View.EndTool();
        if (!_session.Document.IsModified) return true;
        var answer = await Dialogs.Ask(this, "BamCam", F("Save changes to {0}?", _session.Document.Name));
        if (answer == null) return false;
        if (answer == true) return await Save();
        return true;
    }

    private async void NewDrawing()
    {
        if (!await ConfirmDiscard()) return;
        var doc = NewDocument();
        _session.Replace(doc);
        Log(T("New drawing."));
    }

    private void OpenDialog() => OpenDialog(T("Open"), null);

    /// <summary>The example drawings that come with BamCam (the repository's examples folder, copied beside the program).</summary>
    public static string ExamplesFolder => Path.Combine(AppContext.BaseDirectory, "examples");

    /// <summary>Help ▸ Examples: the open dialog in the folder of the example drawings.</summary>
    private void OpenExample()
    {
        if (!Directory.Exists(ExamplesFolder))
        {
            Log(F("The examples are not installed ({0}).", ExamplesFolder));
            return;
        }
        OpenDialog(T("Open Example"), ExamplesFolder);
    }

    private async void OpenDialog(string title, string? folder)
    {
        if (!await ConfirmDiscard()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            SuggestedStartLocation = folder == null ? null : await StorageProvider.TryGetFolderFromPathAsync(folder),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(T("Drawings")) { Patterns = ["*.cb", "*.dxf", "*.svg", .. _plugins.Importers.SelectMany(i => i.Patterns)] },
                CbType, DxfType, SvgType, new FilePickerFileType(T("STL mesh")) { Patterns = ["*.stl"] },
                .. _plugins.Importers.Select(i => new FilePickerFileType(i.Format.Name) { Patterns = i.Patterns }), NcType, AllType],
        });
        if (files.Count == 0) return;
        if (files[0].TryGetLocalPath() is { } path) OpenPath(path);
    }

    /// <summary>
    /// File ▸ Insert File: adds a file to this drawing. Drawings (.cb, .dxf, .svg) bring their objects and, if wanted, their
    /// operations; an STL file becomes a surface; anything else is treated as G-code and becomes an NC File operation.
    /// </summary>
    private async void InsertFile()
    {
        var files = Dialogs.DemoOpenFile != null ? [] : await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = T("Insert File"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(T("Drawings, STL and G-code")) { Patterns = ["*.cb", "*.dxf", "*.svg", "*.stl", .. _plugins.Importers.SelectMany(i => i.Patterns), .. NcType.Patterns!] },
                CbType, DxfType, SvgType, new FilePickerFileType(T("STL mesh")) { Patterns = ["*.stl"] },
                .. _plugins.Importers.Select(i => new FilePickerFileType(i.Format.Name) { Patterns = i.Patterns }), NcType, AllType],
        });
        // A tutorial being recorded chooses the file itself.
        var path = Dialogs.DemoOpenFile is { } demo ? await demo(T("Insert File")) : files.Count == 0 ? null : files[0].TryGetLocalPath();
        if (path == null) return;
        CadDocument source;
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            // A format of a plugin (STEP, ...): its drawing is inserted like a .cb drawing, scaled when its units differ.
            var importer = ext is ".stl" or ".cb" or ".dxf" or ".svg" ? null : _plugins.Importers.FirstOrDefault(i => i.Handles(path));
            switch (importer != null ? "plugin" : ext)
            {
                case "plugin":
                    source = importer!.Read!(path);
                    break;
                case ".stl":
                    InsertSurface(path);
                    return;
                case ".cb":
                    source = CbReader.Load(path);
                    break;
                case ".dxf":
                    source = DxfReader.Load(path, out var warnings, out var unitsFromFile);
                    foreach (var w in warnings.Distinct()) Log(F("DXF: {0}", w));
                    // Units from the file ($INSUNITS): converted to those of this drawing when they differ (reported in
                    // issue 58). Without them the numbers are meant in the units of this drawing.
                    if (unitsFromFile) LogDxfUnits(source.Units);
                    else source.Units = _session.Document.Units;
                    break;
                case ".svg":
                    // SVG has real sizes: read straight into the units of this drawing.
                    source = IO.Svg.SvgReader.Load(path, _session.Document.Units, out var svgWarnings);
                    foreach (var w in svgWarnings) Log(F("SVG: {0}", w));
                    break;
                default:
                    InsertNcFile(path);
                    return;
            }
        }
        catch (Exception ex)
        {
            Log(F("Error opening {0}: {1}", path, ex.Message));
            return;
        }
        await InsertDrawing(path, source, join: Path.GetExtension(path).Equals(".dxf", StringComparison.OrdinalIgnoreCase) && _settings.DxfJoin);
    }

    /// <summary>Says the units a DXF file gives, so that a file with wrong units shows at once.</summary>
    private void LogDxfUnits(DrawingUnits units) =>
        Log(F("DXF: the file is drawn in {0} ($INSUNITS).", units == DrawingUnits.Inches ? T("Inches") : T("Millimeters")));

    /// <summary>
    /// Adds a read drawing to the open one (File ▸ Insert File, and File ▸ Open of formats that add, e.g. STEP): its
    /// objects on their layers, scaled when the units differ, its operations on request; one undo step.
    /// </summary>
    private async Task InsertDrawing(string path, CadDocument source, bool join = false)
    {
        var doc = _session.Document;
        var withOperations = false;
        var operations = source.Parts.Sum(p => p.Operations.Count);
        if (operations > 0 && !DrawingMerge.UnitsDiffer(doc, source))
        {
            var answer = await Dialogs.Ask(this, T("Insert File"), F("Also insert the {0} machining operations of this drawing?", operations));
            if (answer == null) return;
            withOperations = answer == true;
        }

        InsertedDrawing inserted = null!;
        _session.Execute(T("Insert drawing"), () => inserted = DrawingMerge.Insert(doc, source, withOperations));
        foreach (var op in inserted.Operations) LibraryFiles.ApplyStyle(doc, op);
        // A step of its own: undone, the single lines and arcs are there again.
        var entities = inserted.Entities.ToList();
        if (join && JoinOutlines(entities, _settings.DxfJoinTolerance * inserted.Scale, "DXF") is { } joined)
            entities = [.. entities.Where(e => e.Layer != null), .. joined.Created];
        _session.Select(entities);
        // The inserted objects fill the view: a small part beside a large drawing would otherwise be a dot.
        var box = inserted.Entities.Aggregate(Core.Geometry.BoundingBox.Empty, (b, e) => b.Union(e.Bounds()));
        if (box.IsEmpty) View.ZoomToFit();
        else View.ZoomTo(box);
        Log(F("Inserted {0}: {1} objects, {2} new layers, {3} new parts, {4} machining operations.",
            path, inserted.Entities.Count, inserted.NewLayers.Count, inserted.NewParts.Count, inserted.Operations.Count));
        if (!box.IsEmpty)
            Log(F("Size of the inserted objects: {0} × {1} × {2} {3}.", box.Width.ToString("0.###", Inv),
                box.Height.ToString("0.###", Inv), box.Depth.ToString("0.###", Inv), doc.Units == DrawingUnits.Inches ? "in" : "mm"));
        if (inserted.Scale != 1)
            Log(F("The drawing has other units: the geometry was scaled by {0}, machining operations were not inserted.", inserted.Scale));
        foreach (var op in inserted.Operations.OfType<Core.Cam.UnsupportedOp>())
            Log(F("Note: operation '{0}' ({1}) is kept in the file but cannot be machined by this version.", op.Name, op.XmlName));
        if (withOperations)
        {
            foreach (var style in LibraryFiles.MissingStyles(doc))
                Log(F("Warning: CAM style '{0}' is not installed on this computer. Operations using it keep the values stored in the drawing.", style));
            foreach (var warning in inserted.Operations.SelectMany(Core.Cam.ToolpathGenerator.UnknownValueWarnings)) Log(warning);
        }
        _ = AskForScripts(doc);
    }

    /// <summary>Adds an STL file as a surface on the active layer.</summary>
    private void InsertSurface(string path)
    {
        var surface = IO.Stl.StlReader.Load(path);
        _session.Execute(T("Insert surface"), () => _session.Document.AddEntity(surface));
        _session.Select([surface]);
        Log(F("Inserted {0}: {1} triangles.", path, surface.Faces.Count / 3));
        View.ZoomToFit();
    }

    /// <summary>Adds a G-code file as an NC File operation of the active part and back-plots it.</summary>
    private void InsertNcFile(string path)
    {
        var nc = new Core.Cam.NcFileOp { Name = Path.GetFileNameWithoutExtension(path) };
        nc.SourceFile.Set(path);
        var part = _session.Document.ActivePart;
        _session.Execute(T("Insert NC file"), () => part.Operations.Add(nc));
        GenerateToolpaths(new Core.Post.PostScope(Operation: nc));
        View.ZoomToFit();
    }

    /// <summary>
    /// Whether opening <paramref name="path"/> adds it to the drawing (STL, formats of plugins that add, e.g. STEP)
    /// instead of replacing the drawing: then there is nothing to ask about unsaved changes.
    /// </summary>
    private bool AddsToDrawing(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".stl" || ext is not (".cb" or ".dxf" or ".svg") && _plugins.Importers.FirstOrDefault(i => i.Handles(path)) is { Format.AddsToDrawing: true };
    }

    private void OpenPath(string path)
    {
        try
        {
            CadDocument doc;
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".stl")
            {
                InsertSurface(path);
                return;
            }
            var importer = ext is ".cb" or ".dxf" or ".svg" ? null : _plugins.Importers.FirstOrDefault(i => i.Handles(path));
            if (importer == null && ext is not (".cb" or ".dxf" or ".svg"))
            {
                // Anything else is treated as G-code and back-plotted as an NC File operation.
                InsertNcFile(path);
                return;
            }
            if (importer is { Format.AddsToDrawing: true })
            {
                // A model of a part (STEP, ...): added to the open drawing, as an STL file is.
                _ = InsertDrawing(path, importer.Read!(path));
                return;
            }
            if (importer != null)
            {
                // Read by a plugin; saving asks for a .cb file name instead of overwriting the imported file.
                doc = importer.Read!(path);
                doc.FilePath = null;
                if (string.IsNullOrWhiteSpace(doc.Name)) doc.Name = Path.GetFileNameWithoutExtension(path);
            }
            else if (ext == ".dxf")
            {
                doc = DxfReader.Load(path, out var warnings, out var unitsFromFile);
                foreach (var w in warnings.Distinct()) Log(F("DXF: {0}", w));
                if (unitsFromFile) LogDxfUnits(doc.Units);
            }
            else if (ext == ".svg")
            {
                doc = IO.Svg.SvgReader.Load(path, _settings.DrawingUnits, out var warnings);
                foreach (var w in warnings) Log(F("SVG: {0}", w));
            }
            else
            {
                doc = CbReader.Load(path);
            }
            // Opened at start or from the command line without the question: a sketch being edited is kept first.
            if (View.Tool is Sketching.SketchTool) View.EndTool();
            _session.Replace(doc);
            AddRecentFile(path);
            if (ext == ".dxf" && _settings.DxfJoin && JoinOutlines(doc.AllEntities().ToList(), _settings.DxfJoinTolerance, "DXF") != null)
            {
                // Part of opening the file: nothing to save yet.
                doc.IsModified = false;
                UpdateTitle();
            }
            var ops = doc.Parts.Sum(p => p.Operations.Count);
            Log(F("Opened {0}: {1} objects, {2} layers, {3} machining operations.", path, doc.AllEntities().Count(), doc.Layers.Count, ops));
            foreach (var op in doc.Parts.SelectMany(p => p.Operations).OfType<Core.Cam.UnsupportedOp>())
                Log(F("Note: operation '{0}' ({1}) is kept in the file but cannot be machined by this version.", op.Name, op.XmlName));
            foreach (var style in BamCam.IO.Cb.LibraryFiles.MissingStyles(doc))
                Log(F("Warning: CAM style '{0}' is not installed on this computer. Operations using it keep the values stored in the drawing.", style));
            foreach (var warning in doc.Parts.SelectMany(p => p.Operations).SelectMany(Core.Cam.ToolpathGenerator.UnknownValueWarnings)) Log(warning);
            _ = AskForScripts(doc);
        }
        catch (Exception ex)
        {
            Log(F("Error opening {0}: {1}", path, ex.Message));
        }
    }

    private async Task<bool> Save()
    {
        var doc = _session.Document;
#if BROWSER
        // An example, or a drawing of an earlier visit: where on this computer it goes is not known.
        if (!BrowserFiles.Instance.HasTarget(doc.FilePath)) return await SaveAs();
#endif
        if (doc.FilePath == null || !doc.FilePath.EndsWith(".cb", StringComparison.OrdinalIgnoreCase)) return await SaveAs();
        return SaveTo(doc.FilePath) && await Stored(doc.FilePath);
    }

    private async Task<bool> SaveAs()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T("Save As"),
            SuggestedStartLocation = await DrawingFolder(),
            SuggestedFileName = _session.Document.Name + ".cb",
            DefaultExtension = "cb",
            FileTypeChoices = [CbType],
        });
        if (file?.TryGetLocalPath() is not { } path) return false;
        _session.Document.Name = Path.GetFileNameWithoutExtension(path);
        return SaveTo(path) && await Stored(path);
    }

#if !BROWSER
    /// <summary>In the browser version: whether the server has the file.</summary>
    private static Task<bool> Stored(string path) => Task.FromResult(true);
#endif

    private bool SaveTo(string path)
    {
        try
        {
            using (View.Tool is Sketching.SketchTool sketch ? sketch.ShownForSaving() : null)
                CbWriter.Save(_session.Document, path, backups: _settings.FileBackups);
            AddRecentFile(path);
#if BROWSER
            // On the server only when it says so (Stored).
            if (!BrowserFiles.OnServer(path))
#endif
            Log(F("Saved {0}", path));
            var onlyHere = _session.Document.Parts.SelectMany(p => p.Operations).Where(o => o.OnlyInBamCam).Select(o => T(o.DisplayType)).Distinct().ToList();
            if (onlyHere.Count > 0)
                Log(F("Note: CamBam does not know these operations: {0}. It opens this drawing without them, and saving it there loses them.", string.Join(", ", onlyHere)));
            UpdateTitle();
            return true;
        }
        catch (Exception ex)
        {
            Log(F("Error saving {0}: {1}", path, ex.Message));
            return false;
        }
    }

    private async void ExportDxf()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T("Export DXF"),
            SuggestedStartLocation = await DrawingFolder(),
            SuggestedFileName = _session.Document.Name + ".dxf",
            DefaultExtension = "dxf",
            FileTypeChoices = [DxfType],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            DxfWriter.Save(_session.Document, path, version: _settings.DxfExportVersion);
            Log(F("Exported {0}", path));
        }
        catch (Exception ex)
        {
            Log(F("DXF export failed: {0}", ex.Message));
        }
    }

    /// <summary>
    /// File ▸ Export ▸ To STL: the selected surfaces (meshes), or all visible ones when none is selected, as one binary STL
    /// in drawing units.
    /// </summary>
    private async void ExportStl()
    {
        var doc = _session.Document;
        var selected = _session.Selection.OfType<SurfaceEntity>().ToList();
        var surfaces = selected.Count > 0 ? selected
            : doc.Layers.Where(l => l.Visible).SelectMany(l => l.Entities).OfType<SurfaceEntity>().Where(s => !s.Hidden).ToList();
        if (surfaces.Count == 0)
        {
            Log(T("There are no surfaces to export as STL. Make one with Draw > Surface (for example Extrude Solid) or open an STL file."));
            return;
        }
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T("Export STL"),
            SuggestedStartLocation = await DrawingFolder(),
            SuggestedFileName = doc.Name + ".stl",
            DefaultExtension = "stl",
            FileTypeChoices = [new FilePickerFileType(T("STL mesh")) { Patterns = ["*.stl"] }],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            IO.Stl.StlWriter.Save(surfaces, path);
            Log(F("Exported {0}: {1} surface(s), {2} triangles.", path, surfaces.Count, surfaces.Sum(s => s.Faces.Count / 3)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log(F("STL export failed: {0}", ex.Message));
        }
    }

    /// <summary>File ▸ Export with a file format of a plugin.</summary>
    private async void ExportWithPlugin(PluginFileFormatEntry exporter)
    {
        var ext = exporter.Format.Extensions.FirstOrDefault()?.TrimStart('.') ?? "";
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = F("Export {0}", exporter.Format.Name),
            SuggestedStartLocation = await DrawingFolder(),
            SuggestedFileName = _session.Document.Name + (ext.Length > 0 ? "." + ext : ""),
            DefaultExtension = ext,
            FileTypeChoices = [new FilePickerFileType(exporter.Format.Name) { Patterns = exporter.Patterns }],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            exporter.Write!(_session.Document, path);
            Log(F("Exported {0}", path));
        }
        catch (Exception ex)
        {
            Log(F("Export failed ({0}): {1}", exporter.Plugin.Name, ex.Message));
        }
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
#if BROWSER
        if (files?.FirstOrDefault() is not IStorageFile dropped) return;
        var path = (await BrowserFiles.Instance.Import(dropped)).TryGetLocalPath();
#else
        if (files?.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
#endif
        // A dropped script only joins the Scripts menu; it does not run.
        if (Path.GetExtension(path).Equals(ScriptLibrary.Extension, StringComparison.OrdinalIgnoreCase)) _ = AddScriptFile(path);
        // A dropped drawing replaces this one (unsaved changes are asked about first); an STL or STEP file is added.
        else if (AddsToDrawing(path) || await ConfirmDiscard()) OpenPath(path);
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        // Changes of a sketch being edited count as well.
        if (!_closingConfirmed && View.Tool is Sketching.SketchTool) View.EndTool();
        if (_closingConfirmed || !_session.Document.IsModified) return;
        e.Cancel = true;
        if (await ConfirmDiscard())
        {
            _closingConfirmed = true;
            Close();
        }
    }

    // ------------------------------------------------------------------ keyboard

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (ShortcutsShown && e.Key == Key.Escape)
        {
            HideShortcuts();
            e.Handled = true;
            return;
        }
        // AltGr held: a left drag in the drawing rotates the view as with Alt. Not handled, so AltGr still types characters.
        if (Drawing.DrawingView.IsAltGr(e)) View.AltGrHeld = true;
        var inText = FocusManager?.GetFocusedElement() is TextBox;
        if (inText && e.KeyModifiers == KeyModifiers.None) return;
        if (inText && e.Key is Key.C or Key.V or Key.X or Key.Z or Key.Y or Key.A) return;
        // Arrow and page keys in the trees or the properties belong to them, also with Shift (no nudging of objects there).
        if (e.Key is Key.Up or Key.Down or Key.Left or Key.Right or Key.PageUp or Key.PageDown or Key.Home or Key.End && FocusInSidePanel()) return;

        // Space over the drawing view: held, a left drag pans; a plain press reaches the tool when it is released.
        if (!inText && e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && (View.IsPointerOver || View.IsFocused))
        {
            View.SpacePressed();
            e.Handled = true;
            return;
        }

        if (!inText && e.KeyModifiers == KeyModifiers.None && View.Tool.WantsPlainKeys && View.ForwardKeyToTool(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }
        if (HandleShortcut(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }
        // Keys for the drawing view (tools, navigation) when focus is elsewhere, but not when it is in the drawing or system
        // tree or the properties: there the arrow keys move through the items, as in CamBam (issue 23). The focus is on an item
        // of the tree, not the tree itself, so its ancestors count.
        if (FocusInSidePanel()) return;
        if (View.ForwardKeyToTool(e.Key, e.KeyModifiers) || View.HandleNavigationKey(e.Key, e.KeyModifiers))
            e.Handled = true;
    }

    /// <summary>Whether the keyboard focus is in the drawing tree, the system tree or the properties.</summary>
    private bool FocusInSidePanel() =>
        FocusManager?.GetFocusedElement() is Avalonia.Visual focused
        && new Avalonia.Visual[] { DrawingTree, SystemTree, Properties }.Any(p => p == focused || p.IsVisualAncestorOf(focused));

    private void OnWindowKeyUp(object? sender, KeyEventArgs e)
    {
        if (Drawing.DrawingView.IsAltGr(e)) View.AltGrHeld = false;
        if (e.Key != Key.Space || !View.SpaceHeld) return;
        if (View.SpaceReleased()) View.ForwardKeyToTool(Key.Space, KeyModifiers.None);
        e.Handled = true;
    }
}
