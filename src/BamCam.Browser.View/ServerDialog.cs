using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BamCam.App.Views;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App;

/// <summary>Opening and saving on the server: its folders and files, with a button for the files of this computer.</summary>
internal sealed class ServerDialog : Window
{
    private sealed record Row(string Name, bool IsFolder, ServerFile? File);

    /// <summary>The folder of the last file chosen.</summary>
    private static string _last = "";

    private readonly ServerStorage _server;
    private readonly bool _saving;
    private readonly string? _extension;
    private readonly IReadOnlyList<FilePickerFileType> _types;
    private readonly ListBox _list = new() { Height = 320 };
    private readonly TextBlock _where = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.PrefixCharacterEllipsis };
    private readonly TextBlock _note = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly TextBox _name = new();
    private readonly ComboBox _type = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _up = new() { Content = "↑" };
    private string _folder;
    private ServerFolder _content = new([], []);
    private int _loading;

    /// <summary>What was chosen: path on the server; null when cancelled.</summary>
    public string? Chosen { get; private set; }

    /// <summary>Saving: the file exists and may be overwritten.</summary>
    public bool Overwrites { get; private set; }

    /// <summary>The user wants a file of this computer instead.</summary>
    public bool ThisComputer { get; private set; }

    /// <param name="saveAs">The suggested name when saving, null when opening.</param>
    public ServerDialog(ServerStorage server, string title, string? folder, IReadOnlyList<FilePickerFileType>? types, string? saveAs = null, string? extension = null)
    {
        (_server, _saving, _extension, _folder) = (server, saveAs != null, extension?.TrimStart('.'), folder ?? _last);
        _types = types is { Count: > 0 } ? types : [new FilePickerFileType(T("All files")) { Patterns = ["*"] }];
        (Title, Width, SizeToContent, CanResize) = (title, 560, SizeToContent.Height, false);
        _name.Text = saveAs;
        _type.ItemsSource = _types.Select(t => t.Name).ToList();
        _type.SelectedIndex = 0;
        _type.SelectionChanged += (_, _) => ShowRows();
        ToolTip.SetTip(_up, T("Up one folder"));
        _up.Click += async (_, _) => await Show(_folder.Contains('/') ? _folder[.._folder.LastIndexOf('/')] : "");
        _list.ItemTemplate = new FuncDataTemplate<Row>((row, _) => row == null ? null : Line(row));
        _list.SelectionChanged += (_, _) =>
        {
            if (_saving && _list.SelectedItem is Row { IsFolder: false } row) _name.Text = row.Name;
        };
        _list.DoubleTapped += async (_, _) => await Accept(fromList: true);

        var newFolder = new Button { Content = T("New Folder...") };
        newFolder.Click += async (_, _) => await NewFolder();
        var accept = new Button { Content = _saving ? T("Save") : T("Open"), IsDefault = true, MinWidth = 80 };
        accept.Click += async (_, _) => await Accept(fromList: !_saving || _list.IsKeyboardFocusWithin && _list.SelectedItem is Row { IsFolder: true });
        var cancel = new Button { Content = T("Cancel"), IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();
        var computer = new Button { Content = _saving ? T("On This Computer...") : T("From This Computer...") };
        computer.Click += (_, _) =>
        {
            ThisComputer = true;
            Close();
        };

        var top = new DockPanel { Children = { Docked(_up, Dock.Left), Docked(newFolder, Dock.Right), _where } };
        _where.Margin = new Avalonia.Thickness(8, 0);
        var buttons = new DockPanel
        {
            LastChildFill = false,
            Children = { Docked(computer, Dock.Left), Docked(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { accept, cancel } }, Dock.Right) },
        };
        var panel = new StackPanel { Margin = new Avalonia.Thickness(12), Spacing = 8, Children = { top, _list, _note } };
        if (_saving) panel.Children.Add(Labelled(T("File name:"), _name));
        panel.Children.Add(Labelled(T("File type:"), _type));
        panel.Children.Add(buttons);
        Content = panel;
        Opened += async (_, _) =>
        {
            if (_saving)
            {
                _name.Focus();
                _name.SelectionStart = 0;
                _name.SelectionEnd = Path.GetFileNameWithoutExtension(_name.Text ?? "").Length;
            }
            else _list.Focus();
            await Show(_folder);
        };
    }

    private static Control Docked(Control control, Dock side)
    {
        DockPanel.SetDock(control, side);
        return control;
    }

    private static DockPanel Labelled(string label, Control control) =>
        new() { Children = { Docked(new TextBlock { Text = label, Width = 80, VerticalAlignment = VerticalAlignment.Center }, Dock.Left), control } };

    private static DockPanel Line(Row row)
    {
        var line = new DockPanel();
        if (row.File is { } file)
        {
            line.Children.Add(Docked(new TextBlock { Text = file.Modified.ToLocalTime().ToString("g"), Width = 130, TextAlignment = TextAlignment.Right, Foreground = Brushes.DimGray }, Dock.Right));
            line.Children.Add(Docked(new TextBlock { Text = file.Size < 1024 ? $"{file.Size} B" : $"{file.Size / 1024.0:N0} KB", Width = 80, TextAlignment = TextAlignment.Right, Foreground = Brushes.DimGray }, Dock.Right));
        }
        line.Children.Add(new TextBlock { Text = row.IsFolder ? row.Name + "/" : row.Name, FontWeight = row.IsFolder ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis });
        return line;
    }

    private async Task Show(string folder)
    {
        var turn = ++_loading;
        try
        {
            var content = await BrowserFiles.Instance.Call(() => _server.List(folder));
            // Remembered from before, and gone by now: the top one.
            if (content == null && folder.Length > 0) (folder, content) = ("", await _server.List(""));
            if (turn != _loading) return;
            (_folder, _content) = (folder, content ?? new([], []));
            Note(null);
        }
        catch (Exception e) when (BrowserFiles.IsServerError(e))
        {
            if (turn == _loading) Note(BrowserFiles.Reason(e));
            return;
        }
        _where.Text = T("Server") + " / " + _folder.Replace("/", " / ");
        _up.IsEnabled = _folder.Length > 0;
        ShowRows();
    }

    private void ShowRows()
    {
        var patterns = _types[Math.Max(0, _type.SelectedIndex)].Patterns ?? ["*"];
        bool Fits(string name) => patterns.Any(p => p is "*" or "*.*" || p.StartsWith("*.", StringComparison.Ordinal) && name.EndsWith(p[1..], StringComparison.OrdinalIgnoreCase));
        _list.ItemsSource = _content.Folders.Select(f => new Row(f, true, null)).Concat(_content.Files.Where(f => Fits(f.Name)).Select(f => new Row(f.Name, false, f))).ToList();
    }

    private void Note(string? text) => (_note.Text, _note.IsVisible) = (text, text != null);

    private string Inside(string name) => _folder.Length == 0 ? name : _folder + "/" + name;

    private async Task NewFolder()
    {
        if (await Dialogs.Prompt(this, T("New Folder"), T("Name:"), remember: false) is not { Length: > 0 } name) return;
        name = name.Trim();
        if (!ServerStorage.ValidName(name))
        {
            Note(F("'{0}' cannot be used as a name.", name));
            return;
        }
        try
        {
            if (!await BrowserFiles.Instance.Call(() => _server.CreateFolder(Inside(name))))
            {
                Note(F("There is already something named '{0}'.", name));
                return;
            }
            await Show(Inside(name));
        }
        catch (Exception e) when (BrowserFiles.IsServerError(e)) { Note(BrowserFiles.Reason(e)); }
    }

    private async Task Accept(bool fromList)
    {
        if (fromList)
        {
            if (_list.SelectedItem is not Row row) return;
            if (row.IsFolder)
            {
                await Show(Inside(row.Name));
                return;
            }
            if (!_saving)
            {
                Take(row.Name);
                return;
            }
        }
        var name = (_name.Text ?? "").Trim();
        if (_extension is { Length: > 0 } && name.Length > 0 && !Path.HasExtension(name)) name += "." + _extension;
        if (!ServerStorage.ValidName(name))
        {
            Note(F("'{0}' cannot be used as a name.", name));
            return;
        }
        // Asked again: the list may be some minutes old.
        await Show(_folder);
        if (_note.IsVisible) return;
        if (_content.Folders.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            Note(F("There is already something named '{0}'.", name));
            return;
        }
        if (_content.Files.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } there)
        {
            if (await Dialogs.Ask(this, Title ?? "BamCam", F("{0}\nalready exists. Overwrite it?", there.Name), withCancel: false) != true) return;
            (name, Overwrites) = (there.Name, true);
        }
        Take(name);
    }

    private void Take(string name)
    {
        Chosen = Inside(name);
        _last = _folder;
        Close();
    }
}
