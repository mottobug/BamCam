using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.App.Controls;

/// <summary>
/// Reflection-based property editor in the style of a classic desktop property grid:
/// categories, name/value columns, state glyphs for machining parameters, expandable composites.
/// </summary>
public sealed partial class PropertyGrid : DockPanel
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly StackPanel _rows = new();

    /// <summary>Width of the expanded vertical scroll bar, kept free at the right of the rows when it is shown.</summary>
    private const double ScrollBarWidth = 14;
    private readonly TextBlock _help = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4), FontSize = 11 };
    private readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 2) };
    private readonly ToggleButton _sortToggle = new() { Content = "A-Z", Padding = new Thickness(4, 0), MinHeight = 20, FontSize = 11 };
    private readonly ToggleButton _helpToggle = new() { Content = "?", Padding = new Thickness(6, 0), MinHeight = 20, IsChecked = true, FontSize = 11 };
    private readonly Border _helpPanel;
    private readonly HashSet<string> _expanded = [];
    private object? _target;

    public double NameColumnWidth { get; set; } = 150;

    /// <summary>The description of a value also as the tooltip of its editor, not only of its name (the tool window).</summary>
    public bool DescriptionOnValues { get; set; }

    /// <summary>Text of the heading instead of the one that names the object (e.g. the title of a dialog).</summary>
    public string? Title { get; set; }

    /// <summary>Hides properties for which this returns false (e.g. the general settings of an operation in the style editor).</summary>
    public Func<PropertyInfo, bool>? PropertyFilter { get; set; }

    /// <summary>Raised before a value is changed (used for undo snapshots).</summary>
    public event EventHandler? ValueChanging;

    /// <summary>Raised when the [...] button of a point list property is clicked (target object, property).</summary>
    public event EventHandler<(object Target, PropertyInfo Property)>? CollectionEditRequested;

    /// <summary>Raised when the [...] button of a list with <see cref="ChoicesAttribute.Browse"/> is clicked (target object, property).</summary>
    public event EventHandler<(object Target, PropertyInfo Property)>? BrowseRequested;

    /// <summary>Raised after a value was changed.</summary>
    public event EventHandler<string>? ValueChanged;

    private static readonly IBrush BarBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0xDC, 0xDC));
    private static readonly IBrush FlashBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0x70));
    private readonly DockPanel _bar = new() { Background = BarBrush };

    /// <summary>
    /// Lets the heading light up for a moment, so that one sees where the properties are (the context menu's
    /// Properties, reported in the cnc-aus-holz.at forum: it seemed to do nothing when they were shown already).
    /// </summary>
    public void Flash()
    {
        _bar.Background = FlashBrush;
        Avalonia.Threading.DispatcherTimer.RunOnce(() => _bar.Background = BarBrush, TimeSpan.FromMilliseconds(700));
    }

    public PropertyGrid()
    {
        var bar = _bar;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(2) };
        buttons.Children.Add(_sortToggle);
        buttons.Children.Add(_helpToggle);
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);
        bar.Children.Add(_title);
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        BuildFilterBar();
        var filterBack = new Border { Child = _filterBar, Background = BarBrush };
        SetDock(filterBack, Dock.Top);
        Children.Add(filterBack);

        _helpPanel = new Border
        {
            Child = _help, Height = 64, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0, 1, 0, 0),
            Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF4)),
        };
        SetDock(_helpPanel, Dock.Bottom);
        Children.Add(_helpPanel);

        var scroll = new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Background = Brushes.White };
        // The scroll bar lies over the content: when it is needed, the rows end before it, so that the buttons at their
        // right end (▾, [...], the arrow of a list) stay clear of it.
        scroll.PropertyChanged += (_, e) =>
        {
            if (e.Property != ScrollViewer.ExtentProperty && e.Property != ScrollViewer.ViewportProperty) return;
            var needed = scroll.Extent.Height > scroll.Viewport.Height + 0.5;
            var margin = new Thickness(0, 0, needed ? ScrollBarWidth : 0, 0);
            if (_rows.Margin != margin) _rows.Margin = margin;
        };
        Children.Add(scroll);

        _sortToggle.IsCheckedChanged += (_, _) => Rebuild();
        _helpToggle.IsCheckedChanged += (_, _) => _helpPanel.IsVisible = _helpToggle.IsChecked == true;
    }

    public object? SelectedObject
    {
        get => _target;
        set => SetSelectedObjects(value, []);
    }

    private List<object> _others = [];

    /// <summary>Raised when an object is shown, also the same one again (not by <see cref="Refresh"/>).</summary>
    public event EventHandler? ObjectShown;

    /// <summary>Objects edited together with <see cref="SelectedObject"/> (operations selected with it in the tree).</summary>
    public IReadOnlyList<object> OtherObjects => _others;

    /// <summary>
    /// Shows <paramref name="primary"/> and edits <paramref name="others"/> with it (reported in the cnc-aus-holz.at forum:
    /// the target depth of several operations at once): only the values all of them have are shown, empty where they
    /// differ, and a value typed in goes to all of them.
    /// </summary>
    public void SetSelectedObjects(object? primary, IEnumerable<object> others)
    {
        var list = primary == null ? [] : others.Where(o => o != null && !ReferenceEquals(o, primary)).Distinct().ToList();
        if (!ReferenceEquals(_target, primary) || !list.SequenceEqual(_others)) _expanded.Clear();
        _target = primary;
        _others = list;
        Rebuild();
        ObjectShown?.Invoke(this, EventArgs.Empty);
    }

    public void Refresh() => Rebuild();

    // ------------------------------------------------------------------ model

    private sealed class Node
    {
        public required string Key { get; init; }
        public required string Display { get; init; }
        public string Category { get; init; } = "Misc";
        /// <summary>Untranslated category (decides the position of the group).</summary>
        public string CategoryKey { get; init; } = "Misc";
        /// <summary>Position inside the category for machining parameters (<see cref="ParamAttribute.Order"/>).</summary>
        public int? Order { get; init; }
        public string? Description { get; init; }
        public required Type Type { get; init; }
        public required Func<object?> Get { get; init; }
        public Action<object?>? Set { get; init; }
        public ICamParam? Param { get; init; }
        public int Depth { get; init; }
        /// <summary>Fixed list of (value, display text) for a string property, see <see cref="ChoicesAttribute"/>.</summary>
        public IReadOnlyList<KeyValuePair<string, string>>? Choices { get; init; }
        /// <summary>Font family name: edited with a list of the installed fonts.</summary>
        public bool IsFontName { get; init; }
        /// <summary>Action of a [...] button next to a drop-down list (opens where its entries are edited).</summary>
        public Action? Browse { get; init; }
        /// <summary>Values to pick from a ▾ button next to a text field that still takes any typed value (tool numbers).</summary>
        public IReadOnlyList<KeyValuePair<object, string>>? Suggestions { get; init; }
        /// <summary>Why the value has no effect with the other settings as they are (shown greyed out), or null.</summary>
        public string? Inactive { get; init; }
        /// <summary>The objects edited together have different values: shown empty.</summary>
        public bool Mixed { get; init; }
        /// <summary>The same parameter of the objects edited together (their state is set with this one's).</summary>
        public IReadOnlyList<ICamParam> OtherParams { get; init; } = [];
        public bool IsComposite => IsCompositeType(Type);
    }

    /// <summary>
    /// Drop-down entries that depend on the object (the styles of the library a part uses), by object and property name;
    /// null = none, or those of the property's <see cref="ChoicesAttribute"/>.
    /// </summary>
    public Func<object, string, IReadOnlyList<KeyValuePair<string, string>>?>? DynamicChoices { get; set; }

    /// <summary>Values to pick for a text field (tool numbers from the libraries), by object and property name; null = none.</summary>
    public Func<object, string, IReadOnlyList<KeyValuePair<object, string>>?>? DynamicSuggestions { get; set; }

    /// <summary>
    /// Whether a property of an object is shown, by object and property name (the stock of a turned part shows its
    /// diameter instead of corner and sizes); null = all.
    /// </summary>
    public Func<object, string, bool>? PropertyShown { get; set; }

    /// <summary>The value of a parameter in the Auto state, by object and property name (from the stock); null = its own.</summary>
    public Func<object, string, object?>? AutoValue { get; set; }

    public static bool IsCompositeType(Type t) =>
        t == typeof(Stock) || t == typeof(NestingSettings) || t == typeof(LeadMove) ||
        t == typeof(HoldingTabSettings) || t == typeof(SideProfile) || t == typeof(Services.GridInfo) || t == typeof(RotaryAxis);

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex WordBoundary();

    /// <summary>"StepOver" → "Step Over": display text (and translation key) of property and enum names.</summary>
    public static string Humanize(string name) => WordBoundary().Replace(name.Replace('_', ' '), " ").Replace("  ", " ");

    /// <summary>English text of an enum member: its [Description] (e.g. "Bottom + Left" as CamBam shows it), else the humanized name.</summary>
    public static string EnumText(Type type, string name) =>
        type.GetField(name)?.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description ?? Humanize(name);

    /// <summary>English display name of a property (the translation key).</summary>
    public static string DisplayNameOf(PropertyInfo prop) =>
        prop.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? Humanize(prop.GetCustomAttribute<ParamAttribute>()?.XmlName ?? prop.Name);

    /// <summary>English category of a property (the translation key).</summary>
    public static string CategoryOf(PropertyInfo prop) =>
        prop.GetCustomAttribute<ParamAttribute>()?.Category ?? prop.GetCustomAttribute<CategoryAttribute>()?.Category ?? "Misc";

    /// <summary>Whether a property of an object has a row (not hidden by attribute, by the object or by the callbacks).</summary>
    private bool HasRow(object target, PropertyInfo prop)
    {
        if (prop.GetIndexParameters().Length > 0) return false;
        if (prop.GetCustomAttribute<BrowsableAttribute>() is { Browsable: false }) return false;
        if (prop.Name is "EqualityContract") return false;
        if (target is Entity { TurnedInSpace: "" } && prop.Name == nameof(Entity.TurnedInSpace)) return false;
        if (target is MachineOp op && op.HiddenParameters.Contains(prop.Name)) return false;
        if (target is Core.Model.ParametricEntity parametric && parametric.HiddenParameters.Contains(prop.Name)) return false;
        if (PropertyFilter != null && !PropertyFilter(prop)) return false;
        if (PropertyShown != null && !PropertyShown(target, prop.Name)) return false;
        return true;
    }

    /// <summary>
    /// The same property of each object edited together with the shown one, or null when one of them does not show it
    /// (another kind of operation). The name stays each object's own.
    /// </summary>
    private List<PropertyInfo>? Counterparts(PropertyInfo prop)
    {
        // Names and drawing object IDs belong to one object each.
        if (prop.Name is "Name" or "Id") return null;
        var result = new List<PropertyInfo>();
        foreach (var other in _others)
        {
            var p = other.GetType().GetProperty(prop.Name, BindingFlags.Public | BindingFlags.Instance);
            if (p == null || p.PropertyType != prop.PropertyType || !HasRow(other, p)) return null;
            result.Add(p);
        }
        return result;
    }

    /// <summary>The value shown for a parameter: in the Auto state as the toolpath gets it (from the stock).</summary>
    private object? ShownValue(object target, string name, ICamParam param) =>
        param.State == ParamState.Auto && AutoValue?.Invoke(target, name) is { } auto ? auto : param.BoxedValue;

    private static bool SameValue(object? a, object? b) =>
        a is List<int> x && b is List<int> y ? x.SequenceEqual(y) : Equals(a, b);

    /// <summary>
    /// A composite value (lead move, holding tabs, side profile) changed in one member, for another object edited
    /// together: its own value with only the members that changed taken over.
    /// </summary>
    private static object? MergeChanged(object? before, object? after, object? other)
    {
        if (before == null || after == null || other == null || other.GetType() != after.GetType() || !IsRecord(after.GetType())) return after;
        var merged = CloneRecord(other);
        foreach (var p in after.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.SetMethod == null || p.GetIndexParameters().Length > 0 || p.Name == "EqualityContract") continue;
            var value = p.GetValue(after);
            if (!Equals(p.GetValue(before), value)) p.SetValue(merged, value);
        }
        return merged;
    }

    private IEnumerable<Node> NodesFor(object target, int depth, string prefix, Action<object>? replaceTarget)
    {
        // Several objects at once: the values all of them have.
        var multi = depth == 0 && ReferenceEquals(target, _target) && _others.Count > 0;
        foreach (var prop in target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!HasRow(target, prop)) continue;
            List<PropertyInfo>? counterparts = null;
            if (multi && (counterparts = Counterparts(prop)) == null) continue;

            var categoryKey = CategoryOf(prop);
            var category = Tr.T(categoryKey);
            var order = prop.GetCustomAttribute<ParamAttribute>()?.Order;
            var display = Tr.T(DisplayNameOf(prop));
            var desc = prop.GetCustomAttribute<DescriptionAttribute>()?.Description is { } d ? Tr.T(d) : null;
            var choices = prop.GetCustomAttribute<ChoicesAttribute>();
            var dynamicChoices = DynamicChoices?.Invoke(target, prop.Name);
            var suggestions = DynamicSuggestions?.Invoke(target, prop.Name);
            var key = prefix + prop.Name;
            var inactive = target is MachineOp inactiveOp && inactiveOp.InactiveReason(prop.Name) is { } why ? Tr.T(why) : null;

            if (typeof(ICamParam).IsAssignableFrom(prop.PropertyType))
            {
                var param = (ICamParam)prop.GetValue(target)!;
                var others = counterparts == null ? [] : _others.Select((o, i) => (Object: o, Param: (ICamParam)counterparts[i].GetValue(o)!)).ToList();
                var shown = ShownValue(target, prop.Name, param);
                yield return new Node
                {
                    Key = key, Display = display, Category = category, CategoryKey = categoryKey, Order = order, Description = desc, Type = param.ValueType,
                    // An Auto value as the toolpath gets it (from the stock), not the one last stored.
                    Get = () => ShownValue(target, prop.Name, param),
                    Set = v =>
                    {
                        var before = param.BoxedValue;
                        param.BoxedValue = v;
                        param.State = ParamState.Value;
                        param.RawXml = null;
                        // The others: the same value; of a composite only the member that was changed.
                        foreach (var (_, p) in others)
                        {
                            p.BoxedValue = IsCompositeType(param.ValueType) ? MergeChanged(before, v, p.BoxedValue) : v;
                            p.State = ParamState.Value;
                            p.RawXml = null;
                        }
                    },
                    Param = param, Depth = depth, Choices = dynamicChoices ?? choices?.GetChoices(target.GetType()),
                    Browse = choices is { Browse: true } || prop.Name == nameof(MachineOp.StartPoint) ? BrowseAction(target, prop) : null,
                    Suggestions = suggestions, Inactive = inactive,
                    Mixed = others.Any(o => !SameValue(ShownValue(o.Object, prop.Name, o.Param), shown)),
                    OtherParams = others.Select(o => o.Param).ToList(),
                };
                continue;
            }

            if (prop.PropertyType == typeof(List<int>))
            {
                // Id list (Primitive IDs): edited as text "6, 9, 13"; [...] selects interactively in the drawing.
                var listProp = prop;
                var owner = target;
                // With several objects: the lists of the others, set together with this one.
                var lists = counterparts == null ? [] : _others.Select((o, i) => (List<int>)counterparts[i].GetValue(o)!).ToList();
                var own = (List<int>)listProp.GetValue(owner)!;
                yield return new Node
                {
                    Key = key, Display = display, Category = category, CategoryKey = categoryKey, Order = order, Description = desc, Type = prop.PropertyType,
                    Get = () => listProp.GetValue(owner),
                    Set = v =>
                    {
                        if (v is List<int> ids)
                        {
                            foreach (var list in lists.Prepend((List<int>)listProp.GetValue(owner)!))
                            {
                                list.Clear();
                                list.AddRange(ids);
                            }
                        }
                        else
                        {
                            CollectionEditRequested?.Invoke(this, (owner, listProp));
                        }
                    },
                    Depth = depth,
                    Mixed = lists.Any(l => !l.SequenceEqual(own)),
                };
                continue;
            }

            if (prop.PropertyType == typeof(List<Vertex>) || prop.PropertyType == typeof(List<Point3>))
            {
                if (multi) continue;
                var listProp = prop;
                var owner = target;
                yield return new Node
                {
                    Key = key, Display = display, Category = category, CategoryKey = categoryKey, Order = order, Description = desc, Type = prop.PropertyType,
                    Get = () => listProp.GetValue(owner), Set = _ => CollectionEditRequested?.Invoke(this, (owner, listProp)), Depth = depth,
                };
                continue;
            }
            if (!IsEditableType(prop.PropertyType) && !IsCompositeType(prop.PropertyType)) continue;
            var canWrite = prop.SetMethod is { IsPublic: true };
            Action<object?>? setter = null;
            if (canWrite)
            {
                if (replaceTarget != null && IsRecord(target.GetType()))
                {
                    // Immutable record: clone with the changed member and hand back to the parent.
                    setter = v =>
                    {
                        var clone = CloneRecord(target);
                        prop.SetValue(clone, v);
                        replaceTarget(clone);
                    };
                }
                else if (counterparts != null)
                {
                    // Several objects: the value for all of them.
                    var all = counterparts;
                    setter = v =>
                    {
                        prop.SetValue(target, v);
                        for (var i = 0; i < _others.Count; i++)
                            if (all[i].SetMethod is { IsPublic: true }) all[i].SetValue(_others[i], v);
                    };
                }
                else
                {
                    setter = v => prop.SetValue(target, v);
                }
            }
            var value = prop.GetValue(target);
            yield return new Node
            {
                Key = key, Display = display, Category = category, CategoryKey = categoryKey, Order = order, Description = desc, Type = prop.PropertyType,
                Get = () => prop.GetValue(target), Set = setter, Depth = depth,
                Choices = dynamicChoices ?? choices?.GetChoices(target.GetType()),
                IsFontName = prop.GetCustomAttribute<FontNameAttribute>() != null,
                Suggestions = suggestions, Inactive = inactive,
                Mixed = counterparts != null && _others.Where((o, i) => !SameValue(counterparts[i].GetValue(o), value)).Any(),
            };
        }
    }

    private Action BrowseAction(object target, PropertyInfo prop) => () => BrowseRequested?.Invoke(this, (target, prop));

    private static bool IsRecord(Type t) => t.GetMethod("<Clone>$") != null;

    private static object CloneRecord(object r) => r.GetType().GetMethod("<Clone>$")!.Invoke(r, null)!;

    public static bool IsEditableType(Type t) =>
        t == typeof(string) || t == typeof(double) || t == typeof(int) || t == typeof(bool) || t.IsEnum ||
        t == typeof(Point3) || t == typeof(Point2) || t == typeof(RgbColor) || t == typeof(OptionalPoint) ||
        t == typeof(Matrix4) || Nullable.GetUnderlyingType(t) == typeof(string);

    // ------------------------------------------------------------------ layout

    /// <summary>
    /// Diagnostic (--set): sets a value of the shown object as typing it would (the text is parsed as the field parses
    /// it, the events are the same). False when the object has no such value.
    /// </summary>
    /// <summary>The label of a property as shown (translated), for a recorded tutorial to find its row; null if not shown.</summary>
    public string? DisplayNameFor(string key) => FindNode(key)?.Display;

    /// <summary>
    /// The row of a property by its key; a member of a composite as "Parent.Member" (one level), whose parent is then
    /// opened so that the row shows.
    /// </summary>
    private Node? FindNode(string key)
    {
        if (_target == null) return null;
        var nodes = NodesFor(_target, 0, "", null).ToList();
        var dot = key.IndexOf('.');
        if (dot < 0) return nodes.FirstOrDefault(n => n.Key == key);
        if (nodes.FirstOrDefault(n => n.Key == key[..dot]) is not { IsComposite: true } parent || parent.Get() is not { } value) return null;
        if (_expanded.Add(parent.Key)) Rebuild();
        Action<object>? replace = parent.Set == null ? null : v => Apply(parent, v);
        return NodesFor(value, parent.Depth + 1, parent.Key + ".", replace).FirstOrDefault(n => n.Key == key);
    }

    /// <summary>The text a value is shown with: for a choice of an enum its translated text, else the value as it is.</summary>
    public string ShownTextFor(string key, string text) =>
        FindNode(key) is { Type.IsEnum: true } node
            ? Tr.T(EnumText(node.Type, text))
            : text;

    public bool HasRowForDiagnostics(string key) => FindNode(key) != null;

    public bool SetForDiagnostics(string key, string text)
    {
        if (FindNode(key) is not { } node) return false;
        // "auto" as typed text: the calculated value, as the state button of the row sets it.
        if (text == "auto" && node.Param is { } param)
        {
            ValueChanging?.Invoke(this, EventArgs.Empty);
            param.State = ParamState.Auto;
            foreach (var other in node.OtherParams) other.State = ParamState.Auto;
            ValueChanged?.Invoke(this, node.Key);
            Rebuild();
            return true;
        }
        object? value = node.Type == typeof(bool) ? bool.Parse(text)
            : node.Type == typeof(int) ? int.Parse(text, Inv)
            : node.Type == typeof(double) ? double.Parse(text, NumberStyles.Float, Inv)
            : node.Type == typeof(Point2) ? ParsePoint(text).XY
            : node.Type == typeof(Point3) ? ParsePoint(text)
            : node.Type.IsEnum ? Enum.Parse(node.Type, text)
            : node.Type == typeof(List<int>) ? ParseIds(text)
            : node.Type == typeof(Matrix4) ? Matrix4.FromArray(text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, NumberStyles.Float, Inv)).ToArray())
            : text;
        Apply(node, value);
        return true;
    }

    private void Rebuild()
    {
        _rows.Children.Clear();
        _shownKeys.Clear();
        _help.Text = "";
        UpdateFilterBar();
        if (_target == null)
        {
            _title.Text = "";
            return;
        }
        _title.Text = Title ?? (_others.Count > 0
            // Several objects edited together: how many, by name.
            ? Tr.F("{0} objects: {1}", _others.Count + 1, string.Join(", ", _others.Prepend(_target).Take(12)
                .Select(o => o is Entity e ? Tr.F("{0} ({1})", Tr.T(e.TypeName), e.Id) : o.ToString())) + (_others.Count >= 12 ? ", …" : ""))
            : null) ?? _target switch
        {
            Entity e => Tr.F("{0} ({1})", Tr.T(e.TypeName), e.Id),
            MachineOp op => $"{Tr.T(op.DisplayType)}: {op.Name}",
            Layer l => Tr.F("Layer: {0}", l.Name),
            Part p => Tr.F("Part: {0}", p.Name),
            CadDocument d => Tr.F("Drawing: {0}", d.Name),
            MachiningOptions => Tr.T("Machining"),
            Services.AppSettings => Tr.T("Configuration"),
            // Settings objects may name themselves (ToString); otherwise the class name.
            _ => _target.ToString() is { } name && name != _target.GetType().ToString() ? Tr.T(name) : _target.GetType().Name,
        };

        var nodes = NodesFor(_target, 0, "", null).ToList();
        if (Searching) nodes = nodes.Where(Found).ToList();
        if (_sortToggle.IsChecked == true)
        {
            foreach (var n in nodes.OrderBy(n => n.Display)) AddNode(n);
        }
        else
        {
            var appearance = nodes.Select(n => n.CategoryKey).Distinct().ToList();
            var groups = nodes
                .Select((n, i) => (Node: n, Index: i))
                .GroupBy(x => x.Node.CategoryKey)
                .OrderBy(g => CategoryRank(g.Key, appearance.IndexOf(g.Key)))
                .Select(g => g.OrderBy(x => x.Node.Order ?? -1).ThenBy(x => x.Index).Select(x => x.Node).ToList());
            foreach (var group in groups)
            {
                AddHeading(group[0].Category, group[0].CategoryKey);
                if (IsClosed(group[0].CategoryKey)) continue;
                foreach (var n in group) AddNode(n);
            }
        }
        if (Searching && _shownKeys.Count == 0)
            _rows.Children.Add(new TextBlock { Text = Tr.T("No value with these words."), Margin = new Thickness(6), Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap });
    }

    /// <summary>
    /// Category order similar to CamBam: identification first (General), then what is machined and how
    /// (depth, cutting, tabs, lead moves, ...), feeds and machine settings, the tool last. Categories not in
    /// the lists keep their order of appearance between the two groups.
    /// </summary>
    private static readonly string[] TopCategories =
        ["General", "(Main)", "Part", "Depth", "Cutting", "Lathe", "Drilling", "Holding Tabs", "Lead Moves", "3D", "Boundary", "Back Face",
         "NC File", "Machining", "Stock", "Nesting"];

    private static readonly string[] BottomCategories = ["Feedrates", "Spindle", "Options", "G-Code", "Output", "Tool", "Misc"];

    public static int CategoryRank(string category, int appearance)
    {
        var top = Array.IndexOf(TopCategories, category);
        if (top >= 0) return top;
        var bottom = Array.IndexOf(BottomCategories, category);
        if (bottom >= 0) return 10_000 + bottom;
        return 1_000 + appearance;
    }

    /// <summary>Adds the row of a node (and of its parts when expanded); <paramref name="inactive"/>: the reason of a parent that has no effect.</summary>
    private void AddNode(Node node, string? inactive = null)
    {
        inactive = node.Inactive ?? inactive;
        _shownKeys.Add(node.Key);
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{NameColumnWidth},*"),
            MinHeight = 21,
        };
        var nameCell = new DockPanel { Background = Brushes.White };
        var indent = 4 + node.Depth * 12;

        if (node.IsComposite)
        {
            var expanded = IsOpen(node);
            var toggle = new Button
            {
                Content = expanded ? "−" : "+", Padding = new Thickness(0), Width = 14, Height = 14, MinHeight = 14, MinWidth = 14,
                FontSize = 10, Margin = new Thickness(indent - 2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            };
            toggle.Click += (_, _) =>
            {
                if (!_expanded.Remove(node.Key)) _expanded.Add(node.Key);
                Rebuild();
            };
            DockPanel.SetDock(toggle, Dock.Left);
            nameCell.Children.Add(toggle);
            indent = 0;
        }

        if (node.Param != null)
        {
            var glyph = StateGlyph(node);
            DockPanel.SetDock(glyph, Dock.Right);
            nameCell.Children.Add(glyph);
        }

        var name = new TextBlock
        {
            Text = node.Display, Margin = new Thickness(indent, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(name, inactive is null ? node.Description ?? node.Display : $"{inactive}\n\n{node.Description ?? node.Display}");
        nameCell.Children.Add(name);
        nameCell.PointerPressed += (_, _) => _help.Text = inactive is null ? $"{node.Display}\n{node.Description}" : $"{node.Display}\n{inactive}\n{node.Description}";

        var editor = CreateEditor(node);
        var editorCell = new Border
        {
            Child = editor,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)),
            BorderThickness = new Thickness(1, 0, 0, 0),
        };
        Grid.SetColumn(editorCell, 1);
        row.Children.Add(nameCell);
        row.Children.Add(editorCell);
        if (inactive != null)
        {
            // No effect with the other settings as they are: greyed out and in italics, the reason in the tooltip.
            row.Opacity = 0.45;
            name.FontStyle = FontStyle.Italic;
            ToolTip.SetTip(editorCell, inactive);
        }
        else if (DescriptionOnValues && node.Description != null)
            ToolTip.SetTip(editorCell, node.Description);

        _rows.Children.Add(new Border
        {
            Child = row,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xE8)),
            BorderThickness = new Thickness(0, 0, 0, 1),
        });

        if (node.IsComposite && IsOpen(node) && node.Get() is { } value)
        {
            Action<object>? replace = node.Set == null ? null : v => Apply(node, v);
            foreach (var child in NodesFor(value, node.Depth + 1, node.Key + ".", replace)) AddNode(child, inactive);
        }
    }

    private Control StateGlyph(Node node)
    {
        var p = node.Param!;
        var text = p.State switch { ParamState.Value => "V", ParamState.Auto => "A", _ => "D" };
        var b = new Button
        {
            Content = text, FontSize = 9, Padding = new Thickness(0), Width = 16, Height = 16, MinHeight = 16, MinWidth = 16,
            Margin = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Foreground = p.State == ParamState.Value ? Brushes.Black : Brushes.Gray,
        };
        ToolTip.SetTip(b, Tr.T("Default = inherited from style, Value = explicit, Auto = calculated"));
        var menu = new ContextMenu();
        foreach (var s in Enum.GetValues<ParamState>())
        {
            var item = new MenuItem { Header = Tr.T(s.ToString()), IsChecked = p.State == s, ToggleType = MenuItemToggleType.Radio };
            item.Click += (_, _) =>
            {
                ValueChanging?.Invoke(this, EventArgs.Empty);
                p.State = s;
                foreach (var other in node.OtherParams) other.State = s;
                ValueChanged?.Invoke(this, node.Key);
                Rebuild();
            };
            menu.Items.Add(item);
        }
        b.ContextMenu = menu;
        b.Click += (_, _) => menu.Open(b);
        return b;
    }

    private void Apply(Node node, object? value)
    {
        if (node.Set == null) return;
        ValueChanging?.Invoke(this, EventArgs.Empty);
        try
        {
            node.Set(value);
        }
        catch (Exception ex)
        {
            _help.Text = Tr.F("Invalid value: {0}", ex.InnerException?.Message ?? ex.Message);
            return;
        }
        ValueChanged?.Invoke(this, node.Key);
        Dispatcher(() => Rebuild());
    }

    private static void Dispatcher(Action a) => Avalonia.Threading.Dispatcher.UIThread.Post(a);

    // ------------------------------------------------------------------ editors

    private Control CreateEditor(Node node)
    {
        var value = node.Get();
        var t = node.Type;
        var isDefault = node.Param is { State: ParamState.Default };
        var readOnly = node.Set == null;

        if (t == typeof(List<Vertex>) || t == typeof(List<Point3>))
        {
            var count = (value as System.Collections.ICollection)?.Count ?? 0;
            var panel = new DockPanel();
            var button = new Button { Content = "...", Padding = new Thickness(6, 0), MinHeight = 18, Margin = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(button, Tr.T("Edit points"));
            button.Click += (_, _) => node.Set?.Invoke(null);
            DockPanel.SetDock(button, Dock.Right);
            panel.Children.Add(button);
            panel.Children.Add(new TextBlock { Text = Tr.F("({0} points)", count), Margin = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center });
            return panel;
        }

        if (t == typeof(List<int>))
        {
            var panel = new DockPanel();
            var button = new Button { Content = "...", Padding = new Thickness(6, 0), MinHeight = 18, Margin = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(button, Tr.T("Select in the drawing"));
            button.Click += (_, _) => node.Set?.Invoke(null);
            DockPanel.SetDock(button, Dock.Right);
            panel.Children.Add(button);
            var ids = (value as List<int>) ?? [];
            panel.Children.Add(TextEditor(node, node.Mixed ? "" : string.Join(", ", ids), readOnly, isDefault, s => ParseIds(s)));
            return panel;
        }

        if (node.IsComposite)
            // Summaries are enum names ("None", "Automatic") or values ("10 x 20 x 5", "(none)").
            return new TextBlock { Text = !node.Mixed && value?.ToString() is { } summary ? Tr.T(Humanize(summary)) : "", Margin = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray };

        if (t == typeof(bool))
        {
            var cb = new CheckBox { IsChecked = node.Mixed ? null : value is true, IsEnabled = !readOnly, Margin = new Thickness(4, 0), MinHeight = 18, Padding = new Thickness(2, 0) };
            cb.IsCheckedChanged += (_, _) => Apply(node, cb.IsChecked == true);
            return cb;
        }

        if (node.IsFontName && !readOnly) return FontEditor(node, value as string ?? "");

        if (t.IsEnum && t.IsDefined(typeof(FlagsAttribute), false)) return FlagsEditor(node, t, value, readOnly, isDefault);

        if (t.IsEnum || node.Choices != null)
        {
            // (value, display text): enum members are shown humanized and translated ("DepthFirst" → "Depth First").
            var choices = node.Choices ?? Enum.GetNames(t)
                .Select(n => new KeyValuePair<string, string>(n, Tr.T(EnumText(t, n)))).ToList();
            var current = value?.ToString() ?? "";
            if (node.Choices != null) choices = ChoicesWithCurrent(choices, current);
            // Different values of the objects edited together: nothing chosen, any choice goes to all of them.
            if (node.Mixed) current = "\0mixed";
            // A value from the file that BamCam does not know (issue 14): shown as it is, not as the stand-in default.
            var unknown = node.Param?.UnknownText;
            if (unknown != null)
            {
                current = "\0unknown";
                choices = choices.Prepend(new KeyValuePair<string, string>(current, Tr.F("{0} (unknown to BamCam)", unknown))).ToList();
            }
            var combo = new ComboBox
            {
                ItemsSource = choices.Select(c => c.Value).ToList(),
                SelectedIndex = choices.ToList().FindIndex(c => c.Key == current), IsEnabled = !readOnly,
                HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 20, Padding = new Thickness(4, 0),
                BorderThickness = new Thickness(0), FontStyle = isDefault ? FontStyle.Italic : FontStyle.Normal,
                Foreground = unknown != null ? Brushes.Red : isDefault ? Brushes.Gray : Brushes.Black,
            };
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedIndex < 0) return;
                var selected = choices[combo.SelectedIndex].Key;
                if (selected != current) Apply(node, t.IsEnum ? Enum.Parse(t, selected) : selected);
            };
            if (node.Browse is not { } browse) return combo;
            var panel = new DockPanel();
            var button = new Button { Content = "...", Padding = new Thickness(6, 0), MinHeight = 18, Margin = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(button, Tr.T("Show and edit the entries"));
            button.Click += (_, _) => browse();
            DockPanel.SetDock(button, Dock.Right);
            panel.Children.Add(button);
            panel.Children.Add(combo);
            return panel;
        }

        if (t == typeof(RgbColor) && value is RgbColor color)
        {
            var panel = new DockPanel();
            var swatch = new Border
            {
                Width = 18, Height = 12, Margin = new Thickness(4, 0), BorderBrush = Brushes.Black, BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)),
            };
            DockPanel.SetDock(swatch, Dock.Left);
            panel.Children.Add(swatch);
            if (!readOnly)
            {
                // Choose by clicking: the swatch or [...] opens the colour window.
                async void Choose()
                {
                    if (TopLevel.GetTopLevel(this) is not Window owner) return;
                    if (await Views.ColorDialog.Pick(owner, color) is { } picked && picked != color) Apply(node, picked);
                }
                swatch.Cursor = new Cursor(StandardCursorType.Hand);
                swatch.PointerPressed += (_, _) => Choose();
                var button = new Button { Content = "...", Padding = new Thickness(6, 0), MinHeight = 18, Margin = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
                ToolTip.SetTip(button, Tr.T("Choose colour"));
                button.Click += (_, _) => Choose();
                DockPanel.SetDock(button, Dock.Right);
                panel.Children.Add(button);
            }
            panel.Children.Add(TextEditor(node, color.ToString(), readOnly, isDefault, s =>
            {
                var parts = s.Split(',');
                if (parts.Length < 3) throw new FormatException(Tr.T("Expected r,g,b"));
                return new RgbColor(byte.Parse(parts[0].Trim(), Inv), byte.Parse(parts[1].Trim(), Inv), byte.Parse(parts[2].Trim(), Inv));
            }));
            return panel;
        }

        string text = value switch
        {
            _ when node.Mixed => "",
            null => "",
            double d => d.ToString("0.######", Inv),
            Point3 p => $"{F(p.X)},{F(p.Y)},{F(p.Z)}",
            Point2 p => $"{F(p.X)},{F(p.Y)}",
            OptionalPoint op => op.Point is { } pp ? $"{F(pp.X)},{F(pp.Y)},{F(pp.Z)}" : "",
            Matrix4 m => DescribeTransform(m),
            _ => Convert.ToString(value, Inv) ?? "",
        };

        if (t == typeof(Matrix4))
        {
            // The 16 numbers are shown; [...] edits them as scale, rotation and move.
            var shown = TextEditor(node, text, true, isDefault, s => s);
            if (readOnly || value is not Matrix4 matrix) return shown;
            var panel = new DockPanel();
            var button = new Button { Content = "...", Padding = new Thickness(6, 0), MinHeight = 18, Margin = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(button, Tr.T("Edit: scale, rotate, move, mirror"));
            button.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(this) is not Window owner) return;
                if (await Views.TransformDialog.Edit(owner, matrix) is { } edited && edited != matrix) Apply(node, edited);
            };
            DockPanel.SetDock(button, Dock.Right);
            panel.Children.Add(button);
            panel.Children.Add(shown);
            return panel;
        }

        Func<string, object?> parse = t switch
        {
            _ when t == typeof(double) => s => double.Parse(s, NumberStyles.Float, Inv),
            _ when t == typeof(int) => s => int.Parse(s, NumberStyles.Integer, Inv),
            _ when t == typeof(Point3) => s => ParsePoint(s),
            _ when t == typeof(Point2) => s => ParsePoint(s).XY,
            _ when t == typeof(OptionalPoint) => s => string.IsNullOrWhiteSpace(s) ? OptionalPoint.None : new OptionalPoint(ParsePoint(s)),
            _ => s => s,
        };
        var editor = TextEditor(node, text, readOnly, isDefault, parse);
        if (!readOnly && t == typeof(OptionalPoint) && node.Browse is { } clickPoint)
        {
            var panel = new DockPanel();
            var button = new Button { Content = "...", Padding = new Thickness(6, 0), MinHeight = 18, Margin = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(button, Tr.T("Click the point in the drawing"));
            button.Click += (_, _) => clickPoint();
            DockPanel.SetDock(button, Dock.Right);
            panel.Children.Add(button);
            panel.Children.Add(editor);
            return panel;
        }
        if (readOnly || node.Suggestions is not { Count: > 0 } suggestions) return editor;
        // A ▾ button with values to pick (the tools of the libraries); typing any value still works.
        var pick = new Button { Content = "▾", Padding = new Thickness(6, 0), MinHeight = 18, Margin = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(pick, Tr.T("Choose from the list"));
        pick.Click += (_, _) =>
        {
            var menu = new ContextMenu { MaxHeight = 420 };
            foreach (var (value, label) in suggestions)
            {
                var item = new MenuItem { Header = label, FontWeight = Equals(value, node.Get()) ? FontWeight.SemiBold : FontWeight.Normal };
                item.Click += (_, _) => Apply(node, value);
                menu.Items.Add(item);
            }
            menu.Open(pick);
        };
        var withPick = new DockPanel();
        DockPanel.SetDock(pick, Dock.Right);
        withPick.Children.Add(pick);
        withPick.Children.Add(editor);
        return withPick;
    }

    /// <summary>
    /// A transform in words: "Mirror Y", "Scale 2, 2, 1; Rotate 30°; Move 5, 0, 0". Matrices that also turn about X or Y
    /// are shown as their 16 numbers.
    /// </summary>
    public static string DescribeTransform(Matrix4 m)
    {
        if (m.IsIdentity) return Tr.T("Identity");
        if (TransformParts.From(m) is not { } p) return string.Join(" ", m.ToArray().Select(F));
        var parts = new List<string>();
        if (p is { ScaleX: 1, ScaleY: -1, ScaleZ: 1 }) parts.Add(Tr.T("Mirror Y"));
        else if (p is { ScaleX: -1, ScaleY: 1, ScaleZ: 1 }) parts.Add(Tr.T("Mirror X"));
        else if (p is not { ScaleX: 1, ScaleY: 1, ScaleZ: 1 }) parts.Add(Tr.F("Scale {0}, {1}, {2}", F(p.ScaleX), F(p.ScaleY), F(p.ScaleZ)));
        if (p.RotateZ != 0) parts.Add(Tr.F("Rotate {0}°", F(p.RotateZ)));
        if (p is not { MoveX: 0, MoveY: 0, MoveZ: 0 }) parts.Add(Tr.F("Move {0}, {1}, {2}", F(p.MoveX), F(p.MoveY), F(p.MoveZ)));
        return string.Join("; ", parts);
    }

    private static List<string>? _fontNames;

    /// <summary>Font families beside those of the system (the browser version).</summary>
    public static IReadOnlyList<string> MoreFonts
    {
        get;
        set
        {
            field = value;
            _fontNames = null;
        }
    } = [];

    /// <summary>Installed font families, sorted (read once).</summary>
    private static List<string> FontNames() => _fontNames ??=
        FontManager.Current.SystemFonts.Select(f => f.Name).Concat(MoreFonts).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>The members of a flags value, translated and joined ("Flood coolant, Dust extraction"); "None" for none.</summary>
    public static string FlagsText(Type t, object? value)
    {
        var bits = value == null ? 0 : Convert.ToInt64(value);
        var names = Enum.GetValues(t).Cast<object>().Where(v => Convert.ToInt64(v) is var b && b != 0 && (bits & b) == b)
            .Select(v => Tr.T(EnumText(t, v.ToString()!))).ToList();
        return names.Count > 0 ? string.Join(", ", names) : Tr.T(EnumText(t, Enum.GetName(t, 0) ?? "None"));
    }

    /// <summary>
    /// A flags value (several devices at once): a drop-down with a check box for each member, applied when it closes.
    /// </summary>
    private Control FlagsEditor(Node node, Type t, object? value, bool readOnly, bool isDefault)
    {
        var button = new DropDownButton
        {
            Content = new TextBlock { Text = node.Mixed ? "" : FlagsText(t, value), TextTrimming = TextTrimming.CharacterEllipsis },
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            MinHeight = 20, Padding = new Thickness(4, 0), BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            IsEnabled = !readOnly, FontStyle = isDefault ? FontStyle.Italic : FontStyle.Normal,
            Foreground = isDefault ? Brushes.Gray : Brushes.Black,
        };
        var start = value == null ? 0 : Convert.ToInt64(value);
        var list = new StackPanel { Margin = new Thickness(4) };
        var boxes = new List<(CheckBox Box, long Bit)>();
        foreach (var member in Enum.GetValues(t).Cast<object>())
        {
            var bit = Convert.ToInt64(member);
            if (bit == 0) continue;
            var box = new CheckBox { Content = Tr.T(EnumText(t, member.ToString()!)), IsChecked = (start & bit) == bit };
            boxes.Add((box, bit));
            list.Children.Add(box);
        }
        var flyout = new Flyout { Content = list, Placement = PlacementMode.BottomEdgeAlignedLeft };
        flyout.Closed += (_, _) =>
        {
            var bits = boxes.Where(b => b.Box.IsChecked == true).Aggregate(0L, (a, b) => a | b.Bit);
            if (bits != start) Apply(node, Enum.ToObject(t, bits));
        };
        button.Flyout = flyout;
        return button;
    }

    /// <summary>Drop-down of the installed fonts, each shown in its own typeface; unknown names stay selectable.</summary>
    private Control FontEditor(Node node, string current)
    {
        var names = FontNames().ToList();
        if (current.Length > 0 && !names.Contains(current, StringComparer.OrdinalIgnoreCase)) names.Insert(0, current);
        var combo = new ComboBox
        {
            ItemsSource = names,
            SelectedItem = names.FirstOrDefault(n => n.Equals(current, StringComparison.OrdinalIgnoreCase)),
            HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 20, Padding = new Thickness(4, 0),
            BorderThickness = new Thickness(0), MaxDropDownHeight = 360,
            // Bound (not fixed) values: the list recycles its rows while scrolling and may build them without an item.
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((_, _) =>
            {
                var tb = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
                tb.Bind(TextBlock.TextProperty, new Avalonia.Data.Binding("."));
                tb.Bind(TextBlock.FontFamilyProperty, new Avalonia.Data.Binding(".") { Converter = FontNameConverter.Instance });
                return tb;
            }, supportsRecycling: true),
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is string s && !s.Equals(current, StringComparison.Ordinal)) Apply(node, s);
        };
        combo.GotFocus += (_, _) => _help.Text = $"{node.Display}\n{node.Description}";
        return combo;
    }

    /// <summary>Font name → FontFamily for the preview; empty or missing names give the default font.</summary>
    private sealed class FontNameConverter : Avalonia.Data.Converters.IValueConverter
    {
        public static readonly FontNameConverter Instance = new();

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is string { Length: > 0 } name ? new FontFamily(name) : FontFamily.Default;

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private static string F(double v) => v.ToString("0.######", Inv);

    /// <summary>
    /// Adds a stored value that is not in the list (a post processor of another computer), marked as not found:
    /// the list shows what the file holds, instead of an empty field.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ChoicesWithCurrent(IReadOnlyList<KeyValuePair<string, string>> choices, string current) =>
        current.Length == 0 || choices.Any(c => c.Key == current)
            ? choices
            : [.. choices, new KeyValuePair<string, string>(current, Tr.F("{0} (not found)", current))];

    /// <summary>"6, 9, 13" (also separated by spaces or semicolons, optionally in braces) → ids.</summary>
    public static List<int> ParseIds(string s)
    {
        var ids = new List<int>();
        foreach (var part in s.Split([',', ';', ' ', '\t', '{', '}', '[', ']'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, Inv, out var id) || id < 0)
                throw new FormatException(Tr.T("Expected object IDs separated by commas, e.g. 6, 9, 13"));
            if (!ids.Contains(id)) ids.Add(id);
        }
        return ids;
    }

    private static Point3 ParsePoint(string s)
    {
        var parts = s.Split(',', ';');
        double P(int i) => i < parts.Length && parts[i].Trim().Length > 0 ? double.Parse(parts[i].Trim(), NumberStyles.Float, Inv) : 0;
        if (parts.Length < 2) throw new FormatException(Tr.T("Expected x,y[,z]"));
        return new Point3(P(0), P(1), P(2));
    }

    private Control TextEditor(Node node, string text, bool readOnly, bool isDefault, Func<string, object?> parse)
    {
        var box = new TextBox
        {
            Text = text, IsReadOnly = readOnly, Classes = { "cell" },
            FontStyle = isDefault ? FontStyle.Italic : FontStyle.Normal,
            Foreground = readOnly || isDefault ? Brushes.Gray : Brushes.Black,
        };
        void Commit()
        {
            if (readOnly || box.Text == text) return;
            try
            {
                var committed = box.Text;
                var value = parse(committed ?? "");
                // Enter and then losing the focus must not apply the same text twice (a second undo step and message);
                // remembered before applying, because applying may open a question that takes the focus away.
                text = committed ?? "";
                Apply(node, value);
            }
            catch (Exception ex)
            {
                _help.Text = Tr.F("Invalid value for {0}: {1}", node.Display, ex.Message);
                box.Text = text;
            }
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                box.Text = text;
                e.Handled = true;
            }
        };
        box.LostFocus += (_, _) => Commit();
        box.GotFocus += (_, _) => _help.Text = $"{node.Display}\n{node.Description}";
        return box;
    }
}
