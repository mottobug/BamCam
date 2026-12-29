using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using BamCam.App.Controls;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;

namespace BamCam.App.Views;

/// <summary>
/// Recorded tutorials: <c>--demo script.demo --demo-lang de --demo-out dir</c> plays a script in the window and saves
/// it picture by picture (the window renders itself, with the mouse pointer, clicks, keys, captions and value prompts
/// shown over it), then makes a video with ffmpeg when it is installed. The script is a text file, one step per line:
/// <list type="bullet">
/// <item><c>title de: Titel | en: Title</c>: the title (for the list of tutorials on the website)</item>
/// <item><c>order 1</c>: where it goes in the list on the website (smaller first)</item>
/// <item><c>size 1280 720</c>, <c>fps 25</c>: the size of the video and the pictures per second; <c>pace 1.4</c>: slower than
/// the plain timings</item>
/// <item><c>voice de: de_DE-thorsten-medium | en: ...</c>: the Piper voice (else the first one of the language)</item>
/// <item><c>open file.cb</c>: opens a drawing (relative to the script)</item>
/// <item><c>caption de: Text | en: Text</c>: the caption from now on (<c>caption</c> alone removes it)</item>
/// <item><c>wait 1.5</c>: seconds as it is</item>
/// <item><c>sketch</c>: starts a new sketch (Draw ▸ Sketch)</item>
/// <item><c>button Rectangle</c>: moves to the button whose tooltip starts with this text (in the language of the video)
/// and clicks it</item>
/// <item><c>move x,y</c>, <c>click x,y</c>: moves to (and clicks) a drawing coordinate</item>
/// <item><c>key H</c>: presses a key (an Avalonia key name: H, Escape, Enter, D1 ...)</item>
/// <item><c>answer 12</c>: what the next value prompt is answered with, typed visibly</item>
/// <item><c>zoom</c>: zoom to fit</item>
/// </list>
/// Lines starting with # are comments.
/// </summary>
public partial class MainWindow
{
    private DemoOverlay? _demo;
    private string _demoOut = "";
    private int _demoFps = 25;
    private readonly List<(string File, double Seconds)> _demoFrames = [];
    private readonly List<(double From, double To, string Text)> _demoCaptions = [];
    private double _demoTime;
    private double _demoCaptionFrom;
    private readonly Queue<string> _demoAnswers = new();
    /// <summary>The last step clicked an entry of the drawing tree: a following <c>key Delete</c> deletes it there.</summary>
    private bool _demoInTree;
    private readonly Queue<string> _demoFiles = new();
    private string _demoBaseDir = "";
    /// <summary>The window of values open in a recording (see the steps "value" and "ok") and what it answers.</summary>
    private (Window Dialog, PropertyGrid Fields, Action Accept, TaskCompletionSource<bool> Result)? _demoValues;

    /// <summary>How much slower than the plain timings: waits, pointer moves and the pauses after actions.</summary>
    private double _demoPace = 1.4;

    /// <summary>The spoken captions: where each starts in the video, and its sound file.</summary>
    private readonly List<(double Start, string Wav)> _demoSpeech = [];

    /// <summary>
    /// Piper (offline speech synthesis, https://github.com/rhasspy/piper): its folder, with piper/piper(.exe) and
    /// voices/*.onnx; BAMCAM_PIPER or %LOCALAPPDATA%/BamCamTutorials/piper. Without it the video has no sound.
    /// </summary>
    private static string PiperFolder => Environment.GetEnvironmentVariable("BAMCAM_PIPER") is { Length: > 0 } p ? p
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BamCamTutorials", "piper");

    private string? _demoVoice;

    /// <summary>Whether Piper spoke a caption (its loudness needs more evening out than that of the ready sound files).</summary>
    private bool _demoPiper;

    /// <summary>The title of the tutorial (for the list on the website).</summary>
    private string _demoTitle = "";

    /// <summary>Where the tutorial goes in the list on the website (smaller first; without it after the others).</summary>
    private int _demoOrder = 999;
    private string _demoLanguage = "en";

    /// <summary>Plays a tutorial script, records it and closes the window.</summary>
    public void RunDemoAndExit(string script, string language, string outDir)
    {
        _screenshotMode = true;
        _demoOut = Path.GetFullPath(outDir);
        // The language of the video before the plugins are loaded: they take their texts from it then.
        Tr.SetLanguage(language);
        WindowState = WindowState.Normal;
        // Off the screen: the window records itself and does not answer the mouse meanwhile, which looked like a
        // BamCam that hangs. (The recording does not need it on the screen.)
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(-20000, -20000);
        Opened += async (_, _) =>
        {
            try
            {
                await PlayDemo(Path.GetFullPath(script), language);
            }
            catch (Exception ex)
            {
                ReportError(ex);
                Environment.ExitCode = 1;
            }
            finally
            {
                Dialogs.DemoPrompt = null;
                Dialogs.DemoOpenFile = null;
                Dialogs.DemoSaveFile = null;
                _closingConfirmed = true;
                Close();
            }
        };
    }

    private async Task PlayDemo(string script, string language)
    {
        await _pluginsReady.Task;
        var lines = File.ReadAllLines(script);
        var baseDir = Path.GetDirectoryName(script)!;
        _demoBaseDir = baseDir;
        Tr.SetLanguage(language);
        _demoLanguage = language;
        _demoTitle = Path.GetFileNameWithoutExtension(script);
        // Every frame is drawn by Snap: the simulation would else always show its coarse picture while it moves.
        BamCam.App.Controls.SimulationView.AlwaysFine = true;
        Directory.CreateDirectory(_demoOut);
        foreach (var old in Directory.GetFiles(_demoOut, "f*.png")) File.Delete(old);
        if (Directory.Exists(Path.Combine(_demoOut, "speech"))) Directory.Delete(Path.Combine(_demoOut, "speech"), recursive: true);

        // The overlay over the whole window.
        var content = (Control)Content!;
        Content = null;
        _demo = new DemoOverlay();
        var root = new Grid();
        root.Children.Add(content);
        root.Children.Add(_demo);
        Content = root;
        Dialogs.DemoPrompt = DemoPromptAsync;
        Dialogs.DemoOpenFile = DemoOpenFileAsync;
        Dialogs.DemoSaveFile = DemoSaveFileAsync;
        // A window of values (a plugin's AskValues) stays open while the script goes on: "value" fills it, "ok" closes it.
        ValuesDialog.Demo = (dialog, owner) =>
        {
            _demoValues = (dialog, dialog.Fields, dialog.Accept, new TaskCompletionSource<bool>());
            dialog.Show(owner);
            return _demoValues.Value.Result.Task;
        };
        PrintWindow.Demo = (dialog, owner) =>
        {
            _demoValues = (dialog, dialog.Fields, dialog.Accept, new TaskCompletionSource<bool>());
            dialog.Show(owner);
            return _demoValues.Value.Result.Task;
        };
        // The grid reaches far beyond the drawing and makes a picture restless: off unless a script asks for it.
        View.Settings.ShowGrid = false;
        View.Invalidate();

        string? caption = null;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var space = line.IndexOf(' ');
            var command = (space < 0 ? line : line[..space]).ToLowerInvariant();
            var arg = space < 0 ? "" : line[(space + 1)..].Trim();
            if (command is not ("key" or "wait" or "caption" or "say")) _demoInTree = false;
            switch (command)
            {
                case "size":
                {
                    var wh = arg.Split(' ', 'x').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
                    Width = wh[0];
                    Height = wh[1];
                    await Task.Delay(500);
                    _demo.Pointer ??= new Point(Width / 2, Height / 2);
                    break;
                }
                case "fps":
                    _demoFps = int.Parse(arg, CultureInfo.InvariantCulture);
                    break;
                case "pace":
                    _demoPace = Seconds(arg);
                    break;
                case "voice":
                    _demoVoice = Pick(arg, language);
                    break;
                case "title":
                    _demoTitle = Pick(arg, language);
                    break;
                case "order":
                    _demoOrder = int.Parse(arg, CultureInfo.InvariantCulture);
                    break;
                case "open":
                    OpenPath(Path.GetFullPath(Path.Combine(baseDir, arg)));
                    await Task.Delay(800);
                    Snap(0.5 * _demoPace);
                    break;
                case "say":
                    _demoSay = Pick(arg, language);
                    break;
                case "caption":
                {
                    CloseCaption();
                    caption = Pick(arg, language);
                    _demo.Caption = caption;
                    _demoCaptionFrom = _demoTime;
                    // First the sentence is spoken (or there is time to read it), then the steps follow. A "say" line
                    // before it gives the words to speak instead of the caption.
                    var spoken = _demoSay ?? caption;
                    _demoSay = null;
                    var speech = spoken.Length > 0 ? SpeakReady(spoken, language) ?? Speak(SpokenText(spoken, language), language) : null;
                    Snap(speech is { } seconds ? seconds + 0.4 : Math.Max(1.5, caption.Length * 0.055) * _demoPace);
                    break;
                }
                case "wait":
                {
                    // In real time: work in the background (toolpaths, the simulation) goes on meanwhile.
                    var seconds = Seconds(arg) * _demoPace;
                    for (var left = seconds; left > 1e-6; left -= 0.2)
                    {
                        var step = Math.Min(0.2, left);
                        await Task.Delay(TimeSpan.FromSeconds(step));
                        Snap(step);
                    }
                    // Toolpaths that take longer are waited for without pictures: the steps after it need them.
                    while (_generating) await Task.Delay(100);
                    break;
                }
                case "property":
                {
                    // property Name value: sets it; property Name: only scrolls to its row (also a value that is only shown).
                    var space2 = arg.IndexOf(' ');
                    await (space2 < 0 ? DemoProperty(arg.Trim(), null) : DemoProperty(arg[..space2], ByLanguage(arg[(space2 + 1)..].Trim(), language)));
                    break;
                }
                case "gcode":
                    await DemoGCode(arg.Trim() == "part");
                    break;
                case "highlight":
                    _demo.Highlight = DemoArea(arg);
                    Snap(0.3);
                    break;
                case "wheel":
                {
                    // wheel x,y steps: the mouse wheel at a drawing coordinate (+ zooms in, - out).
                    var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var at = Coordinate(parts[0]);
                    var steps = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    MovePointer(View, View.ToViewPoint(at), worldTarget: at);
                    for (var i = 0; i < Math.Abs(steps); i++)
                    {
                        View.ZoomAtViewPoint(View.ToViewPoint(at), steps > 0 ? 1.2 : 1 / 1.2);
                        Snap(0.12 * _demoPace);
                    }
                    Snap(0.3 * _demoPace);
                    break;
                }
                case "rotate":
                {
                    // rotate dx,dy: Alt + left drag over (dx, dy) pixels from the middle of the drawing.
                    var d = arg.Split(',').Select(s => double.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
                    // With the simulation open its picture is turned, by a plain drag.
                    var simulation = OwnedWindows.OfType<SimulationWindow>().FirstOrDefault();
                    if (simulation?.Picture is { } picture)
                        MovePointer(this, OwnedPlace(simulation) + (picture.TranslatePoint(new Point(picture.Bounds.Width / 2, picture.Bounds.Height / 2), simulation) ?? default));
                    else
                    {
                        MovePointer(View, new Point(View.Bounds.Width / 2, View.Bounds.Height / 2));
                        _demo.Key = "Alt";
                    }
                    Snap(0.3 * _demoPace);
                    var frames = Math.Max(1, (int)(1.2 * _demoPace * _demoFps));
                    var from = _demo.Pointer!.Value;
                    for (var i = 1; i <= frames; i++)
                    {
                        if (simulation != null) simulation.Picture.RotateByDrag(d[0] / frames, d[1] / frames);
                        else View.RotateByDrag(d[0] / frames, d[1] / frames);
                        _demo.Pointer = from + new Vector(d[0] * i / frames, d[1] * i / frames);
                        Snap(1.0 / _demoFps);
                    }
                    _demo.Key = null;
                    Snap(0.3 * _demoPace);
                    break;
                }
                case "axis":
                {
                    // axis XY|XZ|YZ|ISO: a click on the axis indicator.
                    MovePointer(View, View.AxisIndicatorPoint(arg));
                    _demo.ClickPhase = 0;
                    Snap(1.0 / _demoFps);
                    View.SetStandardView(arg.ToUpperInvariant());
                    Ring();
                    break;
                }
                case "tree":
                case "tree+":
                    await DemoTree(ByLanguage(arg, language), add: command == "tree+");
                    _demoInTree = true;
                    break;
                case "close":
                    // The windows BamCam opened (the simulation) and the G-code shown: closed again.
                    foreach (var w in OwnedWindows.ToList()) w.Close();
                    _demo.Document = null;
                    await Task.Delay(200);
                    Snap(0.3);
                    break;
                case "simresolution":
                {
                    // simresolution Coarse|Normal|Fine|VeryFine: the resolution of the open simulation window.
                    // Its window opens when the toolpaths are all there.
                    for (var tries = 0; tries < 1800 && (_generating || !OwnedWindows.OfType<SimulationWindow>().Any()); tries++) await Task.Delay(100);
                    var simulation = OwnedWindows.OfType<SimulationWindow>().FirstOrDefault()
                        ?? throw new FormatException("No simulation window open for 'simresolution'.");
                    if (!simulation.SelectResolution(arg)) throw new FormatException($"Unknown simulation resolution '{arg}'.");
                    await Task.Delay(200);
                    Snap(0.5 * _demoPace);
                    break;
                }
                case "sketch":
                    NewSketch();
                    await Task.Delay(300);
                    Snap(0.6);
                    break;
                case "quick":
                    await DemoQuick(arg);
                    break;
                case "button":
                    await DemoButton(arg);
                    break;
                case "save":
                    // The drawing as it is now, into the recording's folder (e.g. as an example); not seen in the video.
                    BamCam.IO.Cb.CbWriter.Save(_session.Document, Path.Combine(_demoOut, arg));
                    break;
                case "press":
                    await DemoPress(arg);
                    break;
                case "move":
                    MovePointer(View, View.ToViewPoint(Coordinate(arg)), worldTarget: Coordinate(arg));
                    break;
                case "click":
                {
                    var at = Coordinate(arg);
                    MovePointer(View, View.ToViewPoint(at), worldTarget: at);
                    _demo.ClickPhase = 0;
                    Snap(1.0 / _demoFps);
                    View.SimulateClick(at);
                    await Task.Delay(50);
                    Ring();
                    break;
                }
                case "drag":
                {
                    // "drag 60,-10 > 60,-16": pressed at the first drawing coordinate, released at the second.
                    var ends = arg.Split('>').Select(Coordinate).ToArray();
                    if (ends.Length != 2) throw new FormatException($"'drag' needs two coordinates with > between them: {arg}");
                    MovePointer(View, View.ToViewPoint(ends[0]), worldTarget: ends[0]);
                    _demo.ClickPhase = 0;
                    Snap(1.0 / _demoFps);
                    View.SimulateButton(ends[0], pressed: true);
                    MovePointer(View, View.ToViewPoint(ends[1]), worldTarget: ends[1]);
                    View.SimulateButton(ends[1], pressed: false);
                    await Task.Delay(50);
                    Ring();
                    break;
                }
                case "doubleclick":
                {
                    // A double-click at a drawing coordinate: opens the object there (a sketch), or a dimension in the sketch.
                    var at = Coordinate(arg);
                    MovePointer(View, View.ToViewPoint(at), worldTarget: at);
                    _demo.ClickPhase = 0;
                    Snap(1.0 / _demoFps);
                    View.SimulateDoubleClick(at);
                    await Task.Delay(150);
                    Ring();
                    break;
                }
                case "key":
                {
                    var key = Enum.Parse<Key>(arg, ignoreCase: true);
                    _demo.Key = key switch { Key.Escape => "Esc", Key.Enter => "Enter", Key.Delete => "Del", Key.Space => Tr.T("Space"), _ => arg.ToUpperInvariant() };
                    Snap(0.35 * _demoPace);
                    if (_demoInTree && key == Key.Delete) DeleteTreeItem();
                    else View.ForwardKeyToTool(key, KeyModifiers.None);
                    // The quick menu of the sketch mode opens a moment after the space bar.
                    for (var i = 0; key == Key.Space && i < 20 && DemoQuickMenu() == null; i++) await Task.Delay(50);
                    await Task.Delay(50);
                    Snap(0.5 * _demoPace);
                    _demo.Key = null;
                    break;
                }
                case "answer":
                    _demoAnswers.Enqueue(arg);
                    break;
                case "file":
                    // The file the next file dialog of a plugin chooses: to open, in the recording's folder (e.g. the G-code
                    // written by "gcode"), else next to the script; to save, the name in the recording's folder.
                    _demoFiles.Enqueue(arg);
                    break;
                case "menu":
                    // "de: Bearbeiten > Bögen entfernen | en: Edit > Remove Arcs" for entries of plugins, which BamCam does
                    // not translate.
                    await DemoMenu(ByLanguage(arg, language));
                    break;
                case "show":
                {
                    // A text file (in the recording's folder, else next to the script), shown as the G-code is.
                    var shown = File.Exists(Path.Combine(_demoOut, arg)) ? Path.Combine(_demoOut, arg) : Path.Combine(baseDir, arg);
                    if (!File.Exists(shown)) throw new FormatException($"No file '{arg}' to show.");
                    _demo.Document = (Path.GetFileName(shown), File.ReadLines(shown).Take(22).ToList());
                    Snap(0.3);
                    break;
                }
                case "value":
                {
                    // A field of the open window of values: "value Width 160".
                    if (_demoValues is not var (dialog, fields, _, _)) throw new FormatException("No window of values open for 'value'.");
                    var sep = arg.IndexOf(' ');
                    var key = sep < 0 ? arg : arg[..sep];
                    var text = sep < 0 ? "" : arg[(sep + 1)..].Trim();
                    // The pointer goes to the value first.
                    if (fields.DisplayNameFor(key) is { } label && fields.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.IsEffectivelyVisible && t.Text == label) is { } row
                        && row.TranslatePoint(new Point(0, row.Bounds.Height / 2), dialog) is { } inDialog && fields.TranslatePoint(new Point(fields.Bounds.Width * 0.5 + 12, 0), dialog) is { } column)
                    {
                        MovePointer(this, OwnedPlace(dialog) + new Point(column.X, inDialog.Y));
                        _demo.ClickPhase = 0;
                        Snap(1.0 / _demoFps);
                        Ring();
                    }
                    if (!fields.SetForDiagnostics(key, text)) throw new FormatException($"No field '{key}' in the window.");
                    // The print window lays its pages out again a moment later.
                    await Task.Delay(dialog is PrintWindow ? 400 : 150);
                    Snap(0.7 * _demoPace);
                    break;
                }
                case "page":
                {
                    // "page 0.3,0.7 2.5": goes near a place of the page in the print window (0 to 1 from its left and top
                    // edge), 2.5 times as large; "page" alone shows the whole page again.
                    if (_demoValues?.Dialog is not PrintWindow print) throw new FormatException("No print window open for 'page'.");
                    var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var place = parts.Length > 0 ? Coordinate(parts[0]) : new Point2(0.5, 0.5);
                    var factor = parts.Length > 1 ? Seconds(parts[1]) : parts.Length > 0 ? 2.5 : 1;
                    var from = print.Look;
                    var steps = Math.Max(1, (int)Math.Round(0.7 * _demoPace * _demoFps));
                    for (var i = 1; i <= steps; i++)
                    {
                        var t = (double)i / steps;
                        t = t * t * (3 - 2 * t);
                        print.Look = (from.Factor + (factor - from.Factor) * t,
                            new Point(from.At.X + (place.X - from.At.X) * t, from.At.Y + (place.Y - from.At.Y) * t));
                        Snap(1.0 / _demoFps);
                    }
                    break;
                }
                case "ok":
                {
                    if (_demoValues is not var (dialog, _, accept, result)) throw new FormatException("No window of values open for 'ok'.");
                    if (dialog is PrintWindow { AcceptButton: var print })
                    {
                        MovePointer(this, OwnedPlace(dialog) + (print.TranslatePoint(new Point(print.Bounds.Width / 2, print.Bounds.Height / 2), dialog) ?? default));
                        _demo.ClickPhase = 0;
                        Snap(1.0 / _demoFps);
                        Ring();
                    }
                    _demoValues = null;
                    Snap(0.4 * _demoPace);
                    accept();
                    result.TrySetResult(true);
                    await Task.Delay(400);
                    Snap(0.8 * _demoPace);
                    break;
                }
                case "grid":
                    View.Settings.ShowGrid = arg.Equals("on", StringComparison.OrdinalIgnoreCase);
                    View.Invalidate();
                    Snap(0.3);
                    break;
                case "zoom":
                    View.ZoomToFit();
                    Snap(0.4);
                    break;
                default:
                    throw new FormatException($"Unknown step '{line}' in {script}.");
            }
        }
        CloseCaption();
        Snap(1.0);
        WriteDemoFiles();
    }

    /// <summary>"de: Text | en: Text": the text of the language (else the first one).</summary>
    private static string Pick(string text, string language)
    {
        var parts = text.Split('|').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        foreach (var p in parts)
            if (p.StartsWith(language + ":", StringComparison.OrdinalIgnoreCase)) return p[(language.Length + 1)..].Trim();
        var first = parts.FirstOrDefault() ?? "";
        var colon = first.IndexOf(':');
        return colon is > 0 and < 4 ? first[(colon + 1)..].Trim() : first;
    }

    /// <summary>A text that may be given by language ("de: Text | en: Text"), else as it is.</summary>
    private static string ByLanguage(string text, string language) =>
        System.Text.RegularExpressions.Regex.IsMatch(text, @"^[a-z]{2}:") ? Pick(text, language) : text;

    private static double Seconds(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static Point2 Coordinate(string text)
    {
        var v = text.Split(',').Select(s => double.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
        return new Point2(v[0], v[1]);
    }

    private void CloseCaption()
    {
        if (!string.IsNullOrEmpty(_demo?.Caption) && _demoTime > _demoCaptionFrom)
            _demoCaptions.Add((_demoCaptionFrom, _demoTime, _demo.Caption));
        if (_demo != null) _demo.Caption = null;
    }

    /// <summary>Moves the pointer smoothly to a point of <paramref name="relativeTo"/>; in the drawing, previews follow.</summary>
    private void MovePointer(Visual relativeTo, Point target, Point2? worldTarget = null)
    {
        if (_demo == null) return;
        var to = relativeTo.TranslatePoint(target, this) ?? target;
        var from = _demo.Pointer ?? to;
        var distance = Math.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y));
        var seconds = Math.Clamp(distance / 900, 0.25, 0.9) * _demoPace;
        var steps = Math.Max(1, (int)Math.Round(seconds * _demoFps));
        for (var i = 1; i <= steps; i++)
        {
            var t = (double)i / steps;
            t = t * t * (3 - 2 * t); // ease in and out
            _demo.Pointer = new Point(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
            // Over the drawing: the tool sees the mouse move (rubber bands, dimension previews).
            if (worldTarget != null && this.TranslatePoint(_demo.Pointer.Value, View) is { } inView
                && inView.X >= 0 && inView.Y >= 0 && inView.X <= View.Bounds.Width && inView.Y <= View.Bounds.Height)
                View.SimulatePointerAt(inView);
            Snap(1.0 / _demoFps);
        }
    }

    /// <summary>The click ring fading at the pointer.</summary>
    private void Ring()
    {
        if (_demo == null) return;
        var steps = (int)(0.4 * _demoFps);
        for (var i = 1; i <= steps; i++)
        {
            _demo.ClickPhase = (double)i / steps;
            Snap(1.0 / _demoFps);
        }
        _demo.ClickPhase = null;
        // A moment to see what the click did.
        Snap(0.35 * _demoPace);
    }

    /// <summary>Moves to the button whose tooltip (or text) starts with <paramref name="text"/> (translated) and clicks it.</summary>
    private async Task DemoButton(string text)
    {
        var wanted = Tr.T(text);
        // In the sketch mode its own buttons first (Rectangle is in the main toolbar too).
        var buttons = SketchBar.IsVisible
            ? SketchBarPanel.GetVisualDescendants().OfType<Button>().Concat(this.GetVisualDescendants().OfType<Button>())
            : this.GetVisualDescendants().OfType<Button>();
        // A window of values open over the main window (the print window: the pages, OK).
        var inWindow = _demoValues?.Dialog;
        if (inWindow != null) buttons = inWindow.GetVisualDescendants().OfType<Button>();
        var button = buttons.FirstOrDefault(b => b.IsEffectivelyVisible
            && (ToolTip.GetTip(b) is string tip && tip.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)
                || b.Content is string s && s.Replace("_", "").Equals(wanted.Replace("_", ""), StringComparison.OrdinalIgnoreCase)))
            ?? throw new FormatException($"No button '{text}' ({wanted}).");
        var middle = new Point(button.Bounds.Width / 2, button.Bounds.Height / 2);
        if (inWindow != null) MovePointer(this, OwnedPlace(inWindow) + (button.TranslatePoint(middle, inWindow) ?? default));
        else MovePointer(button, middle);
        _demo!.ClickPhase = 0;
        Snap(1.0 / _demoFps);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(100);
        Ring();
    }

    /// <summary>Clicks the button with this text (translated) in the question BamCam asks.</summary>
    private async Task DemoPress(string text)
    {
        var wanted = Tr.T(text);
        for (var i = 0; i < 20 && OwnedWindows.Count == 0; i++) await Task.Delay(50);
        var (window, button) = OwnedWindows.Reverse()
            .SelectMany(w => w.GetVisualDescendants().OfType<Button>().Select(b => (Window: w, Button: b)))
            .FirstOrDefault(x => x.Button.IsEffectivelyVisible && x.Button.Content is string s && s.Equals(wanted, StringComparison.OrdinalIgnoreCase));
        if (button == null) throw new FormatException($"No question with the button '{text}' ({wanted}).");
        Snap(0.8 * _demoPace);
        MovePointer(this, OwnedPlace(window) + (button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window) ?? default));
        _demo!.ClickPhase = 0;
        Snap(1.0 / _demoFps);
        Ring();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(400);
        Snap(0.4 * _demoPace);
    }

    /// <summary>
    /// Sets a property of what the properties show (e.g. <c>ToolDiameter</c> of a machining operation): moves to its
    /// row, types the value into its field and enters it.
    /// </summary>
    private async Task DemoProperty(string key, string? value)
    {
        var label = Properties.DisplayNameFor(key) ?? throw new FormatException($"No property '{key}' shown.");
        TextBlock row;
        Point? place;
        var tries = 0;
        do
        {
            row = Properties.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.IsEffectivelyVisible && t.Text == label)
                  ?? throw new FormatException($"No row '{label}' in the properties.");
            // A row further down is scrolled into view first.
            row.BringIntoView();
            await Task.Delay(150);
            UpdateLayout();
            // The rows may have been built again meanwhile (after the value set before): then the new one is looked up.
            place = row.TranslatePoint(new Point(0, 0), Properties);
        } while (place == null && ++tries < 10);
        if (place is not { } rowAt) throw new FormatException($"Row '{label}' not placed.");
        Snap(0.3 * _demoPace);
        if (value == null)
        {
            // Only pointed at: the pointer on the row.
            MovePointer(Properties, new Point(Properties.Bounds.Width * 0.5 + 30, rowAt.Y + row.Bounds.Height / 2));
            Snap(0.5 * _demoPace);
            return;
        }
        // The value column: the right half of the properties, on the height of the label.
        var field = new Rect(Properties.Bounds.Width * 0.5, rowAt.Y + row.Bounds.Height / 2 - 11, Properties.Bounds.Width * 0.5 - 8, 22);
        MovePointer(Properties, new Point(field.X + 30, field.Center.Y));
        _demo!.ClickPhase = 0;
        Snap(1.0 / _demoFps);
        Ring();
        var box = new Rect(Properties.TranslatePoint(field.TopLeft, this) ?? field.TopLeft, field.Size);
        // A check box (true / false) is clicked, not typed into; a choice is shown with its translated text.
        var shown = Properties.ShownTextFor(key, value);
        var check = value is "true" or "false";
        for (var i = 0; !check && i <= shown.Length; i++)
        {
            _demo.Field = (box, shown[..i]);
            Snap(i == 0 ? 0.3 * _demoPace : 0.12 * _demoPace);
        }
        if (!check)
        {
            _demo.Key = "Enter";
            Snap(0.4 * _demoPace);
        }
        if (!Properties.SetForDiagnostics(key, value)) throw new FormatException($"Property '{key}' not set.");
        await Task.Delay(100);
        _demo.Field = null;
        _demo.Key = null;
        Snap(0.5 * _demoPace);
    }

    /// <summary>A part of the window for <c>highlight</c>, in window coordinates; "none" (or unknown) = nothing.</summary>
    private Rect? DemoArea(string name)
    {
        Rect? Of(Control c) => c.TranslatePoint(new Point(0, 0), this) is { } p ? new Rect(p, c.Bounds.Size) : null;
        Rect? Union(Rect? a, Rect? b) => a is { } x && b is { } y ? x.Union(y) : a ?? b;
        return name.ToLowerInvariant() switch
        {
            "menu" => Union(Of(MainMenu), Of(ToolbarPanel)),
            "toolbar" => Of(ToolbarPanel),
            "tree" => Of(LeftTabs),
            "properties" => Of(Properties),
            "drawing" => Of(View),
            "messages" => Union(Of(MessagesHeader), Of(Messages)),
            "status" => StatusText.Parent is Control bar ? Of(bar) : Of(StatusText),
            _ => null,
        };
    }

    /// <summary>Clicks the entry of the drawing tree with this text (a layer, object, part or operation).</summary>
    private async Task DemoTree(string text, bool add = false)
    {
        var label = DrawingTree.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.IsEffectivelyVisible && (t.Text == text || t.Text?.TrimEnd(' ', '◄') == text))
                    ?? throw new FormatException($"No '{text}' in the drawing tree.");
        var item = label.FindAncestorOfType<TreeViewItem>() ?? throw new FormatException($"'{text}' is no tree entry.");
        // An entry further up or down is scrolled into view first.
        label.BringIntoView();
        await Task.Delay(100);
        UpdateLayout();
        MovePointer(label, new Point(Math.Min(label.Bounds.Width / 2, 40), label.Bounds.Height / 2));
        // Added to what is selected, as with Ctrl held.
        if (add) _demo!.Key = "Ctrl";
        _demo!.ClickPhase = 0;
        Snap(1.0 / _demoFps);
        if (add) DrawingTree.SelectedItems.Add(item);
        else DrawingTree.SelectedItem = item;
        await Task.Delay(150);
        Ring();
        if (add)
        {
            Snap(0.3 * _demoPace);
            _demo.Key = null;
        }
    }

    /// <summary>
    /// Produces the G-code with the toolbar button (or that of the part chosen in the drawing tree, with its context menu),
    /// into the recording's folder (no file dialog), and shows the start of the file.
    /// </summary>
    private async Task DemoGCode(bool ofPart)
    {
        var part = !ofPart ? null : _session.Inspected as Core.Cam.Part ?? throw new FormatException("'gcode part' without a part chosen in the drawing tree.");
        var name = _session.Document.Name is { Length: > 0 } n ? n : "tutorial";
        var file = Path.Combine(_demoOut, (part == null ? name : $"{name}.{part.Name}") + _settings.DefaultGCodeExtension);
        if (File.Exists(file)) File.Delete(file);
        if (part == null)
        {
            _session.Document.Machining.OutFile = file;
            await DemoButton("Produce G-code (Ctrl+W)");
        }
        else
        {
            part.OutFile = file;
            await DemoContextMenu("Produce Gcode");
        }
        for (var i = 0; i < 600 && !File.Exists(file); i++) await Task.Delay(100);
        await Task.Delay(300);
        if (!File.Exists(file)) throw new FormatException("No G-code was written.");
        _demo!.Document = (Path.GetFileName(file), File.ReadLines(file).Take(22).ToList());
        Snap(0.3);
    }

    /// <summary>
    /// Opens a menu of the menu bar and clicks an entry: "Edit > Remove Arcs" (the texts in English, translated into the
    /// language of the video; submenus with more ">"). The menus are drawn by the overlay, then the entry runs.
    /// </summary>
    private async Task DemoMenu(string path)
    {
        var names = path.Split('>', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var item = MainMenu.Items.OfType<MenuItem>().FirstOrDefault(m => IsMenuText(m.Header, names[0]))
                   ?? throw new FormatException($"No menu '{names[0]}'.");
        MovePointer(item, new Point(item.Bounds.Width / 2, item.Bounds.Height / 2));
        _demo!.ClickPhase = 0;
        Snap(1.0 / _demoFps);
        var at = item.TranslatePoint(new Point(0, item.Bounds.Height), this) ?? new Point(0, 30);
        try
        {
            for (var level = 1; level < names.Length; level++)
            {
                var entries = item.Items.Where(e => e is MenuItem { IsVisible: true } or Separator).ToList();
                var index = entries.FindIndex(e => e is MenuItem m && IsMenuText(m.Header, names[level]));
                if (index < 0) throw new FormatException($"No entry '{names[level]}' in the menu '{names[level - 1]}'.");
                // A long menu: the entries before are left out, so that the one clicked is on the screen.
                var first = 0;
                while (first < index && at.Y + DemoOverlay.MenuTop(MenuLines(entries.Skip(first).ToList()), index - first) + DemoOverlay.MenuRow > Bounds.Height - 20) first++;
                entries = entries.Skip(first).ToList();
                index -= first;
                var lines = MenuLines(entries);
                _demo.Menus.Add((at, lines, -1));
                if (level == 1) Ring();
                else Snap(0.3 * _demoPace);
                var top = at.Y + DemoOverlay.MenuTop(lines, index);
                MovePointer(this, new Point(at.X + 48, top + DemoOverlay.MenuRow / 2));
                _demo.Menus[^1] = (at, lines, index);
                Snap(0.25 * _demoPace);
                item = (MenuItem)entries[index]!;
                if (level < names.Length - 1)
                {
                    // A submenu opens to the right of its entry.
                    var width = Math.Max(180, lines.Max(l => l is { } e ? e.Text.Length * 7.5 + (e.Keys?.Length ?? 0) * 7.5 + 40 : 0) + 56);
                    at = new Point(at.X + width - 4, top - 4);
                }
            }
            _demo.ClickPhase = 0;
            Snap(1.0 / _demoFps);
            Ring();
        }
        finally
        {
            _demo.Menus.Clear();
        }
        Snap(1.0 / _demoFps);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Task.Delay(150);
        Snap(0.3 * _demoPace);

    }

    private static string MenuText(object? header) =>
        (header switch { string s => s, Avalonia.Controls.Primitives.AccessText a => a.Text, TextBlock t => t.Text, _ => null } ?? "").Replace("_", "");

    // The English text, translated as it is or with the access key in front ("Edit" is "_Edit" in the language files).
    private static bool IsMenuText(object? header, string name) => new[] { Tr.T(name), Tr.T("_" + name), name }
        .Any(t => MenuText(header).Equals(t.Replace("_", ""), StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<(string Text, string? Keys)?> MenuLines(List<object?> entries) => entries
            .Select(e => e is MenuItem m ? ((string Text, string? Keys)?)(MenuText(m.Header), m.InputGesture?.ToString().Replace("OemPlus", "+").Replace("OemMinus", "-")) : null)
            .ToList();

    /// <summary>A right click on the entry chosen in the drawing tree, then on an entry of its context menu.</summary>
    private async Task DemoContextMenu(string name)
    {
        if (DrawingTree.SelectedItem is not TreeViewItem { ContextMenu: { } menu }) throw new FormatException("Nothing with a context menu chosen in the drawing tree.");
        var entries = menu.Items.Where(e => e is MenuItem { IsVisible: true } or Separator).ToList();
        var index = entries.FindIndex(e => e is MenuItem m && IsMenuText(m.Header, name));
        if (index < 0) throw new FormatException($"No entry '{name}' in the context menu.");
        var lines = MenuLines(entries);
        _demo!.ClickPhase = 0;
        Snap(1.0 / _demoFps);
        var at = _demo.Pointer!.Value;
        try
        {
            _demo.Menus.Add((at, lines, -1));
            Ring();
            Snap(0.4 * _demoPace);
            MovePointer(this, new Point(at.X + 48, at.Y + DemoOverlay.MenuTop(lines, index) + DemoOverlay.MenuRow / 2));
            _demo.Menus[^1] = (at, lines, index);
            Snap(0.6 * _demoPace);
            _demo.ClickPhase = 0;
            Snap(1.0 / _demoFps);
            Ring();
        }
        finally
        {
            _demo.Menus.Clear();
        }
        Snap(1.0 / _demoFps);
        ((MenuItem)entries[index]!).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    /// <summary>The file dialog of a plugin during the tutorial: the file of a <c>file</c> step, its name typed.</summary>
    private Task<string?> DemoOpenFileAsync(string title)
    {
        if (_demoFiles.Count == 0) throw new FormatException("A file dialog without a 'file' step before it.");
        var name = _demoFiles.Dequeue();
        var path = File.Exists(Path.Combine(_demoOut, name)) ? Path.Combine(_demoOut, name) : Path.GetFullPath(Path.Combine(_demoBaseDir, name));
        if (!File.Exists(path)) throw new FormatException($"No file '{name}' for the file dialog.");
        TypeFileName(title, Path.GetFileName(path));
        return Task.FromResult<string?>(path);
    }

    /// <summary>
    /// The save dialog of a plugin during the tutorial: the name of a <c>file</c> step (else the suggested name), typed,
    /// in the recording's folder.
    /// </summary>
    private Task<string?> DemoSaveFileAsync(string title, string suggestedName)
    {
        var name = Path.GetFileName(_demoFiles.Count > 0 ? _demoFiles.Dequeue() : suggestedName);
        if (string.IsNullOrWhiteSpace(name)) throw new FormatException("A save dialog without a file name: add a 'file' step before it.");
        TypeFileName(title, name);
        return Task.FromResult<string?>(Path.Combine(_demoOut, name));
    }

    /// <summary>A file name typed into the file dialog shown over the window, then Enter.</summary>
    private void TypeFileName(string title, string shown)
    {
        if (_demo == null) return;
        var label = Tr.T("File name:");
        _demo.Prompt = (title, label, "");
        Snap(0.6 * _demoPace);
        for (var i = 1; i <= shown.Length; i++)
        {
            _demo.Prompt = (title, label, shown[..i]);
            Snap(0.08 * _demoPace);
        }
        _demo.Key = "Enter";
        Snap(0.6 * _demoPace);
        _demo.Key = null;
        _demo.Prompt = null;
        Snap(0.2);
    }

    /// <summary>A value prompt during the tutorial: shown over the window, the answer typed letter by letter.</summary>
    private Task<string?> DemoPromptAsync(string title, string label, string? defaultValue)
    {
        var answer = _demoAnswers.Count > 0 ? _demoAnswers.Dequeue() : defaultValue ?? "";
        if (_demo == null) return Task.FromResult<string?>(answer);
        _demo.Prompt = (title, label, "");
        Snap(0.6 * _demoPace);
        for (var i = 1; i <= answer.Length; i++)
        {
            _demo.Prompt = (title, label, answer[..i]);
            Snap(0.12 * _demoPace);
        }
        _demo.Key = "Enter";
        Snap(0.6 * _demoPace);
        _demo.Key = null;
        _demo.Prompt = null;
        return Task.FromResult<string?>(answer);
    }

    /// <summary>
    /// The name of the ready sound file of a sentence, after the text itself, so that a changed sentence is never spoken
    /// with the old words. The same as speech_name in docs/tutorials/speech/speak.py, which makes the files.
    /// </summary>
    public static string SpeechFile(string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text.Trim())))[..16] + ".opus";

    /// <summary>
    /// A caption whose sound file lies ready beside the script (speech/de/...), spoken by a better voice than Piper's:
    /// starting now in the video. Its length in seconds; null when there is none, or no ffmpeg to read it.
    /// </summary>
    private double? SpeakReady(string text, string language)
    {
        var ready = Path.Combine(_demoBaseDir, "speech", language, SpeechFile(text));
        if (!File.Exists(ready))
        {
            if (Directory.Exists(Path.GetDirectoryName(ready))) Log($"No sound file for: {text}");
            return null;
        }
        var dir = Path.Combine(_demoOut, "speech");
        Directory.CreateDirectory(dir);
        var wav = Path.Combine(dir, $"s{_demoSpeech.Count:D3}.wav");
        try
        {
            // At the sample rate of the Piper voices, as all captions of a video go into one track.
            using var ffmpeg = Process.Start(new ProcessStartInfo("ffmpeg",
                ["-nostdin", "-y", "-loglevel", "error", "-i", ready, "-ac", "1", "-ar", "22050", "-c:a", "pcm_s16le", wav])
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            })!;
            ffmpeg.StandardInput.Close();
            if (!ffmpeg.WaitForExit(TimeSpan.FromSeconds(30))) ffmpeg.Kill();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null; // without ffmpeg there is no video either
        }
        if (!File.Exists(wav) || WavSeconds(wav) is not { } seconds) return null;
        _demoSpeech.Add((_demoTime, wav));
        return seconds;
    }

    /// <summary>
    /// Speaks a caption with Piper into a sound file of the recording, starting now in the video; returns its length in
    /// seconds, or null when Piper or a voice for the language is not there (the video is then silent).
    /// </summary>
    /// <summary>What the next caption speaks instead of its text (a <c>say</c> line); null = the caption.</summary>
    private string? _demoSay;

    /// <summary>English words in German captions and how to write them for the German voice (the start of a word: also
    /// in "Plugins", "Plugin-Ordner").</summary>
    private static readonly (string Word, string Spoken)[] EnglishInGerman = [("Plugin", "Plaggin")];

    /// <summary>
    /// A caption as it is spoken: units and formulas written out, as a reader would say them ("6 mm" → "6 Millimeter",
    /// "d1 / 4" → "d 1 geteilt durch 4"), and without the dashes and quotes that are there for reading.
    /// </summary>
    public static string SpokenText(string text, string language)
    {
        var de = language.StartsWith("de", StringComparison.OrdinalIgnoreCase);
        var t = text.Replace("–", ",").Replace("„", "").Replace("“", "").Replace("\"", "");
        // Units after a number.
        t = System.Text.RegularExpressions.Regex.Replace(t, @"(\d)\s*mm\b", de ? "$1 Millimeter" : "$1 millimeters");
        // M16x2 (a thread): diameter by pitch.
        t = System.Text.RegularExpressions.Regex.Replace(t, @"\bM(\d+)\s*[x×]\s*(\d+(?:[.,]\d+)?)", de ? "M $1 mal $2" : "M $1 by $2");
        // Names of dimensions and variables: a letter and a number are said apart (d1 → d 1).
        t = System.Text.RegularExpressions.Regex.Replace(t, @"\b([a-zA-Z])(\d+)\b", "$1 $2");
        // Operators between two terms.
        t = System.Text.RegularExpressions.Regex.Replace(t, @"(?<=\w)\s*/\s*(?=\w)", de ? " geteilt durch " : " divided by ");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"(?<=\w)\s*\*\s*(?=\w)", de ? " mal " : " times ");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"(?<=\w)\s+\+\s+(?=\w)", de ? " plus " : " plus ");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"(?<=\w)\s+-\s+(?=\w)", de ? " minus " : " minus ");
        // English words in German text, spelt so that the German voice says them in English ("Plugin": plˈaɡɪn, not
        // plˈuːɡɪn).
        if (de)
            foreach (var (word, spoken) in EnglishInGerman)
                t = System.Text.RegularExpressions.Regex.Replace(t, $@"\b{word}", spoken, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return t;
    }

    private double? Speak(string text, string language)
    {
        var folder = PiperFolder;
        var exe = Path.Combine(folder, "piper", OperatingSystem.IsWindows() ? "piper.exe" : "piper");
        var voices = Path.Combine(folder, "voices");
        if (!File.Exists(exe) || !Directory.Exists(voices)) return null;
        var voice = _demoVoice is { Length: > 0 } named ? Path.Combine(voices, named + ".onnx")
            : Directory.GetFiles(voices, language + "_*.onnx").OrderBy(f => f).FirstOrDefault();
        if (voice == null || !File.Exists(voice)) return null;

        var dir = Path.Combine(_demoOut, "speech");
        Directory.CreateDirectory(dir);
        var wav = Path.Combine(dir, $"s{_demoSpeech.Count:D3}.wav");
        var start = new ProcessStartInfo(exe, ["--model", voice, "--output_file", wav])
        {
            RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        using (var piper = Process.Start(start)!)
        {
            piper.StandardInput.WriteLine(text);
            piper.StandardInput.Close();
            piper.StandardError.ReadToEnd();
            piper.WaitForExit();
        }
        if (!File.Exists(wav) || WavSeconds(wav) is not { } seconds) return null;
        _demoPiper = true;
        _demoSpeech.Add((_demoTime, wav));
        return seconds;
    }

    /// <summary>The length of a PCM wave file in seconds (null when it cannot be read).</summary>
    private static double? WavSeconds(string wav) => ReadWav(wav) is { } w ? (double)w.Samples.Length / w.Rate : null;

    /// <summary>The samples of a 16 bit PCM wave file (mono, or the first channel) and its sample rate.</summary>
    private static (short[] Samples, int Rate)? ReadWav(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 44 || Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF") return null;
        int rate = 0, channels = 1, bits = 16, pos = 12;
        while (pos + 8 <= bytes.Length)
        {
            var id = Encoding.ASCII.GetString(bytes, pos, 4);
            var size = BitConverter.ToInt32(bytes, pos + 4);
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(bytes, pos + 10);
                rate = BitConverter.ToInt32(bytes, pos + 12);
                bits = BitConverter.ToInt16(bytes, pos + 22);
            }
            else if (id == "data" && bits == 16 && rate > 0)
            {
                var count = Math.Min(size, bytes.Length - pos - 8) / 2 / channels;
                var samples = new short[count];
                for (var i = 0; i < count; i++) samples[i] = BitConverter.ToInt16(bytes, pos + 8 + i * 2 * channels);
                return (samples, rate);
            }
            pos += 8 + size + (size & 1);
        }
        return null;
    }

    /// <summary>The spoken captions as one sound track the length of the video (16 bit mono PCM).</summary>
    private string? WriteNarration()
    {
        if (_demoSpeech.Count == 0) return null;
        var clips = _demoSpeech.Select(s => (s.Start, Wav: ReadWav(s.Wav))).Where(c => c.Wav != null).ToList();
        if (clips.Count == 0) return null;
        var rate = clips[0].Wav!.Value.Rate;
        // Exactly as long as the video: ffmpeg needs no -shortest (which hung with some lengths).
        var track = new short[(int)Math.Ceiling(_demoTime * rate)];
        foreach (var (startTime, wav) in clips)
        {
            var at = (int)(startTime * rate);
            var samples = wav!.Value.Samples;
            for (var i = 0; i < samples.Length && at + i < track.Length; i++) track[at + i] = samples[i];
        }
        var path = Path.Combine(_demoOut, "narration.wav");
        using var file = new BinaryWriter(File.Create(path));
        file.Write(Encoding.ASCII.GetBytes("RIFF"));
        file.Write(36 + track.Length * 2);
        file.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        file.Write(16);
        file.Write((short)1);
        file.Write((short)1);
        file.Write(rate);
        file.Write(rate * 2);
        file.Write((short)2);
        file.Write((short)16);
        file.Write(Encoding.ASCII.GetBytes("data"));
        file.Write(track.Length * 2);
        foreach (var s in track) file.Write(s);
        return path;
    }

    /// <summary>Saves the window as it is now, shown for <paramref name="seconds"/>.</summary>
    private void Snap(double seconds)
    {
        if (_demo == null || seconds <= 0) return;
        _demo.InvalidateVisual();
        View.InvalidateVisual();
        UpdateLayout();
        var size = new PixelSize((int)Bounds.Width, (int)Bounds.Height);
        using var bitmap = new RenderTargetBitmap(size);
        bitmap.Render(this);
        // Windows BamCam opened (the simulation) are windows of their own: drawn into the picture where they are.
        var owned = OwnedWindows.Where(w => w.IsVisible && w.Bounds.Width > 0).ToList();
        // The quick menu of the sketch mode is a popup, a window of its own too: drawn where it opened in the view.
        var quick = DemoQuickMenu();
        if (owned.Count > 0 || quick != null)
        {
            using var composite = new RenderTargetBitmap(size);
            using (var ctx = composite.CreateDrawingContext())
            {
                ctx.DrawImage(bitmap, new Rect(0, 0, size.Width, size.Height));
                foreach (var w in owned)
                {
                    w.UpdateLayout();
                    using var shot = new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width, (int)w.Bounds.Height));
                    shot.Render(w);
                    var box = new Rect(OwnedPlace(w), w.Bounds.Size);
                    ctx.FillRectangle(new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(70, 0, 0, 0)), box.Translate(new Vector(5, 6)));
                    ctx.DrawImage(shot, box);
                }
                if (quick is var (root, quickAt))
                {
                    root.UpdateLayout();
                    var quickSize = new PixelSize(Math.Max(1, (int)Math.Ceiling(root.Bounds.Width)), Math.Max(1, (int)Math.Ceiling(root.Bounds.Height)));
                    using var shot = new RenderTargetBitmap(quickSize);
                    shot.Render(root);
                    var box = new Rect(quickAt, root.Bounds.Size);
                    ctx.FillRectangle(new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(50, 0, 0, 0)), box.Translate(new Vector(3, 4)));
                    ctx.DrawImage(shot, box);
                }
                // The pointer and the captions stay on top.
                using var overlay = new RenderTargetBitmap(size);
                overlay.Render(_demo);
                ctx.DrawImage(overlay, new Rect(0, 0, size.Width, size.Height));
            }
            SaveFrame(composite, seconds);
            return;
        }
        SaveFrame(bitmap, seconds);
    }

    /// <summary>The open quick menu of the sketch mode: the popup's root and where it is in this window.</summary>
    private (Layoutable Root, Point At)? DemoQuickMenu()
    {
        if (_sketchQuickMenu is not var (_, content, at) || content.GetVisualRoot() is not Layoutable root || root == this) return null;
        return View.TranslatePoint(at, this) is { } inWindow ? (root, inWindow) : null;
    }

    /// <summary>Moves to the button of the open quick menu whose tooltip starts with <paramref name="text"/> and clicks it.</summary>
    private async Task DemoQuick(string text)
    {
        // The popup opens and is laid out a moment after the key.
        for (var i = 0; i < 20 && DemoQuickMenu() == null; i++) await Task.Delay(50);
        if (DemoQuickMenu() is not var (root, at) || _sketchQuickMenu is not var (_, content, _))
            throw new FormatException("No quick menu open for 'quick' (press the space bar in the sketch mode first).");
        var wanted = Tr.T(text);
        var button = content.GetVisualDescendants().OfType<Button>().FirstOrDefault(b =>
                         ToolTip.GetTip(b) is string tip && tip.StartsWith(wanted, StringComparison.OrdinalIgnoreCase))
                     ?? throw new FormatException($"No button '{text}' ({wanted}) in the quick menu.");
        var centre = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), root) ?? default;
        MovePointer(this, at + centre);
        Snap(0.3 * _demoPace);
        _demo!.ClickPhase = 0;
        Snap(1.0 / _demoFps);
        Ring();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(100);
        Snap(0.3 * _demoPace);
    }

    /// <summary>Where a window BamCam opened is drawn: as on the screen, relative to this window; centred when that is not known.</summary>
    private Point OwnedPlace(Window w)
    {
        var scale = RenderScaling > 0 ? RenderScaling : 1;
        var at = new Point((w.Position.X - Position.X) / scale, (w.Position.Y - Position.Y) / scale);
        if (at.X < -w.Bounds.Width / 2 || at.Y < 0 || at.X > Bounds.Width - 40 || at.Y > Bounds.Height - 40)
            at = new Point((Bounds.Width - w.Bounds.Width) / 2, (Bounds.Height - w.Bounds.Height) / 2);
        return at;
    }

    private void SaveFrame(RenderTargetBitmap bitmap, double seconds)
    {
        var file = $"f{_demoFrames.Count:D5}.png";
        bitmap.Save(Path.Combine(_demoOut, file));
        _demoFrames.Add((file, seconds));
        _demoTime += seconds;
    }

    /// <summary>The list of pictures for ffmpeg, the captions as subtitles, and the video when ffmpeg is there.</summary>
    private void WriteDemoFiles()
    {
        var list = new StringBuilder();
        foreach (var (file, seconds) in _demoFrames)
            list.Append(CultureInfo.InvariantCulture, $"file '{file}'\nduration {seconds:0.####}\n");
        // ffmpeg takes the duration of the last picture only when it is listed once more.
        if (_demoFrames.Count > 0) list.Append(CultureInfo.InvariantCulture, $"file '{_demoFrames[^1].File}'\n");
        File.WriteAllText(Path.Combine(_demoOut, "frames.txt"), list.ToString());

        var srt = new StringBuilder();
        static string Time(double s) => TimeSpan.FromSeconds(s).ToString(@"hh\:mm\:ss\,fff", CultureInfo.InvariantCulture);
        for (var i = 0; i < _demoCaptions.Count; i++)
        {
            var (from, to, text) = _demoCaptions[i];
            srt.Append(CultureInfo.InvariantCulture, $"{i + 1}\n{Time(from)} --> {Time(to)}\n{text}\n\n");
        }
        File.WriteAllText(Path.Combine(_demoOut, "captions.srt"), srt.ToString());
        // The same for web pages (WebVTT: a header and a point before the milliseconds).
        var vtt = "WEBVTT\n\n" + System.Text.RegularExpressions.Regex.Replace(srt.ToString(), @"(\d\d:\d\d:\d\d),(\d\d\d)", "$1.$2");
        File.WriteAllText(Path.Combine(_demoOut, "captions.vtt"), vtt);
        // Title, language and length, for the list of tutorials on the website.
        File.WriteAllText(Path.Combine(_demoOut, "info.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            title = _demoTitle, language = _demoLanguage, seconds = Math.Round(_demoTime, 1), order = _demoOrder,
        }));

        var name = Path.GetFileName(_demoOut.TrimEnd(Path.DirectorySeparatorChar)) + ".mp4";
        var video = Path.Combine(Path.GetDirectoryName(_demoOut)!, name);
        var narration = WriteNarration();
        // -nostdin: started by a window program, ffmpeg otherwise polls an input it cannot read for keys (q to quit)
        // and could spin there for good with the CPU at full load.
        List<string> args = ["-nostdin", "-y", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", "frames.txt"];
        if (narration != null) args.AddRange(["-i", narration]);
        args.AddRange(["-vf", $"fps={_demoFps},scale=trunc(iw/2)*2:trunc(ih/2)*2", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "20"]);
        // The encoder chooses the bitrate: a fixed 96k made the AAC encoder hang with some narrations (mono 22 kHz).
        // The Piper voice drops at the end of some sentences to almost a whisper ("60 hoch"): a compressor evens out the
        // loudness, a limiter keeps the peaks below full scale. The ready sound files are even already, and only made a little louder.
        if (narration != null && !_demoPiper) args.AddRange(["-af", "volume=4dB,alimiter=limit=0.9:level=false", "-c:a", "aac"]);
        else if (narration != null)
            args.AddRange(["-af", "acompressor=threshold=-30dB:ratio=6:attack=5:release=80:makeup=6,alimiter=limit=0.8:level=false", "-c:a", "aac"]);
        args.Add(video);
        try
        {
            using var ffmpeg = Process.Start(new ProcessStartInfo("ffmpeg", args)
            {
                WorkingDirectory = _demoOut, UseShellExecute = false, RedirectStandardInput = true,
            });
            ffmpeg?.StandardInput.Close();
            // Never wait forever: a hanging ffmpeg is stopped (and the window does not hang with it).
            if (ffmpeg != null && !ffmpeg.WaitForExit(TimeSpan.FromMinutes(10)))
            {
                ffmpeg.Kill();
                ffmpeg.WaitForExit();
            }
            Log(ffmpeg is { ExitCode: 0 } ? $"Video: {video}" : "ffmpeg failed.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Log($"ffmpeg not found: the pictures and frames.txt are in {_demoOut}.");
        }
        File.WriteAllText(Path.Combine(_demoOut, "demo.log"), Messages.Text);
    }
}
