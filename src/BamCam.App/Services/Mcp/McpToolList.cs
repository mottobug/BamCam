using System.Text.Json.Nodes;

namespace BamCam.App.Services.Mcp;

/// <summary>The tools an AI assistant sees: names, descriptions and arguments. English, as they are read by the model.</summary>
public static class McpToolList
{
    /// <param name="Arguments">JSON properties of the arguments.</param>
    /// <param name="Required">Names of the arguments that must be given, separated by spaces.</param>
    private sealed record Tool(string Name, string Title, bool Changes, string Description, string Arguments = "", string Required = "", bool Deletes = false);

    private const string Ids = """{"type":"array","items":{"type":"integer"},"minItems":1,"description":"Ids of drawing objects"}""";
    private const string Operation = """{"type":"string","description":"Name of the operation, or Part/Operation when several parts have one of that name"}""";
    private const string Part = """{"type":"string","description":"Name of a part"}""";
    private const string Set = """{"type":"object","description":"Values by parameter name as get_operation shows them, e.g. {\"TargetDepth\": -5, \"ToolNumber\": 3, \"HoldingTabs\": {\"TabMethod\": \"Automatic\"}}"}""";
    private const string States = """{"type":"array","items":{"type":"string"},"description":"Parameter names"}""";

    private static readonly Tool[] Tools =
    [
        new("get_drawing", "Read the drawing", false,
            "Overview of the drawing open in BamCam: units, layers, number of objects, extent, selected objects, stock, the post processor in use, parts and their machining operations. Check that the post processor suits the machine (milling, turning); only the user can change it."),
        new("list_objects", "List drawing objects", false,
            "Drawing objects with id, type, layer, extent and size. Filter by layer, type or ids; long lists come in pages.",
            $$$"""{"layer":{"type":"string"},"type":{"type":"string","description":"e.g. Circle, Polyline, Rectangle"},"ids":{{{Ids}}},"selected":{"type":"boolean","description":"Only the objects the user has selected"},"offset":{"type":"integer","minimum":0},"limit":{"type":"integer","minimum":1,"maximum":500}}"""),
        new("get_object", "Read a drawing object", false,
            "All values of one drawing object, with the points of a polyline as [x, y, z, bulge] (bulge = tan(angle/4) of the arc to the next point, positive counter-clockwise).",
            """{"id":{"type":"integer"}}""", "id"),
        new("get_operation", "Read a machining operation", false,
            "All parameters of an operation: value, state (Default = from the CAM style, Value = set here, Auto = from the stock), what is possible, and why a parameter has no effect.",
            $$$"""{"operation":{{{Operation}}},"descriptions":{"type":"boolean","description":"With the explanation of each parameter"}}""", "operation"),
        new("list_operation_types", "List kinds of operations", false, "The kinds of machining operations for add_operation."),
        new("list_tools", "List tools of the library", false,
            "Milling, turning or other tools of the tool libraries available to the drawing, with number, diameter and profile, and the CAM styles.",
            $$$"""{"part":{{{Part}}}}"""),
        new("get_messages", "Read the message window", false, "The last lines of the message window of BamCam.",
            """{"lines":{"type":"integer","minimum":1,"maximum":500}}"""),
        new("get_picture", "Picture of the drawing", false,
            "The drawing with its toolpaths as a picture. Rapids are shown dashed or in their own colour. The view of the user does not change.",
            """{"view":{"type":"string","enum":["current","XY","XZ","YZ","ISO"],"description":"current = as the user sees it"}}"""),
        new("generate_toolpaths", "Generate toolpaths", false,
            "Computes the toolpaths of the enabled operations (all, of one part, or one operation) and returns warnings, estimated time and lowest Z of each.",
            $$$"""{"part":{{{Part}}},"operation":{{{Operation}}}}"""),
        new("get_gcode", "Read the G-code", false,
            "The G-code as the post processor of the drawing makes it, as text to check. No file is written: the user does that in BamCam. Long programs come in pages.",
            $$$"""{"part":{{{Part}}},"operation":{{{Operation}}},"offset":{"type":"integer","minimum":0,"description":"First line, from 0"},"limit":{"type":"integer","minimum":1,"maximum":2000} }"""),
        new("select_objects", "Select drawing objects", false, "Selects objects in the BamCam window, for example to show the user what is meant.",
            """{"ids":{"type":"array","items":{"type":"integer"},"description":"Empty: nothing selected"}}""", "ids"),

        new("draw_objects", "Draw objects", true,
            "Adds drawing objects as one undo step and returns their ids. circle: center, diameter. rectangle: corner (lower left), width, height, corner_radius. " +
            "line: points (2 or more). polyline: points as [x, y] or [x, y, z, bulge], closed. arc: center, radius, start_angle, sweep (degrees, counter-clockwise). " +
            "points: points (for drilling). text: text, position, height, font.",
            """
            {"layer":{"type":"string","description":"Name of the layer, made when missing; else the active layer"},
             "objects":{"type":"array","minItems":1,"maxItems":1000,"items":{"type":"object","required":["type"],"properties":{
              "type":{"type":"string","enum":["circle","rectangle","line","polyline","arc","points","text"]},
              "center":{"type":"array","items":{"type":"number"}},"diameter":{"type":"number"},"radius":{"type":"number"},
              "corner":{"type":"array","items":{"type":"number"}},"width":{"type":"number"},"height":{"type":"number"},"corner_radius":{"type":"number"},
              "points":{"type":"array","items":{"type":"array","items":{"type":"number"}}},"closed":{"type":"boolean"},
              "start_angle":{"type":"number"},"sweep":{"type":"number"},
              "text":{"type":"string"},"position":{"type":"array","items":{"type":"number"}},"font":{"type":"string"}}}}}
            """, "objects"),
        new("change_objects", "Change drawing objects", true,
            "Sets values of drawing objects by the names get_object shows, e.g. {\"Diameter\": 8}, or moves them to another layer.",
            $$$"""{"ids":{{{Ids}}},"set":{"type":"object"},"layer":{"type":"string"}}""", "ids", Deletes: true),
        new("transform_objects", "Move, turn, scale, mirror, copy", true,
            "In this order: scale, mirror, rotate (degrees about Z, counter-clockwise), all about center (default 0, 0), then move. With copies the originals stay and each copy goes one step further.",
            $$$"""{"ids":{{{Ids}}},"move":{"type":"array","items":{"type":"number"},"description":"[x, y] or [x, y, z]"},"rotate":{"type":"number"},"scale":{"type":"number","exclusiveMinimum":0},"mirror":{"type":"string","enum":["X","Y"],"description":"X: left and right are swapped, Y: top and bottom"},"center":{"type":"array","items":{"type":"number"}},"copies":{"type":"integer","minimum":1,"maximum":500}}""", "ids", Deletes: true),
        new("delete_objects", "Delete drawing objects", true, "Deletes drawing objects. Operations that used them are named in the answer.",
            $$$"""{"ids":{{{Ids}}}}""", "ids", Deletes: true),
        new("add_operation", "Add a machining operation", true,
            "Adds a machining operation for drawing objects, with the defaults of BamCam and the CAM style. A profile of holes and outlines together gives two operations (inside, outside). Then set the depth and the tool and generate the toolpaths.",
            $$$"""{"type":{"type":"string","description":"As list_operation_types names it, e.g. profile, pocket, drill"},"objects":{"type":"array","items":{"type":"integer"},"description":"Ids of drawing objects"},"part":{{{Part}}},"name":{"type":"string"},"set":{{{Set}}},"auto":{{{States}}} }""", "type"),
        new("change_operation", "Change a machining operation", true,
            "Changes parameters, objects, name, style or order of an operation. A parameter set to default takes the value of the CAM style again, one set to auto that of the stock.",
            $$$"""{"operation":{{{Operation}}},"set":{{{Set}}},"default":{{{States}}},"auto":{{{States}}},"objects":{{{Ids}}},"name":{"type":"string"},"enabled":{"type":"boolean"},"style":{"type":"string"},"position":{"type":"integer","minimum":1,"description":"Place in its part, 1 = first"}}""", "operation", Deletes: true),
        new("delete_operation", "Delete a machining operation", true, "Deletes a machining operation.", $$$"""{"operation":{{{Operation}}}}""", "operation", Deletes: true),
        new("change_setup", "Stock, tools and parts", true,
            "Stock, tool library, tool and CAM style of the whole drawing or, with part, of one part (made when missing). The stock is a block from min to max; min Z is its bottom, max Z its top.",
            $$$"""{"part":{{{Part}}},"stock":{"type":"object","properties":{"min":{"type":"array","items":{"type":"number"}},"max":{"type":"array","items":{"type":"number"}},"material":{"type":"string"} } },"tool_library":{"type":"string"},"tool_number":{"type":"integer","minimum":0},"tool_diameter":{"type":"number","minimum":0},"style_library":{"type":"string"},"style":{"type":"string"},"new_name":{"type":"string"},"enabled":{"type":"boolean"}}""", "", Deletes: true),
    ];

    public static bool Contains(string name) => Tools.Any(t => t.Name == name);

    /// <summary>Whether the tool changes the drawing, so that the user must have allowed it.</summary>
    public static bool Changes(string name) => Tools.First(t => t.Name == name).Changes;

    public static IEnumerable<string> Names => Tools.Select(t => t.Name);

    public static JsonArray ToJson() => new(Tools.Select(t =>
    {
        var schema = new JsonObject { ["type"] = "object", ["additionalProperties"] = false };
        if (t.Arguments.Length > 0) schema["properties"] = JsonNode.Parse(t.Arguments);
        if (t.Required.Length > 0) schema["required"] = new JsonArray(t.Required.Split(' ').Select(r => (JsonNode)r).ToArray());
        return (JsonNode)new JsonObject
        {
            ["name"] = t.Name, ["title"] = t.Title, ["description"] = t.Description, ["inputSchema"] = schema,
            ["annotations"] = new JsonObject { ["readOnlyHint"] = !t.Changes, ["destructiveHint"] = t.Deletes, ["openWorldHint"] = false },
        };
    }).ToArray());
}
