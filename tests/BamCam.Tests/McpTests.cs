using System.Text.Json.Nodes;
using BamCam.App.Services;
using BamCam.App.Services.Mcp;
using BamCam.Core.Cam;
using BamCam.Core.Geometry;
using BamCam.Core.Model;
using BamCam.Core.Post;
using BamCam.IO.Cb;
using Xunit;

namespace BamCam.Tests;

/// <summary>AI assistants (Model Context Protocol): protocol, local channel and the tools on a drawing.</summary>
[Collection(GlobalLibrariesCollection.Name)]
public class McpTests
{
    private sealed class Host : IMcpHost
    {
        private static readonly CbMeshStore Meshes = new();
        public DocumentSession Session { get; } = new(CadDocument.CreateNew())
        {
            Snapshot = doc => CbWriter.ToSnapshot(doc, Meshes), Restore = text => CbReader.FromSnapshot(text, Meshes),
        };
        public string? BusyReason { get; set; }
        public bool Allow { get; set; } = true;
        public int Asked { get; private set; }
        public List<string> Logged { get; } = [];
        public string Messages => string.Join("\n", Logged);
        public void Log(string message) => Logged.Add(message);
        public byte[] Picture(string view) => [1, 2, 3];
        public string PostProcessor { get; set; } = "Default";
        public PostResult Post(PostScope scope) => GCodePoster.Post(Session.Document, Session.Toolpaths, PostProcessorDefinition.BuiltIn().First(p => p.Name == PostProcessor), scope);

        public Task<bool> AskMayChange(string client)
        {
            Asked++;
            return Task.FromResult(Allow);
        }

        public Task<bool> Generate(PostScope scope)
        {
            foreach (var op in Session.Document.Parts.SelectMany(p => p.Operations).Where(o => o.Enabled && (scope.Operation == null || o == scope.Operation)))
                Session.SetToolpath(op, ToolpathGenerator.Generate(Session.Document, op));
            return Task.FromResult(true);
        }
    }

    private readonly Host _host = new();
    private readonly McpConnection _connection = new() { Client = "test" };
    private readonly McpTools _tools;

    public McpTests() => _tools = new McpTools(_host);

    private CadDocument Doc => _host.Session.Document;

    private async Task<JsonObject> Raw(string tool, string arguments = "{}") => await _tools.Call(_connection, tool, JsonNode.Parse(arguments)!.AsObject());

    private static string TextOf(JsonObject result) => (string)result["content"]![0]!["text"]!;

    private async Task<JsonObject> Ok(string tool, string arguments = "{}")
    {
        var result = await Raw(tool, arguments);
        Assert.True(result["isError"] == null, TextOf(result));
        return JsonNode.Parse(TextOf(result))!.AsObject();
    }

    private async Task<string> Fails(string tool, string arguments)
    {
        var before = CbWriter.ToSnapshot(Doc, new CbMeshStore());
        var result = await Raw(tool, arguments);
        Assert.True((bool?)result["isError"], TextOf(result));
        Assert.Equal(before, CbWriter.ToSnapshot(Doc, new CbMeshStore()));
        return TextOf(result);
    }

    private const string Plate = """
        {"objects":[{"type":"rectangle","corner":[0,0],"width":80,"height":50,"corner_radius":5},
                    {"type":"circle","center":[20,25],"diameter":12}]}
        """;

    [Fact]
    public async Task Draws_AddsOperations_GeneratesAndShowsGCode()
    {
        var drawn = await Ok("draw_objects", Plate);
        var ids = drawn["objects"]!.AsArray().Select(o => (int)o!["id"]!).ToList();
        await Ok("change_setup", """{"stock":{"min":[-5,-5,-10],"max":[85,55,0],"material":"Alu"}}""");
        var added = await Ok("add_operation", $$"""{"type":"profile","objects":[{{ids[0]}},{{ids[1]}}],"set":{"TargetDepth":-10,"DepthIncrement":2,"ToolDiameter":6,"HoldingTabs":{"TabMethod":"Automatic","Height":2} } }""");

        // Hole and outline together: two profiles, both with the values given.
        Assert.Equal(["Inside", "Outside"], added["operations"]!.AsArray().Select(o => (string)o!["side"]!));
        var ops = Doc.Parts[0].Operations.Cast<ProfileOp>().ToList();
        Assert.All(ops, o => Assert.Equal((-10, 6, TabMethod.Automatic, 2), (o.TargetDepth.Value, o.ToolDiameter.Value, o.HoldingTabs.Value.TabMethod, o.HoldingTabs.Value.Height)));
        Assert.Equal(3, ops[0].HoldingTabs.Value.Width); // members not given stay

        var generated = await Ok("generate_toolpaths");
        Assert.All(generated["operations"]!.AsArray(), o => Assert.Equal(-10, (double)o!["lowest_z"]!, 6));
        var gcode = await Ok("get_gcode", """{"limit":20}""");
        Assert.Contains("G21", (string)gcode["gcode"]!);
        Assert.Equal(20, (int)gcode["next_offset"]!);
        Assert.Equal(1, _host.Asked);
    }

    [Fact]
    public async Task Drilling_TellsItsDepth()
    {
        await Ok("draw_objects", Plate);
        await Ok("add_operation", """{"type":"drill","objects":[2],"set":{"TargetDepth":-10.5,"ToolDiameter":5,"PeckDistance":2}}""");
        Assert.Equal(-10.5, (double)(await Ok("generate_toolpaths"))["operations"]![0]!["lowest_z"]!, 6);
    }

    /// <summary>The post processor in use is named, also when the drawing chooses none; one for lathes warns when milling.</summary>
    [Fact]
    public async Task PostProcessorInUse_IsShown_AndWarnsWhenItLeavesOutY()
    {
        await Ok("draw_objects", Plate);
        await Ok("add_operation", """{"type":"profile","objects":[1],"set":{"TargetDepth":-2,"ToolDiameter":6}}""");
        Assert.Empty((await Ok("get_gcode"))["warnings"]!.AsArray());
        _host.PostProcessor = "LinuxCNC Turn";
        var machining = (await Ok("get_drawing"))["machining"]!;
        Assert.Equal("LinuxCNC Turn", (string)machining["post_processor"]!);
        Assert.StartsWith("default", (string)machining["post_processor_from"]!);
        var gcode = await Ok("get_gcode");
        Assert.Equal("LinuxCNC Turn", (string)gcode["post_processor"]!);
        Assert.Contains("Profile1", (string)Assert.Single(gcode["warnings"]!.AsArray())!);
        Doc.Machining.PostProcessor = "Other";
        Assert.Contains("Other", (string)(await Ok("get_drawing"))["machining"]!["post_processor_from"]!);
    }

    /// <summary>Turning, and drilling on the axis, need no Y.</summary>
    [Fact]
    public async Task LathePost_WithoutYMoves_DoesNotWarn()
    {
        _host.PostProcessor = "LinuxCNC Turn";
        await Ok("draw_objects", """{"objects":[{"type":"points","points":[[0,0]]},{"type":"line","points":[[0,5],[-20,5],[-20,8]]}]}""");
        await Ok("add_operation", """{"type":"drill","objects":[1],"set":{"TargetDepth":-10,"ToolDiameter":5}}""");
        await Ok("add_operation", """{"type":"turning","objects":[2]}""");
        Assert.DoesNotContain((await Ok("get_gcode"))["warnings"]!.AsArray(), w => ((string)w!).Contains("writes no Y"));
        Assert.Equal(2, _host.Session.Toolpaths.Count);
    }

    [Fact]
    public async Task EachChange_IsOneUndoStep()
    {
        await Ok("draw_objects", Plate);
        await Ok("add_operation", """{"type":"pocket","objects":[2],"name":"Hole","set":{"ToolDiameter":4}}""");
        Assert.Equal("Hole", Doc.Parts[0].Operations.Single().Name);
        _host.Session.Undo();
        Assert.Empty(Doc.Parts[0].Operations);
        Assert.Equal(2, Doc.AllEntities().Count());
        _host.Session.Undo();
        Assert.Empty(Doc.AllEntities());
    }

    [Fact]
    public async Task WithoutTheUsersYes_OnlyReading()
    {
        _host.Allow = false;
        Assert.Contains("does not allow", await Fails("draw_objects", Plate));
        Assert.Contains("does not allow", await Fails("draw_objects", Plate));
        Assert.Equal(1, _host.Asked); // a no holds as long as the connection
        Assert.Equal("Millimeters", (string)(await Ok("get_drawing"))["units"]!);
        _host.BusyReason = "A dialog is open.";
        Assert.Equal("A dialog is open.", TextOf(await Raw("get_drawing")));
    }

    [Fact]
    public async Task WrongArguments_LeaveTheDrawingAsItIs()
    {
        await Ok("draw_objects", Plate);
        await Ok("add_operation", """{"type":"pocket","objects":[2],"set":{"ToolDiameter":4}}""");
        Assert.Contains("must be greater than 0", await Fails("draw_objects", """{"objects":[{"type":"circle","center":[0,0],"diameter":5},{"type":"circle","center":[0,0],"diameter":0}]}"""));
        Assert.Contains("Not in the drawing: 99", await Fails("add_operation", """{"type":"drill","objects":[2,99]}"""));
        Assert.Contains("has no parameter Depth", await Fails("change_operation", """{"operation":"Pocket1","set":{"TargetDepth":-3,"Depth":3}}"""));
        Assert.Contains("one of", await Fails("change_operation", """{"operation":"Pocket1","set":{"MillingDirection":"Sideways"}}"""));
        Assert.Contains("one of", await Fails("change_operation", """{"operation":"Pocket1","set":{"MillingDirection":"7"}}"""));
        Assert.Contains("a number", await Fails("change_operation", """{"operation":"Pocket1","set":{"TargetDepth":"deep"}}"""));
        Assert.Contains("greater than 0", await Fails("change_operation", """{"operation":"Pocket1","set":{"DepthIncrement":0}}"""));
        Assert.Contains("There is no operation X", await Fails("delete_operation", """{"operation":"X"}"""));
        Assert.Contains("stock.max", await Fails("change_setup", """{"stock":{"min":[0,0,0],"max":[10,10,0]}}"""));
        Doc.Layers[0].Locked = true;
        Assert.Contains("locked", await Fails("delete_objects", """{"ids":[2]}"""));
        Assert.Contains("locked", await Fails("draw_objects", Plate));
    }

    /// <summary>Raw G-code, scripts and files are not for the assistant: neither shown nor set.</summary>
    [Fact]
    public async Task GCodeScriptsAndFiles_AreOutOfReach()
    {
        await Ok("draw_objects", Plate);
        await Ok("add_operation", """{"type":"drill","objects":[2],"set":{"ToolDiameter":4}}""");
        var shown = (await Ok("get_operation", """{"operation":"Drill1"}"""))["parameters"]!.AsObject();
        Assert.True(shown.ContainsKey("TargetDepth"));
        foreach (var name in new[] { "CustomMOPHeader", "CustomMOPFooter", "CustomScript" })
        {
            Assert.False(shown.ContainsKey(name));
            Assert.Contains("only be set by the user", await Fails("change_operation", $$"""{"operation":"Drill1","set":{"{{name}}":"M3"} }"""));
        }
        Assert.Contains("no operation ncfile", await Fails("add_operation", """{"type":"ncfile","objects":[2]}"""));
        Doc.AddEntity(new ScriptEntity());
        Assert.Contains("only be changed by the user", await Fails("change_objects", """{"ids":[3],"set":{"Script":"1"}}"""));
    }

    [Fact]
    public async Task ObjectsChanged_Moved_Copied_Deleted()
    {
        await Ok("draw_objects", """{"layer":"New","objects":[{"type":"circle","center":[10,0],"diameter":6},{"type":"polyline","closed":true,"points":[[0,0],[10,0,0,1],[10,10]]}]}""");
        Assert.Equal("New", Doc.FindEntity(1)!.Layer!.Name);
        await Ok("add_operation", """{"type":"pocket","objects":[1],"set":{"ToolDiameter":3}}""");
        await Ok("generate_toolpaths");
        await Ok("change_objects", """{"ids":[1],"set":{"Diameter":8}}""");
        Assert.Equal(8, ((CircleEntity)Doc.FindEntity(1)!).Diameter);
        Assert.Empty(_host.Session.Toolpaths); // out of date

        var copies = await Ok("transform_objects", """{"ids":[1],"rotate":90,"copies":3}""");
        var centers = copies["objects"]!.AsArray().Select(o => o!["center"]!.AsArray().Select(v => Math.Round((double)v!, 6)).ToArray()).ToList();
        Assert.Equal([[0, 10, 0], [-10, 0, 0], [0, -10, 0]], centers);
        await Ok("transform_objects", """{"ids":[1],"scale":2,"mirror":"X","center":[5,0],"move":[1,2,3]}""");
        var moved = (CircleEntity)Doc.FindEntity(1)!;
        Assert.Equal((-4, 2, 3), (Math.Round(moved.Center.X, 9), Math.Round(moved.Center.Y, 9), Math.Round(moved.Center.Z, 9)));
        Assert.Equal(16, moved.Diameter, 9);

        var deleted = await Ok("delete_objects", """{"ids":[1]}""");
        Assert.Equal("Pocket1", (string)deleted["used_by_operations"]![0]!);
        Assert.Null(Doc.FindEntity(1));
        var points = (await Ok("get_object", """{"id":2}"""))["values"]!["Points"]!.AsArray();
        Assert.Equal(1, (double)points[1]![3]!);
    }

    /// <summary>Every kind of operation offered can be made, read and changed.</summary>
    [Fact]
    public async Task EveryOperationType_CanBeAddedAndRead()
    {
        await Ok("draw_objects", """{"objects":[{"type":"line","points":[[0,5],[-20,5],[-20,8]]}]}""");
        var mesh = new SurfaceEntity();
        mesh.Vertices.AddRange([new(0, 0, 0), new(10, 0, 0), new(0, 10, -2)]);
        mesh.Faces.AddRange([0, 1, 2]);
        Doc.AddEntity(mesh);
        var types = (await Ok("list_operation_types"))["types"]!.AsArray().Select(t => (string)t!["type"]!).ToList();
        Assert.Contains("turning", types);
        foreach (var type in types)
        {
            var made = await Ok("add_operation", $$"""{"type":"{{type}}","objects":[{{(type == "profile_3d" ? 2 : 1)}}]}""");
            var name = (string)made["operations"]![0]!["name"]!;
            var read = await Ok("get_operation", $$"""{"operation":"{{name}}","descriptions":true}""");
            Assert.NotEmpty(read["parameters"]!.AsObject());
            // What is read can be set again.
            foreach (var (key, value) in read["parameters"]!.AsObject())
                await Ok("change_operation", new JsonObject { ["operation"] = name, ["set"] = new JsonObject { [key] = value!["value"]?.DeepClone() } } is var o
                    && key is "DepthIncrement" or "CutFeedrate" or "PlungeFeedrate" && (double)value["value"]! <= 0 ? $$"""{"operation":"{{name}}"}""" : o.ToJsonString());
        }
    }

    [Fact]
    public async Task EveryTool_HasValidSchema_AndAnswers()
    {
        foreach (var tool in McpToolList.ToJson())
        {
            var schema = tool!["inputSchema"]!;
            Assert.Equal("object", (string)schema["type"]!);
            foreach (var required in schema["required"]?.AsArray() ?? []) Assert.NotNull(schema["properties"]![(string)required!]);
            var result = await Raw((string)tool["name"]!);
            Assert.NotEmpty(result["content"]!.AsArray());
        }
        Assert.Equal("image/png", (string)(await Raw("get_picture"))["content"]![0]!["mimeType"]!);
    }

    // ------------------------------------------------------------------ protocol and channel

    private static async Task<List<JsonObject>> Talk(Func<string, string, JsonObject, Task<JsonObject>> call, params string[] lines)
    {
        var output = new StringWriter();
        await new McpProtocol(call, "1.2.3").Run(new StringReader(string.Join("\n", lines)), output);
        await Task.Delay(100);
        return output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
    }

    [Fact]
    public async Task Protocol_WithHandshake()
    {
        string? client = null;
        var answers = await Talk((c, tool, _) => Task.FromResult(new JsonObject { ["content"] = new JsonArray(McpProtocol.TextContent((client = c) + tool)) }),
            """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"claude","version":"1"}}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":"a","method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"get_drawing"}}""",
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"nothing"}}""",
            """{"jsonrpc":"2.0","id":4,"method":"resources/list"}""",
            "no json");
        JsonObject Of(string id) => answers.Single(a => a["id"]?.ToJsonString() == id);
        Assert.Equal("2025-06-18", (string)Of("0")["result"]!["protocolVersion"]!);
        Assert.Equal(McpToolList.Names, Of("\"a\"")["result"]!["tools"]!.AsArray().Select(t => (string)t!["name"]!));
        Assert.Equal("claudeget_drawing", (string)Of("2")["result"]!["content"]![0]!["text"]!);
        Assert.Equal("claude", client);
        Assert.Equal(-32602, (int)Of("3")["error"]!["code"]!);
        Assert.Equal(-32601, (int)Of("4")["error"]!["code"]!);
        Assert.Equal(-32700, (int)answers.Single(a => a["id"] == null)["error"]!["code"]!);
    }

    [Fact]
    public async Task Protocol_WithoutHandshake()
    {
        static string Request(int id, string method, string version, string more = "") =>
            $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"{{{method}}}","params":{{{{more}}}"_meta":{"io.modelcontextprotocol/protocolVersion":"{{{version}}}","io.modelcontextprotocol/clientInfo":{"name":"new","version":"2"} } } }""";
        var answers = await Talk((c, _, _) => Task.FromResult(new JsonObject { ["content"] = new JsonArray(McpProtocol.TextContent(c)) }),
            Request(1, "server/discover", "2026-07-28"), Request(2, "tools/call", "2026-07-28", "\"name\":\"get_drawing\","), Request(3, "tools/list", "1900-01-01"));
        Assert.Equal("2026-07-28", (string)answers[0]["result"]!["supportedVersions"]![0]!);
        Assert.Equal("complete", (string)answers[0]["result"]!["resultType"]!);
        Assert.Equal("new", (string)answers.Single(a => (int)a["id"]! == 2)["result"]!["content"]![0]!["text"]!);
        Assert.Equal(-32022, (int)answers.Single(a => (int)a["id"]! == 3)["error"]!["code"]!);
    }

    [Fact]
    public async Task Channel_CarriesCalls_AndConnectsAgain()
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        var lockFile = Path.Combine(Path.GetTempPath(), $"bamcam-{id}.lock");
        using var bridge = new McpBridge("bamcam-t" + id);
        Assert.Contains("not running", TextOf(await bridge.Call("c", "get_drawing", [])));
        for (var round = 1; round <= 2; round++)
        {
            using var server = new McpServer((c, tool, a) => Task.FromResult(new JsonObject { ["content"] = new JsonArray(McpProtocol.TextContent($"{round} {c.Client} {tool} {a["ü"]}")) }),
                "bamcam-t" + id, lockFile);
            server.Start();
            // The first call may still find the old connection half closed.
            var text = TextOf(await bridge.Call("Größe", "get_drawing", new JsonObject { ["ü"] = "a\nb" }));
            if (text.Contains("closed the connection")) text = TextOf(await bridge.Call("Größe", "get_drawing", new JsonObject { ["ü"] = "a\nb" }));
            Assert.Equal($"{round} Größe get_drawing a\nb", text);
            Assert.Single(server.Connections());
        }
        await Task.Delay(200);
        File.Delete(lockFile);
    }
}
