using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using BamCam.App.Controls;
using BamCam.App.Drawing;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.App.Services;

public enum OutFilePrompt { IfExists, Always, Never }

/// <summary>How windows are drawn on Linux: with the processor, or with the graphics card (OpenGL).</summary>
public enum LinuxRendering { Software, [Description("OpenGL")] OpenGL }

/// <summary>Grid definition for one unit system.</summary>
public sealed class GridInfo
{
    public Point2 Minimum { get; set; }
    public Point2 Maximum { get; set; }
    [DisplayName("Major Scale")] public double MajorScale { get; set; }
    [DisplayName("Minor Scale")] public double MinorScale { get; set; }

    public override string ToString() => $"{MinorScale} / {MajorScale}";
}

/// <summary>
/// Application configuration (Tools ▸ Options), stored as JSON in the system folder.
/// Property categories are shown as groups in the options dialog.
/// </summary>
public sealed class AppSettings
{
    public const int CurrentVersion = 1;

    [Browsable(false)] public int Version { get; set; } = CurrentVersion;

    // ---- General ----
    [Category("General"), DisplayName("Language"), Choices(nameof(LanguageChoices)),
     Description("User interface language. Automatic = language of the operating system (English if there is no translation for it). Further languages: put a {code}.json file into the lang folder of the system folder.")]
    public string Language { get; set; } = "";

    /// <summary>Entries of the language list: automatic, then every available translation in its own name.</summary>
    public static IEnumerable<KeyValuePair<string, string>> LanguageChoices() =>
        new[] { new KeyValuePair<string, string>("", Tr.T("Automatic (system language)")) }
            .Concat(Tr.Available().Select(l => new KeyValuePair<string, string>(l.Code, l.Name)));

    // ---- Display ----
    [Category("Display"), DisplayName("Show Grid")] public bool ShowGrid { get; set; } = true;
    [Category("Display"), DisplayName("Show Axis")] public bool ShowAxis { get; set; } = true;
    [Category("Display"), DisplayName("Show Axis Indicator"), Description("X, Y and Z arrows in the lower left corner of the drawing that show the direction of view. A click on an arrow tip looks along that axis, a click on the centre gives the isometric view.")]
    public bool ShowAxisIndicator { get; set; } = true;
    [Category("Display"), DisplayName("Show Toolpaths")] public bool ShowToolpaths { get; set; } = true;
    [Category("Display"), DisplayName("Show Direction Arrows")] public bool ShowDirectionArrows { get; set; } = true;
    [Category("Display"), DisplayName("Shade Surfaces"), Description("Show meshes as shaded surfaces instead of wireframes.")]
    public bool ShadeSurfaces { get; set; } = true;
    [Category("Display"), DisplayName("Show Nests")] public bool ShowNests { get; set; } = true;
    [Category("Display"), DisplayName("Select Fade"), Description("Fade unselected objects while something is selected.")]
    public bool SelectFade { get; set; } = true;
    [Category("Display"), DisplayName("Holding Tab Drag Toolpath Refresh"), Description("Regenerate the toolpath while a holding tab is dragged.")]
    public bool TabDragToolpathRefresh { get; set; }

    // ---- Colors ----
    [Category("Colors"), DisplayName("View Background Color")] public RgbColor ViewBackColor { get; set; } = new(50, 50, 60);
    [Category("Colors"), DisplayName("Grid Minor Color")] public RgbColor GridMinorColor { get; set; } = new(58, 58, 68);
    [Category("Colors"), DisplayName("Grid Major Color")] public RgbColor GridMajorColor { get; set; } = new(80, 80, 90);
    [Category("Colors"), DisplayName("Select Color")] public RgbColor SelectColor { get; set; } = new(255, 0, 0);
    [Category("Colors"), DisplayName("Toolpath Line Color")] public RgbColor ToolpathLineColor { get; set; } = new(35, 85, 205);
    [Category("Colors"), DisplayName("Toolpath Arc Color")] public RgbColor ToolpathArcColor { get; set; } = new(0, 220, 0);
    [Category("Colors"), DisplayName("Toolpath Rapid Color")] public RgbColor ToolpathRapidColor { get; set; } = new(255, 69, 0);
    [Category("Colors"), DisplayName("Cut Width Color")] public RgbColor CutWidthColor { get; set; } = new(0, 139, 139);
    [Category("Colors"), DisplayName("Default Layer Color"),
     Description("Colour of the layers of new drawings and of new layers. Light grey stands apart from the red and green axes; CamBam's yellow green (127,255,0) is close to the green Y axis.")]
    public RgbColor DefaultLayerColor { get; set; } = NewLayerColor;

    /// <summary>The default colour of new layers: light grey, apart from the axes (CamBam's yellow green was all but the Y axis).</summary>
    public static readonly RgbColor NewLayerColor = new(220, 220, 220);

    /// <summary>1 once the layer colour of settings saved before light grey was the default has been looked at.</summary>
    [Browsable(false)] public int LayerColorVersion { get; set; }

    // ---- Grid ----
    [Category("Grid"), DisplayName("Grid Info (Metric)")]
    public GridInfo GridMetric { get; set; } = new() { Minimum = new(-100, -100), Maximum = new(100, 100), MajorScale = 10, MinorScale = 1 };

    [Category("Grid"), DisplayName("Grid Info (Inches)")]
    public GridInfo GridInches { get; set; } = new() { Minimum = new(-4, -4), Maximum = new(4, 4), MajorScale = 1, MinorScale = 0.0625 };

    // ---- Drawing ----
    [Category("Drawing"), DisplayName("Drawing Units"), Description("Units for new drawings.")]
    public DrawingUnits DrawingUnits { get; set; } = DrawingUnits.Millimeters;
    [Category("Drawing"), DisplayName("Default Font Family"), Description("Font for text objects without a font."), FontName]
    public string DefaultFontFamily { get; set; } = "Arial";
    [Category("Drawing"), DisplayName("Repeat Commands"), Description("Drawing commands restart after finishing an object until Esc.")]
    public bool RepeatCommands { get; set; } = true;
    [Category("Drawing"), DisplayName("Rotation Mode"),
     Description("Mouse buttons that rotate the view: Alt + left drag; Left Middle: hold the middle button and drag with the left one; Left Right: hold the right button and drag with the left one (for mice without a middle button); Middle Drag: drag with the middle button (Ctrl or Shift + middle button pans); Right Drag: drag with the right button (a right click without moving opens the context menu). Alt + left drag works in every mode.")]
    public RotationMode RotationMode { get; set; } = RotationMode.AltLeft;
    [Category("Drawing"), DisplayName("Snap To Grid")] public bool SnapToGrid { get; set; } = true;
    [Category("Drawing"), DisplayName("Snap To Points")] public bool SnapToPoints { get; set; }
    /// <summary>Kinds of object snap points (View ▸ Object Snap Modes).</summary>
    [Browsable(false)] public BamCam.Core.Cad.SnapKinds ObjectSnap { get; set; } = BamCam.Core.Cad.SnapKinds.All;
    [Category("Drawing"), DisplayName("Spline To Polyline Tolerance"),
     Description("Largest deviation of the lines and arcs used for splines (display, toolpaths, export as polylines).")]
    public double SplineTolerance { get; set; } = 0.001;

    // ---- Display ----
    [Category("Display"), DisplayName("Linux Rendering"),
     Description("Linux only, from the next start: how windows are drawn. Software: with the processor; never flickers. OpenGL: with the graphics card, faster with very large drawings, but with some graphics drivers (often without a compositor, e.g. on LinuxCNC machines) the window flickers when the mouse moves and shows what is behind it. The start option --rendering or BAMCAM_RENDERING takes precedence.")]
    public LinuxRendering LinuxRendering { get; set; } = LinuxRendering.Software;
    /// <summary>The note about Linux Rendering was shown (once, at the first start on Linux).</summary>
    [Browsable(false)] public bool LinuxRenderingNoted { get; set; }

    // ---- CAM ----
    [Category("CAM"), DisplayName("Default Post Processor"), Description("Post processor used when a drawing does not name one.")]
    public string DefaultPostProcessor { get; set; } = "Default";
    [Category("CAM"), DisplayName("Default GCode Extension")] public string DefaultGCodeExtension { get; set; } = ".nc";
    [Category("CAM"), DisplayName("Out File Prompt"), Description("When to ask for the G-code file name: if the file exists, always, or never.")]
    public OutFilePrompt OutFilePrompt { get; set; } = OutFilePrompt.IfExists;
    [Category("CAM"), DisplayName("G-code Follows Selection"),
     Description("Machining > Produce G-code (Ctrl+W) and its toolbar button post only the part or operation selected in the drawing tree (all of them when Machining, the drawing or nothing is selected). Off: they always post the whole drawing, as in CamBam. The right-click menus of a part or operation post just that one either way.")]
    public bool GCodeFollowsSelection { get; set; }

    [Category("CAM"), DisplayName("Lathe: X+ Towards the Operator"),
     Description("The X axis of the lathe points to the operator: its tools work in front of the centre, between you and the part (most manual and converted lathes, gang tooling in front). The tool window then shows the lathe as you see it from above, X+ down towards you. Off: X+ up, as on a lathe with the turret behind the centre. The G-code is the same either way.")]
    public bool LatheXTowardsOperator { get; set; } = true;
    [Category("CAM"), DisplayName("GCode Editor"), Description("External editor command for Edit Gcode. Empty = internal editor.")]
    public string GCodeEditor { get; set; } = "";

    // ---- Files ----
    [Category("Files"), DisplayName("File Backups"), Description("Number of name.b1 … name.bN backups kept when saving.")]
    public int FileBackups { get; set; } = 3;
    [Category("Files"), DisplayName("Recent Files Count")] public int MaxRecentFiles { get; set; } = 10;
    [Category("Files"), DisplayName("Drawing Template"),
     Description("A .cb drawing that File > New starts from (post processor, stock, styles, layers, objects and operations). Empty = an empty drawing. The template file itself is never changed; File > New from Template chooses one each time.")]
    public string DrawingTemplate { get; set; } = "";
    [Category("Files"), DisplayName("Join DXF Outlines"),
     Description("Opening or inserting a DXF file joins lines, arcs, splines and open polylines whose ends meet into outlines, each layer on its own. Undo brings the single objects back.")]
    public bool DxfJoin { get; set; } = true;
    [Category("Files"), DisplayName("DXF Join Tolerance"),
     Description("How far apart the ends may be to be joined when a DXF file is read, in the units of the file.")]
    public double DxfJoinTolerance { get; set; } = 0.001;
    [Category("Files"), DisplayName("DXF Export Version"),
     Description("R2000 keeps splines as splines; R12 is read by older programs (splines and texts become polylines).")]
    public BamCam.IO.Dxf.DxfVersion DxfExportVersion { get; set; } = BamCam.IO.Dxf.DxfVersion.R2000;
    [Browsable(false)] public List<string> RecentFiles { get; set; } = [];

    /// <summary>Plugin files the user allowed or refused (path, SHA-256, enabled).</summary>
    [Browsable(false)] public List<PluginApproval> Plugins { get; set; } = [];

    // ---- AI assistants ----
    [Category("AI Assistants"), DisplayName("Allow AI Assistants (MCP)"),
     Description("AI assistants on this computer that speak MCP (Model Context Protocol) may work with the open drawing: read it, look at it, and after you have agreed draw and set up operations. Each change can be undone. They cannot save drawings or write G-code files. What the assistant reads goes to its provider. The message window shows the command to enter in the assistant.")]
    public bool AllowAiAssistants { get; set; }

    // ---- Updates ----
    [Category("Updates"), DisplayName("Check For Updates"),
     Description("At start, at most once a day, ask GitHub whether a newer BamCam version exists. Only the list of versions is requested; nothing about you or your drawings is sent.")]
    public bool CheckForUpdates { get; set; }
    [Category("Updates"), DisplayName("Offer Prereleases"), Description("Also offer test versions (e.g. 0.8.0-beta.1).")]
    public bool UpdatePrereleases { get; set; }
    /// <summary>The question about update checks was answered (asked once at the first start).</summary>
    [Browsable(false)] public bool UpdateCheckAsked { get; set; }
    [Browsable(false)] public DateTime? LastUpdateCheck { get; set; }
    /// <summary>Version the user chose to skip ("Skip This Version").</summary>
    [Browsable(false)] public string? SkippedVersion { get; set; }

    /// <summary>Script object texts (SHA-256) the user allowed to run.</summary>
    [Browsable(false)] public List<string> ApprovedScripts { get; set; } = [];

    /// <summary>Post-build commands the user allowed to run (program and argument template).</summary>
    [Browsable(false)] public List<string> ApprovedPostBuildCommands { get; set; } = [];

    /// <summary>Reference of the align commands.</summary>
    [Browsable(false)] public BamCam.Core.Cad.AlignReference AlignReference { get; set; } = BamCam.Core.Cad.AlignReference.LastSelected;
    [Browsable(false)] public BamCam.Core.Cad.AlignX AlignX { get; set; } = BamCam.Core.Cad.AlignX.Left;
    [Browsable(false)] public BamCam.Core.Cad.AlignY AlignY { get; set; } = BamCam.Core.Cad.AlignY.Bottom;
    [Browsable(false)] public BamCam.Core.Cad.AlignZ AlignZ { get; set; } = BamCam.Core.Cad.AlignZ.None;
    /// <summary>Align dialog: the objects moved as one block (their places to each other kept).</summary>
    [Browsable(false)] public bool AlignTogether { get; set; }

    /// <summary>How the properties are shown (closed groups, search field and description).</summary>
    [Browsable(false)] public PropertyViewSettings PropertyView { get; set; } = new();

    /// <summary>Last inputs of File ▸ Print and the PDF export.</summary>
    [Browsable(false)] public PrintOptions Print { get; set; } = new();

    /// <summary>Last inputs of Tools ▸ Speeds and Feeds.</summary>
    [Browsable(false)] public SpeedsFeedsSettings SpeedsFeeds { get; set; } = new();

    // ---- Window (not shown in the dialog) ----
    [Browsable(false)] public double WindowWidth { get; set; } = 1366;
    [Browsable(false)] public double WindowHeight { get; set; } = 860;
    [Browsable(false)] public bool WindowMaximized { get; set; }
    [Browsable(false)] public double LeftColumnWidth { get; set; } = 310;
    [Browsable(false)] public double MessagesHeight { get; set; } = 110;
    /// <summary>The Numeric Transform window was open when BamCam was closed: it opens again at the next start.</summary>
    [Browsable(false)] public bool NumericTransformOpen { get; set; }
    /// <summary>Where the Numeric Transform window was last, in screen pixels (null: not opened yet).</summary>
    [Browsable(false)] public int? NumericTransformX { get; set; }
    [Browsable(false)] public int? NumericTransformY { get; set; }

    // ------------------------------------------------------------------ persistence

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(), new Point2Converter(), new RgbColorConverter() },
    };

    /// <summary>Points as "x,y" (geometry structs have computed properties that must not be serialized).</summary>
    private sealed class Point2Converter : JsonConverter<Point2>
    {
        public override Point2 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var parts = (reader.GetString() ?? "").Split(',');
            double P(int i) => i < parts.Length && double.TryParse(parts[i], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
            return new Point2(P(0), P(1));
        }

        public override void Write(Utf8JsonWriter writer, Point2 value, JsonSerializerOptions options) =>
            writer.WriteStringValue(FormattableString.Invariant($"{value.X},{value.Y}"));
    }

    /// <summary>Colours as "r,g,b", like in drawing files.</summary>
    private sealed class RgbColorConverter : JsonConverter<RgbColor>
    {
        public override RgbColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var parts = (reader.GetString() ?? "").Split(',');
            byte B(int i) => i < parts.Length && byte.TryParse(parts[i].Trim(), out var v) ? v : (byte)0;
            return new RgbColor(B(0), B(1), B(2));
        }

        public override void Write(Utf8JsonWriter writer, RgbColor value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }

    public static string DefaultPath => Path.Combine(SystemLibrary.SystemFolder, "settings.json");

    /// <summary>Loads settings; missing or unreadable files give defaults (the error is reported, not thrown).</summary>
    public static AppSettings Load(string path, out string? error)
    {
        error = null;
        if (!File.Exists(path)) return new AppSettings();
        try
        {
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new AppSettings();
            s.Sanitize();
            return s;
        }
        catch (Exception ex)
        {
            error = Tr.F("Settings file '{0}' could not be read ({1}); using defaults.", path, ex.Message);
            return new AppSettings();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }

    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, Json), Json)!;

    /// <summary>Repairs values that would break the UI (from hand-edited or older files).</summary>
    public void Sanitize()
    {
        Print ??= new PrintOptions();
        // Settings saved while yellow green was the default layer colour: still that default, they get light grey once;
        // a colour chosen in the options stays.
        if (LayerColorVersion < 1)
        {
            if (DefaultLayerColor == RgbColor.DefaultLayer) DefaultLayerColor = NewLayerColor;
            LayerColorVersion = 1;
        }
        GridMetric ??= new AppSettings().GridMetric;
        GridInches ??= new AppSettings().GridInches;
        foreach (var g in new[] { GridMetric, GridInches })
        {
            if (g.MinorScale <= 0) g.MinorScale = 1;
            if (g.MajorScale < g.MinorScale) g.MajorScale = g.MinorScale * 10;
        }
        RecentFiles ??= [];
        Plugins ??= [];
        SpeedsFeeds ??= new();
        PropertyView ??= new();
        PropertyView.ClosedGroups ??= [];
        ApprovedPostBuildCommands ??= [];
        ApprovedScripts ??= [];
        Language = (Language ?? "").Trim().ToLowerInvariant();
        MaxRecentFiles = Math.Clamp(MaxRecentFiles, 0, 50);
        FileBackups = Math.Clamp(FileBackups, 0, 20);
        if (SplineTolerance is <= 0 or > 1 || double.IsNaN(SplineTolerance)) SplineTolerance = 0.001;
        if (WindowWidth < 400) WindowWidth = 1366;
        if (WindowHeight < 300) WindowHeight = 860;
        LeftColumnWidth = Math.Clamp(LeftColumnWidth, 150, 1000);
        MessagesHeight = Math.Clamp(MessagesHeight, 40, 800);
        if (string.IsNullOrWhiteSpace(DefaultGCodeExtension)) DefaultGCodeExtension = ".nc";
        if (!DefaultGCodeExtension.StartsWith('.')) DefaultGCodeExtension = "." + DefaultGCodeExtension;
    }

    public void AddRecentFile(string path)
    {
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);
        if (RecentFiles.Count > MaxRecentFiles) RecentFiles.RemoveRange(MaxRecentFiles, RecentFiles.Count - MaxRecentFiles);
    }

    // ------------------------------------------------------------------ application

    /// <summary>Copies display settings into the drawing view (colours, grid for the given units, toggles).</summary>
    public void ApplyTo(ViewSettings v, DrawingUnits units)
    {
        static Avalonia.Media.Color C(RgbColor c) => Avalonia.Media.Color.FromRgb(c.R, c.G, c.B);
        v.ShowGrid = ShowGrid;
        v.ShowAxis = ShowAxis;
        v.ShowAxisIndicator = ShowAxisIndicator;
        v.ShowToolpaths = ShowToolpaths;
        v.ShowDirectionArrows = ShowDirectionArrows;
        v.ShadeSurfaces = ShadeSurfaces;
        v.ShowNests = ShowNests;
        v.SelectFade = SelectFade;
        v.TabDragToolpathRefresh = TabDragToolpathRefresh;
        v.SnapToGrid = SnapToGrid;
        v.SnapToObjects = SnapToPoints;
        v.ObjectSnapKinds = ObjectSnap;
        v.RotationMode = RotationMode;
        v.Background = C(ViewBackColor);
        v.GridMinorColor = C(GridMinorColor);
        v.GridMajorColor = C(GridMajorColor);
        v.SelectColor = C(SelectColor);
        v.ToolpathColor = C(ToolpathLineColor);
        v.ToolpathArcColor = C(ToolpathArcColor);
        v.RapidColor = C(ToolpathRapidColor);
        v.CutWidthColor = C(CutWidthColor);
        ApplyGrid(v, units);
    }

    public void ApplyGrid(ViewSettings v, DrawingUnits units)
    {
        var g = units == DrawingUnits.Inches ? GridInches : GridMetric;
        v.GridMinor = g.MinorScale;
        v.GridMajor = g.MajorScale;
        v.GridMin = g.Minimum;
        v.GridMax = g.Maximum;
    }

    /// <summary>Takes back the toggles the user changed through the View menu.</summary>
    public void CaptureFrom(ViewSettings v)
    {
        ShowGrid = v.ShowGrid;
        ShowAxis = v.ShowAxis;
        ShowAxisIndicator = v.ShowAxisIndicator;
        ShowToolpaths = v.ShowToolpaths;
        ShowDirectionArrows = v.ShowDirectionArrows;
        ShadeSurfaces = v.ShadeSurfaces;
        ShowNests = v.ShowNests;
        SnapToGrid = v.SnapToGrid;
        SnapToPoints = v.SnapToObjects;
        ObjectSnap = v.ObjectSnapKinds;
        RotationMode = v.RotationMode;
    }
}

/// <summary>How the properties are shown.</summary>
public sealed class PropertyViewSettings
{
    /// <summary>The search field and the description of the values are shown (the question mark).</summary>
    [Browsable(false)] public bool SearchAndHelp { get; set; }

    /// <summary>Groups folded up: the category for operations, "type/category" for other objects.</summary>
    [Browsable(false)] public HashSet<string> ClosedGroups { get; set; } = [];
}

/// <summary>Machine limits and the last material of the speeds and feeds calculator.</summary>
public sealed class SpeedsFeedsSettings
{
    public string Material { get; set; } = "Softwood";
    public double MinRpm { get; set; } = 5000;
    public double MaxRpm { get; set; } = 24000;
    public double PlungeFactor { get; set; } = 0.3;

    // Turning (the window for a turning operation).
    public string TurningMaterial { get; set; } = "Steel";
    public double TurningMaxRpm { get; set; } = 2000;
    public bool HighSpeedSteel { get; set; }
    public bool ConstantSurfaceSpeed { get; set; }
}
