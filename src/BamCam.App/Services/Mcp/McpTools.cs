using System.ComponentModel;
using System.Reflection;
using System.Text.Json.Nodes;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;
using BamCam.IO.Cb;
using static BamCam.Core.Localization.Tr;

namespace BamCam.App.Services.Mcp;

/// <summary>What the tools need of the window.</summary>
public interface IMcpHost
{
    DocumentSession Session { get; }

    /// <summary>Why the drawing cannot be used just now (a dialog is open, a sketch is being edited), or null.</summary>
    string? BusyReason { get; }

    /// <summary>Asks the user whether this assistant may change the drawing.</summary>
    Task<bool> AskMayChange(string client);

    /// <summary>Generates toolpaths as the menu does; false when cancelled.</summary>
    Task<bool> Generate(PostScope scope);

    PostResult Post(PostScope scope);

    /// <summary>The post processor that is used: that of the drawing, else the default one of BamCam.</summary>
    string PostProcessor { get; }

    /// <summary>The drawing as PNG; the view of the user stays as it is.</summary>
    byte[] Picture(string view);

    string Messages { get; }
    void Log(string message);
}

/// <summary>
/// The tools of <see cref="McpToolList"/> on the open drawing. Everything is checked before the drawing is touched, each
/// change is one undo step. Texts for the assistant are English, those in the message window in the user's language.
/// Must be called on the thread of the window.
/// </summary>
public sealed class McpTools(IMcpHost host)
{
    /// <summary>
    /// Parameters an assistant does not get at: raw G-code and scripts would go past every check, and files are the
    /// user's business.
    /// </summary>
    private static readonly HashSet<string> Locked = ["CustomMOPHeader", "CustomMOPFooter", "CustomScript", "SourceFile", "Transform"];

    private readonly SemaphoreSlim _one = new(1, 1);

    private DocumentSession Session => host.Session;
    private CadDocument Doc => host.Session.Document;

    public async Task<JsonObject> Call(McpConnection connection, string tool, JsonObject arguments)
    {
        if (!McpToolList.Contains(tool)) return McpProtocol.Failure($"Unknown tool: {tool}");
        await _one.WaitAsync();
        try
        {
            if (host.BusyReason is { } busy) return McpProtocol.Failure(busy);
            if (McpToolList.Changes(tool) && !await MayChange(connection))
                return McpProtocol.Failure("The user does not allow this assistant to change the drawing. Reading still works. Do not try again; the user can allow it with a click on the AI field in the status bar of BamCam.");
            var args = new Args(arguments);
            if (tool == "get_picture")
                return new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(host.Picture(args.Text("view") ?? "current")), ["mimeType"] = "image/png" }),
                };
            var result = tool switch
            {
                "get_drawing" => GetDrawing(),
                "list_objects" => ListObjects(args),
                "get_object" => ObjectValues(Find(args.Int("id") ?? throw new McpException("id is missing."))),
                "get_operation" => GetOperation(args),
                "list_operation_types" => new JsonObject { ["types"] = new JsonArray(OperationTypes().Select(t => (JsonNode)new JsonObject { ["type"] = t.Key, ["name"] = t.Value.DisplayType }).ToArray()) },
                "list_tools" => ListTools(args),
                "get_messages" => new JsonObject { ["lines"] = new JsonArray(host.Messages.Split('\n').TakeLast(args.Int("lines") ?? 50).Select(l => (JsonNode)l.TrimEnd('\r')).ToArray()) },
                "generate_toolpaths" => await Generate(args),
                "get_gcode" => await GetGCode(args),
                "select_objects" => Select(args),
                "draw_objects" => Draw(args),
                "change_objects" => ChangeObjects(args),
                "transform_objects" => TransformObjects(args),
                "delete_objects" => DeleteObjects(args),
                "add_operation" => AddOperation(args),
                "change_operation" => ChangeOperation(args),
                "delete_operation" => DeleteOperation(args),
                "change_setup" => ChangeSetup(args),
                _ => throw new McpException($"Unknown tool: {tool}"),
            };
            return new JsonObject { ["content"] = new JsonArray(McpProtocol.TextContent(result.ToJsonString(McpProtocol.Json))) };
        }
        catch (McpException ex)
        {
            return McpProtocol.Failure(ex.Message);
        }
        finally
        {
            _one.Release();
        }
    }

    private async Task<bool> MayChange(McpConnection connection)
    {
        connection.MayChange ??= await host.AskMayChange(connection.Client);
        // The user may have started something else while the question was open.
        return connection.MayChange == true && (host.BusyReason is not { } busy ? true : throw new McpException(busy));
    }

    // ------------------------------------------------------------------ reading

    private JsonObject GetDrawing()
    {
        var doc = Doc;
        var bounds = doc.Bounds(false);
        return new JsonObject
        {
            ["name"] = doc.FilePath != null ? Path.GetFileName(doc.FilePath) : doc.Name,
            ["units"] = doc.Units.ToString(),
            ["unsaved_changes"] = doc.IsModified,
            ["extent"] = Box(bounds),
            ["objects"] = new JsonObject(doc.AllEntities().GroupBy(e => e.TypeName).Select(g => KeyValuePair.Create(g.Key, (JsonNode?)g.Count()))),
            ["selected"] = new JsonArray(Session.Selection.Take(200).Select(e => (JsonNode)e.Id).ToArray()),
            ["layers"] = new JsonArray(doc.Layers.Select(l => (JsonNode)new JsonObject
            {
                ["name"] = l.Name, ["objects"] = l.EntityCount, ["visible"] = l.Visible, ["locked"] = l.Locked, ["clamps"] = l.IsClamp, ["active"] = l == doc.ActiveLayer,
            }).ToArray()),
            ["machining"] = new JsonObject
            {
                ["post_processor"] = host.PostProcessor, ["post_processor_from"] = PostProcessorFrom(),
                ["stock"] = StockOf(doc.Machining.Stock),
                ["tool_library"] = doc.Machining.ToolLibrary, ["tool_number"] = doc.Machining.ToolNumber, ["tool_diameter"] = McpValues.Number(doc.Machining.ToolDiameter),
                ["style_library"] = doc.Machining.StyleLibrary, ["style"] = doc.Machining.Style, ["origin"] = McpValues.ToJson(doc.Machining.MachiningOrigin),
            },
            ["parts"] = new JsonArray(doc.Parts.Select(p => (JsonNode)new JsonObject
            {
                ["name"] = p.Name, ["enabled"] = p.Enabled, ["stock"] = StockOf(p.Stock),
                ["tool_library"] = p.ToolLibrary, ["tool_number"] = p.ToolNumber, ["tool_diameter"] = McpValues.Number(p.ToolDiameter),
                ["style_library"] = p.StyleLibrary, ["style"] = p.Style, ["origin"] = McpValues.ToJson(p.MachiningOrigin),
                ["operations"] = new JsonArray(p.Operations.Select(o => (JsonNode)Summary(o)).ToArray()),
            }).ToArray()),
        };
    }

    private string PostProcessorFrom() => string.IsNullOrWhiteSpace(Doc.Machining.PostProcessor) ? "default of BamCam, none is chosen in the drawing"
        : Doc.Machining.PostProcessor.Equals(host.PostProcessor, StringComparison.OrdinalIgnoreCase) ? "drawing"
        : $"default of BamCam, '{Doc.Machining.PostProcessor}' of the drawing was not found";

    private JsonObject Summary(MachineOp op)
    {
        var o = new JsonObject
        {
            ["name"] = op.Name, ["type"] = op.DisplayType, ["enabled"] = op.Enabled,
            ["objects"] = new JsonArray(op.PrimitiveIds.Take(200).Select(i => (JsonNode)i).ToArray()),
            ["tool_number"] = op.EffectiveToolNumber(Doc), ["tool_diameter"] = McpValues.Number(op.EffectiveToolDiameter(Doc)),
        };
        if (op.PrimitiveIds.Count > 200) o["object_count"] = op.PrimitiveIds.Count;
        if (op is DepthOp depth) o["target_depth"] = McpValues.ToJson(op.AutoValue(Doc, nameof(DepthOp.TargetDepth)) ?? depth.TargetDepth.Value);
        o["toolpath"] = Session.Toolpaths.ContainsKey(op);
        return o;
    }

    private static JsonObject? StockOf(Stock stock) => stock.IsEmpty ? null : new JsonObject
    {
        ["min"] = McpValues.Point(stock.PMin), ["max"] = McpValues.Point(stock.PMax), ["material"] = stock.Material,
    };

    private static JsonObject? Box(BoundingBox b) => b.IsEmpty ? null : new JsonObject { ["min"] = McpValues.Point(b.Min), ["max"] = McpValues.Point(b.Max) };

    private JsonObject ListObjects(Args args)
    {
        IEnumerable<Entity> found = args.Bool("selected") == true ? Session.Selection : Doc.AllEntities();
        if (args.Text("layer") is { } layer) found = found.Where(e => e.Layer == FindLayer(layer));
        if (args.Text("type") is { } type) found = found.Where(e => e.TypeName.Replace(" ", "").Equals(type.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
        if (args.Ids("ids") is { } ids)
        {
            var wanted = ids.ToHashSet();
            found = found.Where(e => wanted.Contains(e.Id));
        }
        var all = found.ToList();
        var offset = Math.Max(0, args.Int("offset") ?? 0);
        var page = all.Skip(offset).Take(Math.Clamp(args.Int("limit") ?? 100, 1, 500)).ToList();
        var result = new JsonObject { ["total"] = all.Count, ["objects"] = new JsonArray(page.Select(e => (JsonNode)Short(e)).ToArray()) };
        if (offset + page.Count < all.Count) result["next_offset"] = offset + page.Count;
        return result;
    }

    private static JsonObject Short(Entity e)
    {
        var o = new JsonObject { ["id"] = e.Id, ["type"] = e.TypeName, ["layer"] = e.Layer?.Name, ["extent"] = Box(e.Bounds()) };
        switch (e)
        {
            case CircleEntity c: o["center"] = McpValues.Point(c.Center); o["diameter"] = McpValues.Number(c.Diameter); break;
            case ArcEntity a: o["center"] = McpValues.Point(a.Center); o["radius"] = McpValues.Number(a.Radius); break;
            case PointListEntity p: o["points"] = p.Points.Count; break;
            case TextEntity t: o["text"] = t.Text; break;
            case SurfaceEntity s: o["triangles"] = s.Faces.Count / 3; break;
            default:
                var paths = e.ToPaths().ToList();
                if (paths.Count > 0) o["closed"] = paths.All(p => p.Closed);
                if (paths.Count > 1) o["outlines"] = paths.Count;
                break;
        }
        if (e.Hidden) o["hidden"] = true;
        if (e.TurnedInSpace.Length > 0) o["turned_in_space"] = e.TurnedInSpace;
        return o;
    }

    private const int MaxPoints = 500;

    private static JsonObject ObjectValues(Entity e)
    {
        var o = Short(e);
        var values = new JsonObject();
        foreach (var p in EntityProperties(e, writable: false))
        {
            var value = p.GetValue(e);
            if (value is System.Collections.ICollection { Count: > MaxPoints } many) values[p.Name] = $"{many.Count} entries, too many to show";
            else values[p.Name] = McpValues.ToJson(value);
        }
        o["values"] = values;
        // Objects without points of their own (sketches, text, shapes of plugins): their outlines.
        if (e is not (PolylineEntity or LineEntity or CircleEntity or ArcEntity or PointListEntity or SurfaceEntity))
        {
            var paths = e.ToPaths().ToList();
            if (paths.Sum(p => p.Vertices.Count) <= MaxPoints)
                o["paths"] = new JsonArray(paths.Select(p => (JsonNode)new JsonObject
                {
                    ["closed"] = p.Closed, ["points"] = new JsonArray(p.Vertices.Select(v => McpValues.ToJson(v)).ToArray()),
                }).ToArray());
        }
        return o;
    }

    /// <summary>The values of an object as the property grid shows them.</summary>
    private static IEnumerable<PropertyInfo> EntityProperties(Entity e, bool writable) =>
        e.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p =>
            p.GetIndexParameters().Length == 0 && p.Name is not (nameof(Entity.Id) or nameof(Entity.TurnedInSpace)) &&
            p.GetCustomAttribute<BrowsableAttribute>() is not { Browsable: false } &&
            !(e is ParametricEntity parametric && parametric.HiddenParameters.Contains(p.Name)) &&
            (!writable || p.SetMethod is { IsPublic: true } && McpValues.CanConvert(p.PropertyType) || p.Name == "Points" && (e is PolylineEntity or LineEntity or PointListEntity)));

    private JsonObject GetOperation(Args args)
    {
        var (part, op) = FindOperation(args.Need("operation"));
        var o = Summary(op);
        o["part"] = part.Name;
        o["style"] = op.Style;
        o["parameters"] = new JsonObject(Shown(op).Select(p =>
        {
            var auto = p.Param.State == ParamState.Auto ? op.AutoValue(Doc, p.Name) : null;
            var v = new JsonObject { ["value"] = McpValues.ToJson(auto ?? p.Param.BoxedValue), ["state"] = p.Param.State.ToString() };
            if (p.Param.ValueType.IsEnum || p.Param.BoxedValue is LeadMove or HoldingTabSettings or SideProfile) v["possible"] = McpValues.TypeOf(p.Param.ValueType);
            if (op.InactiveReason(p.Property.Name) is { } reason) v["no_effect"] = reason;
            if (p.Param.UnknownText is { } unknown) v["unknown_value"] = unknown;
            if (args.Bool("descriptions") == true && p.Property.GetCustomAttribute<DescriptionAttribute>() is { } d) v["description"] = d.Description;
            return KeyValuePair.Create(p.Name, (JsonNode?)v);
        }));
        return o;
    }

    /// <summary>The parameters of an operation as the property grid shows them, without the locked ones.</summary>
    private static IEnumerable<(string Name, ICamParam Param, PropertyInfo Property)> Shown(MachineOp op)
    {
        foreach (var (name, param, _) in op.Parameters())
        {
            var property = op.GetType().GetProperties().First(p => typeof(ICamParam).IsAssignableFrom(p.PropertyType) && ReferenceEquals(p.GetValue(op), param));
            if (!Locked.Contains(name) && !op.HiddenParameters.Contains(property.Name) && McpValues.CanConvert(param.ValueType)) yield return (name, param, property);
        }
    }

    private JsonObject ListTools(Args args)
    {
        var part = args.Text("part") is { } name ? FindPart(name) : null;
        JsonNode Of(ToolDefinition t, string library) => new JsonObject
        {
            ["number"] = t.Index, ["name"] = CamLibraries.ToolLabel(t), ["library"] = library, ["diameter"] = McpValues.Number(t.Diameter),
            ["profile"] = t.ToolProfile.ToString(), ["flutes"] = t.Flutes, ["flute_length"] = McpValues.Number(t.FluteLength),
        };
        var tools = CamLibraries.AvailableTools(Doc, part);
        var lathe = CamLibraries.AvailableTools(Doc, part, lathe: true).Where(t => tools.All(m => m.Tool != t.Tool));
        var styles = CamLibraries.FindStyleLibrary(Doc, part);
        return new JsonObject
        {
            ["tools"] = new JsonArray(tools.Concat(lathe).Take(500).Select(t => Of(t.Tool, t.Library)).ToArray()),
            ["tool_libraries"] = new JsonArray(CamLibraries.ToolLibraries.Select(l => (JsonNode)l.Name).ToArray()),
            ["style_library"] = styles?.Name,
            ["styles"] = new JsonArray((styles?.Styles ?? []).Where(s => s.Name.Length > 0).Select(s => (JsonNode)s.Name).ToArray()),
        };
    }

    private JsonObject Select(Args args)
    {
        var objects = args.Ids("ids") is { Count: > 0 } ids ? FindAll(ids) : [];
        Session.Select(objects);
        return new JsonObject { ["selected"] = objects.Count };
    }

    // ------------------------------------------------------------------ toolpaths and G-code

    private PostScope Scope(Args args)
    {
        if (args.Text("operation") is { } operation)
        {
            var (part, op) = FindOperation(operation);
            return new PostScope(part, op);
        }
        return args.Text("part") is { } name ? new PostScope(FindPart(name)) : PostScope.All;
    }

    private List<MachineOp> InScope(PostScope scope) => scope.Operation != null ? [scope.Operation]
        : Doc.Parts.Where(p => scope.Part == p || scope.Part == null && p.Enabled).SelectMany(p => p.Operations).Where(o => o.Enabled).ToList();

    private async Task<JsonObject> Generate(Args args)
    {
        var scope = Scope(args);
        var ops = InScope(scope);
        if (ops.Count == 0) throw new McpException("There are no enabled operations.");
        if (!await host.Generate(scope)) throw new McpException("The user cancelled it. Some toolpaths may be missing.");
        return new JsonObject
        {
            ["operations"] = new JsonArray(ops.Select(op =>
            {
                var o = new JsonObject { ["name"] = op.Name };
                if (!Session.Toolpaths.TryGetValue(op, out var path)) return (JsonNode)o;
                var cuts = path.Moves.Where(m => m.IsMotion && m.Kind != MoveKind.Rapid || m.Kind == MoveKind.DrillCycle).ToList();
                o["moves"] = path.Moves.Count;
                o["seconds"] = Math.Round(path.EstimateSeconds(spindleSpeed: op.SpindleSpeed.Value));
                if (cuts.Count > 0) o["lowest_z"] = McpValues.Number(cuts.Min(m => m.To.Z));
                o["warnings"] = new JsonArray(path.Warnings.Distinct().Take(50).Select(w => (JsonNode)w).ToArray());
                return o;
            }).ToArray()),
            ["total_seconds"] = Math.Round(PartTime.Of(Doc, ops, Session.Toolpaths).Sum(p => p.Seconds)),
            ["note"] = "Times without tool changes.",
        };
    }

    private async Task<JsonObject> GetGCode(Args args)
    {
        var scope = Scope(args);
        var ops = InScope(scope);
        if (ops.Count == 0) throw new McpException("There are no enabled operations.");
        if (ops.Any(o => !Session.Toolpaths.ContainsKey(o)) && !await host.Generate(scope)) throw new McpException("The user cancelled generating the toolpaths.");
        var post = host.Post(scope);
        var lines = post.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var offset = Math.Max(0, args.Int("offset") ?? 0);
        var page = lines.Skip(offset).Take(Math.Clamp(args.Int("limit") ?? 300, 1, 2000)).ToList();
        var result = new JsonObject
        {
            ["post_processor"] = host.PostProcessor, ["lines"] = lines.Count, ["offset"] = offset, ["gcode"] = string.Join("\n", page),
            ["warnings"] = new JsonArray(post.Warnings.Distinct().Take(50).Select(w => (JsonNode)w).ToArray()),
        };
        if (offset + page.Count < lines.Count) result["next_offset"] = offset + page.Count;
        return result;
    }

    // ------------------------------------------------------------------ drawing

    private JsonObject Draw(Args args)
    {
        var list = args.Node("objects") as JsonArray ?? throw new McpException("objects is missing.");
        if (list.Count is 0 or > 1000) throw new McpException("Give 1 to 1000 objects.");
        var objects = list.Select((o, i) => NewObject(o as JsonObject ?? throw new McpException($"objects[{i}] is no object."), $"objects[{i}]")).ToList();
        var layerName = args.Text("layer");
        var layer = layerName == null ? Doc.ActiveLayer : Doc.Layers.FirstOrDefault(l => l.Name.Equals(layerName, StringComparison.OrdinalIgnoreCase));
        if (layer is { Locked: true }) throw new McpException($"The layer {layer.Name} is locked by the user.");
        if (layer == null && string.IsNullOrWhiteSpace(layerName)) throw new McpException("layer needs a name.");
        Change(T("Draw"), () =>
        {
            if (layer == null) Doc.Layers.Add(layer = new Layer(layerName!) { Color = Doc.ActiveLayer.Color });
            foreach (var e in objects) Doc.AddEntity(e, layer);
        }, F("{0} object(s) drawn", objects.Count));
        Session.Select(objects);
        return new JsonObject { ["layer"] = layer!.Name, ["objects"] = new JsonArray(objects.Select(e => (JsonNode)Short(e)).ToArray()) };
    }

    private static Entity NewObject(JsonObject json, string where)
    {
        var a = new Args(json, where + ".");
        double Positive(string name) => a.Double(name) is { } v ? v > 1e-9 ? v : throw new McpException($"{where}.{name} must be greater than 0.") : throw new McpException($"{where}.{name} is missing.");
        Point3 Place(string name) => McpValues.Coordinates(a.Node(name), 2, 3) is { } v ? McpValues.ToPoint(v) : throw new McpException($"{where}.{name} must be [x, y].");
        switch (a.Need("type").ToLowerInvariant())
        {
            case "circle":
                return new CircleEntity { Center = Place("center"), Diameter = Positive("diameter") };
            case "rectangle":
                var (w, h, r) = (Positive("width"), Positive("height"), a.Double("corner_radius") ?? 0);
                if (r < 0 || r > Math.Min(w, h) / 2 + 1e-9) throw new McpException($"{where}.corner_radius must be between 0 and half of the shorter side.");
                return new RectEntity { LowerLeft = Place("corner"), Width = w, Height = h, CornerRadius = r };
            case "arc":
                var sweep = a.Double("sweep") ?? throw new McpException($"{where}.sweep is missing.");
                if (Math.Abs(sweep) is < 1e-9 or > 360) throw new McpException($"{where}.sweep must be between -360 and 360 and not 0.");
                return new ArcEntity { Center = Place("center"), Radius = Positive("radius"), StartAngle = a.Double("start_angle") ?? 0, Sweep = sweep };
            case "text":
                var text = new TextEntity { Text = a.Need("text"), Position = Place("position"), Height = Positive("height") };
                if (a.Text("font") is { } font) text.Font = font;
                return text;
            case "line":
                var line = new LineEntity();
                SetPoints(line, a.Node("points"), where + ".points");
                return line;
            case "points":
                var points = new PointListEntity();
                SetPoints(points, a.Node("points"), where + ".points");
                return points;
            case "polyline":
                var polyline = new PolylineEntity { Closed = a.Bool("closed") ?? false };
                SetPoints(polyline, a.Node("points"), where + ".points");
                return polyline;
            default:
                throw new McpException($"{where}.type must be circle, rectangle, line, polyline, arc, points or text.");
        }
    }

    private static void SetPoints(Entity e, JsonNode? node, string where)
    {
        var min = e is PointListEntity ? 1 : 2;
        var max = e is PolylineEntity ? 4 : 3;
        if (node is not JsonArray list || list.Count < min || list.Count > 100000) throw new McpException($"{where} must have at least {min} points.");
        var points = list.Select((p, i) => McpValues.Coordinates(p, 2, max) ?? throw new McpException($"{where}[{i}] must be {(max == 4 ? "[x, y], [x, y, z] or [x, y, z, bulge]" : "[x, y] or [x, y, z]")}.")).ToList();
        switch (e)
        {
            case PolylineEntity polyline:
                polyline.Points.Clear();
                polyline.Points.AddRange(points.Select(v => new Vertex(McpValues.ToPoint(v), v.Length > 3 ? v[3] : 0)));
                break;
            case LineEntity line:
                line.Points.Clear();
                line.Points.AddRange(points.Select(McpValues.ToPoint));
                break;
            case PointListEntity cloud:
                cloud.Points.Clear();
                cloud.Points.AddRange(points.Select(McpValues.ToPoint));
                break;
        }
    }

    private JsonObject ChangeObjects(Args args)
    {
        var objects = Editable(args.Ids("ids"));
        var set = args.Node("set") as JsonObject ?? [];
        var layer = args.Text("layer") is { } name ? FindLayer(name) : null;
        if (layer is { Locked: true }) throw new McpException($"The layer {layer.Name} is locked by the user.");
        if (set.Count == 0 && layer == null) throw new McpException("Give values in set, or a layer.");
        // First on copies: a wrong name or value then leaves the drawing as it is.
        foreach (var e in objects) SetValues(e.CloneEntity(), set, e.Id);
        Change(T("Change objects"), () =>
        {
            foreach (var e in objects)
            {
                SetValues(e, set, e.Id);
                if (layer != null && e.Layer != layer) Doc.MoveEntity(e, layer);
            }
        }, F("{0} object(s) changed", objects.Count));
        DropToolpaths(objects);
        return new JsonObject { ["objects"] = new JsonArray(objects.Take(100).Select(e => (JsonNode)Short(e)).ToArray()) };
    }

    private static void SetValues(Entity e, JsonObject set, int id)
    {
        if (set.Count > 0 && e is ScriptEntity or ImageEntity or SketchEntity or UnknownEntity)
            throw new McpException($"The values of object {id} ({e.TypeName}) can only be changed by the user.");
        foreach (var (key, value) in set)
        {
            var p = EntityProperties(e, writable: true).FirstOrDefault(x => x.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                ?? throw new McpException($"Object {id} ({e.TypeName}) has no value {key} to set; it has {string.Join(", ", EntityProperties(e, writable: true).Select(x => x.Name))}.");
            if (p.Name == "Points") SetPoints(e, value, "Points");
            else
            {
                if (p.Name is "Diameter" or "Radius" or "Width" or "Height" && McpValues.Double(value) is <= 0) throw new McpException($"{p.Name} must be greater than 0.");
                try
                {
                    p.SetValue(e, McpValues.FromJson(p.Name, value, p.PropertyType, p.GetValue(e)));
                }
                catch (TargetInvocationException ex)
                {
                    throw new McpException($"{p.Name}: {ex.InnerException?.Message ?? ex.Message}");
                }
            }
        }
        if (e is TextEntity text) text.InvalidateOutlines();
        if (e is ParametricEntity parametric) parametric.Invalidate();
    }

    private JsonObject TransformObjects(Args args)
    {
        var objects = Editable(args.Ids("ids"));
        Point3 Vector(string name) => args.Node(name) == null ? default
            : McpValues.ToPoint(McpValues.Coordinates(args.Node(name), 2, 3) ?? throw new McpException($"{name} must be [x, y] or [x, y, z]."));
        var center = Vector("center");
        var move = Vector("move");
        var matrix = Matrix4.Translation(-center.X, -center.Y, -center.Z);
        if (args.Double("scale") is { } s) matrix *= s > 1e-9 ? Matrix4.Scale(s, s, s) : throw new McpException("scale must be greater than 0.");
        if (args.Text("mirror") is { } mirror)
            matrix *= mirror.ToUpperInvariant() switch { "X" => Matrix4.Scale(-1, 1), "Y" => Matrix4.Scale(1, -1), _ => throw new McpException("mirror must be X or Y.") };
        if (args.Double("rotate") is { } degrees) matrix *= Matrix4.RotationZ(Angles.ToRadians(degrees));
        matrix = matrix * Matrix4.Translation(center.X, center.Y, center.Z) * Matrix4.Translation(move.X, move.Y, move.Z);
        var copies = args.Int("copies") ?? 0;
        if (copies is < 0 or > 500) throw new McpException("copies must be between 1 and 500.");
        if ((long)copies * objects.Count > 20000) throw new McpException("That would be more than 20000 new objects.");
        var made = new List<Entity>();
        Change(T("Transform"), () =>
        {
            if (copies == 0)
            {
                foreach (var e in objects) e.ApplyTransform(matrix);
                return;
            }
            var step = matrix;
            for (var i = 0; i < copies; i++, step *= matrix)
                foreach (var e in objects)
                {
                    var copy = e.CloneEntity();
                    copy.ApplyTransform(step);
                    Doc.AddEntity(copy, e.Layer);
                    made.Add(copy);
                }
        }, copies == 0 ? F("{0} object(s) transformed", objects.Count) : F("{0} object(s) copied", copies * objects.Count));
        if (copies == 0) DropToolpaths(objects);
        var shown = copies == 0 ? objects : made;
        return new JsonObject { ["count"] = shown.Count, ["objects"] = new JsonArray(shown.Take(100).Select(e => (JsonNode)Short(e)).ToArray()) };
    }

    private JsonObject DeleteObjects(Args args)
    {
        var objects = Editable(args.Ids("ids"));
        var ids = objects.Select(e => e.Id).ToHashSet();
        var users = Doc.Parts.SelectMany(p => p.Operations).Where(o => o.PrimitiveIds.Any(ids.Contains)).ToList();
        Change(T("Delete"), () =>
        {
            foreach (var e in objects) Doc.RemoveEntity(e);
        }, F("{0} object(s) deleted", objects.Count));
        Drop(users);
        return new JsonObject { ["deleted"] = objects.Count, ["used_by_operations"] = new JsonArray(users.Select(o => (JsonNode)o.Name).ToArray()) };
    }

    // ------------------------------------------------------------------ operations

    /// <summary>The kinds of operations an assistant may add, by a short name.</summary>
    private static Dictionary<string, MachineOp> OperationTypes()
    {
        var types = new Dictionary<string, MachineOp>(StringComparer.OrdinalIgnoreCase)
        {
            ["profile"] = new ProfileOp(), ["pocket"] = new PocketOp(), ["face_milling"] = new FaceMillingOp(), ["drill"] = new DrillOp(),
            ["thread_milling"] = new ThreadMillOp(), ["tapping"] = new TapOp(), ["engrave"] = new EngraveOp(), ["v_engrave"] = new VEngraveOp(),
            ["profile_3d"] = new Profile3DOp(), ["helix_profile"] = new HelixProfileOp(), ["lollipop_engrave"] = new LollipopEngraveOp(),
            ["drag_knife"] = new DragKnifeOp(), ["plasma"] = new PlasmaOp(),
            ["turning"] = new LatheOp(), ["facing"] = new LatheFacingOp(), ["grooving"] = new LatheGrooveOp(), ["threading"] = new LatheThreadOp(), ["lathe_drilling"] = new LatheDrillOp(),
        };
        foreach (var (name, create) in MachineOpFactory.Registered) types.TryAdd(name, create());
        return types;
    }

    private JsonObject AddOperation(Args args)
    {
        var type = args.Need("type");
        if (!OperationTypes().TryGetValue(type, out var op)) throw new McpException($"There is no operation {type}; there are {string.Join(", ", OperationTypes().Keys)}.");
        var objects = args.Ids("objects") is { Count: > 0 } ids ? FindAll(ids) : [];
        if (OperationBuilder.Refusal(op, objects) != null)
            throw new McpException(op is Profile3DOp ? "A 3D profile needs surfaces (meshes) as objects." : $"The operation {type} needs drawing objects it can machine.");
        var part = args.Text("part") is { } partName ? FindPart(partName) : Doc.ActivePart;
        var set = args.Node("set") as JsonObject ?? [];
        var auto = args.Names("auto");
        var name = NewName(args.Text("name"), null);
        SetParameters(op.CloneOp(), set, [], auto);
        var named = false;
        var made = OperationBuilder.Add(Session, op, objects, part, configure: o =>
        {
            if (name != null && !named) (o.Name, named) = (name, true); // of two operations the first
            SetParameters(o, set, [], auto);
            LibraryFiles.ApplyStyle(Doc, o);
        });
        Session.Inspect(made[0].Op);
        LogChange(F("{0} added to {1}", string.Join(", ", made.Select(m => m.Op.Name)), part.Name));
        return new JsonObject
        {
            ["part"] = part.Name,
            ["operations"] = new JsonArray(made.Select(m =>
            {
                var o = Summary(m.Op);
                if (m.Side is { } side) o["side"] = side.ToString();
                if (ToolNote(m.Op) is { } note) o["tool_note"] = note;
                return (JsonNode)o;
            }).ToArray()),
        };
    }

    private JsonObject ChangeOperation(Args args)
    {
        var (part, op) = FindOperation(args.Need("operation"));
        var set = args.Node("set") as JsonObject ?? [];
        var (defaults, auto) = (args.Names("default"), args.Names("auto"));
        var objects = args.Ids("objects") is { Count: > 0 } ids ? FindAll(ids) : null;
        var name = NewName(args.Text("name"), op);
        var style = args.Text("style");
        if (!string.IsNullOrEmpty(style)) CheckStyle(part, style);
        var position = args.Int("position");
        if (position is { } place && (place < 1 || place > part.Operations.Count)) throw new McpException($"position must be between 1 and {part.Operations.Count}.");
        SetParameters(op.CloneOp(), set, defaults, auto);
        Change(T("Change operation"), () =>
        {
            if (style != null) op.Style = style;
            SetParameters(op, set, defaults, auto);
            if (set.Any(s => s.Key.Equals("ToolNumber", StringComparison.OrdinalIgnoreCase)) && !set.Any(s => s.Key.Equals("ToolDiameter", StringComparison.OrdinalIgnoreCase)))
                CamLibraries.FollowToolNumber(Doc, op);
            if (objects != null)
            {
                op.PrimitiveIds.Clear();
                op.PrimitiveIds.AddRange(objects.Select(e => e.Id));
                op.Contours.Clear();
            }
            if (name != null) op.Name = name;
            if (args.Bool("enabled") is { } enabled) op.Enabled = enabled;
            if (position is { } p) part.Operations.Move(part.Operations.IndexOf(op), p - 1);
            LibraryFiles.ApplyStyle(Doc, op);
        }, F("{0} changed", op.Name));
        Drop([op]);
        Session.Inspect(op);
        var result = Summary(op);
        if (ToolNote(op) is { } note) result["tool_note"] = note;
        var idle = Shown(op).Where(p => set.Any(s => s.Key.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) && op.InactiveReason(p.Property.Name) != null)
            .Select(p => (JsonNode)$"{p.Name}: {op.InactiveReason(p.Property.Name)}").ToArray();
        if (idle.Length > 0) result["no_effect"] = new JsonArray(idle);
        return result;
    }

    private JsonObject DeleteOperation(Args args)
    {
        var (part, op) = FindOperation(args.Need("operation"));
        Change(T("Delete"), () => part.Operations.Remove(op), F("{0} deleted", op.Name));
        Drop([op]);
        if (Session.Inspected == op) Session.Inspect(null);
        return new JsonObject { ["deleted"] = op.Name };
    }

    private string? ToolNote(MachineOp op) => op.EffectiveToolNumber(Doc) is > 0 and var number
        && CamLibraries.FindTool(Doc, Doc.Parts.FirstOrDefault(p => p.Operations.Contains(op)), number, op is TurningOp) == null
            ? $"Tool {number} is not in the tool libraries."
            : op.EffectiveToolDiameter(Doc) <= 0 && op is not (NcFileOp or TurningOp or VEngraveOp or DragKnifeOp) ? "No tool diameter is known: set ToolNumber or ToolDiameter." : null;

    private static void SetParameters(MachineOp op, JsonObject set, IReadOnlyList<string> defaults, IReadOnlyList<string> auto)
    {
        var shown = Shown(op).ToList();
        ICamParam Of(string name) => shown.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Param
            ?? throw new McpException(Locked.Contains(name, StringComparer.OrdinalIgnoreCase) ? $"{name} can only be set by the user in BamCam."
                : $"A {op.DisplayType} operation has no parameter {name}; it has {string.Join(", ", shown.Select(p => p.Name))}.");
        foreach (var name in defaults) Of(name).State = ParamState.Default;
        foreach (var name in auto)
            Of(name).State = name.Equals(nameof(MachineOp.StockSurface), StringComparison.OrdinalIgnoreCase) || name.Equals(nameof(DepthOp.TargetDepth), StringComparison.OrdinalIgnoreCase)
                ? ParamState.Auto : throw new McpException($"{name} cannot be automatic; only StockSurface and TargetDepth take their value from the stock.");
        foreach (var (name, value) in set)
        {
            var p = Of(name);
            var converted = McpValues.FromJson(name, value, p.ValueType, p.BoxedValue);
            if (converted is <= 0.0 && name.ToLowerInvariant() is "cutfeedrate" or "plungefeedrate" or "depthincrement") throw new McpException($"{name} must be greater than 0.");
            if (converted is < 0.0 && name.ToLowerInvariant() is "tooldiameter" or "spindlespeed" or "stepover") throw new McpException($"{name} must not be negative.");
            p.BoxedValue = converted;
            p.State = ParamState.Value;
        }
    }

    private JsonObject ChangeSetup(Args args)
    {
        var partName = args.Text("part");
        var part = partName == null ? null : Doc.Parts.FirstOrDefault(p => p.Name.Equals(partName, StringComparison.OrdinalIgnoreCase));
        if (partName != null && string.IsNullOrWhiteSpace(partName)) throw new McpException("part needs a name.");
        var newPart = partName != null && part == null;
        if (newPart) part = new Part { Name = partName! };
        if (part == null && (args.Text("new_name") ?? (object?)args.Bool("enabled")) != null) throw new McpException("new_name and enabled need a part.");

        (Point3 Min, Point3 Max, string? Material)? stock = null;
        if (args.Node("stock") is JsonObject block)
        {
            if (McpValues.Coordinates(block["min"], 3, 3) is not { } min || McpValues.Coordinates(block["max"], 3, 3) is not { } max) throw new McpException("stock needs min and max as [x, y, z].");
            if (min.Zip(max).Any(m => m.Second - m.First < 1e-9)) throw new McpException("Each value of stock.max must be greater than that of stock.min.");
            stock = (McpValues.ToPoint(min), McpValues.ToPoint(max), new Args(block, "stock.").Text("material"));
        }
        string? Library(string argument, IEnumerable<string> names) => args.Text(argument) is not { } l ? null : l.Length == 0 ? ""
            : names.FirstOrDefault(n => n.Equals(l, StringComparison.OrdinalIgnoreCase)) ?? throw new McpException($"There is no {argument} {l}; there are {string.Join(", ", names)}.");
        var tools = Library("tool_library", CamLibraries.ToolLibraries.Select(l => l.Name));
        var styles = Library("style_library", CamLibraries.StyleLibraries.Select(l => l.Name));
        var style = args.Text("style");
        var (number, diameter) = (args.Int("tool_number"), args.Double("tool_diameter"));
        if (number < 0 || diameter < 0) throw new McpException("tool_number and tool_diameter must not be negative.");
        var newName = args.Text("new_name");
        if (newName != null && (string.IsNullOrWhiteSpace(newName) || Doc.Parts.Any(p => p != part && p.Name.Equals(newName, StringComparison.OrdinalIgnoreCase)))) throw new McpException("new_name must be a free name.");

        Change(T("Change part"), () =>
        {
            if (newPart) Doc.Parts.Add(part!);
            var target = part?.Stock ?? Doc.Machining.Stock;
            if (stock is { } s)
            {
                (target.PMin, target.PMax) = (s.Min, s.Max);
                if (s.Material != null) target.Material = s.Material;
            }
            if (part != null)
            {
                part.ToolLibrary = tools ?? part.ToolLibrary;
                part.StyleLibrary = styles ?? part.StyleLibrary;
                part.Style = style ?? part.Style;
                part.ToolNumber = number ?? part.ToolNumber;
                part.ToolDiameter = diameter ?? part.ToolDiameter;
                part.Enabled = args.Bool("enabled") ?? part.Enabled;
                if (newName != null)
                {
                    var active = Doc.IsActive(part);
                    part.Name = newName;
                    if (active) Doc.SetActive(part);
                }
            }
            else
            {
                var m = Doc.Machining;
                m.ToolLibrary = tools ?? m.ToolLibrary;
                m.StyleLibrary = styles ?? m.StyleLibrary;
                m.Style = style ?? m.Style;
                m.ToolNumber = number ?? m.ToolNumber;
                m.ToolDiameter = diameter ?? m.ToolDiameter;
            }
            foreach (var op in Affected()) LibraryFiles.ApplyStyle(Doc, op);
        }, part != null ? F("{0} changed", part.Name) : T("Machining changed"));
        Drop(Affected().ToList());
        var missing = LibraryFiles.MissingStyles(Doc);
        var result = GetDrawing();
        return new JsonObject
        {
            ["machining"] = result["machining"]!.DeepClone(),
            ["parts"] = new JsonArray(result["parts"]!.AsArray().Select(p => (JsonNode)new JsonObject(p!.AsObject().Where(v => v.Key != "operations").Select(v => KeyValuePair.Create(v.Key, v.Value?.DeepClone())))).ToArray()),
            ["warnings"] = new JsonArray(missing.Select(m => (JsonNode)m).ToArray()),
        };

        IEnumerable<MachineOp> Affected() => part != null ? part.Operations : Doc.Parts.SelectMany(p => p.Operations);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>One undo step, noted in the message window.</summary>
    private void Change(string description, Action action, string log)
    {
        Session.Execute(description, action);
        LogChange(log);
    }

    private void LogChange(string text) => host.Log(F("AI assistant: {0}", text));

    /// <summary>Toolpaths of operations that use these objects are out of date.</summary>
    private void DropToolpaths(IEnumerable<Entity> objects)
    {
        var ids = objects.Select(e => e.Id).ToHashSet();
        Drop(Doc.Parts.SelectMany(p => p.Operations).Where(o => o.PrimitiveIds.Any(ids.Contains)).ToList());
    }

    private void Drop(IReadOnlyList<MachineOp> operations)
    {
        foreach (var op in operations.Where(Session.Toolpaths.ContainsKey).ToList()) Session.SetToolpath(op, null);
    }

    private Entity Find(int id) => Doc.FindEntity(id) ?? throw new McpException($"There is no object {id} in the drawing.");

    private List<Entity> FindAll(IReadOnlyList<int> ids)
    {
        var byId = new Dictionary<int, Entity>();
        foreach (var e in Doc.AllEntities()) byId.TryAdd(e.Id, e);
        var missing = ids.Where(i => !byId.ContainsKey(i)).ToList();
        if (missing.Count > 0) throw new McpException($"Not in the drawing: {string.Join(", ", missing.Take(50))}.");
        return ids.Distinct().Select(i => byId[i]).ToList();
    }

    private List<Entity> Editable(List<int>? ids)
    {
        if (ids is not { Count: > 0 }) throw new McpException("ids is missing.");
        var objects = FindAll(ids);
        if (objects.FirstOrDefault(e => e.Layer is { Locked: true }) is { } locked) throw new McpException($"Object {locked.Id} is on the layer {locked.Layer!.Name}, which the user has locked.");
        return objects;
    }

    private Layer FindLayer(string name) => Doc.Layers.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new McpException($"There is no layer {name}; there are {string.Join(", ", Doc.Layers.Select(l => l.Name))}.");

    private Part FindPart(string name) => Doc.Parts.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new McpException($"There is no part {name}; there are {string.Join(", ", Doc.Parts.Select(p => p.Name))}.");

    private (Part Part, MachineOp Op) FindOperation(string name)
    {
        var all = Doc.Parts.SelectMany(p => p.Operations.Select(o => (Part: p, Op: o))).ToList();
        var found = all.Where(x => x.Op.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count == 0) found = all.Where(x => $"{x.Part.Name}/{x.Op.Name}".Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return found.Count switch
        {
            1 => found[0],
            0 => throw new McpException($"There is no operation {name}; there are {string.Join(", ", all.Select(x => $"{x.Part.Name}/{x.Op.Name}"))}."),
            _ => throw new McpException($"Several operations are called {name}: {string.Join(", ", found.Select(x => $"{x.Part.Name}/{x.Op.Name}"))}. If they are in the same part, ask the user to rename one."),
        };
    }

    private string? NewName(string? name, MachineOp? own)
    {
        if (name == null) return null;
        // The name goes into comments of the G-code, where brackets and line breaks would end them.
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.Any(c => char.IsControl(c) || c is '(' or ')' or ';' or '/')) throw new McpException("name must be 1 to 80 characters without brackets, slash and semicolon.");
        return Doc.Parts.SelectMany(p => p.Operations).Any(o => o != own && o.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ? throw new McpException($"There is already an operation {name}.") : name;
    }

    private void CheckStyle(Part part, string style)
    {
        var library = CamLibraries.FindStyleLibrary(Doc, part);
        if (library?.Find(style) == null) throw new McpException($"There is no style {style}; there are {string.Join(", ", (library?.Styles ?? []).Where(s => s.Name.Length > 0).Select(s => s.Name))}.");
    }

    /// <summary>The arguments of a call; a value of the wrong kind is an error instead of being left out.</summary>
    private sealed class Args(JsonObject json, string prefix = "")
    {
        public JsonNode? Node(string name) => json[name];

        public string? Text(string name) => json[name] is not { } n ? null : n is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new McpException($"{prefix}{name} must be a text.");

        public string Need(string name) => Text(name) is { Length: > 0 } s ? s : throw new McpException($"{prefix}{name} is missing.");

        public bool? Bool(string name) => json[name] is not { } n ? null : n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : throw new McpException($"{prefix}{name} must be true or false.");

        public double? Double(string name) => json[name] is not { } n ? null : McpValues.Double(n) ?? throw new McpException($"{prefix}{name} must be a number.");

        public int? Int(string name) => Double(name) is not { } d ? null : d == Math.Floor(d) ? (int)d : throw new McpException($"{prefix}{name} must be a whole number.");

        public List<int>? Ids(string name) => json[name] is not { } n ? null
            : n is JsonArray a && a.Select(McpValues.Double).ToList() is var list && list.All(v => v is { } d && d == Math.Floor(d)) ? list.Select(v => (int)v!.Value).ToList()
            : throw new McpException($"{prefix}{name} must be a list of ids.");

        public List<string> Names(string name) => json[name] is not { } n ? []
            : n is JsonArray a && a.All(v => v is JsonValue t && t.TryGetValue<string>(out _)) ? a.Select(v => v!.GetValue<string>()).ToList()
            : throw new McpException($"{prefix}{name} must be a list of names.");
    }
}
