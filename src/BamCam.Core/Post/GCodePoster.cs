using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Localization;
using BamCam.Core.Model;

namespace BamCam.Core.Post;

/// <summary>What to post: whole drawing, one part or one operation.</summary>
public sealed record PostScope(Part? Part = null, MachineOp? Operation = null)
{
    public static readonly PostScope All = new();
}

public sealed class PostResult
{
    public string Text { get; init; } = "";
    public List<string> Warnings { get; } = [];
    public int LineCount { get; init; }
}

/// <summary>
/// Expands post processor templates over generated toolpaths to produce G-code.
/// Implements the {$macro} language of CamBam-style post processors.
/// </summary>
public sealed partial class GCodePoster
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly CadDocument _doc;
    private readonly PostProcessorDefinition _post;
    private readonly List<Job> _jobs;
    private readonly Dictionary<string, string> _userMacros = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _warnings = [];

    /// <summary>Operations whose tapped holes were left out (warned once each).</summary>
    private readonly HashSet<string> _tapWarned = [];
    private readonly DateTime _now;

    // Modal output state: last emitted formatted value per register (null = unknown).
    private readonly Dictionary<char, string?> _last = [];
    private string? _lastG;
    private double _posZ = double.NaN;
    private int _currentTool = -1;
    private string? _spindleState;
    private string? _workplaneState;
    private string? _velocityState;
    private Job? _doneJob; // the last operation written: a clearance move retracts from where it ended
    private MachineAuxiliary _devices; // coolant, air, lubrication, extraction switched on
    private bool _cutting;

    private Job? _job;

    /// <summary>Operations whose Y moves the post processor leaves out (warned about once).</summary>
    private readonly HashSet<MachineOp> _withoutY = [];

    /// <summary>Operations whose holes the post processor has no drilling cycle for (warned about once).</summary>
    private readonly HashSet<MachineOp> _drillWarned = [];
    // Clamps (by the radius of the tool) and where the tool is in drawing coordinates, for rapid moves over clamps.
    private readonly Dictionary<double, Clamps?> _clamps = [];
    private Point3? _drawingPos;
    private ToolInfo? _toolContext;

    private sealed record Job(Part Part, MachineOp Op, Toolpath Toolpath, Matrix4 Copy, Point2 Origin);

    /// <summary>The wrapping of each part that wraps (issue 54).</summary>
    private readonly Dictionary<Part, RotaryMap> _maps = [];

    /// <summary>The wrapping of the operation being written (kept after the last one, for the footer).</summary>
    private RotaryMap? _wrap;

    /// <summary>The index angle of the operation being written, added to the wrapped angle.</summary>
    private double _indexAngle;

    /// <summary>The machining origin of the operation being written (the wrapping works in drawing coordinates).</summary>
    private Point2 _wrapOrigin;
    private sealed record ToolInfo(int Index, double Diameter, ToolProfile Profile, string Comment = "");

    private GCodePoster(CadDocument doc, PostProcessorDefinition post, List<Job> jobs, DateTime now)
    {
        _doc = doc;
        _post = post;
        _jobs = jobs;
        _now = now;
        foreach (var part in jobs.Select(j => j.Part).Distinct())
        {
            var partPaths = jobs.Where(j => j.Part == part).Select(j => j.Toolpath).Distinct().ToList();
            if (RotaryMap.Of(doc, part, partPaths, out var problem) is { } map)
            {
                _maps[part] = map;
                if (map.CoverageHint(part, partPaths) is { } hint) _warnings.Add(hint);
            }
            else if (problem != null) _warnings.Add(problem);
        }
        // A milling post plunges and retracts a laser and leaves it on in rapid moves.
        if (Writes(post.FeedMove, 'Z'))
            foreach (var op in jobs.Select(j => j.Op).Distinct().Where(o => o.ToolProfile.Value == ToolProfile.Laser))
                _warnings.Add(Tr.F("Operation '{0}' uses a laser, but post processor '{1}' writes Z moves: choose GRBL Laser or GRBL Laser M3.", op.Name, post.Name));
        // A device chosen in an operation that the post processor cannot switch on.
        foreach (var op in jobs.Select(j => j.Op).Distinct())
            foreach (var d in Devices.Where(d => op.Auxiliaries.Value.HasFlag(d) && post.Commands(d).On.Trim().Length == 0))
                _warnings.Add(Tr.F("Operation '{0}' wants {1}, but post processor '{2}' has no command to switch it on (M Codes).",
                    op.Name, Tr.T(typeof(MachineAuxiliary).GetField(d.ToString())!.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()!.Description), post.Name));
        foreach (var src in new[] { post.PostProcessorMacros, doc.Machining.PostProcessorMacros })
        foreach (var line in (src ?? "").Split(['\r', '\n', '|'], StringSplitOptions.RemoveEmptyEntries))
        {
            var t = line.Trim();
            if (t.StartsWith('#') || !t.StartsWith('$')) continue;
            var eq = t.IndexOf('=');
            if (eq > 1) _userMacros[t[1..eq].Trim()] = t[(eq + 1)..].Trim();
        }
    }

    public static PostResult Post(CadDocument doc, IReadOnlyDictionary<MachineOp, Toolpath> toolpaths,
        PostProcessorDefinition post, PostScope? scope = null, DateTime? now = null)
    {
        scope ??= PostScope.All;
        var jobs = new List<Job>();
        foreach (var part in doc.Parts)
        {
            if (scope.Part != null && part != scope.Part) continue;
            if (!part.Enabled && scope.Part == null && scope.Operation == null) continue;
            var origin = part.MachiningOrigin.Point?.XY ?? doc.Machining.MachiningOrigin.Point?.XY ?? Point2.Zero;
            var copies = part.Nesting.NestMethod != NestMethod.None && part.NestingItems.Count > 0
                ? part.NestingItems.Select(i => i.Transform * Matrix4.Translation(i.Location.X, i.Location.Y)).ToList()
                : [Matrix4.Identity];
            foreach (var op in part.Operations)
            {
                if (scope.Operation != null && op != scope.Operation) continue;
                if (!op.Enabled && scope.Operation == null) continue;
                if (!toolpaths.TryGetValue(op, out var tp) || tp.Moves.Count == 0) continue;
                foreach (var copy in copies) jobs.Add(new Job(part, op, tp, copy, origin));
            }
        }

        var poster = new GCodePoster(doc, post, jobs, now ?? DateTime.Now);
        var raw = poster.Expand(post.PostFile);
        var lines = poster.Normalize(raw);
        var eol = post.EndOfLineText;
        var result = new PostResult { Text = string.Join(eol, lines) + eol, LineCount = lines.Count };
        result.Warnings.AddRange(poster._warnings);
        if (jobs.Count == 0) result.Warnings.Add(Tr.T("No toolpaths to post. Generate toolpaths first."));
        if (post.MaximumLines > 0 && lines.Count > post.MaximumLines)
            result.Warnings.Add(Tr.F("The G-code has {0} lines, the machine takes at most {1}. Split it into several parts.", lines.Count, post.MaximumLines));
        return result;
    }

    // ------------------------------------------------------------------ text handling

    [GeneratedRegex(" {2,}")]
    private static partial Regex MultiSpace();

    private List<string> Normalize(string raw)
    {
        var result = new List<string>();
        var lineNo = _post.LineNumberStart;
        foreach (var l in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var line = MultiSpace().Replace(l, " ").Trim(' ', '\r');
            if (line.Trim().Length == 0) continue;
            line = FlattenNestedComments(line);
            if (_post.UpperCase) line = line.ToUpperInvariant();
            if (_post.AddLineNumbers && (line.Length == 0 || !_post.LineNumberSkip.Contains(line[0])))
            {
                line = _post.LineNumberPrefix + lineNo.ToString(_post.LineNumberFormat, Inv) + (_post.LineNumberSpaceAfter ? " " : "") + line;
                lineNo += _post.LineNumberIncrement;
            }
            result.Add(line);
        }
        return result;
    }

    /// <summary>
    /// With comments in round brackets, brackets inside a comment (an operation named "Profile (copy)", a tool comment)
    /// become square ones: many controls do not take nested comments. A comment left open at the end of the line is
    /// closed.
    /// </summary>
    private string FlattenNestedComments(string line)
    {
        if (_post.Comment.Trim() != "(" || _post.EndComment.Trim() != ")" || line.IndexOf('(') < 0) return line;
        return SquareNestedBrackets(line);
    }

    /// <summary>Square brackets for round ones inside a comment in round brackets; an open comment is closed.</summary>
    public static string SquareNestedBrackets(string line)
    {
        var sb = new StringBuilder(line.Length + 1);
        var inComment = false;
        var nested = 0;
        foreach (var c in line)
        {
            if (!inComment)
            {
                if (c == '(') inComment = true;
                sb.Append(c);
            }
            else if (c == '(')
            {
                nested++;
                sb.Append('[');
            }
            else if (c == ')' && nested > 0)
            {
                nested--;
                sb.Append(']');
            }
            else
            {
                if (c == ')') inComment = false;
                sb.Append(c);
            }
        }
        if (inComment) sb.Append(']', nested).Append(')');
        return sb.ToString();
    }

    /// <summary>Expands all {$...} macros in a template, left to right.</summary>
    private string Expand(string template)
    {
        if (string.IsNullOrEmpty(template)) return "";
        var sb = new StringBuilder();
        var i = 0;
        string? speedJustWritten = null; // the speed word that {$spindle} wrote right before
        while (i < template.Length)
        {
            var start = template.IndexOf("{$", i, StringComparison.Ordinal);
            if (start < 0)
            {
                sb.Append(template, i, template.Length - i);
                break;
            }
            var between = template.AsSpan(i, start - i);
            sb.Append(between);
            if (!between.IsWhiteSpace()) speedJustWritten = null;
            var end = FindMacroEnd(template, start + 2);
            if (end < 0)
            {
                sb.Append(template, start, template.Length - start);
                break;
            }
            var body = template.Substring(start + 2, end - start - 2);
            var key = body.Trim().ToLowerInvariant();
            var value = EvalMacro(body);
            // "{$spindle} {$s}" with a spindle text that has the speed in it ("M3 {$s}"): the speed once, not twice.
            if (key == "s" && speedJustWritten != null && value == speedJustWritten) value = "";
            speedJustWritten = key == "spindle" && SpindleSpeed() is { Length: > 0 } speed && ContainsWord(value, speed) ? speed : null;
            sb.Append(value);
            i = end + 1;
        }
        return sb.ToString();
    }

    private static bool ContainsWord(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
        {
            var after = at + word.Length;
            if ((at == 0 || char.IsWhiteSpace(text[at - 1])) && (after == text.Length || !char.IsAsciiDigit(text[after]) && text[after] != '.')) return true;
        }
        return false;
    }

    /// <summary>The operation whose spindle the header means: the first one, as no operation is being posted yet.</summary>
    private Job? SpindleJob => _job ?? _jobs.FirstOrDefault();

    private static int FindMacroEnd(string s, int from)
    {
        var depth = 0;
        for (var i = from; i < s.Length; i++)
        {
            switch (s[i])
            {
                case '(': depth++; break;
                case ')': depth--; break;
                case '}' when depth <= 0: return i;
            }
        }
        return -1;
    }

    private string Num(double v)
    {
        var s = v.ToString(_post.NumberFormat, Inv);
        // Avoid "-0.0".
        if (s.StartsWith('-') && s.Trim('-', '0', '.').Length == 0) s = s[1..];
        return s;
    }

    // ------------------------------------------------------------------ macro evaluation

    private static readonly Dictionary<string, Func<CadDocument, MachineOp?, string?, string>> PluginMacros = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Adds a macro {$name} or {$name(arguments)} for post processor templates (plugins). Built-in macros and the
    /// post processor's own macros take precedence. The function gets the drawing, the operation being posted (null
    /// in the header and footer) and the arguments.
    /// </summary>
    public static void RegisterMacro(string name, Func<CadDocument, MachineOp?, string?, string> evaluate) =>
        PluginMacros[name.Trim()] = evaluate;

    /// <summary>Removes all macros registered by plugins.</summary>
    public static void ClearRegisteredMacros() => PluginMacros.Clear();

    private string EvalMacro(string body)
    {
        string name = body.Trim();
        string? args = null;
        var paren = name.IndexOf('(');
        if (paren > 0 && name.EndsWith(')'))
        {
            args = name[(paren + 1)..^1];
            name = name[..paren];
        }
        var key = name.ToLowerInvariant();
        var op = _job?.Op;

        switch (key)
        {
            case "header": return Expand(_post.Header);
            case "footer": return Footer();
            case "mops": return Mops();
            case "blocks": return _job == null ? "" : Lines(SwitchDevices(_job.Op.Auxiliaries.Value), Blocks(_job));
            case "comment": return _post.Comment;
            case "endcomment": return _post.EndComment;
            case "cbfile.name": return _doc.Name;
            case "cbfile.header": return Expand(_doc.Machining.CustomFileHeader.Replace("|", "\r\n"));
            case "cbfile.footer": return Expand(_doc.Machining.CustomFileFooter.Replace("|", "\r\n"));
            case "date": return _now.ToString("G", CultureInfo.GetCultureInfo("en-US"));
            case "units": return _doc.Units == DrawingUnits.Inches ? _post.UnitsInches : _post.UnitsMetric;
            case "distancemode": return _post.DistanceAbsolute;
            case "cuttercomp":
                return (args ?? "off").Trim().ToLowerInvariant() switch
                {
                    "l" or "left" => _post.CutterCompLeft,
                    "r" or "right" => _post.CutterCompRight,
                    _ => _post.CutterCompOff,
                };
            case "arccentermode":
                return _doc.Machining.ArcCenterMode == ArcCenterMode.Absolute ? _post.ArcCenterAbsolute : _post.ArcCenterIncremental;
            case "lathexmode": return _post.LatheXMode == LatheXMode.Diameter ? _post.XModeDiameter : _post.XModeRadius;
            case "velocitymode": return VelocityMode();
            case "workplane": return Workplane();
            case "spindle": return Spindle(args);
            case "s": return SpindleSpeed();
            case "endrewind": return _post.EndRewind;
            case "repeat": return _post.Repeat;
            case "stop": return _post.Stop;
            case "clearance": return Clearance();
            case "toolchange": return ToolChange(args?.Trim().Equals("first", StringComparison.OrdinalIgnoreCase) == true);
            case "post.toolchange": return Expand(_post.ToolChange);
            case "tooltable": return ToolTable();
            case "set": return SetRegister(args);
            case "check": return "";

            case "tool.index": return Tool()?.Index.ToString(Inv) ?? "";
            case "tool.diameter": return Tool() is { } td ? Num(td.Diameter) : "";
            case "tool.radius": return Tool() is { } tr ? Num(tr.Profile is ToolProfile.BallNose or ToolProfile.BullNose or ToolProfile.Lathe ? tr.Diameter / 2 : 0) : "";
            case "tool.length": return Num(0);
            case "tool.profile": return Tool()?.Profile.ToString() ?? "";
            case "tool.name": return Tool() is { } tn ? $"{Num(tn.Diameter)} {tn.Profile}" : "";
            // Free text of the tool library entry; it may contain macros ({$comment}, {$tool.radius}, ...).
            case "tool.comment": return Tool() is { Comment.Length: > 0 } tc ? Expand(tc.Comment) : "";
            case "tool.veeangle": return Num(0);

            case "mop.name": return op?.Name ?? "";
            case "mop.tag": return op?.Tag ?? "";
            case "mop.header": return op == null ? "" : Expand(op.CustomMOPHeader.Value.Replace("|", "\r\n"));
            case "mop.footer": return op == null ? "" : Expand(op.CustomMOPFooter.Value.Replace("|", "\r\n"));
            case "mop.clearanceplane": return op == null ? "" : Num(op.ClearancePlane.Value);
            case "mop.cutfeedrate": return op == null ? "" : Num(op.CutFeedrate.Value);
            case "mop.plungefeedrate": return op == null ? "" : Num(op.PlungeFeedrate.Value);
            case "mop.stocksurface": return op == null ? "" : Num(op.StockSurface.Value);
            case "mop.targetdepth": return op is DepthOp d1 ? Num(d1.TargetDepth.Value) : "";
            case "mop.depthincrement": return op is DepthOp d2 ? Num(d2.DepthIncrement.Value) : "";
            case "mop.retractheight": return op is DrillOp dr ? Num(dr.RetractHeight.Value) : "";
            case "mop.peckdistance": return op is DrillOp dp ? Num(dp.PeckDistance.Value) : "";
            case "mop.dwell": return op is DrillOp dw ? Num(dw.Dwell.Value) : "";
            case "mop.holediameter": return op is DrillOp dh ? Num(dh.HoleDiameter.Value) : "";
            case "mop.cutdata": return op is PlasmaOp pc ? pc.CutData.Value : "";
            // Issue 34: the plasma heights (above the material) and the pierce delay (seconds) as bare numbers.
            case "mop.pierceheight": return op is PlasmaOp ph ? Num(ph.PierceHeight.Value) : "";
            case "mop.piercedelay": return op is PlasmaOp pd ? Num(pd.PierceDelay.Value) : "";
            case "mop.cutheight": return op is PlasmaOp ch ? Num(ch.CutHeight.Value) : "";
            case "mop.first.x": return First()?.X is { } fx ? Num(fx) : "";
            case "mop.first.y": return First()?.Y is { } fy ? Num(fy) : "";
            case "mop.first.z": return First()?.Z is { } fz ? Num(fz) : "";
            case "part.name": return _job?.Part.Name ?? "";
        }

        if (key.StartsWith("stock")) return StockMacro(key);

        // G-code word macros, modal with leading underscore.
        var modal = key.StartsWith('_');
        var word = modal ? key[1..] : key;
        if (word is "g0" or "g1" or "g2" or "g3" or "g81" or "g82" or "g83" or "g84")
        {
            var text = word switch
            {
                "g0" => _post.G0, "g1" => _post.G1, "g2" => _post.G2, "g3" => _post.G3,
                "g81" => _post.G81, "g82" => _post.G82, "g84" => _post.G84, _ => _post.G83,
            };
            if (modal && text == _lastG) return "";
            _lastG = text;
            return text;
        }

        if (_userMacros.TryGetValue(name, out var user)) return Expand(user);

        if (PluginMacros.TryGetValue(name, out var plugin))
        {
            try
            {
                return plugin(_doc, op, args) ?? "";
            }
            catch (Exception ex)
            {
                _warnings.Add(Tr.F("Macro {{${0}}} failed: {1}", name, ex.Message));
                return "";
            }
        }

        if (!_post.SuppressParserErrors) _warnings.Add(Tr.F("Unknown post processor macro: {{${0}}}", name));
        return "";
    }

    private string StockMacro(string key)
    {
        var s = _job?.Part.Stock is { IsEmpty: false } ps ? ps : _doc.Machining.Stock;
        var size = s.Size;
        return key switch
        {
            "stock.xsize" or "stock.width" or "stock_width" => Num(size.X),
            "stock.ysize" or "stock.length" or "stock_length" => Num(size.Y),
            "stock.zsize" or "stock.height" or "stock_height" => Num(size.Z),
            "stock.xoffset" => Num(s.PMin.X),
            "stock.yoffset" => Num(s.PMin.Y),
            "stock_x" => Num(-s.PMin.X),
            "stock_y" => Num(-s.PMin.Y),
            "stock_z" => Num(-s.PMin.Z),
            _ => "",
        };
    }

    private Point3? First()
    {
        if (_job == null) return null;
        foreach (var m in _job.Toolpath.Moves)
            if (m.IsMotion || m.Kind == MoveKind.DrillCycle) return Out(m.To);
        return null;
    }

    private ToolInfo? Tool() => _toolContext ?? (_job is { } j ? ToolOf(j) : null);

    private ToolInfo ToolOf(Job j)
    {
        var number = j.Op.ToolNumber.Value;
        var part = _doc.Parts.FirstOrDefault(p => p.Operations.Contains(j.Op));
        var comment = CamLibraries.FindTool(_doc, part, number, j.Op is TurningOp)?.Comment ?? "";
        return new(number, j.Op.EffectiveToolDiameter(_doc), j.Op.ToolProfile.Value, comment);
    }

    private string Mops()
    {
        var sb = new StringBuilder();
        foreach (var job in _jobs)
        {
            _job = job;
            _wrap = _maps.GetValueOrDefault(job.Part);
            _indexAngle = job.Op.RotaryIndex.Value ? job.Op.IndexAngle.Value : 0;
            _wrapOrigin = job.Origin;
            sb.Append(Expand(_post.MOP)).Append("\r\n");
            _doneJob = job;
        }
        _job = null;
        return sb.ToString();
    }

    private string VelocityMode()
    {
        var mode = _job?.Op.VelocityMode.Value is { } vm and not Cam.VelocityMode.Undefined and not Cam.VelocityMode.Default
            ? vm
            : _doc.Machining.VelocityMode is Cam.VelocityMode.ExactStop ? Cam.VelocityMode.ExactStop : Cam.VelocityMode.ConstantVelocity;
        var text = mode == Cam.VelocityMode.ExactStop ? _post.VelocityModeExactStop : _post.VelocityModeConstantVelocity;
        if (text == _velocityState) return "";
        _velocityState = text;
        return text;
    }

    private string Workplane()
    {
        var plane = _job?.Op.WorkPlane.Value ?? Cam.WorkPlane.XY;
        var text = plane switch { Cam.WorkPlane.XZ => _post.WorkplaneXZ, Cam.WorkPlane.YZ => _post.WorkplaneYZ, _ => _post.WorkplaneXY };
        if (text == _workplaneState) return "";
        _workplaneState = text;
        return text;
    }

    private string Spindle(string? args)
    {
        string text;
        var a = args?.Trim().ToLowerInvariant();
        if (a == "off") text = _post.SpindleOff;
        else if (a == "cw") text = _post.SpindleCW;
        else if (a == "ccw") text = _post.SpindleCCW;
        else
        {
            var dir = SpindleJob?.Op.SpindleDirection.Value ?? SpindleDirection.CW;
            text = dir switch { SpindleDirection.CCW => _post.SpindleCCW, SpindleDirection.Off => _post.SpindleOff, _ => _post.SpindleCW };
        }
        // A post can have macros in these texts ("M3 {$s}"); then a new speed is a new state too.
        text = Expand(text);
        if (args == null && text == _spindleState) return "";
        _spindleState = text;
        // Coolant and the other devices off before the spindle stops.
        return a == "off" && _devices != MachineAuxiliary.None ? Lines(SwitchDevices(MachineAuxiliary.None), text) : text;
    }

    private static readonly MachineAuxiliary[] Devices =
        [MachineAuxiliary.Flood, MachineAuxiliary.Air, MachineAuxiliary.Mql, MachineAuxiliary.Extraction];

    /// <summary>
    /// The commands that switch the devices from those on to <paramref name="wanted"/>: off what is no longer wanted,
    /// on what is new. A device that stays on is switched on again when an off command of another one is its own too
    /// (M9 ends M7 and M8).
    /// </summary>
    private string SwitchDevices(MachineAuxiliary wanted)
    {
        var lines = new List<string>();
        var offs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in Devices)
        {
            if (!_devices.HasFlag(d) || wanted.HasFlag(d)) continue;
            var off = Expand(_post.Commands(d).Off).Trim();
            if (off.Length > 0 && offs.Add(off)) lines.Add(off);
        }
        foreach (var d in Devices)
        {
            if (!wanted.HasFlag(d)) continue;
            var (on, off) = _post.Commands(d);
            if (_devices.HasFlag(d) && !offs.Contains(Expand(off).Trim())) continue;
            var text = Expand(on).Trim();
            if (text.Length > 0) lines.Add(text);
        }
        _devices = wanted;
        return string.Join("\r\n", lines);
    }

    /// <summary>Texts on lines of their own, the empty ones left out.</summary>
    private static string Lines(params string[] texts) => string.Join("\r\n", texts.Where(t => t.Length > 0));

    /// <summary>The program footer; devices still on are switched off before it when it does not stop the spindle.</summary>
    private string Footer()
    {
        var footer = Expand(_post.Footer);
        return _devices == MachineAuxiliary.None ? footer : Lines(SwitchDevices(MachineAuxiliary.None), footer);
    }

    private string SpindleSpeed()
    {
        // In the header: the speed of the first operation, so that a spindle started there runs at it.
        if (SpindleJob is not { } job) return "";
        // Not modal: the reference output repeats the S word in every operation.
        return "S" + job.Op.SpindleSpeed.Value.ToString("0.###", Inv);
    }

    private double ClearanceZ() => (_job?.Op ?? _jobs.FirstOrDefault()?.Op)?.ClearancePlane.Value ?? 0;

    private string Clearance()
    {
        if (_post.ClearancePlaneAxis.Trim().Equals("X", StringComparison.OrdinalIgnoreCase))
        {
            // Turning: retract radially, from the operation that ended last (before a tool change, at the end), to the
            // radius its toolpath retracts to, on the side of the centre of its tool.
            if ((_doneJob ?? _job ?? _jobs.FirstOrDefault()) is not { } job) return "";
            // Nothing was cut yet: no tool to retract before the first tool change. And where the machine stands is not
            // known: the way into a bore goes along Z first, with the first move of the toolpath.
            if (_doneJob == null && job.Op is TurningOp && (_toolContext != null || StartsInsideBore(job.Op))) return "";
            _latheXSign = LatheXSign(job);
            return MoveLine(_post.Rapid, MoveKind.Rapid, new Dictionary<char, double> { ['X'] = LatheX(LatheClearanceRadius(job)) });
        }
        var z = ClearanceZ();
        if (!double.IsNaN(_posZ) && _posZ >= z - 1e-9) return "";
        return MoveLine(_post.Rapid, MoveKind.Rapid, new Dictionary<char, double> { ['Z'] = z }, forceEmit: true);
    }

    /// <summary>
    /// The radius a turning operation retracts to: that of the first rapid move of its toolpath, which the generator puts
    /// at its clearance (the Clearance Plane, raised above the Stock Surface when it lies below it; inside a bore below
    /// it). The Clearance Plane itself only when the toolpath has no rapid move. Without this the end of the program went
    /// to the bare Clearance Plane, e.g. X6 on a part of radius 6, into the part.
    /// </summary>
    private static double LatheClearanceRadius(Job job)
    {
        double Radius(Point3 p) => job.Copy.Transform(p).Y - job.Origin.Y;
        var motion = job.Toolpath.Moves.Where(m => m.IsMotion).ToList();
        if (job.Op is not TurningOp || motion.Count == 0) return job.Op.ClearancePlane.Value;
        // The profile lies on one side of the axis (as in LatheBlocks).
        var side = motion.Average(m => Radius(m.To)) < 0 ? -1 : 1;
        var rapid = motion.FindIndex(m => m.Kind == MoveKind.Rapid);
        return rapid < 0 ? job.Op.ClearancePlane.Value : Radius(motion[rapid].To) * side;
    }

    private string ToolChange(bool first)
    {
        var job = first ? _jobs.FirstOrDefault() : _job;
        if (job == null) return "";
        var tool = ToolOf(job);
        // Tool 0 still gets the initial tool change (reference output: "T0 M6"); later a 0 means "no change".
        if (tool.Index == _currentTool || tool.Index < 0 || (tool.Index == 0 && !first)) return "";
        _currentTool = tool.Index;
        _toolContext = tool;
        // As in CamBam's output: after a tool change the spindle is started again ("M3 S1000", not only "S1000").
        _spindleState = null;
        var saved = _job;
        _job ??= job;
        var front = ChangesSide(job) && _post.ToolChange.Trim().Length > 0 ? ToFront() : "";
        var text = Lines(front, Expand(_post.ToolChange));
        _job = saved;
        _toolContext = null;
        // Turning: the change may move the machine (to the change position, by hand), and the new tool has other offsets, so
        // the axes are where nobody knows. The moves after it name both again.
        if (job.Op is TurningOp && text.Trim().Length > 0)
        {
            _last.Remove('X');
            _last.Remove('Z');
        }
        // Coolant and the other devices off while the tool is changed; the next operation switches them on again.
        return _devices == MachineAuxiliary.None ? text : Lines(SwitchDevices(MachineAuxiliary.None), text);
    }

    /// <summary>Whether a turning operation has its tool on the other side of the centre (X+, X−) than the one before it.</summary>
    private bool ChangesSide(Job job) =>
        job.Op is TurningOp && _doneJob is { Op: TurningOp } done && done != job && LatheXSign(done) != LatheXSign(job);

    /// <summary>
    /// The way to the other side of the centre leads past the front of the part, not through it: out of the material in X,
    /// then in front of the part along Z.
    /// </summary>
    private string ToFront()
    {
        _atFront = true;
        var clearance = Clearance();
        return Lines(clearance, MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['Z'] = FrontZ() }));
    }

    /// <summary>The tool was taken in front of the part for the operation that comes now.</summary>
    private bool _atFront;

    /// <summary>A lathe Z in front of the stock and of every turning toolpath.</summary>
    private double FrontZ()
    {
        var front = double.NegativeInfinity;
        foreach (var job in _jobs.Where(j => j.Op is TurningOp))
        {
            var stock = PartSetup.StockOf(_doc, job.Op);
            if (!stock.IsEmpty) front = Math.Max(front, stock.PMax.X - job.Origin.X);
            foreach (var m in job.Toolpath.Moves.Where(m => m.IsMotion))
                front = Math.Max(front, job.Copy.Transform(m.To).X - job.Origin.X);
        }
        return front + 2 / CuttingData.MillimetresPerUnit(_doc.Units);
    }

    /// <summary>Turning that comes at the material from the axis: beside the part, X must not go to its clearance.</summary>
    private static bool StartsInsideBore(MachineOp op) =>
        op is LatheOp { TurningSide.Value: TurningSide.Internal } or LatheThreadOp { ThreadType.Value: ThreadType.Internal };

    private string ToolTable()
    {
        var sb = new StringBuilder();
        var seen = new HashSet<int>();
        foreach (var job in _jobs)
        {
            var t = ToolOf(job);
            if (t.Index < 0 || !seen.Add(t.Index)) continue;
            _toolContext = t;
            sb.Append(Expand(_post.ToolTableItem)).Append("\r\n");
        }
        _toolContext = null;
        return sb.ToString();
    }

    private string SetRegister(string? args)
    {
        if (args == null) return "";
        var parts = args.Split(',');
        if (parts.Length != 2) return "";
        var reg = char.ToUpperInvariant(parts[0].Trim()[0]);
        var val = parts[1].Trim();
        if (val.Equals("NaN", StringComparison.OrdinalIgnoreCase))
        {
            _last[reg] = null;
            if (reg == 'Z') _posZ = double.NaN;
        }
        else if (double.TryParse(val, NumberStyles.Float, Inv, out var d))
        {
            _last[reg] = Num(d);
            if (reg == 'Z') _posZ = d;
        }
        return "";
    }

    // ------------------------------------------------------------------ motion blocks

    private Point3 Out(Point3 p)
    {
        var j = _job!;
        var t = j.Copy.Transform(p);
        return new Point3(t.X - j.Origin.X, t.Y - j.Origin.Y, t.Z);
    }

    private Point2 OutXY(Point2 p)
    {
        var j = _job!;
        var t = j.Copy.Transform(p);
        return new Point2(t.X - j.Origin.X, t.Y - j.Origin.Y);
    }

    private string Blocks(Job job)
    {
        if (job.Op is NcFileOp nc)
        {
            // NC file operations are copied verbatim; the controller state afterwards is unknown.
            var path = ToolpathGenerator.ResolveNcPath(_doc, nc);
            _last.Clear();
            _posZ = double.NaN;
            _lastG = null;
            return path == null ? "" : File.ReadAllText(path).Replace("\r\n", "\n").TrimEnd('\n').Replace("\n", "\r\n") + "\r\n";
        }
        if (job.Op is TurningOp) return LatheBlocks(job);
        var sb = new StringBuilder();
        var mirrored = job.Copy.DeterminantXY < 0;
        var stockSurface = job.Op.StockSurface.Value;
        var inCanned = false;
        Point3? pos = null;

        void Line(string s)
        {
            if (s.Length > 0) sb.Append(s).Append("\r\n");
        }

        // Index (issue 54): the rotary axis turns to the angle of the operation, with the tool at the clearance plane.
        // When the part wraps, the angle turns the wrapped toolpath instead.
        if (job.Op.RotaryIndex.Value && _wrap == null)
        {
            Line(Clearance());
            Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { [job.Part.Rotary.Letter.ToString()[0]] = job.Op.IndexAngle.Value }, forceEmit: true));
        }

        foreach (var m in job.Toolpath.Moves)
        {
            if (m.Kind != MoveKind.DrillCycle && inCanned)
            {
                Line(Expand(_post.CannedCycleEnd));
                inCanned = false;
            }
            switch (m.Kind)
            {
                case MoveKind.Comment:
                    Line($"{_post.Comment} {m.Text} {_post.EndComment}");
                    continue;
                case MoveKind.Dwell:
                    continue;
                case MoveKind.Torch:
                    TorchBlocks(m, Line);
                    continue;
                case MoveKind.DrillCycle when m.Text != null:
                {
                    // Custom drilling script (Drilling Method = Custom Script): the generator filled in the
                    // operation's macros, the position of the hole is known only here. "|" starts a new line.
                    var hole = Out(m.To);
                    var text = System.Text.RegularExpressions.Regex.Replace(m.Text, @"\$([xy])",
                        x => Num(x.Groups[1].Value == "x" ? hole.X : hole.Y));
                    foreach (var l in text.Replace("\r", "").Split('|', '\n')) Line(l.Trim());
                    // What the script did is unknown: write every word again, and leave the hole upwards first.
                    _last.Clear();
                    _lastG = null;
                    _posZ = hole.Z;
                    pos = m.To;
                    continue;
                }
                case MoveKind.DrillCycle:
                {
                    if (m.Cycle.TapPitch > 0 && string.IsNullOrWhiteSpace(_post.Tap))
                    {
                        // A machine that cannot tap: the holes are left out, not drilled with the tap.
                        if (_tapWarned.Add(job.Op.Name)) _warnings.Add(Tr.F("Post processor '{0}' has no tapping cycle (Tap): the tapped holes are left out.", _post.Name));
                        continue;
                    }
                    if (!inCanned)
                    {
                        Line(Expand(_post.CannedCycleStart));
                        inCanned = true;
                    }
                    var p = Out(m.To);
                    // Wrapped: a drilling cycle knows no rotary axis, so the axis turns to the hole first.
                    if (_wrap is { } w)
                        Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { [w.Wrapped] = w.Wrapped == 'X' ? p.X : p.Y }));
                    var regs = new Dictionary<char, double> { ['X'] = p.X, ['Y'] = p.Y, ['Z'] = p.Z, ['R'] = m.Cycle.RetractZ, ['F'] = m.Feed };
                    var tpl = _post.Drill;
                    if (m.Cycle.TapPitch > 0)
                    {
                        tpl = _post.Tap;
                        regs['K'] = m.Cycle.TapPitch;
                        regs['P'] = m.Cycle.Dwell;
                    }
                    else if (m.Cycle.Peck > 0) { tpl = _post.DrillPeck; regs['Q'] = m.Cycle.Peck; }
                    else if (m.Cycle.Dwell > 0) { tpl = _post.DrillDwell; regs['P'] = m.Cycle.Dwell; }
                    // A machine that cannot drill (a plasma torch): the holes are missing in the G-code.
                    if (string.IsNullOrWhiteSpace(tpl) && _drillWarned.Add(job.Op))
                        _warnings.Add(Tr.F("Operation '{0}': post processor '{1}' has no drilling cycle for these holes, they are left out.", job.Op.Name, _post.Name));
                    Line(MoveLine(tpl, MoveKind.DrillCycle, regs, forceEmit: true, keepZ: true));
                    pos = m.To with { Z = _posZ };
                    continue;
                }
            }

            var target = Out(m.To);
            CutState(m, target.Z, stockSurface, Line);

            if (m.Kind == MoveKind.Rapid)
            {
                RaiseOverClamps(job, m, target, Line);
                var cur = _last.TryGetValue('X', out _) ? (double?)_posZ : null;
                var xyChanges = !SameXY(target);
                var zChanges = double.IsNaN(_posZ) || Math.Abs(_posZ - target.Z) > 1e-9;
                if (xyChanges && zChanges && !double.IsNaN(_posZ) && target.Z > _posZ)
                {
                    // Retract first, then move across.
                    Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['Z'] = target.Z }));
                    Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['X'] = target.X, ['Y'] = target.Y }));
                }
                else if (xyChanges && zChanges)
                {
                    Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['X'] = target.X, ['Y'] = target.Y }));
                    Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['Z'] = target.Z }));
                }
                else
                {
                    Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['X'] = target.X, ['Y'] = target.Y, ['Z'] = target.Z }));
                }
                _ = cur;
            }
            else if (m.Kind == MoveKind.Feed)
            {
                Line(MoveLine(_post.FeedMove, MoveKind.Feed, new() { ['X'] = target.X, ['Y'] = target.Y, ['Z'] = target.Z, ['F'] = m.Feed }));
            }
            else if (m.IsArc && pos is { } from)
            {
                EmitArc(m, from, target, mirrored, Line);
            }
            else if (m.IsArc)
            {
                Line(MoveLine(_post.FeedMove, MoveKind.Feed, new() { ['X'] = target.X, ['Y'] = target.Y, ['Z'] = target.Z, ['F'] = m.Feed }));
            }
            if (m.IsMotion) _drawingPos = job.Copy.Transform(m.To);
            pos = m.To;
        }
        if (inCanned) Line(Expand(_post.CannedCycleEnd));
        if (_cutting && _post.EndCut.Length > 0)
        {
            Line(Expand(_post.EndCut));
            _cutting = false;
        }
        return sb.ToString();
    }

    /// <summary>
    /// A rapid move that would pass over a clamp lower than its top plus the operation's clearance: first up to that
    /// height and across, then the move goes on as it was (down). Rapid moves inside an operation are raised when its
    /// toolpath is generated; this also catches the move from one operation to the next, which no toolpath contains.
    /// </summary>
    private void RaiseOverClamps(Job job, Move m, Point3 target, Action<string> line)
    {
        if (_drawingPos is not { } from || job.Op is NcFileOp or TurningOp) return;
        var radius = job.Op.EffectiveToolDiameter(_doc) / 2;
        if (!_clamps.TryGetValue(radius, out var clamps)) _clamps[radius] = clamps = Clamps.Of(_doc, radius + ToolpathGenerator.ClampRoom);
        if (clamps == null) return;
        var to = job.Copy.Transform(m.To);
        if (clamps.Over(from.XY, to.XY) is not { } top) return;
        var safe = top + Math.Max(job.Op.ClearancePlane.Value - job.Op.StockSurface.Value, 1);
        if (Math.Min(from.Z, to.Z) >= safe - 1e-9) return;
        if (double.IsNaN(_posZ) || _posZ < safe - 1e-9) line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['Z'] = safe }));
        line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['X'] = target.X, ['Y'] = target.Y }));
    }

    /// <summary>
    /// Lathe X word value: radius, or diameter when the post is in diameter mode; negative for a tool working in front
    /// of the centre (<see cref="LatheToolSide.NegativeX"/>).
    /// </summary>
    private double LatheX(double radius) => (_post.LatheXMode == LatheXMode.Diameter ? radius * 2 : radius) * _latheXSign;

    /// <summary>-1 while the operation written uses a tool in front of the centre (X−), else 1.</summary>
    private double _latheXSign = 1;

    /// <summary>The side of the centre the lathe tool of an operation works on: -1 in front (X−), else 1.</summary>
    private double LatheXSign(Job job)
    {
        if (job.Op is not TurningOp) return 1;
        var part = _doc.Parts.FirstOrDefault(p => p.Operations.Contains(job.Op));
        return CamLibraries.FindTool(_doc, part, job.Op.EffectiveToolNumber(_doc), lathe: true) is { LatheSide: LatheToolSide.NegativeX } ? -1 : 1;
    }

    private string NoFeedPerRevolution(MachineOp op) =>
        Tr.F("{0}: post processor '{1}' has no feed per revolution; the feeds are converted to feeds per minute.", op.Name, _post.Name);

    /// <summary>
    /// Turning moves: drawing X (minus origin) becomes lathe Z, the distance from the spindle axis lathe X.
    /// Arcs use I (along X) and K (along Z); their direction is taken in the Z-X view and flipped when the
    /// post sets Invert Arcs.
    /// </summary>
    private string LatheBlocks(Job job)
    {
        var sb = new StringBuilder();
        void Line(string s)
        {
            if (s.Length > 0) sb.Append(s).Append("\r\n");
        }

        // Without a tool change in the post processor nothing took the tool in front of the part yet.
        var changesSide = ChangesSide(job);
        if (changesSide && !_atFront) Line(ToFront());
        _atFront = false;

        // The profile lies on one side of the axis; the tool tip may cross it slightly (negative X).
        var motion = job.Toolpath.Moves.Where(m => m.IsMotion).Select(m => Out(m.To).Y).ToList();
        double side = motion.Count > 0 && motion.Average() < 0 ? -1 : 1;
        // A tool in front of the centre: X words negative (in LatheX), the Z-X view mirrored, so arcs and the
        // compensation side turn round.
        _latheXSign = LatheXSign(job);
        var mirrored = _latheXSign < 0;
        if (changesSide && job.Toolpath.Moves.FirstOrDefault(m => m.IsMotion) is { } first)
        {
            // Across the centre in front of the part, to the X the toolpath starts at; along Z only then.
            Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['Z'] = FrontZ() }));
            Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['X'] = LatheX(Out(first.To).Y * side) }));
        }
        Point3? pos = null;
        var compensated = false;
        var css = job.Op is SurfaceSpeedTurningOp { SurfaceSpeed.Value: > 0 } cssOp ? cssOp : null;
        if (css != null)
        {
            var max = css.MaxSpindleSpeed.Value;
            if (max > 0 && _post.SpindleSpeedLimit.Trim().Length > 0)
                Line(MoveLine(_post.SpindleSpeedLimit, MoveKind.Comment, new() { ['S'] = max }, forceEmit: true));
            var regs = new Dictionary<char, double> { ['S'] = css.SurfaceSpeed.Value };
            if (max > 0) regs['D'] = max;
            Line(MoveLine(_post.ConstantSurfaceSpeed, MoveKind.Comment, regs, forceEmit: true));
        }
        // Feed per turn of the spindle; a control without it gets the feed per minute of each move.
        // As the toolpath was made: the operation may have been changed since.
        var feedsPerTurn = job.Op is TurningOp && job.Toolpath.Moves.Any(m => m.PerRevolution > 0);
        var perTurn = feedsPerTurn && _post.FeedPerRevolution.Trim().Length > 0;
        if (perTurn)
        {
            Line(_post.FeedPerRevolution);
            _last.Remove('F');
        }
        else if (feedsPerTurn && !_warnings.Contains(NoFeedPerRevolution(job.Op))) _warnings.Add(NoFeedPerRevolution(job.Op));
        double Feed(Move m) => perTurn ? m.PerRevolution : m.Feed;
        foreach (var move in job.Toolpath.Moves)
        {
            if (move.Kind == MoveKind.CutterComp)
            {
                if (move.Side == CutterSide.Off)
                {
                    compensated = false;
                    Line(_post.CutterCompOff);
                    continue;
                }
                // Machine compensation: the programmed part contour replaces the computed moves up to the G40.
                var left = (move.Side == CutterSide.Left) ^ _post.InvertArcs ^ mirrored;
                Line(left ? _post.CutterCompLeft : _post.CutterCompRight);
                foreach (var pm in move.Programmed ?? []) Emit(pm);
                compensated = true;
                continue;
            }
            if (!compensated) Emit(move);
        }
        if (perTurn)
        {
            Line(_post.FeedPerMinute);
            _last.Remove('F');
        }
        if (css != null)
            Line(MoveLine(_post.ConstantSpindleSpeed, MoveKind.Comment, new() { ['S'] = css.SpindleSpeed.Value }, forceEmit: true));
        return sb.ToString();

        void Emit(Move m)
        {
            if (m.Kind == MoveKind.Comment)
            {
                Line($"{_post.Comment} {m.Text} {_post.EndComment}");
                return;
            }
            if (m.Kind == MoveKind.ThreadCycle && pos is { } threadStart)
            {
                ThreadBlocks(m, Out(threadStart), Out(m.To), side, Line);
                return;
            }
            if (!m.IsMotion) return;
            var t = Out(m.To);
            var x = LatheX(t.Y * side);
            var z = t.X;
            if (m.Kind == MoveKind.Rapid)
            {
                // Both axes: retract radially first (or travel along Z first when going in), like CamBam.
                var lastX = _last.TryGetValue('X', out var lx) ? lx : null;
                var lastZ = _last.TryGetValue('Z', out var lz) ? lz : null;
                if (lastX != Num(x) && lastZ != Num(z))
                {
                    // Away from the axis on either side of the centre. From an unknown place (after a tool change) to the
                    // clearance outside the part first; into a bore from in front of it.
                    var outward = lastX == null || lastZ == null ? !StartsInsideBore(job.Op) : double.TryParse(lastX, NumberStyles.Float, Inv, out var px) && Math.Abs(x) > Math.Abs(px);
                    if (outward)
                    {
                        Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['X'] = x }));
                        Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['Z'] = z }));
                    }
                    else
                    {
                        Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['Z'] = z }));
                        Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['X'] = x }));
                    }
                }
                else
                {
                    Line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['X'] = x, ['Z'] = z }));
                }
            }
            else if (m.Kind == MoveKind.Feed || pos == null)
            {
                Line(MoveLine(_post.FeedMove, MoveKind.Feed, new() { ['X'] = x, ['Z'] = z, ['F'] = Feed(m) }));
            }
            else
            {
                var from = Out(pos.Value);
                var center = OutXY(m.Center);
                // Below the axis the drawing is mirrored relative to the Z-X view.
                var cw = (m.Kind == MoveKind.ArcCW) ^ (side < 0) ^ (job.Copy.DeterminantXY < 0) ^ _post.InvertArcs ^ mirrored;
                var regs = new Dictionary<char, double> { ['X'] = x, ['Z'] = z, ['F'] = Feed(m) };
                var cx = center.Y * side;
                var fx = from.Y * side;
                if (_doc.Machining.ArcCenterMode == ArcCenterMode.Absolute)
                {
                    regs['I'] = LatheX(cx);
                    regs['K'] = center.X;
                }
                else
                {
                    regs['I'] = (cx - fx) * _latheXSign;
                    regs['K'] = center.X - from.X;
                }
                Line(MoveLine(cw ? _post.ArcCW : _post.ArcCCW, m.Kind, regs, forceEmit: true));
            }
            pos = m.To;
        }
    }

    /// <summary>
    /// Threading from the drive line <paramref name="start"/> to the thread end: the post's thread cycle, or single
    /// passes with radial infeed (depth of pass n = first cut x n^(1/degression), then spring passes); the tool
    /// ends at the start position in both cases.
    /// </summary>
    private void ThreadBlocks(Move m, Point3 start, Point3 end, double side, Action<string> line)
    {
        var tc = m.Thread;
        var startZ = start.X;
        var driveX = start.Y * side;
        if (_post.ThreadCycle.Trim().Length > 0)
        {
            line(MoveLine(_post.ThreadCycle, MoveKind.ThreadCycle, new Dictionary<char, double>
            {
                // The peak offset from the drive line turns round in front of the centre (X−).
                ['Z'] = end.X, ['P'] = tc.Pitch, ['I'] = tc.PeakOffset * _latheXSign, ['J'] = tc.FirstCut, ['K'] = tc.Depth,
                ['R'] = tc.Degression, ['Q'] = tc.InfeedAngle, ['H'] = tc.SpringPasses,
            }, forceEmit: true));
            // The cycle returns to the start point.
            _last['Z'] = Num(startZ);
            _last['X'] = Num(LatheX(driveX));
            return;
        }
        var peak = driveX + tc.PeakOffset;
        var inward = tc.PeakOffset < 0 ? -1.0 : 1.0; // external threads cut towards the axis
        var depths = new List<double>();
        for (var n = 1; depths.Count < 1000; n++)
        {
            var d = tc.FirstCut * Math.Pow(n, 1 / Math.Max(1, tc.Degression));
            if (d >= tc.Depth - 1e-9) break;
            depths.Add(d);
        }
        depths.Add(tc.Depth);
        for (var k = 0; k < tc.SpringPasses; k++) depths.Add(tc.Depth);
        foreach (var d in depths)
        {
            line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['X'] = LatheX(peak + inward * d) }, forceEmit: true));
            line(MoveLine(_post.ThreadPass, MoveKind.Feed, new() { ['Z'] = end.X, ['K'] = tc.Pitch }, forceEmit: true));
            line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['X'] = LatheX(driveX) }));
            line(MoveLine(_post.Rapid, MoveKind.Rapid, new() { ['Z'] = startZ }));
        }
    }

    /// <summary>Plasma torch commands: on with pierce delay, off, THC on / off, probing the material.</summary>
    private void TorchBlocks(Move m, Action<string> line)
    {
        switch (m.Torch)
        {
            case TorchAction.On:
                line(Expand(_post.TorchOn));
                if (m.Seconds > 0) line(MoveLine(_post.PierceDelay, MoveKind.Torch, new() { ['P'] = m.Seconds }, forceEmit: true));
                break;
            case TorchAction.Off: line(Expand(_post.TorchOff)); break;
            case TorchAction.ThcOn: line(Expand(_post.ThcOn)); break;
            case TorchAction.ThcOff: line(Expand(_post.ThcOff)); break;
            case TorchAction.Probe:
                line(MoveLine(_post.TorchProbe, MoveKind.Torch, new() { ['Z'] = Out(m.To).Z, ['F'] = m.Feed }, forceEmit: true));
                // The probe stops somewhere above its lowest Z; from here on Z is the value set at the trigger point.
                line(MoveLine(_post.TorchProbeSetZ, MoveKind.Torch, new() { ['Z'] = Out(m.To with { Z = m.ProbeZ }).Z }, forceEmit: true));
                break;
        }
    }

    private void CutState(Move m, double z, double stockSurface, Action<string> line)
    {
        if (_post.StartCut.Length == 0 && _post.EndCut.Length == 0) return;
        var below = z < stockSurface - 1e-9;
        if (m.Kind != MoveKind.Rapid && below && !_cutting)
        {
            line(Expand(_post.StartCut));
            _cutting = true;
        }
        else if ((m.Kind == MoveKind.Rapid || !below) && _cutting)
        {
            line(Expand(_post.EndCut));
            _cutting = false;
        }
    }

    private bool SameXY(Point3 target) =>
        _last.TryGetValue('X', out var x) && x == Num(target.X) &&
        _last.TryGetValue('Y', out var y) && y == Num(target.Y);

    private void EmitArc(Move m, Point3 fromWorld, Point3 target, bool mirrored, Action<string> line)
    {
        var from = Out(fromWorld);
        var center = OutXY(m.Center);
        var cw = (m.Kind == MoveKind.ArcCW) ^ mirrored;
        var radius = Point2.Distance(from.XY, center);
        var a0 = (from.XY - center).Angle;
        var a1 = (target.XY - center).Angle;
        var sweep = cw ? -Angles.Normalize(a0 - a1) : Angles.Normalize(a1 - a0);
        if (Math.Abs(sweep) < 1e-9) sweep = cw ? -Angles.TwoPi : Angles.TwoPi;
        var length = Math.Abs(sweep) * radius;

        // Wrapped round a rotary axis an arc is no arc any more: always lines.
        var asLines = _post.ArcOutput != ArcOutputMode.Normal || length < _post.MinimumArcLength || radius > _post.MaximumArcRadius || _wrap != null;
        if (asLines)
        {
            var arc = new Arc2(center, radius, a0, sweep);
            var n = _post.ArcOutput == ArcOutputMode.Normal && _wrap == null ? 1 : arc.SegmentCount(Math.Max(_post.ArcToLinesTolerance, 1e-4));
            for (var i = 1; i <= n; i++)
            {
                var t = (double)i / n;
                var p = i == n ? target.XY : arc.PointAt(t);
                var z = from.Z + (target.Z - from.Z) * t;
                line(MoveLine(_post.FeedMove, MoveKind.Feed, new() { ['X'] = p.X, ['Y'] = p.Y, ['Z'] = z, ['F'] = m.Feed }));
            }
            return;
        }

        var regs = new Dictionary<char, double> { ['X'] = target.X, ['Y'] = target.Y, ['Z'] = target.Z, ['F'] = m.Feed };
        if (_doc.Machining.ArcCenterMode == ArcCenterMode.Absolute)
        {
            regs['I'] = center.X;
            regs['J'] = center.Y;
        }
        else
        {
            regs['I'] = center.X - from.X;
            regs['J'] = center.Y - from.Y;
        }
        line(MoveLine(cw ? _post.ArcCW : _post.ArcCCW, m.Kind, regs, forceEmit: true));
    }

    /// <summary>
    /// Expands a move template with pending register values. Modal registers ({$_x}) are emitted only
    /// when their formatted value changes. Linear moves that change nothing are dropped.
    /// </summary>
    private string MoveLine(string template, MoveKind kind, Dictionary<char, double> regs, bool forceEmit = false, bool keepZ = false)
    {
        // The tool height in the drawing, before wrapping makes it a radius.
        var hasZ = regs.TryGetValue('Z', out var z);
        if (_wrap is { } wrap) regs = Wrapped(regs, wrap);
        // The post processor of a lathe leaves out Y: milled, the shape would collapse to a line. On the axis (Y 0) nothing is lost.
        if (_job is { Op: not TurningOp } job && regs.TryGetValue('Y', out var y) && Math.Abs(y) > 1e-6 && !string.IsNullOrWhiteSpace(template) && !Writes(template, 'Y') && _withoutY.Add(job.Op))
            _warnings.Add(Tr.F("Operation '{0}' moves in Y, but post processor '{1}' writes no Y (a post processor for lathes). Do not run this G-code; choose one for milling machines.", job.Op.Name, _post.Name));
        // Registers not set by this move keep their last values (so modal tokens print nothing).
        if (!forceEmit && kind is MoveKind.Rapid or MoveKind.Feed)
        {
            // Only axes the template writes count: a laser post without Z leaves out the plunges and retracts.
            var changes = regs.Where(r => r.Key is 'X' or 'Y' or 'Z' or 'A' or 'B' or 'C' && Writes(template, r.Key))
                .Any(r => !_last.TryGetValue(r.Key, out var last) || last != Num(r.Value));
            if (!changes) return "";
        }

        var sb = new StringBuilder();
        var i = 0;
        while (i < template.Length)
        {
            var start = template.IndexOf("{$", i, StringComparison.Ordinal);
            if (start < 0) { sb.Append(template, i, template.Length - i); break; }
            sb.Append(template, i, start - i);
            var end = FindMacroEnd(template, start + 2);
            if (end < 0) { sb.Append(template, start, template.Length - start); break; }
            var token = template.Substring(start + 2, end - start - 2).Trim();
            sb.Append(RegisterToken(token, regs));
            i = end + 1;
        }

        if (hasZ && !keepZ) _posZ = z;
        return sb.ToString();
    }

    /// <summary>Whether a move template writes register <paramref name="reg"/> ({$x} or {$_x}, any case).</summary>
    private static bool Writes(string template, char reg)
    {
        var r = char.ToLowerInvariant(reg);
        var i = 0;
        while ((i = template.IndexOf("{$", i, StringComparison.Ordinal)) >= 0)
        {
            i += 2;
            var end = template.IndexOf('}', i);
            if (end < 0) break;
            var token = template.AsSpan(i, end - i).Trim().TrimStart('_');
            if (token.Length == 1 && char.ToLowerInvariant(token[0]) == r) return true;
            i = end + 1;
        }
        return false;
    }

    /// <summary>
    /// Registers of a move round the rotary axis (issue 54): the wrapped one (X or Y) becomes the angle of the rotary
    /// axis, Z and the retract height R become distances from the axis.
    /// </summary>
    private Dictionary<char, double> Wrapped(Dictionary<char, double> regs, RotaryMap wrap)
    {
        var result = new Dictionary<char, double>(regs);
        if (result.Remove(wrap.Wrapped, out var along))
        {
            var drawing = along + (wrap.Wrapped == 'X' ? _wrapOrigin.X : _wrapOrigin.Y);
            result[wrap.Letter] = wrap.Angle(drawing) + _indexAngle;
        }
        foreach (var key in new[] { 'Z', 'R' })
            if (result.TryGetValue(key, out var v)) result[key] = wrap.Radius(v);
        return result;
    }

    private string RegisterToken(string token, Dictionary<char, double> regs)
    {
        var key = token.ToLowerInvariant();
        var modal = key.StartsWith('_');
        var core = modal ? key[1..] : key;
        // S and D are registers only where a template line sets them (constant cutting speed); elsewhere {$s} is the macro.
        if (core.Length == 1 && ("xyzabcfijkrpqh".Contains(core[0]) || core[0] is 's' or 'd' && regs.ContainsKey(char.ToUpperInvariant(core[0]))))
        {
            var reg = char.ToUpperInvariant(core[0]);
            if (!regs.TryGetValue(reg, out var value))
            {
                // Not part of this move: modal prints nothing; non-modal prints the last value if known.
                if (modal) return "";
                return _last.TryGetValue(reg, out var lv) && lv != null ? reg + lv : "";
            }
            // Speeds (S, D) are whole numbers.
            var text = reg is 'S' or 'D' ? Math.Round(value).ToString(CultureInfo.InvariantCulture) : Num(value);
            if (modal && _last.TryGetValue(reg, out var last) && last == text) return "";
            _last[reg] = text;
            return reg + text;
        }
        // Sign variants: {$xneg}, {$xabs}
        if (core.Length > 1 && "xyz".Contains(core[0]) && regs.TryGetValue(char.ToUpperInvariant(core[0]), out var v2))
        {
            if (core.EndsWith("neg")) return char.ToUpperInvariant(core[0]) + Num(-v2);
            if (core.EndsWith("abs")) return char.ToUpperInvariant(core[0]) + Num(Math.Abs(v2));
        }
        return EvalMacro(token);
    }
}
