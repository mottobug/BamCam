using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BamCam.App.Controls;
using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.IO.Cb;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Views;

/// <summary>What the editor of a style needs from the main window.</summary>
public sealed class StyleEditorHost
{
    /// <summary>A value, the name or the parent of the style was changed and is saved.</summary>
    public Action<StyleEditorPanel> Changed { get; init; } = _ => { };

    /// <summary>Renames the style with everything that refers to it; false when the name cannot be used.</summary>
    public Func<string, bool>? Rename { get; init; }

    /// <summary>The tools to choose a tool number from (true: for turning).</summary>
    public Func<bool, IReadOnlyList<KeyValuePair<object, string>>?>? Tools { get; init; }

    /// <summary>The tool with a number (true: for turning).</summary>
    public Func<int, bool, ToolDefinition?>? FindTool { get; init; }
}

/// <summary>
/// Edits one CAM style: its name, the style it inherits from and its values, shown for one kind of operation at a
/// time (a style holds the values of all kinds). Values left at Default are inherited from the parent style; every
/// change is saved to the library file at once. Shown under the System tab in place of the properties, and in a window.
/// </summary>
public sealed class StyleEditorPanel : DockPanel
{
    /// <summary>Kinds of operations whose parameters a style can set.</summary>
    private static readonly Func<MachineOp>[] Kinds =
    [
        () => new ProfileOp(), () => new PocketOp(), () => new FaceMillingOp(), () => new DrillOp(), () => new ThreadMillOp(), () => new TapOp(), () => new HelixProfileOp(), () => new LollipopEngraveOp(),
        () => new EngraveOp(), () => new Profile3DOp(),
        () => new VEngraveOp(), () => new DragKnifeOp(), () => new PlasmaOp(),
        () => new LatheOp(), () => new LatheFacingOp(), () => new LatheGrooveOp(), () => new LatheThreadOp(), () => new LatheDrillOp(),
    ];

    /// <summary>General settings of an operation that do not belong to a style.</summary>
    private static readonly HashSet<string> NotInStyles =
        [nameof(MachineOp.Name), nameof(MachineOp.Enabled), nameof(MachineOp.PrimitiveIds), nameof(MachineOp.Style), nameof(MachineOp.Tag)];

    /// <summary>
    /// Turning: an operation sets its work plane itself, and the diameter (nose radius, blade width) comes with the tool;
    /// one set in the style is shown, as it counts.
    /// </summary>
    private bool NotInTurningStyle(string name) =>
        name == nameof(MachineOp.WorkPlane) || name == nameof(MachineOp.ToolDiameter) && _op.ToolDiameter.State == ParamState.Default;

    private readonly bool _readOnly;
    private readonly StyleEditorHost _host;
    private readonly PropertyGrid _grid;
    private readonly ComboBox _kind = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _parent = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _name = new();

    /// <summary>The title bar over the editor under the System tab: it sets it apart from the tree, as that of the properties does.</summary>
    private readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private MachineOp _op;
    private bool _loading;

    /// <summary>The kind of operation shown last, so that the next style opens with the same one.</summary>
    private static Type? _lastKind;

    public CamStyleLibrary Library { get; }
    public CamStyle Style { get; }

    public StyleEditorPanel(CamStyleLibrary library, CamStyle style, bool readOnly, StyleEditorHost host, MachineOp? showFor = null,
        Func<PropertyViewSettings>? viewSettings = null, bool compact = false)
    {
        Library = library;
        Style = style;
        _readOnly = readOnly;
        _host = host;
        _grid = new PropertyGrid { NameColumnWidth = compact ? 150 : 190 };
        if (viewSettings != null) _grid.ViewSettings = viewSettings;

        _grid.PropertyFilter = p => !NotInStyles.Contains(p.Name) && !(_op is TurningOp && NotInTurningStyle(p.Name));
        _grid.DynamicSuggestions = (target, property) =>
            property == nameof(MachineOp.ToolNumber) ? _host.Tools?.Invoke(target is TurningOp) : null;
        _grid.ValueChanged += (_, key) => Store(key);
        _grid.IsEnabled = !readOnly;

        // Operations of plugins are not in the list: shown when the settings of one were just taken.
        var kinds = Kinds.Select(k => k()).ToList();
        var wantedType = showFor?.GetType() ?? _lastKind;
        if (wantedType != null && kinds.All(k => k.GetType() != wantedType)) kinds.Add((MachineOp)Activator.CreateInstance(wantedType)!);
        _kind.ItemsSource = kinds.Select(k => T(k.DisplayType)).ToList();
        var first = Math.Max(0, kinds.FindIndex(k => k.GetType() == wantedType));
        _kind.SelectedIndex = first;
        _op = kinds[first];
        if (showFor != null) _lastKind = wantedType;
        _kind.SelectionChanged += (_, _) =>
        {
            if (_kind.SelectedIndex < 0) return;
            _lastKind = kinds[_kind.SelectedIndex].GetType();
            Load();
        };

        _name.Text = style.Name;
        _name.IsEnabled = !readOnly && style.Name.Length > 0; // the default style has no name
        _name.LostFocus += (_, _) => CommitName();
        _name.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) CommitName();
        };
        FillParents();
        _parent.IsEnabled = !readOnly && style.Name.Length > 0;
        _parent.SelectionChanged += (_, _) =>
        {
            if (_loading || _parent.SelectedIndex < 0) return;
            Style.ParentStyle = _parent.SelectedIndex == 0 ? "" : (string)_parent.SelectedItem!;
            Load();
            _host.Changed(this);
        };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
        header.Margin = compact ? new Thickness(6, 3) : new Thickness(10, 10, 10, 6);
        void Row(int row, string label, Control editor)
        {
            var gap = compact ? 1 : 3;
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, gap, 10, gap) };
            Grid.SetRow(text, row);
            Grid.SetRow(editor, row);
            Grid.SetColumn(editor, 1);
            editor.Margin = new Thickness(0, gap);
            header.Children.Add(text);
            header.Children.Add(editor);
        }
        Row(0, T("Name"), _name);
        Row(1, T("Parent Style"), _parent);
        Row(2, T("Show values for"), _kind);
        if (compact)
        {
            var bar = new Border { Child = _title };
            bar.Classes.Add("panelHeader");
            SetDock(bar, Dock.Top);
            Children.Add(bar);
        }
        SetDock(header, Dock.Top);
        Children.Add(header);

        var hint = (readOnly
                ? T("This library belongs to CamBam and is read-only. Right-click it in the System tab and choose Copy to BamCam to edit it.")
                : T("Values set here (V, A) are part of the style; values marked D are inherited from the parent style. Use the D / V / A button of a value to inherit it again."))
            + " " + T("A style holds values for every kind of operation; the list above only chooses which are shown.");
        // Under the System tab there is little room: the hint only where it says why nothing can be edited.
        if (compact) ToolTip.SetTip(header, hint);
        if (!compact || readOnly)
        {
            var text = new TextBlock
            {
                Text = compact ? T("This library belongs to CamBam and is read-only. Right-click it in the System tab and choose Copy to BamCam to edit it.") : hint,
                TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = readOnly ? Brushes.DarkRed : Brushes.DimGray,
                Margin = compact ? new Thickness(6, 0, 6, 3) : new Thickness(10, 0, 10, 6),
            };
            SetDock(text, Dock.Top);
            Children.Add(text);
        }
        Children.Add(_grid);
        Load();

        void Load()
        {
            _op = (MachineOp)Activator.CreateInstance(kinds[_kind.SelectedIndex].GetType())!;
            ShowValues();
        }
    }

    private void FillParents()
    {
        _loading = true;
        // Not the style itself nor styles inheriting from it (that would be a loop).
        var choices = Library.Styles.Where(s => s.Name.Length > 0 && s != Style && !Library.Chain(s.Name).Contains(Style))
            .Select(s => s.Name).Prepend(T("(default)")).ToList();
        _parent.ItemsSource = choices;
        _parent.SelectedIndex = Math.Max(0, choices.FindIndex(1, c => c.Equals(Style.ParentStyle, StringComparison.OrdinalIgnoreCase)));
        _loading = false;
    }

    /// <summary>The style was changed elsewhere (its window, an operation taken into it): shown again as it is now.</summary>
    public void Reload()
    {
        _name.Text = Style.Name;
        FillParents();
        ShowValues();
    }

    private void ShowValues()
    {
        _title.Text = F("CAM Style: {0} ({1})", Style, Library.Name);
        _grid.Title = T(_op.DisplayType);
        LibraryFiles.LoadStyle(Library, Style, _op);
        // A tool number without a diameter or profile of the style's own: those of the tool, as the operations get them.
        if (_op.ToolNumber.Value > 0 && _host.FindTool?.Invoke(_op.ToolNumber.Value, _op is TurningOp) is { } tool)
        {
            if (_op.ToolDiameter is { State: ParamState.Default, Value: <= 0 }) _op.ToolDiameter.Value = tool.Diameter;
            if (_op.ToolProfile.State == ParamState.Default && tool.ToolProfile != ToolProfile.Unspecified
                && !Library.Chain(Style.Name).Any(s => s.Values.ContainsKey(nameof(MachineOp.ToolProfile))))
                _op.ToolProfile.Value = tool.ToolProfile;
        }
        _grid.SelectedObject = _op;
    }

    /// <summary>A value was edited: into the style, saved, and shown again with the inherited values updated.</summary>
    private void Store(string key)
    {
        if (_readOnly) return;
        // Another tool: its diameter and profile, not those set for the one before (as in an operation).
        if (key == nameof(MachineOp.ToolNumber) && _op.ToolNumber is { State: ParamState.Value, Value: > 0 }
            && _host.FindTool?.Invoke(_op.ToolNumber.Value, _op is TurningOp) != null)
            _op.ToolDiameter.State = _op.ToolProfile.State = ParamState.Default;
        LibraryFiles.StoreStyle(Style, _op);
        ShowValues();
        _host.Changed(this);
    }

    /// <summary>Takes the name typed in; one that is empty or taken goes back to the old one.</summary>
    public void CommitName()
    {
        var name = _name.Text?.Trim() ?? "";
        if (_readOnly || name == Style.Name) return;
        if (_host.Rename?.Invoke(name) == true) _host.Changed(this);
        _name.Text = Style.Name;
        _title.Text = F("CAM Style: {0} ({1})", Style, Library.Name);
    }
}
