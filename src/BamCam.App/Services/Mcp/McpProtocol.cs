using System.Collections.Concurrent;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BamCam.App.Services.Mcp;

/// <summary>
/// The Model Context Protocol over standard input and output, tools only: one JSON message per line. Speaks the version
/// without a handshake (2026-07-28) and the ones before it (initialize). Needs no running BamCam: only the calls of the
/// tools go there.
/// </summary>
public sealed class McpProtocol(Func<string, string, JsonObject, Task<JsonObject>> callTool, string serverVersion)
{
    public const string Modern = "2026-07-28";

    /// <summary>Versions with a handshake, the newest first.</summary>
    private static readonly string[] Legacy = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    private const string Meta = "io.modelcontextprotocol/";

    private const string Instructions =
        "Works on the drawing that is open in the BamCam window (2.5D/3D CAD/CAM). Start with get_drawing. Lengths are in the units of the " +
        "drawing, Z 0 is usually the top of the stock and depths are negative. After making or changing operations call generate_toolpaths, " +
        "read its warnings and look at get_picture. The user confirms the first change in BamCam and can undo each one. You cannot save " +
        "drawings or write G-code files; the user does that. Never call G-code safe to run: say what the user must check " +
        "(tool, feeds, depths, zero point, clamps).";

    /// <summary>Plain text in the messages (umlauts, quotes) instead of escapes.</summary>
    internal static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly ConcurrentDictionary<string, bool> _cancelled = new();
    private string _client = "";

    /// <summary>Answers messages until the input ends.</summary>
    public async Task Run(TextReader input, TextWriter output)
    {
        async Task Send(JsonObject message)
        {
            await _write.WaitAsync();
            try
            {
                await output.WriteAsync(message.ToJsonString(Json) + "\n");
                await output.FlushAsync();
            }
            finally
            {
                _write.Release();
            }
        }

        while (await input.ReadLineAsync() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonObject? message;
            try
            {
                message = JsonNode.Parse(line) as JsonObject;
            }
            catch (JsonException)
            {
                await Send(Error(null, -32700, "Parse error"));
                continue;
            }
            if (message == null || Text(message["method"]) is not { } method)
            {
                // Answers to requests are not expected: this side sends none.
                if (message?["result"] == null && message?["error"] == null) await Send(Error(message?["id"], -32600, "Invalid request"));
                continue;
            }
            var parameters = message["params"] as JsonObject ?? [];
            if (message["id"] is not { } id)
            {
                if (method == "notifications/cancelled" && parameters["requestId"] is { } cancelled) _cancelled[cancelled.ToJsonString()] = true;
                continue;
            }
            // A tool may wait for the user: the next messages are read meanwhile.
            if (method == "tools/call") _ = Call(id, parameters);
            else await Send(Answer(method, id, parameters));
        }

        async Task Call(JsonNode id, JsonObject parameters)
        {
            var answer = await CallTool(id, parameters);
            if (!_cancelled.TryRemove(id.ToJsonString(), out _)) await Send(answer);
        }
    }

    private JsonObject Answer(string method, JsonNode id, JsonObject parameters)
    {
        if (WrongVersion(id, parameters) is { } wrong) return wrong;
        switch (method)
        {
            case "server/discover":
                return Result(id, new JsonObject
                {
                    ["supportedVersions"] = new JsonArray([Modern, .. Legacy.Select(v => (JsonNode)v)]),
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["instructions"] = Instructions,
                    ["ttlMs"] = 3600000,
                    ["cacheScope"] = "public",
                });
            case "initialize":
                _client = Text(parameters["clientInfo"]?["name"]) ?? "";
                var asked = Text(parameters["protocolVersion"]);
                return Result(id, new JsonObject
                {
                    ["protocolVersion"] = Legacy.Contains(asked) ? asked : Legacy[0],
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = ServerInfo(),
                    ["instructions"] = Instructions,
                });
            case "ping":
                return Result(id, []);
            case "tools/list":
                return Result(id, new JsonObject { ["tools"] = McpToolList.ToJson(), ["ttlMs"] = 3600000, ["cacheScope"] = "public" });
            default:
                return Error(id, -32601, $"Method not found: {method}");
        }
    }

    private async Task<JsonObject> CallTool(JsonNode id, JsonObject parameters)
    {
        if (WrongVersion(id, parameters) is { } wrong) return wrong;
        var name = Text(parameters["name"]) ?? "";
        if (!McpToolList.Contains(name)) return Error(id, -32602, $"Unknown tool: {name}");
        var client = Text((parameters["_meta"] as JsonObject)?[Meta + "clientInfo"]?["name"]) ?? _client;
        try
        {
            return Result(id, await callTool(client, name, parameters["arguments"] as JsonObject ?? []));
        }
        catch (Exception ex)
        {
            return Result(id, Failure(ex.Message));
        }
    }

    /// <summary>A request that names a protocol version this side does not speak.</summary>
    private static JsonObject? WrongVersion(JsonNode id, JsonObject parameters)
    {
        if (Text((parameters["_meta"] as JsonObject)?[Meta + "protocolVersion"]) is not { } version || version == Modern || Legacy.Contains(version)) return null;
        var error = Error(id, -32022, "Unsupported protocol version");
        error["error"]!["data"] = new JsonObject { ["supported"] = new JsonArray([Modern, .. Legacy.Select(v => (JsonNode)v)]), ["requested"] = version };
        return error;
    }

    private JsonObject ServerInfo() => new() { ["name"] = "BamCam", ["version"] = serverVersion };

    private JsonObject Result(JsonNode id, JsonObject result)
    {
        result["resultType"] = "complete";
        result["_meta"] = new JsonObject { [Meta + "serverInfo"] = ServerInfo() };
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result };
    }

    private static JsonObject Error(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    /// <summary>The result of a tool that could not do what was asked.</summary>
    public static JsonObject Failure(string message) => new() { ["content"] = new JsonArray(TextContent(message)), ["isError"] = true };

    public static JsonObject TextContent(string text) => new() { ["type"] = "text", ["text"] = text };

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
