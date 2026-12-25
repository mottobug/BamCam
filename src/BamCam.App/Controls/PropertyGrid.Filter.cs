using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BamCam.App.Services;
using BamCam.Core.Cam;
using BamCam.Core.Localization;

namespace BamCam.App.Controls;

/// <summary>Fewer rows at a time: groups that fold up with a click on their heading, and a search field.</summary>
public sealed partial class PropertyGrid
{
    private readonly DockPanel _filterBar = new() { Margin = new Thickness(2, 0, 2, 2), IsVisible = false };
    private readonly TextBox _search = new() { MinHeight = 22, Padding = new Thickness(4, 1), FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _clearSearch = new() { Content = "×", Padding = new Thickness(5, 0), MinHeight = 18, FontSize = 12, IsVisible = false };

    /// <summary>Closed groups of a grid without <see cref="ViewSettings"/> (dialogs): not kept.</summary>
    private readonly HashSet<string> _closedHere = [];
    private Func<PropertyViewSettings>? _viewSettings;

    /// <summary>
    /// Gives the settings that the closed groups and the question mark are kept in, and adds the search field. Null
    /// (dialogs with a few values): no search field, nothing is kept.
    /// </summary>
    public Func<PropertyViewSettings>? ViewSettings
    {
        get => _viewSettings;
        set
        {
            _viewSettings = value;
            Rebuild();
        }
    }

    /// <summary>Raised after the user changed <see cref="ViewSettings"/> (a group closed or opened, the question mark).</summary>
    public event EventHandler? ViewSettingsChanged;

    /// <summary>The words searched for; empty = no search.</summary>
    public string SearchText
    {
        get => _search.Text ?? "";
        set => _search.Text = value;
    }

    private bool Searching => _viewSettings != null && !string.IsNullOrWhiteSpace(_search.Text);

    private void BuildFilterBar()
    {
        _search.InnerRightContent = _clearSearch;
        _filterBar.Children.Add(_search);

        _search.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty) return;
            _clearSearch.IsVisible = SearchText.Length > 0;
            Rebuild();
        };
        _search.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || SearchText.Length == 0) return;
            _search.Text = "";
            e.Handled = true;
        };
        _clearSearch.Click += (_, _) => _search.Text = "";
        // The question mark: description and search field, both or neither (the search field always there was in the way).
        _helpToggle.Click += (_, _) => ShowHelp(_helpToggle.IsChecked == true);
    }

    /// <summary>
    /// Shows or hides the description and the search field, and keeps it in the settings. Hiding ends a search: no value
    /// may be missing without a visible reason.
    /// </summary>
    public void ShowHelp(bool show)
    {
        if (!show) _search.Text = "";
        if (_viewSettings?.Invoke() is { } view)
        {
            view.SearchAndHelp = show;
            ViewSettingsChanged?.Invoke(this, EventArgs.Empty);
        }
        else _helpToggle.IsChecked = show;
        Rebuild();
    }

    /// <summary>Whether the search field is there.</summary>
    public bool SearchShown => _filterBar.IsVisible;

    /// <summary>Texts (the language can change) and state of the bar.</summary>
    private void UpdateFilterBar()
    {
        if (_viewSettings?.Invoke() is not { } view) return;
        ToolTip.SetTip(_helpToggle, Tr.T("Show or hide the search field and the description of the values."));
        _helpToggle.IsChecked = view.SearchAndHelp;
        _filterBar.IsVisible = view.SearchAndHelp;
        _search.Watermark = Tr.T("Search");
        ToolTip.SetTip(_search, Tr.T("Show only the values with these words in their name or group, also those of closed groups. Esc clears the search."));
    }

    // ------------------------------------------------------------------ search

    /// <summary>Every word somewhere in the name (translated or as in CamBam), the group, or a member of a composite value.</summary>
    private bool Found(Node node) => FoundItself(node) || FoundInside(node);

    private bool FoundItself(Node node)
    {
        var text = $"{node.Display} {Humanize(node.Key)} {node.Key} {node.Category}";
        return SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase));
    }

    private bool FoundInside(Node node) =>
        node.IsComposite && node.Get() is { } value && NodesFor(value, node.Depth + 1, node.Key + ".", null).Any(Found);

    /// <summary>A composite value whose member was found is open while searching.</summary>
    private bool IsOpen(Node node) => _expanded.Contains(node.Key) || Searching && node.IsComposite && !FoundItself(node) && FoundInside(node);

    // ------------------------------------------------------------------ groups

    private ICollection<string> ClosedGroups => _viewSettings?.Invoke().ClosedGroups ?? (ICollection<string>)_closedHere;

    /// <summary>A group closed for one operation is closed for all of them; other objects have their own, by kind.</summary>
    private string GroupKey(string category) => _target is MachineOp or null ? category : $"{_target.GetType().Name}/{category}";

    /// <summary>Whether a group (untranslated category) is folded up; a search shows what it finds in any group.</summary>
    public bool IsClosed(string category) => !Searching && ClosedGroups.Contains(GroupKey(category));

    /// <summary>Folds a group (untranslated category) up or opens it again, as a click on its heading.</summary>
    public void ToggleGroup(string category)
    {
        var (groups, key) = (ClosedGroups, GroupKey(category));
        if (!groups.Remove(key)) groups.Add(key);
        ViewSettingsChanged?.Invoke(this, EventArgs.Empty);
        Rebuild();
    }

    /// <summary>The heading of a group with its arrow; a click anywhere on it folds the group up or opens it.</summary>
    private void AddHeading(string text, string category)
    {
        var arrow = new Avalonia.Controls.Shapes.Polygon
        {
            Points = IsClosed(category) ? [new(0, 0), new(5, 4), new(0, 8)] : [new(0, 0), new(8, 0), new(4, 5)],
            Fill = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        row.Children.Add(new Panel { Width = 10, Children = { arrow } });
        row.Children.Add(new TextBlock { Text = text, FontWeight = FontWeight.SemiBold });
        var heading = new Border { Background = new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE4)), Padding = new Thickness(3, 2), Child = row };
        if (!Searching)
        {
            heading.PointerEntered += (_, _) => heading.Cursor ??= new Cursor(StandardCursorType.Hand);
            heading.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(heading).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                // A value just typed is taken over first (its field loses the focus), then the rows are built anew.
                Focusable = true;
                Focus();
                Dispatcher(() => ToggleGroup(category));
            };
        }
        _rows.Children.Add(heading);
    }

    /// <summary>Keys of the rows shown now, members of open composites included (tests).</summary>
    public IReadOnlyList<string> ShownKeys => _shownKeys;

    private readonly List<string> _shownKeys = [];
}
