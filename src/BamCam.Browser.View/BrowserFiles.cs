using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App;

/// <summary>A file chosen in a dialog: a copy in the memory of the page, which BamCam reads and writes as any file.</summary>
public sealed class BrowserFile(string path)
{
    public string Name => Path.GetFileName(path);
    public string TryGetLocalPath() => path;
}

/// <summary>
/// The file dialogs. The browser gives no paths: a chosen file is copied into <see cref="Folder"/>. What BamCam writes
/// there goes to the file chosen in the browser, or, when the browser has none for it, to the downloads.
/// The folder and the settings are kept for the next visit.
/// </summary>
public sealed partial class BrowserFiles
{
    public static BrowserFiles Instance { get; } = new();

    /// <summary>Drawings, G-code and everything else the user opens and saves.</summary>
    public static string Folder { get; set; } = "/files";

    /// <summary>The examples: what BamCam writes beside one (its G-code) goes to the user as well.</summary>
    private static string Examples => Views.MainWindow.ExamplesFolder;

    private readonly Dictionary<string, IStorageFile> _chosen = [];
    private readonly Dictionary<string, (DateTime Time, long Length)> _known = [];
    private readonly HashSet<string> _writing = [];
    private string? _startFolder;

    private static IStorageProvider? Dialogs => Avalonia.Controls.TopLevel.GetTopLevel(Desktop.Current)?.StorageProvider;

    /// <summary>Starts looking after files that BamCam writes. Those there now are not new.</summary>
    public void Watch()
    {
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory(ServerRoot);
        WatchServer();
        foreach (var file in Watched()) _known[file.FullName] = (file.LastWriteTimeUtc, file.Length);
        DispatcherTimer.Run(() =>
        {
            Check();
            return true;
        }, TimeSpan.FromMilliseconds(400), DispatcherPriority.Background);
    }

    /// <summary>BamCam is closing: what was written last is kept as well.</summary>
    public void Leave()
    {
        Check();
        BrowserHost.Current.Closed();
    }

    private static IEnumerable<FileInfo> Watched() =>
        new[] { Folder, ServerRoot, Services.SystemLibrary.SystemFolder, Examples }.Where(Directory.Exists)
            .SelectMany(f => new DirectoryInfo(f).EnumerateFiles("*", SearchOption.AllDirectories));

    public void Check()
    {
        var present = new HashSet<string>();
        foreach (var file in Watched().ToList())
        {
            var path = file.FullName;
            present.Add(path);
            var state = (file.LastWriteTimeUtc, file.Length);
            if (_known.TryGetValue(path, out var known) && known == state) continue;
            _known[path] = state;
            var data = File.ReadAllBytes(path);
            if (OnServer(path))
            {
                if (!IsWorkFile(path)) SendNext(path, data);
                continue;
            }
            if (!Inside(path, Examples)) BrowserHost.Current.Keep(path, data);
            // Backups (.b1, .b2) and files on their way (.tmp) stay inside.
            if ((Inside(path, Folder) || Inside(path, Examples)) && !IsWorkFile(path)) _ = Deliver(path, data);
        }
        foreach (var gone in _known.Keys.Where(k => !present.Contains(k)).ToList())
        {
            _known.Remove(gone);
            BrowserHost.Current.Forget(gone);
        }
    }

    private static bool IsWorkFile(string path) => System.Text.RegularExpressions.Regex.IsMatch(path, @"\.(b\d+|tmp)$");

    private static bool Inside(string path, string folder) =>
        path.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>True when the file was opened from or saved to this computer in this visit.</summary>
    public bool HasTarget(string? path) => path != null && (Server != null && OnServer(path) || _chosen.ContainsKey(path));

    private async Task Deliver(string path, byte[] data)
    {
        if (!_chosen.TryGetValue(path, out var file))
        {
            BrowserHost.Current.Download(Path.GetFileName(path), data);
            return;
        }
        if (!_writing.Add(path)) return;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            await stream.WriteAsync(data);
        }
        catch (Exception)
        {
            // Not allowed to write the file that was opened: as a download.
            _chosen.Remove(path);
            BrowserHost.Current.Download(Path.GetFileName(path), data);
        }
        finally { _writing.Remove(path); }
    }

    /// <summary>Copies a file of the browser (chosen or dropped) into the folder.</summary>
    public async Task<BrowserFile> Import(IStorageFile file)
    {
        using var buffer = new MemoryStream();
        await using (var stream = await file.OpenReadAsync()) await stream.CopyToAsync(buffer);
        var path = Folder + "/" + file.Name;
        await File.WriteAllBytesAsync(path, buffer.ToArray());
        var info = new FileInfo(path);
        _known[path] = (info.LastWriteTimeUtc, info.Length);
        _chosen[path] = file;
        BrowserHost.Current.Keep(path, buffer.ToArray());
        return new BrowserFile(path);
    }

    /// <summary>The folder the next dialog starts in, when it is one of the page (examples, templates).</summary>
    public Task<IStorageFolder?> TryGetFolderFromPathAsync(string path)
    {
        _startFolder = path;
        return Task.FromResult<IStorageFolder?>(null);
    }

    public async Task<IReadOnlyList<BrowserFile>> OpenFilePickerAsync(FilePickerOpenOptions options)
    {
        var folder = _startFolder;
        _startFolder = null;
        if (folder != null && folder != Folder && !OnServer(folder) && Directory.Exists(folder))
        {
            var patterns = options.FileTypeFilter?.FirstOrDefault()?.Patterns ?? ["*"];
            var names = patterns.SelectMany(p => Directory.GetFiles(folder, p)).Distinct().Order().ToList();
            if (names.Count > 0)
            {
                var (own, chosen) = await ChooseFromPage(options.Title ?? "", names);
                if (!own) return chosen == null ? [] : [new BrowserFile(chosen)];
            }
        }
        else if (Server != null)
        {
            var dialog = await ShowServer(options.Title, folder, options.FileTypeFilter);
            if (dialog.Chosen is { } chosen) return await Fetch(LocalCopy(chosen)) ? [new BrowserFile(LocalCopy(chosen))] : [];
            if (!dialog.ThisComputer) return [];
        }
        if (Dialogs is not { } dialogs) return [];
        if (!await Clicked(options.Title, T("Open"))) return [];
        var files = await dialogs.OpenFilePickerAsync(new FilePickerOpenOptions { Title = options.Title, AllowMultiple = options.AllowMultiple, FileTypeFilter = options.FileTypeFilter?.Select(ForBrowser).ToList() });
        var result = new List<BrowserFile>();
        foreach (var file in files) result.Add(await Import(file));
        return result;
    }

    public async Task<BrowserFile?> SaveFilePickerAsync(FilePickerSaveOptions options)
    {
        var folder = _startFolder;
        _startFolder = null;
        var name = string.Concat((options.SuggestedFileName ?? "file").Split('/', '\\', ':', '*', '?', '"', '<', '>', '|'));
        if (Server != null)
        {
            var dialog = await ShowServer(options.Title, folder, options.FileTypeChoices, name, options.DefaultExtension);
            if (dialog.Chosen != null) return Place(dialog);
            if (!dialog.ThisComputer) return null;
        }
        if (Dialogs is not { } dialogs) return null;
        if (!await Clicked(options.Title, T("Save"))) return null;
        var file = await dialogs.SaveFilePickerAsync(new FilePickerSaveOptions { Title = options.Title, SuggestedFileName = name, DefaultExtension = options.DefaultExtension, FileTypeChoices = options.FileTypeChoices?.Select(ForBrowser).ToList() });
        if (file == null) return null;
        var path = Folder + "/" + file.Name;
        _chosen[path] = file;
        _known.Remove(path); // written again with the same content: still to be delivered
        return new BrowserFile(path);
    }

    /// <summary>A folder of the computer: its files are copied into one of the page.</summary>
    public async Task<IReadOnlyList<BrowserFile>> OpenFolderPickerAsync(FolderPickerOpenOptions options)
    {
        _startFolder = null;
        if (Dialogs is not { } dialogs) return [];
        if (!await Clicked(options.Title, T("Open"))) return [];
        var folders = await dialogs.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = options.Title });
        if (folders.Count == 0) return [];
        var target = Path.Combine(Path.GetTempPath(), "folder", folders[0].Name);
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        await Copy(folders[0], target);
        return [new BrowserFile(target)];

        static async Task Copy(IStorageFolder from, string to)
        {
            Directory.CreateDirectory(to);
            await foreach (var item in from.GetItemsAsync())
            {
                var path = Path.Combine(to, item.Name);
                if (item is IStorageFolder folder) await Copy(folder, path);
                else if (item is IStorageFile file)
                {
                    await using var read = await file.OpenReadAsync();
                    await using var write = File.Create(path);
                    await read.CopyToAsync(write);
                }
            }
        }
    }

    /// <summary>
    /// After a long calculation the browser refuses its file dialog, without a word to the user: a window of our own asks
    /// for the click it wants. False: cancelled.
    /// </summary>
    private static async Task<bool> Clicked(string? title, string action)
    {
        if (BrowserHost.Current.MayOpenDialog) return true;
        var go = new Button { Content = action, IsDefault = true, MinWidth = 80 };
        var cancel = new Button { Content = T("Cancel"), IsCancel = true, MinWidth = 80 };
        var window = new Window
        {
            Title = title ?? "BamCam", Width = 420, SizeToContent = SizeToContent.Height, CanResize = false,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(12), Spacing = 12,
                Children =
                {
                    new TextBlock { Text = T("The browser opens its file dialog only right after a click."), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { go, cancel } },
                },
            },
        };
        var clicked = false;
        go.Click += (_, _) =>
        {
            clicked = true;
            window.Close();
        };
        cancel.Click += (_, _) => window.Close();
        await window.ShowDialog(Desktop.Current.Main!);
        return clicked;
    }

    /// <summary>The browser accepts only plain extensions ("*.cb").</summary>
    private static FilePickerFileType ForBrowser(FilePickerFileType type) => type.Patterns?.Any(p => p is "*" or "*.*") == true
        ? new FilePickerFileType(type.Name) { Patterns = ["*"] }
        : new FilePickerFileType(type.Name) { Patterns = type.Patterns, MimeTypes = ["application/octet-stream"] };

    /// <summary>A list of files that come with the page. Own: the user wants one of the computer instead.</summary>
    private static async Task<(bool Own, string? Path)> ChooseFromPage(string title, List<string> files)
    {
        var list = new ListBox
        {
            ItemsSource = files, SelectedIndex = 0, Height = 340,
            ItemTemplate = new FuncDataTemplate<string>((f, _) => new TextBlock { Text = Path.GetFileName(f) }),
        };
        var open = new Button { Content = T("Open"), IsDefault = true, MinWidth = 80 };
        var computer = new Button { Content = T("From This Computer...") };
        var cancel = new Button { Content = T("Cancel"), IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { computer, open, cancel } };
        var window = new Window
        {
            Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false,
            Content = new StackPanel { Margin = new Avalonia.Thickness(12), Spacing = 10, Children = { list, buttons } },
        };
        var own = false;
        string? chosen = null;
        void Take()
        {
            chosen = list.SelectedItem as string;
            window.Close();
        }
        open.Click += (_, _) => Take();
        list.DoubleTapped += (_, _) => Take();
        cancel.Click += (_, _) => window.Close();
        computer.Click += (_, _) =>
        {
            own = true;
            window.Close();
        };
        await window.ShowDialog(Desktop.Current.Main!);
        return (own, chosen);
    }
}
