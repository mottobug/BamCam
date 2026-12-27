using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App;

/// <summary>What became of a file that was written to the server.</summary>
public enum Sent
{
    Done,

    /// <summary>Not there; the user was told.</summary>
    Failed,

    /// <summary>Somebody else had changed it, and the user took that version.</summary>
    Reloaded,

    /// <summary>Somebody else had changed it, and the user wants to save this one under another name.</summary>
    AnotherName,
}

/// <summary>
/// The files on a BamCam server. They are worked on as copies in <see cref="ServerRoot"/>; what is written there is sent.
/// What cannot be sent is kept in the browser, also over a restart of the page, and tried again.
/// </summary>
public sealed partial class BrowserFiles
{
    public static string ServerRoot { get; set; } = "/server";

    /// <summary>Ending under which the browser keeps what an unsent file was made from.</summary>
    private const string BasisEnding = ".basis";

    /// <summary>The tag of the content on the server a copy was made from; null: there was none.</summary>
    private readonly Dictionary<string, string?> _basis = [];

    /// <summary>The tag of a copy read again while the drawing of this name is open, which was made from an older one.</summary>
    private readonly Dictionary<string, string> _read = [];

    private readonly Dictionary<string, Task<Sent>> _sending = [];
    private readonly HashSet<string> _unsent = [];

    /// <summary>Null when the page comes from an ordinary web server.</summary>
    public ServerStorage? Server { get; private set; }

    /// <summary>For the message window.</summary>
    public event Action<string>? Message;

    /// <summary>The file of the drawing that is open.</summary>
    public Func<string?> OpenDrawing { get; set; } = () => null;

    /// <summary>Opens a drawing again, without asking about changes.</summary>
    public Action<string> Reopen { get; set; } = _ => { };

    public static bool OnServer(string? path) => path != null && Inside(path, ServerRoot);

    private static string RemoteName(string path) => Path.GetRelativePath(ServerRoot, path).Replace('\\', '/');

    private static string LocalCopy(string name) => Path.GetFullPath(Path.Combine(ServerRoot, name));

    public void Connect(string address)
    {
        if (address.Length > 0) Server = new ServerStorage(new HttpClient { BaseAddress = new Uri(address) });
    }

    private void WatchServer()
    {
        if (Server == null) return;
        // Not sent at the last visit.
        foreach (var note in Directory.GetFiles(ServerRoot, "*" + BasisEnding, SearchOption.AllDirectories))
        {
            var path = note[..^BasisEnding.Length];
            var basis = File.ReadAllText(note);
            File.Delete(note);
            if (!File.Exists(path)) continue;
            _basis[path] = basis.Length == 0 ? null : basis;
            _unsent.Add(path);
        }
        if (_unsent.Count > 0) Dispatcher.UIThread.Post(SendAgain, DispatcherPriority.Background);
        DispatcherTimer.Run(() =>
        {
            SendAgain();
            return true;
        }, TimeSpan.FromSeconds(20), DispatcherPriority.Background);
    }

    private void SendAgain()
    {
        foreach (var path in _unsent.ToList())
            if (File.Exists(path) && _sending.GetValueOrDefault(path) is null or { IsCompleted: true })
                Track(path, Send(path, File.ReadAllBytes(path), again: true));
    }

    /// <summary>One after the other: the next content of a file is made from the one before.</summary>
    private void SendNext(string path, byte[] data)
    {
        var before = _sending.GetValueOrDefault(path);
        Track(path, Next());

        async Task<Sent> Next()
        {
            if (before != null) await before;
            return await Send(path, data, again: false);
        }
    }

    private async void Track(string path, Task<Sent> sending)
    {
        _sending[path] = sending;
        BrowserHost.Current.SetSending(true);
        await sending;
        BrowserHost.Current.SetSending(_sending.Values.Any(s => !s.IsCompleted));
    }

    /// <summary>Waits until a file just written is on the server.</summary>
    public async Task<Sent> Stored(string path)
    {
        Check();
        return _sending.TryGetValue(path, out var sending) ? await sending : Sent.Done;
    }

    private async Task<Sent> Send(string path, byte[] data, bool again)
    {
        var name = RemoteName(path);
        while (true)
        {
            try
            {
                Task<string> Write() => Server!.Write(name, data, _basis.GetValueOrDefault(path));
                // Tried again in the background: without asking for the password each time.
                _basis[path] = again ? await Write() : await Call(Write);
                if (_unsent.Contains(path)) Message?.Invoke(F("'{0}' is on the server now.", name));
                Settled(path);
                return Sent.Done;
            }
            catch (ServerConflictException)
            {
                var isOpen = path == OpenDrawing();
                switch (await AskConflict(name, isOpen))
                {
                    case Conflict.Overwrite:
                        _basis[path] = ServerStorage.Anything;
                        continue;
                    case Conflict.TakeTheirs:
                        Settled(path);
                        if (await Fetch(path, sending: true)) Reopen(path);
                        return Sent.Reloaded;
                    case Conflict.AnotherName:
                        Settled(path);
                        if (!isOpen && await SaveFilePickerAsync(new FilePickerSaveOptions { Title = T("Save As"), SuggestedFileName = Path.GetFileName(path) }) is { } other)
                            await File.WriteAllBytesAsync(other.TryGetLocalPath(), data);
                        return Sent.AnotherName;
                    default:
                        // Not asked again until the next saving or the next visit.
                        if (!isOpen) KeepUnsent(path, data);
                        _unsent.Remove(path);
                        Message?.Invoke(F("Warning: '{0}' was not saved on the server.", name));
                        return Sent.Failed;
                }
            }
            catch (HttpRequestException e) when (e.StatusCode is { } status && (int)status is >= 400 and < 500)
            {
                // The server does not want it, now or later.
                Settled(path);
                Message?.Invoke(F("Error: the server did not take '{0}': {1}", name, Reason(e)));
                if (path != OpenDrawing()) BrowserHost.Current.Download(Path.GetFileName(path), data);
                return Sent.Failed;
            }
            catch (Exception e) when (IsServerError(e))
            {
                if (!_unsent.Contains(path))
                    Message?.Invoke(F("Warning: '{0}' is not on the server yet ({1}) It is kept in this browser and sent as soon as possible.", name, Reason(e)));
                KeepUnsent(path, data);
                return Sent.Failed;
            }
        }
    }

    private void KeepUnsent(string path, byte[] data)
    {
        _unsent.Add(path);
        BrowserHost.Current.Keep(path, data);
        BrowserHost.Current.Keep(path + BasisEnding, System.Text.Encoding.UTF8.GetBytes(_basis.GetValueOrDefault(path) ?? ""));
    }

    private void Settled(string path)
    {
        _unsent.Remove(path);
        BrowserHost.Current.Forget(path);
        BrowserHost.Current.Forget(path + BasisEnding);
    }

    /// <summary>Gets the newest version of a file on the server. False: not there or not reachable, the user was told.</summary>
    public Task<bool> Fetch(string path) => Fetch(path, sending: false);

    private async Task<bool> Fetch(string path, bool sending)
    {
        if (Server == null || !OnServer(path)) return File.Exists(path);
        if (!sending && _sending.TryGetValue(path, out var before)) await before;
        // What is here is newer.
        if (_unsent.Contains(path)) return true;
        var name = RemoteName(path);
        try
        {
            if (await Call(() => Server.Read(name)) is not { } file)
            {
                Message?.Invoke(F("'{0}' is no longer on the server.", name));
                return false;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, file.Data);
            var info = new FileInfo(path);
            _known[path] = (info.LastWriteTimeUtc, info.Length);
            // Inserting the file that is open: the drawing itself is still made from the content before.
            if (path == OpenDrawing()) _read[path] = file.Tag;
            else _basis[path] = file.Tag;
            return true;
        }
        catch (Exception e) when (IsServerError(e))
        {
            Message?.Invoke(F("Error: '{0}' could not be read from the server: {1}", name, Reason(e)));
            return false;
        }
    }

    /// <summary>The drawing was opened from this file: what is saved from now on is made from its content.</summary>
    public void Opened(string? path)
    {
        if (path != null && _read.Remove(path, out var tag)) _basis[path] = tag;
    }

    // ------------------------------------------------------------------ dialogs

    private async Task<ServerDialog> ShowServer(string? title, string? folder, IReadOnlyList<FilePickerFileType>? types, string? saveAs = null, string? extension = null)
    {
        var start = OnServer(folder) ? RemoteName(folder!) : null;
        var dialog = new ServerDialog(Server!, title ?? "BamCam", start, types, saveAs, extension);
        await dialog.ShowDialog(Desktop.Current.Main!);
        return dialog;
    }

    /// <summary>The place of a file to be written on the server.</summary>
    private BrowserFile Place(ServerDialog dialog)
    {
        var path = LocalCopy(dialog.Chosen!);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // The copy of an earlier content is not to be sent once more.
        File.Delete(path);
        _known.Remove(path);
        _read.Remove(path);
        _basis[path] = dialog.Overwrites ? ServerStorage.Anything : null;
        return new BrowserFile(path);
    }

    private enum Conflict { Cancel, Overwrite, TakeTheirs, AnotherName }

    private static Task<Conflict> AskConflict(string name, bool isOpen)
    {
        var text = isOpen
            ? F("'{0}' was changed on another computer since you opened it.", name)
            : F("There is another version of '{0}' on the server.", name);
        var answers = new List<(string, Conflict)>();
        if (isOpen) answers.Add((T("Load That Version"), Conflict.TakeTheirs));
        answers.Add((T("Overwrite It"), Conflict.Overwrite));
        answers.Add((T("Save Under Another Name..."), Conflict.AnotherName));
        return Ask(T("Changed on the Server"), isOpen ? text + "\n" + T("Loading that version discards your changes.") : text, answers, Conflict.Cancel);
    }

    /// <summary>Runs a request; when the login has run out, the user is asked for the password.</summary>
    public async Task<TResult> Call<TResult>(Func<Task<TResult>> request)
    {
        while (true)
        {
            try { return await request(); }
            catch (LoginNeededException)
            {
                if (!await LogIn()) throw;
            }
        }
    }

    /// <summary>False: cancelled. Of several requests that need it only the first asks.</summary>
    private Task<bool> LogIn() => _login is { IsCompleted: false } open ? open : _login = AskPassword();

    private Task<bool>? _login;

    private async Task<bool> AskPassword()
    {
        var password = new TextBox { PasswordChar = '•' };
        var note = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var ok = new Button { Content = T("Log In"), IsDefault = true, MinWidth = 80 };
        var cancel = new Button { Content = T("Cancel"), IsCancel = true, MinWidth = 80 };
        var window = new Window
        {
            Title = T("Log In"), Width = 380, SizeToContent = SizeToContent.Height, CanResize = false,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(12), Spacing = 10,
                Children =
                {
                    new TextBlock { Text = T("Your login to the server has run out. Password:"), TextWrapping = TextWrapping.Wrap }, password, note,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
                },
            },
        };
        var done = false;
        ok.Click += async (_, _) =>
        {
            ok.IsEnabled = false;
            try
            {
                var wrong = await Server!.LogIn(password.Text ?? "");
                if (done = wrong == null)
                {
                    window.Close();
                    return;
                }
                note.Text = wrong == System.Net.HttpStatusCode.TooManyRequests ? T("Too many wrong passwords. Wait a moment.") : T("Wrong password.");
            }
            catch (Exception e) when (IsServerError(e)) { note.Text = Reason(e); }
            note.IsVisible = true;
            ok.IsEnabled = true;
        };
        cancel.Click += (_, _) => window.Close();
        window.Opened += (_, _) => password.Focus();
        await window.ShowDialog(Desktop.Current.Main!);
        return done;
    }

    private static async Task<TAnswer> Ask<TAnswer>(string title, string text, List<(string Text, TAnswer Answer)> answers, TAnswer cancelled)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        var window = new Window
        {
            Title = title, Width = 560, SizeToContent = SizeToContent.Height, CanResize = false,
            Content = new StackPanel { Margin = new Avalonia.Thickness(12), Spacing = 12, Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, buttons } },
        };
        var result = cancelled;
        foreach (var (label, answer) in answers)
        {
            var button = new Button { Content = label };
            button.Click += (_, _) =>
            {
                result = answer;
                window.Close();
            };
            buttons.Children.Add(button);
        }
        var cancel = new Button { Content = T("Cancel"), IsCancel = true };
        cancel.Click += (_, _) => window.Close();
        buttons.Children.Add(cancel);
        await window.ShowDialog(Desktop.Current.Main!);
        return result;
    }

    internal static bool IsServerError(Exception e) => e is HttpRequestException or TaskCanceledException or LoginNeededException or System.Text.Json.JsonException;

    internal static string Reason(Exception e) => e switch
    {
        LoginNeededException => T("You are not logged in."),
        HttpRequestException { StatusCode: not null } => e.Message,
        _ => T("The server cannot be reached."),
    };
}
